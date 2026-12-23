using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;
using Roll4d4.Klep.Community;

namespace Roll4d4.Klep.Checks
{
    public static class PoolChecks
    {
        private static readonly KLEPKeyDefinition Reply =
            new KLEPKeyDefinition(new KLEPKeyId("reply"), "Reply");
        private sealed class Job : KLEPExecutableBase
        {
            public Job(string id, float value) : base(new KLEPExecutableDefinition(
                id, id, KLEPExecutableKind.Action, baseAttractiveness: value)) { }
        }

        private sealed class Device : IKLEPFragmentWorld
        {
            private int value;
            internal static KLEPKeyPayload Reading(int value) =>
                new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { ["value"] = value });
            public KLEPKeyPayload Observe() => Reading(value);
            public bool Invoke(string port, int argument)
            {
                if (port != "add" || argument != 0) return false;
                value++;
                return true;
            }
        }

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        private static KLEPCharacter Worker(KLEPNeuronLease lease)
        {
            var person = lease.CreateCharacter();
            person.ConfigureRoutines("pool.1", new[] { new KLEPFragmentPort("add", false) });
            person.Neuron.RegisterExecutable(new Job("ask", 2));
            person.RegisterDelayedConsequence("ask", Reply, 3);
            return person;
        }

        public static void Run()
        {
            var pool = new KLEPNeuronPool(1);
            byte[] history;
            string recipe;
            Guid ticket;
            KLEPCharacter retired;
            using (var first = pool.Rent("Ada"))
            {
                retired = Worker(first);
                var trial = new KLEPRoutineComposition(retired, null, () => new Device(),
                    Device.Reading(2), new[] { "add" }, 2);
                recipe = retired.Routines.Remember(trial.Program);
                retired.Neuron.AddKey(Reply, lifetime: KLEPKeyLifetime.Persistent);
                retired.Tick();
                ticket = retired.Memory.PendingConsequences.Single().Id;
                history = retired.SaveLearning();
            }
            using (var second = pool.Rent("Bo"))
            {
                var other = Worker(second);
                Require(other.Neuron.StableId == "Bo" && other.Memory.Tick == 0 &&
                    other.Memory.PendingConsequences.Count == 0 && other.Routines.Count == 0 &&
                    !other.TryCloseConsequence(ticket), "Leaked one worker's private state to another.");
                var trace = other.Tick();
                Require(!trace.Decision.KeySnapshot.Contains("reply") && trace.LearningUpdates.Count == 0 &&
                    trace.Decision.SelectedExecutableId == "ask", "Leaked keys or pending learning.");
            }
            using (var third = pool.Rent("Ada"))
            {
                var restored = KLEPCharacter.LoadLearning(history, () => Worker(third));
                Require(!ReferenceEquals(restored.Neuron, retired.Neuron) &&
                    !ReferenceEquals(restored.Agent, retired.Agent) &&
                    !ReferenceEquals(restored.Memory, retired.Memory) &&
                    restored.Memory.PendingConsequences.Single().Id == ticket &&
                    restored.Routines.TryGet(recipe, out var program) &&
                    program.Execute(new Device()).Final.TryGetInteger("value", out long value) && value == 2 &&
                    restored.TryResolveConsequence(ticket, Device.Reading(2)), "Lost Ada's routine or reply.");
                var next = restored.Tick();
                Require(next.Decision.CycleIndex == 2 && next.LearningUpdates.Count == 1 &&
                    !next.Decision.KeySnapshot.Contains("reply"), "Reload changed the next decision boundary.");
            }
            Require(pool.CreatedCount == 1 && pool.ReuseCount == 2 && pool.ActiveCount == 0, "Slot did not cycle.");
            try
            {
                using var bad = pool.Rent("Bo");
                KLEPCharacter.LoadLearning(history, () => Worker(bad));
                throw new InvalidOperationException("Accepted someone else's checkpoint.");
            }
            catch (InvalidDataException) { }
            Require(pool.ActiveCount == 0, "Failed restoration retained a slot.");

            // Compare the same restored choices against ordinary construction, byte for byte.
            var seed = Shift(null, null);
            Require(seed.SequenceEqual(Shift(pool, null)), "Different initial learning.");
            var expected = Shift(null, seed);
            for (int i = 0; i < 8; i++)
                Require(Shift(pool, seed).SequenceEqual(expected), "Pooled continuation changed learning.");
#if NET10_0_OR_GREATER
            // Diagnostic only. Include the whole rental, restore, selection, save and release.
            const int iterations = 128;
            long Bytes(KLEPNeuronPool owner)
            {
                long start = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < iterations; i++)
                    Require(Shift(owner, seed).AsSpan().SequenceEqual(expected), "Unexpected continuation.");
                return (GC.GetAllocatedBytesForCurrentThread() - start) / iterations;
            }
            for (int i = 0; i < 12; i++) { Shift(pool, seed); Shift(null, seed); }
            long a = Bytes(null), b = Bytes(pool), c = Bytes(pool), d = Bytes(null);
            Console.WriteLine($"12 actions, {iterations} continuations per block. Allocated bytes per shift " +
                $"fresh {a}/{d}, pooled {b}/{c}.");
#endif
        }

        private static byte[] Shift(KLEPNeuronPool pool, byte[] history)
        {
            using var lease = pool?.Rent("scout");
            KLEPCharacter Make()
            {
                var worker = lease == null ? new KLEPCharacter("scout") : lease.CreateCharacter();
                for (int i = 0; i < 12; i++)
                    worker.Neuron.RegisterExecutable(new Job("job" + i, i + 1));
                return worker;
            }
            var person = history == null ? Make() : KLEPCharacter.LoadLearning(history, Make);
            var tick = person.Tick();
            Require(tick.Decision.SelectedExecutableId == "job11" && tick.Decision.Candidates.Count == 12,
                "Changed the menu or selected the wrong job.");
            return person.SaveLearning();
        }
    }
}
