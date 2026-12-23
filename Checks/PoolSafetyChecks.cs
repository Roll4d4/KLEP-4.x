using System;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Ethics;

namespace Roll4d4.Klep.Checks
{
    public static class PoolSafetyChecks
    {
        private sealed class Step : KLEPExecutableBase
        {
            public Action DuringTick;
            public KLEPExecutableTickStatus Status = KLEPExecutableTickStatus.Succeeded;
            public int Cleanups;

            public Step(string id, KLEPExecutionMode mode = KLEPExecutionMode.Solo)
                : base(new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action,
                    baseAttractiveness: 1, executionMode: mode)) { }

            protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
            {
                DuringTick?.Invoke();
                return Status;
            }

            protected override void OnCleanup(KLEPExecutableExitContext context) => Cleanups++;
        }

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        private static void Reject<T>(Action action) where T : Exception
        {
            try { action(); }
            // ObjectDisposedException derives from InvalidOperationException.
            // A busy lease must remain live after a rejected return.
            catch (T error) when (error.GetType() == typeof(T)) { return; }
            throw new InvalidOperationException("Expected " + typeof(T).Name);
        }

        public static void Run()
        {
            Reservations();
            FailedConstruction();
            RetiredHandles();
            DuringCallbacks();
            Running(KLEPExecutionMode.Solo);
            Running(KLEPExecutionMode.Tandem);
        }

        private static void Reservations()
        {
            Reject<ArgumentOutOfRangeException>(() => new KLEPNeuronPool(0));
            var pool = new KLEPNeuronPool(2);
            Reject<ArgumentException>(() => pool.Rent(" "));
            var first = pool.Rent("one");
            Reject<InvalidOperationException>(() => pool.Rent("one"));
            var unused = pool.Rent("two");
            Reject<InvalidOperationException>(() => pool.Rent("three"));
            first.CreateCharacter();
            Reject<InvalidOperationException>(() => first.CreateCharacter());
            Require(pool.Capacity == 2 && pool.ActiveCount == 2, "Reservation count changed.");
            unused.Dispose();
            Reject<ObjectDisposedException>(() => unused.CreateCharacter());
            var replacement = pool.Rent("three");
            unused.Dispose();
            Require(pool.ActiveCount == 2, "A duplicate return released a different reservation.");
            replacement.Dispose();
            first.Dispose();
            Require(pool.ActiveCount == 0, "Reservations leaked.");
        }

        private static void FailedConstruction()
        {
            var pool = new KLEPNeuronPool(1);
            var lease = pool.Rent("worker");
            // Host code can run while the constructor enumerates preferences.
            var broken = new[] { 0 }.Select<int, KLEPPreference>(_ =>
            {
                Reject<InvalidOperationException>(lease.Dispose);
                Reject<InvalidOperationException>(() => lease.CreateCharacter());
                throw new FormatException("Invalid host configuration.");
            });
            Reject<FormatException>(() => lease.CreateCharacter(preferences: broken));
            Reject<InvalidOperationException>(() => lease.CreateCharacter());
            lease.Dispose();
            using var retry = pool.Rent("worker");
            Require(retry.CreateCharacter().Memory.Tick == 0, "Failed construction spoiled the slot.");
        }

