using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Checks
{
    public static class RecallChecks
    {
        private static readonly string[] Controls = { "up", "right" };
        private static readonly KLEPKeyDefinition Receipt = new KLEPKeyDefinition(new KLEPKeyId("travel"), "Travel");

        // Produce real episodes through the public character clock.
        private sealed class Move : KLEPExecutableBase
        {
            internal KLEPKeyPayload Reading;
            internal Move() : base(new KLEPExecutableDefinition("move", "Move", KLEPExecutableKind.Action,
                baseAttractiveness: 1, declaredOutputs: new[] { Receipt })) { }

            protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
            {
                context.Add(Receipt, Reading);
                return KLEPExecutableTickStatus.Succeeded;
            }
        }

        private static KLEPTransitionReceipt? Decode(MemoryEpisode episode)
        {
            if (episode.Action != "move") return null;
            foreach (var output in episode.Outputs)
            {
                var p = output.Payload;
                if (output.KeyId.Value == "travel" && p != null && p.TryGetText("origin", out var origin) &&
                    p.TryGetText("port", out var port) && p.TryGetText("arrived", out var arrived) &&
                    p.TryGetBoolean("ok", out var ok))
                    return new KLEPTransitionReceipt(origin, port, arrived, ok);
            }
            return null;
        }

        private sealed class Trial : IKLEPFragmentWorld
        {
            internal string At = "A", Middle = "B", End = "C";
            internal bool Deny;
            internal int Calls;
            public KLEPKeyPayload Observe() =>
                new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { ["place"] = At });

            public bool Invoke(string port, int argument)
            {
                Calls++;
                if (Deny || argument != 0) return false;
                if (Calls == 1 && port == "up") At = Middle;
                else if (Calls == 2 && port == "right") At = End;
                else return false;
                return true;
            }
        }

        private static void Require(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        public static void Run()
        {
            var person = new KLEPCharacter("walker", memory: new KLEPMemory(ringSize: 1, repetitions: 1));
            var move = new Move();
            person.Neuron.RegisterExecutable(move);
            person.ConfigureRoutines("travel.1", Controls.Select(p => new KLEPFragmentPort(p, false)));
            long Record(string from, string control, string to, bool ok = true)
            {
                move.Reading = new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue>
                    { ["origin"] = from, ["port"] = control, ["arrived"] = to, ["ok"] = ok });
                person.Tick();
                return person.Memory.Tick;
            }

            int decoded = 0;
            KLEPRoutineRecall Recall(Func<IKLEPFragmentWorld> open = null, string[] controls = null,
                int steps = 2, int visits = 10, int slots = 128, KLEPCharacter owner = null) =>
                new KLEPRoutineRecall(owner ?? person, "A", "C", controls ?? Controls,
                    e => { decoded++; return Decode(e); },
                    open ?? (() => throw new InvalidOperationException("Unexpected trial.")),
                    state => state.TryGetText("place", out var place) ? place : null, steps, visits, slots);

            // The first leg must come from the archive. The second occupies both stores.
            long first = Record("A", "up", "B");
            long second = Record("B", "right", "C");
            var before = person.SaveLearning();
            var result = Recall(() => new Trial());
            Require(result.Program != null && result.Reason == null && result.Checks == 2 &&
                result.EvidenceTicks.SequenceEqual(new[] { first, second }), "Missing verified receipt chain.");
            Require(result.Reviewed == 3 && decoded == 2 && result.Visits == 3, "Incorrect work or duplicate decoding.");
            Require(person.Routines.Count == 0 && person.SaveLearning().SequenceEqual(before),
                "Recall changed live learning or retained a draft.");

            // Exercise the complete public path, including the new options on one character.
            KLEPCharacter Fresh()
            {
                var walker = new KLEPCharacter("walker", memory: new KLEPMemory(ringSize: 1, repetitions: 1));
                walker.Neuron.RegisterExecutable(new Move { Reading = move.Reading });
                walker.ConfigureRoutines("travel.1", Controls.Select(p => new KLEPFragmentPort(p, false)));
                return walker;
            }
            var walker = KLEPCharacter.LoadLearning(before, Fresh);
            var recalled = Recall(() => new Trial(), owner: walker);
            Require(walker.Routines.TryRemember(recalled.Program, out var id), "Could not admit the recalled route.");
            walker = KLEPCharacter.LoadLearning(walker.SaveLearning(), Fresh);
            var live = new Trial();
            var option = KLEPRoutineOption.InstallUse(walker, "route", id, 2f, () => new Trial(), () => live,
                run => run.Final.TryGetText("place", out var at) && at == "C");
            walker.SetActionValuation((keys, action) => action == "route"
                ? new KLEPActionValue(-1.5f, "Two calls cost more than one") : null);
            walker.Agent.SetPassiveGuidance("dispatch", "1", 1f, proposal => "route");
            Require(option.Stage() && walker.Tick().Decision.SelectedExecutableId == "move" && live.Calls == 0,
                "The first offer should lose on cost without executing the recalled route.");
            Require(option.Stage(), "Could not stage the route on its return.");
            var revisit = walker.Tick();
            Require(revisit.ProvisionalExecutableId == "move" && revisit.Decision.SelectedExecutableId == "route" &&
                revisit.Decision.GuidanceAdvice?.WasApplied == true && option.Succeeded && live.Calls == 2 &&
                live.At == "C", "Valuation, passive guidance and recalled execution failed to compose.");

            Require(Recall(owner: new KLEPCharacter("stranger")).Program == null, "Borrowed somebody else's memory.");
            Require(Recall(controls: new[] { "up" }).Program == null, "Used a forbidden later control.");
            Require(Recall(steps: 1).Program == null, "Exceeded depth limit.");
            var shortSearch = Recall(visits: 2);
            Require(shortSearch.Program == null && shortSearch.Visits == 2, "Exceeded visit budget.");
            var partial = Recall(slots: 2);
            Require(partial.Program == null && partial.Reviewed == 2 && partial.Visits == 0,
                "Used partially checked evidence.");
            bool rejected = false;
            try { Recall(steps: 1 + KLEPChunkSearch.MaxLength / 2); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Require(rejected, "Allowed a route longer than the portable instruction limit.");

            void Reject(Trial trial, int checks)
            {
                var rejectedRoute = Recall(() => trial);
                Require(rejectedRoute.Program == null && rejectedRoute.Reason != null &&
                    rejectedRoute.Checks == checks && trial.Calls == checks, "Bad replay accepted or continued.");
            }
            Reject(new Trial { At = "X" }, 0);
            Reject(new Trial { Middle = "X" }, 1);
            Reject(new Trial { End = "X" }, 2);
            Reject(new Trial { Deny = true }, 1);
            Record("A", "up", "B", false);
            Require(Recall().Program == null, "A failed receipt left an older route usable.");
            Record("A", "up", "B");
            Record("A", "up", "X");
            Require(Recall().Program == null, "A changed successful destination left the old link usable.");
            Record("A", "up", "B");
            Record("A", "up", "A");
            Require(Recall().Program == null, "A stationary result left a stale link usable.");

            // An older success arriving last must not erase the newer failure.
            person.RegisterDelayedConsequence("move", new KLEPKeyDefinition(new KLEPKeyId("ack"), "Ack"), 5);
            Record("A", "up", "B");
            Record("A", "up", "A", false);
            var pending = person.Memory.PendingConsequences.ToArray();
            Require(pending.Length == 2 && person.TryCloseConsequence(pending[1].Id) &&
                person.TryCloseConsequence(pending[0].Id) && Recall().Program == null,
                "Receipt arrival order displaced the latest action.");
            long recovery = Record("A", "up", "B");
            Require(person.TryCloseConsequence(person.Memory.PendingConsequences.Single().Id), "Missing recovery.");
            var restored = Recall(() => new Trial());
            Require(restored.Program != null && restored.EvidenceTicks.SequenceEqual(new[] { recovery, second }) &&
                person.Routines.TryRemember(restored.Program, out _), "Successful recovery failed explicit admission.");
        }
    }
}
