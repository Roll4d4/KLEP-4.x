using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Planning
{
    public sealed partial class PlanGraph
    {
        private readonly Projection projection;

        // One frozen decision per graph. Never run an Executable or stage a
        // fact during search. The two workers share lazily expanded edges.
        public static PlanGraph FromNeuron(KLEPAgentGuidanceContext context, KLEPKeyId target) =>
            FromDecision(context.Trace.Decision, context.RootExecutables, target);

        internal static PlanGraph FromDecision(KLEPDecisionTrace decision,
            IReadOnlyList<KLEPExecutableDefinition> roots, KLEPKeyId target)
        {
            if (string.IsNullOrWhiteSpace(target.Value)) throw new ArgumentException(nameof(target));
            var model = new Projection(decision, roots, target);
            return new PlanGraph(model.Start, Projection.Reached, model);
        }

        private PlanGraph(string start, string goal, Projection model)
            : this(start, goal, Array.Empty<PlanEdge>()) => projection = model;

        public string Describe(string state) => projection?.Describe(state) ?? state;

        // KLEP presence Locks ignore multiplicity, scope and payload. Preserve
        // the longest visible lifetime if several occurrences have the same ID.
        private sealed class KeyState : IKLEPLockKeySource
        {
            private readonly SortedDictionary<string, KLEPKeyLifetime> keys =
                new SortedDictionary<string, KLEPKeyLifetime>(StringComparer.Ordinal);
            public bool Contains(string id) => keys.ContainsKey(id);
            internal void Add(string id, KLEPKeyLifetime lifetime)
            {
                if (!keys.ContainsKey(id) || lifetime == KLEPKeyLifetime.Persistent)
                    keys[id] = lifetime;
            }
            internal KeyState Next()
            {
                var next = new KeyState();
                foreach (var pair in keys)
                    if (pair.Value == KLEPKeyLifetime.Persistent) next.Add(pair.Key, pair.Value);
                return next;
            }
            internal string Id => "state/" + string.Concat(keys.Select(k =>
                FormattableString.Invariant($"{(int)k.Value}/{k.Key.Length}:{k.Key}")));
            public override string ToString() => keys.Count == 0 ? "No Keys" : string.Join(", ", keys.Keys);
        }

        private sealed class Projection
        {
            internal const string Reached = "target";
            private readonly KLEPKeyId target;
            private readonly Dictionary<string, KeyState> states = new Dictionary<string, KeyState>();
            private readonly List<(KLEPExecutableDefinition definition, KLEPExecutableStructuralNode node)>
                producers = new List<(KLEPExecutableDefinition, KLEPExecutableStructuralNode)>();
            private readonly HashSet<string> eligible;
            internal string Start { get; }

            internal Projection(KLEPDecisionTrace decision, IReadOnlyList<KLEPExecutableDefinition> roots,
                KLEPKeyId target)
            {
                this.target = target;
                var initial = new KeyState();
                foreach (var fact in decision.KeySnapshot.Facts) initial.Add(fact.KeyId.Value, fact.Lifetime);
                Start = Intern(initial);
                eligible = new HashSet<string>(decision.Candidates.Where(c => c.IsEligible && c.Score.HasValue)
                    .Select(c => c.StableId), StringComparer.Ordinal);
                var map = decision.StructuralMap.ActiveAssessment;
                foreach (var root in roots.OrderBy(r => r.StableId, StringComparer.Ordinal))
                {
                    // The lane determines schedulability. A producer's role label
                    // says nothing about which Locks its emitted Keys can open.
                    if (root.ExecutionMode != KLEPExecutionMode.Solo) continue;
                    if (map.TryGetExecutable(root.StableId, out var node) && node.IsRoot &&
                        node.GuaranteedDeclaredOutputs.Count > 0) producers.Add((root, node));
                }
            }

            private string Intern(KeyState state)
            {
                if (state.Contains(target.Value)) return Reached;
                string id = state.Id;
                states.TryAdd(id, state);
                return id;
            }

            internal string Describe(string id) => id == Reached ? target.Value :
                states.TryGetValue(id, out var state) ? state.ToString() : id;

            internal IReadOnlyList<PlanEdge> Expand(string id)
            {
                if (!states.TryGetValue(id, out var state)) return Array.Empty<PlanEdge>();
                var result = new List<PlanEdge>();
                foreach (var (definition, node) in producers)
                {
                    if (id == Start && !eligible.Contains(definition.StableId)) continue;
                    if (!definition.ValidationLocks.All(l => l.Evaluate(state).IsSatisfied) ||
                        !definition.ExecutionLocks.All(l => l.Evaluate(state).IsSatisfied)) continue;
                    var next = state.Next();
                    foreach (var output in node.GuaranteedDeclaredOutputs)
                        next.Add(output.KeyId.Value, output.DefaultLifetime);
                    string to = Intern(next);
                    if (to != id) result.Add(new PlanEdge(id, definition.StableId, to));
                }
                return result.AsReadOnly();
            }
        }
    }
}