        private static void RetiredHandles()
        {
            var pool = new KLEPNeuronPool(1);
            var lease = pool.Rent("worker");
            var former = lease.CreateCharacter();
            var neuron = former.Neuron;
            var agent = former.Agent;
            var key = new KLEPKeyDefinition(new KLEPKeyId("pass"), "Pass",
                defaultLifetime: KLEPKeyLifetime.Persistent);
            var oldFact = neuron.AddKey(key);
            var committed = new Step("work");
            neuron.RegisterExecutable(committed);
            former.Tick();

            // Only an accepted registration claims ownership. An independent
            // character with the same ID can commit this staged instance first.
            var pending = new Step("pending");
            neuron.RegisterExecutable(pending);
            var independent = new KLEPCharacter("worker");
            independent.Neuron.RegisterExecutable(pending);
            independent.Tick();
            Reject<InvalidOperationException>(() => independent.Neuron.RegisterExecutable(committed));
            lease.Dispose();

            // Reuse the same ID to expose checks that rely only on text IDs,
            // occurrence numbers or matching cycle counters.
            using var next = pool.Rent("worker");
            var current = next.CreateCharacter();
            var fresh = current.Neuron.AddKey(key);
            Require(!current.Neuron.RemoveKey(oldFact), "An old Key removed a new occurrence.");
            Reject<InvalidOperationException>(() => current.Neuron.ReplaceKey(oldFact, null));
            current.Neuron.RegisterExecutable(committed);
            var decision = current.Tick().Decision;
            Require(decision.SelectedExecutableId == "work" && decision.Candidates.Count == 1 &&
                decision.KeySnapshot.Contains("pass"), "Lost a root or inherited staged changes.");
            Reject<InvalidOperationException>(() => current.Neuron.RegisterExecutable(pending));

            lease.Dispose();
            Reject<ObjectDisposedException>(() => lease.CreateCharacter());
            Reject<ObjectDisposedException>(() => neuron.AddKey(key));
            Reject<ObjectDisposedException>(() => neuron.RegisterExecutable(new Step("late")));
            Reject<ObjectDisposedException>(() => neuron.GetRootExecutableDefinitionsSnapshot());
            Reject<ObjectDisposedException>(() => _ = former.Routines);
            Reject<ObjectDisposedException>(() => _ = neuron.KeyManager);
            Reject<ObjectDisposedException>(() => agent.Tick());
            Reject<ObjectDisposedException>(() => former.Tick());
            Reject<ObjectDisposedException>(() => former.SaveLearning());
            var sender = new KLEPCharacter("sender");
            sender.Neuron.AddKey(key);
            var gift = sender.Tick().Decision.KeySnapshot.Facts.Single();
            Reject<ObjectDisposedException>(() => KLEPKeyExchange.CopyKey("late", sender.Neuron, gift, neuron));
            Require(current.Neuron.RemoveKey(fresh), "A stale handle consumed the live Key.");
            var after = current.Tick().Decision;
            Require(pool.ActiveCount == 1 && after.Candidates.Count == 1 &&
                !after.KeySnapshot.Contains("pass"), "A stale handle changed the new lease.");
        }

        private static void DuringCallbacks()
        {
            var pool = new KLEPNeuronPool(1);
            var lease = pool.Rent("caller");
            int executions = 0, appraisals = 0;
            var step = new Step("act") { DuringTick = () =>
            {
                Reject<InvalidOperationException>(lease.Dispose);
                executions++;
            }};
            // Appraisal runs after the Agent has left its decision boundary.
            var rule = new KLEPWeightedEthicsRule<KLEPAgentTickTrace>("probe", 1, trace =>
            {
                Reject<InvalidOperationException>(lease.Dispose);
                appraisals++;
                return true;
            }, KLEPEmotionVector.Zero, "probe");
            var ethics = new KLEPWeightedEthicsEvaluator<KLEPAgentTickTrace>(
                "probe", "1", "valence", "arousal", KLEPEmotionVector.Zero, new[] { rule });
            var character = lease.CreateCharacter(ethics: ethics);
            character.Neuron.RegisterExecutable(step);
            character.Tick();
            Require(executions == 1 && appraisals == 1 && character.Memory.Tick == 1 &&
                pool.ActiveCount == 1, "Callback return interrupted a character decision.");
            // Exercise the Agent boundary independently of Character.Tick.
            character.Agent.Tick();
            Require(executions == 2 && pool.ActiveCount == 1, "Return interrupted a direct Agent tick.");
            lease.Dispose();
            Require(pool.ActiveCount == 0, "Return failed after callbacks finished.");
        }

        private static void Running(KLEPExecutionMode mode)
        {
            var pool = new KLEPNeuronPool(1);
            var lease = pool.Rent("runner");
            var character = lease.CreateCharacter();
            var step = new Step("run", mode) { Status = KLEPExecutableTickStatus.Running };
            character.Neuron.RegisterExecutable(step);
            character.Tick();
            var running = character.Agent.GetRootExecutableRuntimeSnapshot().Single();
            Require(running.State == KLEPExecutableState.Running && running.ExecutionMode == mode,
                "Expected an active " + mode);
            Reject<InvalidOperationException>(lease.Dispose);
            Reject<InvalidOperationException>(() => pool.Rent("other"));
            Require(step.Cleanups == 0 && pool.ActiveCount == 1, "Interrupted a running " + mode);
            step.Status = KLEPExecutableTickStatus.Succeeded;
            character.Tick();
            var finished = character.Agent.GetRootExecutableRuntimeSnapshot().Single();
            Require(finished.State == KLEPExecutableState.Succeeded &&
                finished.RunIndex == running.RunIndex, "Failed to finish the original " + mode);
            lease.Dispose();
            Require(step.Cleanups == 1 && pool.ActiveCount == 0, "Incorrect cleanup for " + mode);
        }
    }
}
