using System;
using System.Collections.Generic;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    public readonly struct KLEPDiscoveryMove
    {
        public string Action { get; }
        public KLEPKeyValue Argument { get; }
        public KLEPDiscoveryMove(string action, KLEPKeyValue argument = default)
        {
            Action = action;
            Argument = argument;
        }
    }

    public sealed class KLEPDiscoveryPlan
    {
        public IReadOnlyList<KLEPDiscoveryMove> Moves { get; }
        public IReadOnlyList<KLEPKeyPayload> States { get; }
        public int Inspected { get; }
        public bool Found => States.Count != 0;
        public bool Uncertain { get; }
        public bool Truncated { get; }
        public bool Incomplete { get; }
        // Closure concerns this learned model and these finite choices only.
        public bool Exhausted => !Found && !Truncated && !Incomplete;
        public IReadOnlyList<KLEPKeyPayload> Reachable { get; }
        private readonly Dictionary<KLEPKeyPayload, Step> seen =
            new Dictionary<KLEPKeyPayload, Step>(new StateComparer());

        public IReadOnlyList<KLEPDiscoveryMove> PathTo(KLEPKeyPayload state)
        {
            if (!seen.TryGetValue(state, out var step))
                throw new ArgumentException("State was not admitted to this search.", nameof(state));
            var moves = new KLEPDiscoveryMove[step.Depth];
            for (; step.Previous != null; step = step.Previous) moves[step.Depth - 1] = step.Move;
            return Array.AsReadOnly(moves);
        }

        // Supply desired fields or a pure test on the projected state.
        // A null result means a possible but disputed outcome.
        public KLEPDiscoveryPlan(KLEPDiscovery model, KLEPKeyPayload start, KLEPKeyPayload goal,
            IReadOnlyList<KLEPDiscoveryMove> choices, int depth = 6, int limit = 256,
            Func<KLEPKeyPayload, bool?> evaluate = null)
        {
            if (evaluate == null && goal.Count == 0) throw new ArgumentException("Specify a goal.", nameof(goal));
            if (depth < 0 || limit < 1) throw new ArgumentOutOfRangeException();
            var root = new Step(null, default, start);
            var open = new Queue<Step>();
            var admitted = new List<KLEPKeyPayload> { start };
            seen.Add(start, root);
            open.Enqueue(root);
            Step disputed = null, solved = null;
            while (open.Count > 0)
            {
                var at = open.Dequeue();
                Inspected++;
                bool unknown = false;
                bool? reached = evaluate != null ? evaluate(at.State) : Match(model, at.State, goal, out unknown);
                if (unknown || !reached.HasValue) Incomplete = true;
                if (reached == true) { solved = at; break; }
                if (!reached.HasValue && disputed == null) disputed = at;
                foreach (var move in choices)
                {
                    var after = model.Project(at.State, move.Action, move.Argument, out bool missing);
                    if (missing) Incomplete = true;
                    if (after == null || seen.ContainsKey(after)) continue;
                    // Probe even at a boundary. A back edge consumes no state or depth.
                    if (at.Depth >= depth || seen.Count >= limit)
                    {
                        Truncated = true;
                        continue;
                    }
                    var child = new Step(at, move, after);
                    seen.Add(after, child);
                    admitted.Add(after);
                    open.Enqueue(child);
                }
            }
            Reachable = admitted.AsReadOnly();
            // Prefer a consensus plan. A disputed plan is a proposed experiment.
            Uncertain = solved == null && disputed != null;
            var end = solved ?? disputed;
            Moves = end == null ? Array.Empty<KLEPDiscoveryMove>() : PathTo(end.State);
            var states = new Stack<KLEPKeyPayload>();
            for (var p = end; p != null; p = p.Previous) states.Push(p.State);
            States = Array.AsReadOnly(states.ToArray());
        }

        private static bool? Match(KLEPDiscovery model, KLEPKeyPayload state, KLEPKeyPayload goal, out bool unknown)
        {
            bool possible = true;
            unknown = false;
            foreach (var target in goal.Fields)
            {
                var law = model.Reading(target.Name);
                if (law == null)
                {
                    if (!state.TryGetValue(target.Name, out var v) || v.Kind != target.Value.Kind) unknown = true;
                    if (!v.Equals(target.Value)) possible = false;
                    continue;
                }
                int matches = 0;
                foreach (var h in law.Fits)
                {
                    var guess = h.Predict(state);
                    if (guess.Kind != target.Value.Kind) unknown = true;
                    if (guess.Equals(target.Value)) matches++;
                }
                if (matches == 0) possible = false;
                if (law.Fits.Count == 0 || (matches > 0 && matches < law.Fits.Count)) unknown = true;
            }
            if (!possible) return false;
            return unknown ? (bool?)null : true;
        }

        private sealed class Step
        {
            internal readonly Step Previous;
            internal readonly KLEPDiscoveryMove Move;
            internal readonly KLEPKeyPayload State;
            internal readonly int Depth;
            internal Step(Step previous, KLEPDiscoveryMove move, KLEPKeyPayload state)
            {
                Previous = previous;
                State = state;
                Move = move;
                Depth = previous == null ? 0 : previous.Depth + 1;
            }
        }

        // KeyPayload fields are sorted by opaque ID. Preserve type and value in state identity.
        internal sealed class StateComparer : IEqualityComparer<KLEPKeyPayload>
        {
            public bool Equals(KLEPKeyPayload x, KLEPKeyPayload y)
            {
                if (x.Count != y.Count) return false;
                for (int i = 0; i < x.Count; i++)
                    if (x.Fields[i].Name != y.Fields[i].Name ||
                        !x.Fields[i].Value.Equals(y.Fields[i].Value)) return false;
                return true;
            }

            public int GetHashCode(KLEPKeyPayload x)
            {
                int hash = 0;
                foreach (var field in x.Fields) hash = unchecked(hash * 31 + field.Value.GetHashCode());
                return hash;
            }
        }
    }
}
