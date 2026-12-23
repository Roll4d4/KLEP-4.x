using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Planning
{
    /// <summary>
    /// A frozen projection of declared Key transitions. Each hop assumes one
    /// changing Key plus caller-supplied fixed context. Other outputs can become
    /// alternative next Keys. Full state, payloads and side effects are outside
    /// this projection, so actual execution still requires a fresh Agent decision.
    /// </summary>
    public sealed class KLEPBlobGraph
    {
        private sealed class Keys : IKLEPLockKeySource
        {
            private readonly HashSet<string> context;
            private readonly string anchor;
            internal Keys(HashSet<string> context, string anchor = null)
            {
                this.context = context;
                this.anchor = anchor;
            }
            public bool Contains(string id) => id == anchor || context.Contains(id);
        }

        private readonly ILookup<string, PlanEdge> outgoing, incoming;
        private readonly KLEPExecutableDefinition[] starters;
        private readonly HashSet<string> context;
        private readonly KLEPBlobGraph declared;
        private readonly int edgeCount;
        // A saved inspection can compare origins without retaining the whole projection.
        internal object Identity { get; } = new object();

        private static IOrderedEnumerable<PlanEdge> Ordered(IEnumerable<PlanEdge> edges) =>
            edges.OrderBy(e => e.Action, StringComparer.Ordinal)
                .ThenBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.To, StringComparer.Ordinal);

        private KLEPBlobGraph(List<PlanEdge> edges, HashSet<string> context,
            KLEPExecutableDefinition[] starters, KLEPBlobGraph declared = null)
        {
            var sorted = Ordered(edges).ToArray();
            outgoing = sorted.ToLookup(e => e.From);
            incoming = sorted.ToLookup(e => e.To);
            edgeCount = sorted.Length + (declared?.edgeCount ?? 0);
            this.context = context;
            this.starters = starters;
            this.declared = declared;
        }

        /// <summary>Preview the proposed root catalog including staged changes,
        /// without committing Keys, running behaviors or training the Planner.
        /// Supply any fixed Key IDs explicitly. With no context, only the
        /// current hypothesized Key is present at each hop.</summary>
        public static KLEPBlobGraph FromCharacter(KLEPCharacter character,
            IEnumerable<string> persistentKeys = null)
        {
            var neuron = character?.Neuron ?? throw new ArgumentNullException(nameof(character));
            var roots = neuron.CaptureProposedCatalogRoots();
            var map = KLEPExecutableStructuralMapper.Build(
                neuron.FormatCatalogRevision(neuron.GetProposedCatalogRevision()), roots);
            return FromMap(map, roots.ToDictionary(r => r.Executable.StableId, r => r.Executable.Definition),
                persistentKeys);
        }

        /// <summary>Reuse an existing structural map and its matching definitions.
        /// The catalog is indexed once, independently of the inspection budget.</summary>
        public static KLEPBlobGraph FromMap(KLEPExecutableStructuralMap map,
            IReadOnlyDictionary<string, KLEPExecutableDefinition> roots, IEnumerable<string> persistentKeys = null)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            if (!map.IsValid) throw new ArgumentException("Invalid structural map.", nameof(map));
            if (roots == null) throw new ArgumentNullException(nameof(roots));
            var context = new HashSet<string>(persistentKeys ?? Array.Empty<string>(), StringComparer.Ordinal);
            if (context.Any(string.IsNullOrWhiteSpace)) throw new ArgumentException(nameof(persistentKeys));
            var baseline = new Keys(context);
            var starters = new List<KLEPExecutableDefinition>();
            var dependent = new Dictionary<string, KLEPExecutableDefinition>(StringComparer.Ordinal);
            foreach (var node in map.Snapshot.Roots)
            {
                if (node.ExecutionMode != KLEPExecutionMode.Solo || node.GuaranteedDeclaredOutputs.Count == 0) continue;
                if (!roots.TryGetValue(node.StableExecutableId, out var root) || root == null ||
                    root.StableId != node.StableExecutableId || root.ExecutionMode != node.ExecutionMode ||
                    root.DeclaredOutputs.Count != node.GuaranteedDeclaredOutputs.Count ||
                    node.GuaranteedDeclaredOutputs.Any(o => !root.DeclaresOutput(o.KeyId)))
                    throw new ArgumentException("The map and root declarations disagree.", nameof(roots));

                // A sensor can produce a Key even without a positive prerequisite.
                if (Allows(root, baseline)) starters.Add(root);
                else dependent.Add(root.StableId, root);
            }

            var edges = new List<PlanEdge>();
            foreach (var relation in map.KeyRelations)
            {
                string from = relation.KeyId.Value;
                if (context.Contains(from)) continue;
                var keys = new Keys(context, from);
                // Several positive leaves may refer to one Key within a Lock.
                foreach (var id in relation.PositiveConsumers.Where(c => c.Consumer.IsRoot)
                    .Select(c => c.Consumer.StableExecutableId).Distinct(StringComparer.Ordinal))
                {
                    if (!dependent.TryGetValue(id, out var root) || !Allows(root, keys)) continue;
                    Append(edges, root, from, context);
                }
            }
            return new KLEPBlobGraph(edges, context, starters.ToArray());
        }

        /// <summary>For hosts that have already evaluated their transition conditions.</summary>
        public static KLEPBlobGraph FromEdges(IEnumerable<PlanEdge> edges)
        {
            if (edges == null) throw new ArgumentNullException(nameof(edges));
            var links = edges.ToList();
            if (links.Any(e => e == null || string.IsNullOrWhiteSpace(e.From) ||
                string.IsNullOrWhiteSpace(e.Action) || string.IsNullOrWhiteSpace(e.To)))
                throw new ArgumentException("Every transition needs a source, an Executable and an output.", nameof(edges));
            return new KLEPBlobGraph(links, new HashSet<string>(), Array.Empty<KLEPExecutableDefinition>());
        }

        private static bool Allows(KLEPExecutableDefinition root, Keys keys) =>
            root.ValidationLocks.All(l => l.Evaluate(keys).IsSatisfied) &&
            root.ExecutionLocks.All(l => l.Evaluate(keys).IsSatisfied);

        private static void Append(List<PlanEdge> edges, KLEPExecutableDefinition root,
            string from, HashSet<string> context)
        {
            foreach (var output in root.DeclaredOutputs)
            {
                string to = output.Id.Value;
                if (from != to && !context.Contains(to)) edges.Add(new PlanEdge(from, root.StableId, to));
            }
        }

        // A context-only producer is considered once at departure. It does not
        // become an artificial producer from every intermediate state.
        internal KLEPBlobGraph Query(string here, string target)
        {
            if (string.IsNullOrWhiteSpace(here)) throw new ArgumentException(nameof(here));
            if (string.IsNullOrWhiteSpace(target)) throw new ArgumentException(nameof(target));
            if (starters.Length == 0) return this;
            var edges = new List<PlanEdge>();
            var keys = new Keys(context, here);
            foreach (var root in starters)
                if (Allows(root, keys)) Append(edges, root, here, context);
            return new KLEPBlobGraph(edges, context, Array.Empty<KLEPExecutableDefinition>(), this);
        }

        internal IEnumerable<PlanEdge> Links(string key, bool reverse)
        {
            var local = (reverse ? incoming : outgoing)[key];
            if (declared == null) return local;
            var existing = declared.Links(key, reverse);
            return local.Any() ? Ordered(local.Concat(existing)).ToArray() : existing;
        }

        /// <summary>Each inspection expands at most one Key from one end.
        /// Joins are suggestions. No exhaustive cut search is performed here.</summary>
        public KLEPPartialPlan Inspect(string here, string target, SearchOrder order, int budget) =>
            new KLEPPartialPlan(this, here, target, order, budget);

        /// <summary>Exact minimum hops within this projection, independent of partial plans.</summary>
        public int? Distance(string here, string target) =>
            Query(here, target).Distances(here).TryGetValue(target, out int n) ? n : (int?)null;

        /// <summary>Optional exhaustive control for small projections. Repeats
        /// a breadth-first search after removing each relevant Key or action.</summary>
        public KLEPBlobAnalysis Analyze(string here, string target, int maxEdges = 256)
        {
            if (maxEdges < 0) throw new ArgumentOutOfRangeException(nameof(maxEdges));
            var graph = Query(here, target);
            if (graph.edgeCount > maxEdges)
                throw new InvalidOperationException("The graph exceeds the exhaustive analysis budget.");
            return new KLEPBlobAnalysis(graph, here, target);
        }

        internal Dictionary<string, int> Distances(string origin, bool reverse = false,
            string exclude = null, string omit = null)
        {
            var costs = new Dictionary<string, int> { [origin] = 0 };
            var queue = new Queue<string>();
            queue.Enqueue(origin);
            while (queue.Count > 0)
            {
                string at = queue.Dequeue();
                foreach (var e in Links(at, reverse))
                {
                    string next = reverse ? e.From : e.To;
                    if (e.Action == omit || next == exclude || costs.ContainsKey(next)) continue;
                    costs.Add(next, costs[at] + 1);
                    queue.Enqueue(next);
                }
            }
            return costs;
        }
    }

    /// <summary>Reachability under single interventions in the supplied graph.
    /// A null distance after removing a Key or action means it was mandatory.</summary>
    public sealed class KLEPBlobAnalysis
    {
        public int? Steps { get; }
        public IReadOnlyCollection<string> Reached { get; }
        public IReadOnlyDictionary<string, int?> WithoutKey { get; }
        public IReadOnlyDictionary<string, int?> WithoutAction { get; }
        public IReadOnlyList<string> Blobs { get; }

        internal KLEPBlobAnalysis(KLEPBlobGraph graph, string here, string target)
        {
            int? Length(Dictionary<string, int> distances) =>
                distances.TryGetValue(target, out int n) ? n : (int?)null;
            var forward = graph.Distances(here);
            var back = graph.Distances(target, reverse: true);
            Reached = forward.Keys;
            Steps = Length(forward);
            var keys = new Dictionary<string, int?>();
            var actions = new Dictionary<string, int?>();
            foreach (string key in forward.Keys)
            {
                if (here == target || !back.ContainsKey(key)) continue;
                if (key != here && key != target) keys.Add(key, Length(graph.Distances(here, exclude: key)));
                foreach (var edge in graph.Links(key, false))
                    if (back.ContainsKey(edge.To) && !actions.ContainsKey(edge.Action))
                        actions.Add(edge.Action, Length(graph.Distances(here, omit: edge.Action)));
            }
            WithoutKey = new System.Collections.ObjectModel.ReadOnlyDictionary<string, int?>(keys);
            WithoutAction = new System.Collections.ObjectModel.ReadOnlyDictionary<string, int?>(actions);
            Blobs = Array.AsReadOnly(keys.Keys.Where(k => !keys[k].HasValue || keys[k] > Steps)
                .OrderBy(k => forward[k]).ThenBy(k => k, StringComparer.Ordinal).ToArray());
        }
    }
}
