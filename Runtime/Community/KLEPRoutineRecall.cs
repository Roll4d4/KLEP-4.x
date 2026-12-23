using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;
using Roll4d4.Klep.Memory;
using Roll4d4.Klep.Planning;

namespace Roll4d4.Klep.Community
{
    /// <summary>An observed primitive result. A completed action may report a failed move.</summary>
    public readonly struct KLEPTransitionReceipt
    {
        public string From { get; }
        public string Control { get; }
        public string To { get; }
        public bool Succeeded { get; }

        public KLEPTransitionReceipt(string from, string control, string to, bool succeeded)
        {
            From = from;
            Control = control;
            To = to;
            Succeeded = succeeded;
        }
    }

    /// <summary>
    /// Propose a straight-line routine from one character's retained episodes.
    /// The host decodes actual receipts (including failures), supplies permitted
    /// unsigned controls and opens an isolated device that checks each call.
    /// This query never executes on the character or stores the proposal.
    /// </summary>
    public sealed class KLEPRoutineRecall
    {
        public KLEPAssembledProgram Program { get; }
        public string Reason { get; }
        public IReadOnlyList<PlanEdge> Route { get; } = Array.Empty<PlanEdge>();
        public IReadOnlyList<long> EvidenceTicks { get; } = Array.Empty<long>();
        public int Reviewed { get; }
        public int Visits { get; }
        public int Checks { get; }

        public KLEPRoutineRecall(KLEPCharacter person, string from, string to,
            IReadOnlyList<string> controls, Func<MemoryEpisode, KLEPTransitionReceipt?> readReceipt,
            Func<IKLEPFragmentWorld> fresh, Func<KLEPKeyPayload, string> readState,
            int maxSteps, int visitBudget = 512, int memoryBudget = 4096)
        {
            if (person == null) throw new ArgumentNullException(nameof(person));
            if (string.IsNullOrWhiteSpace(from)) throw new ArgumentException(nameof(from));
            if (string.IsNullOrWhiteSpace(to)) throw new ArgumentException(nameof(to));
            if (controls == null) throw new ArgumentNullException(nameof(controls));
            if (readReceipt == null) throw new ArgumentNullException(nameof(readReceipt));
            if (fresh == null) throw new ArgumentNullException(nameof(fresh));
            if (readState == null) throw new ArgumentNullException(nameof(readState));
            if (maxSteps < 1 || maxSteps > Math.Min(KLEPFragmentProgram.CallLimit, KLEPChunkSearch.MaxLength / 2))
                throw new ArgumentOutOfRangeException(nameof(maxSteps));
            if (visitBudget < 1) throw new ArgumentOutOfRangeException(nameof(visitBudget));
            if (memoryBudget < 1) throw new ArgumentOutOfRangeException(nameof(memoryBudget));
            if (from == to)
            {
                Reason = "Already at the requested state.";
                return;
            }

            var allowed = new HashSet<string>(controls, StringComparer.Ordinal);
            if (allowed.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("Supply nonempty control IDs.", nameof(controls));

            // Count physical slots, including overlap. Decode each completed
            // decision once. Delayed results can arrive out of action order.
            var seen = new HashSet<long>();
            var latest = new Dictionary<(string, string), (long Tick, PlanEdge Edge)>();
            var memory = person.Memory;
            var ring = Enumerable.Range(0, memory.RecentCount).Select(memory.Recent);
            foreach (var episode in ring.Concat(memory.Archive.SelectMany(c => c.Samples)))
            {
                if (Reviewed == memoryBudget)
                {
                    Reason = "Memory budget exhausted before checking all retained evidence.";
                    return;
                }
                Reviewed++;
                if ((episode.State != KLEPExecutableState.Succeeded && episode.State != KLEPExecutableState.Failed)
                    || !seen.Add(episode.Tick)) continue;
                var receipt = readReceipt(episode);
                if (!receipt.HasValue) continue;
                var move = receipt.Value;
                if (!allowed.Contains(move.Control) || string.IsNullOrWhiteSpace(move.From)) continue;
                var key = (move.From, move.Control);
                if (latest.TryGetValue(key, out var prior) && prior.Tick >= episode.Tick) continue;
                bool usable = episode.State == KLEPExecutableState.Succeeded && move.Succeeded &&
                    !string.IsNullOrWhiteSpace(move.To) && move.From != move.To;
                latest[key] = (episode.Tick, usable ? new PlanEdge(move.From, move.Control, move.To) : null);
            }

            var edges = latest.Values.Select(v => v.Edge).Where(e => e != null)
                .OrderBy(e => e.Action, StringComparer.Ordinal).ThenBy(e => e.From, StringComparer.Ordinal).ToArray();
            var search = new FrontierSearch(new PlanGraph(from, to, edges), controls, maxSteps, SearchOrder.BreadthFirst);
            IReadOnlyList<PlanEdge> route = null;
            while (!search.Exhausted && route == null && Visits < visitBudget)
            {
                Visits++;
                route = search.Step();
            }
            if (route == null)
            {
                Reason = search.Exhausted ? "No remembered route within the step limit." : "Visit budget exhausted.";
                return;
            }

            Route = Array.AsReadOnly(route.ToArray());
            EvidenceTicks = Array.AsReadOnly(route.Select(e => latest[(e.From, e.Action)].Tick).ToArray());
            var code = route.SelectMany(e => new[] {
                new KLEPInstruction(KLEPChunk.Bind, e.Action), new KLEPInstruction(KLEPChunk.Invoke)
            }).ToArray();
            var candidate = new KLEPAssembledProgram(code, Array.Empty<string>());
            var trial = new Replay(fresh(), readState, route);
            var run = candidate.Execute(trial);
            Checks = trial.Calls;
            if (!run.Passed || !trial.Matched || Checks != route.Count)
            {
                Reason = "The isolated replay contradicted the remembered route.";
                return;
            }
            Program = candidate;
        }

        // The interpreter observes on entry and after each call. Stop the
        // device at the first divergence, even if a later move could recover.
        private sealed class Replay : IKLEPFragmentWorld
        {
            private readonly IKLEPFragmentWorld device;
            private readonly Func<KLEPKeyPayload, string> readState;
            private readonly IReadOnlyList<PlanEdge> route;
            internal int Calls { get; private set; }
            internal bool Matched { get; private set; } = true;

            internal Replay(IKLEPFragmentWorld device, Func<KLEPKeyPayload, string> readState,
                IReadOnlyList<PlanEdge> route)
            {
                this.device = device;
                this.readState = readState;
                this.route = route;
            }

            public KLEPKeyPayload Observe()
            {
                var reading = device?.Observe();
                string expected = Calls == 0 ? route[0].From : route[Calls - 1].To;
                Matched = Matched && reading != null && readState(reading) == expected;
                return reading;
            }

            public bool Invoke(string port, int argument)
            {
                if (!Matched || Calls >= route.Count || port != route[Calls].Action || argument != 0) return false;
                Calls++;
                return device.Invoke(port, argument);
            }
        }
    }
}
