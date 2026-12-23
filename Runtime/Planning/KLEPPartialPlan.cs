using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Roll4d4.Klep.Planning
{
    /// <summary>
    /// Bidirectional, budgeted inspection of declared transitions. Keep at most two
    /// edges at either end. The unexamined middle remains unknown, even on overlap.
    /// Missing exits and producers describe the projection, never the external world.
    /// </summary>
    public class KLEPPartialPlan
    {
        // Retain only the moves nearest the origin, even at great structural depth.
        private sealed class Probe
        {
            internal readonly string Key;
            internal readonly int Depth;
            internal readonly PlanEdge[] Near;
            internal readonly string NearestJoin;
            internal Probe(string key, Probe prior = null, PlanEdge move = null, bool fromJoin = false)
            {
                Key = key;
                NearestJoin = fromJoin ? prior.Key : prior?.NearestJoin;
                Depth = prior == null ? 0 : prior.Depth + 1;
                Near = prior == null ? Array.Empty<PlanEdge>() :
                    prior.Near.Length == 2 ? prior.Near : prior.Near.Append(move).ToArray();
            }
        }

        private sealed class Side
        {
            internal readonly LinkedList<Probe> Queue = new LinkedList<Probe>();
            internal readonly HashSet<string> Seen = new HashSet<string>();
            internal readonly List<Probe> Joins = new List<Probe>();
            internal Probe End;

            internal Side(string origin)
            {
                Queue.AddLast(new Probe(origin));
                Seen.Add(origin);
            }

            internal Probe Focus => End == null && Queue.Count == 0 ? null :
                Joins.OrderBy(p => p.Depth).FirstOrDefault() ?? End ??
                Queue.OrderByDescending(p => p.Depth).FirstOrDefault();
        }

        private readonly object source;
        private readonly bool exhaustedApart;
        public string Origin { get; }
        public string Target { get; }
        public SearchOrder Order { get; }
        public IReadOnlyList<string> Log { get; }
        public IReadOnlyCollection<string> Inspected { get; }
        public IReadOnlyCollection<string> Guesses { get; }
        public IReadOnlyDictionary<string, string> Neighborhoods { get; }
        public IReadOnlyDictionary<string, int> FoundAt { get; }
        public IReadOnlyList<string> DeadEnds { get; }
        public IReadOnlyCollection<string> MissingProducers { get; }
        public IReadOnlyDictionary<string, string> BoundaryBlobs { get; }
        public IReadOnlyCollection<string> MissingExits { get; }
        public IReadOnlyList<PlanEdge> Prefix { get; }
        public IReadOnlyList<PlanEdge> Tail { get; }
        public string Aim { get; }
        public IReadOnlyList<string> Ahead { get; }
        public IReadOnlyList<string> Behind { get; }
        public int Relations { get; private set; }
        public int FirstGuess { get; private set; }
        public int FirstLead { get; private set; }
        public int LocalChecks { get; private set; }
        public bool Exhausted { get; private set; }
        public string MetAt { get; private set; }

        protected internal KLEPPartialPlan(KLEPBlobGraph graph, string here, string target,
            SearchOrder order, int budget)
        {
            if (budget < 0) throw new ArgumentOutOfRangeException(nameof(budget));
            if (order != SearchOrder.DepthFirst && order != SearchOrder.BreadthFirst)
                throw new ArgumentOutOfRangeException(nameof(order));
            source = graph?.Identity ?? throw new ArgumentNullException(nameof(graph));
            graph = graph.Query(here, target);
            Origin = here;
            Target = target;
            Order = order;
            bool Valid(string at, PlanEdge edge) => edge.From == at && graph.Links(at, false).Contains(edge);
            var log = new List<string>();
            var inspected = new HashSet<string>();
            var guesses = new HashSet<string>();
            var neighborhoods = new Dictionary<string, string>();
            var foundAt = new Dictionary<string, int>();
            var deadEnds = new List<string>();
            var missingProducers = new HashSet<string>();
            var boundaryBlobs = new Dictionary<string, string>();
            var missingExits = new HashSet<string>();
            var prefix = new List<PlanEdge>();
            var tail = new List<PlanEdge>();

            var forward = new Side(here);
            var back = new Side(target);
            if (here != target)
            {
                for (int i = 0; i < budget; i++)
                {
                    bool reverse = i % 2 == 1;
                    if ((reverse ? back : forward).Queue.Count == 0) reverse = !reverse;
                    var side = reverse ? back : forward;
                    if (side.Queue.Count == 0) break;
                    Visit(side, reverse);
                    if (MetAt != null) break;
                    if (i == 0 && forward.Queue.Count > 0)
                    {
                        LocalChecks++;
                        if (Valid(here, forward.Queue.First.Value.Near[0])) FirstLead = log.Count;
                    }
                }
            }

            Exhausted = here == target || MetAt != null ||
                (forward.Queue.Count == 0 && back.Queue.Count == 0);
            // Exhausted also includes early success. Only two drained queues
            // with no overlap or reached endpoint establish a disconnected search.
            exhaustedApart = Exhausted && here != target && forward.End == null && back.End == null;
            Ahead = Array.AsReadOnly(forward.Joins.OrderBy(p => p.Depth).Select(p => p.Key).ToArray());
            Behind = Array.AsReadOnly(back.Joins.OrderByDescending(p => p.Depth).Select(p => p.Key).ToArray());
            var focus = forward.Focus;
            Aim = focus?.Key;
            string at = here;
            if (focus != null)
            {
                foreach (var e in focus.Near)
                {
                    LocalChecks++;
                    if (!Valid(at, e)) break;
                    prefix.Add(e);
                    at = e.To;
                }
            }
            var finish = back.Focus;
            if (finish != null && at != target)
            {
                tail.AddRange(finish.Near.Reverse());
                int overlap = tail.FindIndex(e => e.From == at);
                if (overlap > 0) tail.RemoveRange(0, overlap);
            }

            Log = log.AsReadOnly();
            Inspected = Array.AsReadOnly(inspected.ToArray());
            Guesses = Array.AsReadOnly(guesses.ToArray());
            Neighborhoods = new ReadOnlyDictionary<string, string>(neighborhoods);
            FoundAt = new ReadOnlyDictionary<string, int>(foundAt);
            DeadEnds = deadEnds.AsReadOnly();
            MissingProducers = Array.AsReadOnly(missingProducers.ToArray());
            BoundaryBlobs = new ReadOnlyDictionary<string, string>(boundaryBlobs);
            MissingExits = Array.AsReadOnly(missingExits.ToArray());
            Prefix = prefix.AsReadOnly();
            Tail = tail.AsReadOnly();

            void Visit(Side side, bool reverse)
            {
                var probe = side.Queue.First.Value;
                side.Queue.RemoveFirst();
                string key = probe.Key;
                // Both directions inspect a Key at most once. Stop on their first overlap.
                // Meeting structurally does not promote the middle to a checked plan.
                if (!inspected.Add(key))
                {
                    MetAt = key;
                    side.End = probe;
                    log.Add("Both reached " + key);
                    return;
                }
                if (key == (reverse ? here : target))
                {
                    side.End = probe;
                    side.Queue.Clear();
                    log.Add((reverse ? "Back" : "Forward") + " reached " + key);
                    return;
                }
                var inputs = graph.Links(key, true);
                var outputs = graph.Links(key, false);
                int incoming = inputs.Count();
                int outgoing = outputs.Count();
                Relations += incoming + outgoing;
                bool join = key != here && key != target && incoming > 1 && outgoing > 0 &&
                    inputs.Select(e => e.Action).Distinct().Skip(1).Any();
                if (join)
                {
                    side.Joins.Add(probe);
                    if (guesses.Add(key))
                    {
                        foundAt.Add(key, log.Count + 1);
                        var into = inputs.Select(e => e.From);
                        var exits = outputs.Select(e => e.To);
                        neighborhoods[key] = string.Join(" / ", into) + " → [" + key + "] → " +
                            string.Join(" / ", exits);
                    }
                    if (FirstGuess == 0) FirstGuess = log.Count + 1;
                }
                bool dead = (reverse ? incoming : outgoing) == 0;
                string label = (reverse ? "Back  " : "Forward  ") + key;
                if (dead)
                {
                    deadEnds.Add(label);
                    (reverse ? missingProducers : missingExits).Add(key);
                    if (probe.NearestJoin != null) boundaryBlobs[key] = probe.NearestJoin;
                }
                log.Add(label + $"    {incoming} in / {outgoing} out" +
                    (dead ? "    gap" : join ? "    possible blob" : ""));
                if (dead) return;
                var links = reverse ? inputs : outputs;
                foreach (var edge in order == SearchOrder.DepthFirst ? links.Reverse() : links)
                {
                    string from = edge.From;
                    string to = edge.To;
                    string next = reverse ? from : to;
                    if (!side.Seen.Add(next)) continue;
                    var child = new Probe(next, probe, edge, join);
                    if (order == SearchOrder.DepthFirst) side.Queue.AddFirst(child);
                    else side.Queue.AddLast(child);
                }
            }
        }

        /// <summary>Compare depth and breadth inquiries on one frozen graph.
        /// Return possible downstream Keys and their nearest inferred joins only
        /// when both observed the two open ends and agreed on distinct joins.</summary>
        public static Dictionary<string, string> Frontiers(KLEPPartialPlan a, KLEPPartialPlan b, string location)
        {
            if (a == null || b == null) throw new ArgumentNullException(a == null ? nameof(a) : nameof(b));
            if (a.source != b.source || a.Origin != b.Origin || a.Target != b.Target || a.Order == b.Order)
                throw new ArgumentException("Compare opposite search orders on one graph and one query.");
            var ends = new Dictionary<string, string>();
            if (a.MetAt != null || b.MetAt != null || !a.MissingExits.Contains(location) ||
                !b.MissingExits.Contains(location) || !a.BoundaryBlobs.TryGetValue(location, out var left) ||
                !b.BoundaryBlobs.TryGetValue(location, out var other) || left != other) return ends;
            foreach (var key in a.MissingProducers.Intersect(b.MissingProducers))
                if (a.BoundaryBlobs.TryGetValue(key, out var right) &&
                    b.BoundaryBlobs.TryGetValue(key, out var second) && right == second && left != right)
                    ends.Add(key, right);
            return ends;
        }

        /// <summary>
        /// Prefer the agreed blob boundaries. Optionally consider the directly
        /// observed open ends when both inquiries ran out of reachable Keys
        /// in both directions without connecting. No extra visits are made.
        /// These are possible outputs to investigate, never guaranteed effects.
        /// </summary>
        public static IReadOnlyList<string> Candidates(KLEPPartialPlan a, KLEPPartialPlan b,
            string location, bool allowExhaustedFallback, out bool usedFallback)
        {
            var agreed = Frontiers(a, b, location);
            usedFallback = false;
            if (agreed.Count != 0)
                return Array.AsReadOnly(agreed.Keys.OrderBy(id => id, StringComparer.Ordinal).ToArray());
            if (!allowExhaustedFallback || !a.exhaustedApart || !b.exhaustedApart ||
                !a.MissingExits.Contains(location) || !b.MissingExits.Contains(location))
                return Array.Empty<string>();

            var direct = a.MissingProducers.Intersect(b.MissingProducers, StringComparer.Ordinal)
                .OrderBy(id => id, StringComparer.Ordinal).ToArray();
            usedFallback = direct.Length != 0;
            return Array.AsReadOnly(direct);
        }
    }
}
