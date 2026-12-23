using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Planning
{
    public enum SearchOrder { DepthFirst, BreadthFirst }

    // One predicted transition. Only the first Executable is offered
    // to the Agent, which rechecks actual evidence and eligibility next tick.
    public sealed class PlanEdge
    {
        public PlanEdge(string from, string action, string to)
        {
            From = from ?? throw new ArgumentNullException(nameof(from));
            Action = action ?? throw new ArgumentNullException(nameof(action));
            To = to ?? throw new ArgumentNullException(nameof(to));
        }
        public string From { get; }
        public string Action { get; }
        public string To { get; }
    }

    public sealed partial class PlanGraph
    {
        private readonly Dictionary<string, IReadOnlyList<PlanEdge>> edges;
        public string Start { get; }
        public string Goal { get; }

        public PlanGraph(string start, string goal, params PlanEdge[] edges)
        {
            Start = start ?? throw new ArgumentNullException(nameof(start));
            Goal = goal ?? throw new ArgumentNullException(nameof(goal));
            this.edges = edges.GroupBy(e => e.From).ToDictionary(g => g.Key,
                g => (IReadOnlyList<PlanEdge>)Array.AsReadOnly(g.ToArray()));
        }

        public IReadOnlyList<PlanEdge> From(string state)
        {
            if (edges.TryGetValue(state, out var next)) return next;
            if (projection == null || state == Goal) return Array.Empty<PlanEdge>();
            return edges[state] = projection.Expand(state);
        }
    }

    // Replace either search independently. A step examines one frontier node.
    // A non-null solution is a complete path using edges of the supplied graph.
    public interface IKLEPPlanSearch
    {
        bool Exhausted { get; }
        IReadOnlyList<PlanEdge> Step();
    }

    public delegate IKLEPPlanSearch SearchFactory(
        PlanGraph graph, IReadOnlyList<string> eligible, int depthLimit);

    internal sealed class FrontierSearch : IKLEPPlanSearch
    {
        private readonly PlanGraph graph;
        private readonly IReadOnlyList<string> eligible;
        private readonly int depthLimit;
        private readonly SearchOrder order;
        private readonly LinkedList<PlanEdge[]> pending = new LinkedList<PlanEdge[]>();
        private readonly Dictionary<string, int> reached = new Dictionary<string, int>();

        internal FrontierSearch(PlanGraph graph, IReadOnlyList<string> eligible, int depthLimit,
            SearchOrder order)
        {
            this.graph = graph;
            this.eligible = eligible;
            this.depthLimit = depthLimit;
            this.order = order;
            pending.AddLast(Array.Empty<PlanEdge>());
        }

        public bool Exhausted => pending.Count == 0;
        internal string LastState { get; private set; }
        internal string LastAction { get; private set; }
        public IReadOnlyList<PlanEdge> Step()
        {
            var path = pending.First.Value;
            pending.RemoveFirst();
            string state = path.Length == 0 ? graph.Start : path[path.Length - 1].To;
            LastState = graph.Describe(state);
            LastAction = path.Length == 0 ? "Start" : path[path.Length - 1].Action;
            if (state == graph.Goal) return path;
            if (path.Length >= depthLimit ||
                (reached.TryGetValue(state, out int best) && best <= path.Length)) return null;
            reached[state] = path.Length;
            var next = graph.From(state);
            bool deep = order == SearchOrder.DepthFirst;
            for (int i = 0; i < next.Count; i++)
            {
                var edge = next[deep ? next.Count - 1 - i : i];
                if (path.Length == 0 && !eligible.Contains(edge.Action)) continue;
                int depth = path.Length + 1;
                if (reached.TryGetValue(edge.To, out int prior) && prior <= depth) continue;
                var extended = new PlanEdge[depth];
                path.CopyTo(extended, 0);
                extended[depth - 1] = edge;
                if (deep) pending.AddFirst(extended);
                else pending.AddLast(extended);
            }
            return null;
        }
    }

    public readonly struct PlanVisit
    {
        internal PlanVisit(SearchOrder worker, string action, string state, bool solved)
        {
            Worker = worker;
            Action = action;
            State = state;
            Solved = solved;
        }
        public SearchOrder Worker { get; }
        public string Action { get; }
        public string State { get; }
        public bool Solved { get; }
    }

    public sealed class PlanRace
    {
        public long Cycle { get; internal set; }
        public int PreferenceBefore { get; internal set; }
        public int PreferenceAfter { get; internal set; }
        public bool EqualBudget { get; internal set; }
        public SearchOrder First { get; internal set; }
        public bool Exploring { get; internal set; }
        public double? Draw { get; internal set; }
        public int FirstQuota { get; internal set; }
        public bool IsTrial { get; internal set; }
        public IReadOnlyList<PlanVisit> Visits { get; internal set; }
        public int DepthSteps { get; internal set; }
        public int BreadthSteps { get; internal set; }
        public SearchOrder? Winner { get; internal set; }
        public bool Tie { get; internal set; }
        public IReadOnlyList<PlanEdge> Route { get; internal set; } = Array.Empty<PlanEdge>();
    }

    /// <summary>One Planner per learner. Positive preference favors aroN (depth).</summary>
    public sealed class KLEPPlanner : IKLEPGuidanceObserver
    {
        private readonly Func<KLEPAgentGuidanceContext, PlanGraph> problem;
        private readonly SearchFactory depth, breadth;
        private readonly int stepBudget, depthLimit;
        private readonly float polish;
        private readonly Random random;
        private readonly KLEPKeyId? targetKey;
        private readonly string learningId;
        private readonly int seed;
        private readonly bool customDepth, customBreadth;
        private ulong schedule;
        public double ExplorationChance { get; }
        private int preference, sinceComparison;

        /// <summary>Supply a stable learningId to resume the learned scheduling
        /// preference, comparison phase and exploration draws. Change the ID
        /// if the host's graph or search policy changes. Search callbacks and
        /// the last race are always supplied or recomputed locally.</summary>
        public bool PersistsLearning => learningId != null;

        public KLEPPlanner(KLEPKeyId target, int stepBudget = 64, int depthLimit = 12,
            float polish = 1f, SearchFactory depthFirst = null, SearchFactory breadthFirst = null,
            double explorationChance = .2, int seed = 17, string learningId = null)
            : this(c => PlanGraph.FromNeuron(c, target), stepBudget, depthLimit, polish,
                depthFirst, breadthFirst, explorationChance, seed, learningId)
        {
            if (string.IsNullOrWhiteSpace(target.Value)) throw new ArgumentException(nameof(target));
            targetKey = target;
        }

        public KLEPPlanner(Func<KLEPAgentGuidanceContext, PlanGraph> problem,
            int stepBudget = 64, int depthLimit = 12, float polish = 1f,
            SearchFactory depthFirst = null, SearchFactory breadthFirst = null,
            double explorationChance = .2, int seed = 17, string learningId = null)
        {
            this.problem = problem ?? throw new ArgumentNullException(nameof(problem));
            if (stepBudget < 2) throw new ArgumentOutOfRangeException(nameof(stepBudget));
            if (depthLimit < 1) throw new ArgumentOutOfRangeException(nameof(depthLimit));
            if (!(polish > 0) || float.IsInfinity(polish)) throw new ArgumentOutOfRangeException(nameof(polish));
            this.stepBudget = stepBudget;
            this.depthLimit = depthLimit;
            this.polish = polish;
            if (!(explorationChance >= 0 && explorationChance <= 1))
                throw new ArgumentOutOfRangeException(nameof(explorationChance));
            ExplorationChance = explorationChance;
            if (learningId != null && string.IsNullOrWhiteSpace(learningId))
                throw new ArgumentException("Provide a stable planner policy ID.", nameof(learningId));
            this.learningId = learningId;
            this.seed = seed;
            customDepth = depthFirst != null;
            customBreadth = breadthFirst != null;
            if (PersistsLearning) schedule = unchecked((uint)seed);
            else random = new Random(seed);
            depth = depthFirst ?? ((g, e, d) => new FrontierSearch(g, e, d, SearchOrder.DepthFirst));
            breadth = breadthFirst ?? ((g, e, d) => new FrontierSearch(g, e, d, SearchOrder.BreadthFirst));
        }

        public string StableId => "klep.planner";
        public string Version => "1";
        public PlanRace LastRace { get; private set; }

        private double NextDraw()
        {
            // Existing planners retain their original stream. Opted-in planners
            // use SplitMix64 so resumption never has to replay earlier draws.
            if (!PersistsLearning) return random.NextDouble();
            unchecked
            {
                ulong value = schedule += 0x9E3779B97F4A7C15UL;
                value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
                value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
                return ((value ^ (value >> 31)) >> 11) * (1.0 / 9007199254740992.0);
            }
        }

        // Fixed-length data only. No saved type names, callbacks or loop counts.
        private byte[] PolicyFingerprint()
        {
            if (!PersistsLearning) throw new InvalidOperationException("Planner learning is disabled.");
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes, Encoding.UTF8, true);
            writer.Write("klep.planner.schedule.1");
            writer.Write(learningId);
            writer.Write(targetKey?.Value ?? string.Empty);
            writer.Write(customDepth);
            writer.Write(customBreadth);
            writer.Write(stepBudget);
            writer.Write(depthLimit);
            writer.Write(polish);
            writer.Write(ExplorationChance);
            writer.Write(seed);
            writer.Flush();
            using var hash = SHA256.Create();
            return hash.ComputeHash(bytes.GetBuffer(), 0, (int)bytes.Length);
        }

        internal void WriteLearning(BinaryWriter writer)
        {
            writer.Write(PolicyFingerprint());
            writer.Write((sbyte)preference);
            writer.Write((byte)sinceComparison);
            writer.Write(schedule);
        }

        internal void ReadLearning(BinaryReader reader)
        {
            if (LastRace != null || preference != 0 || sinceComparison != 0 || schedule != unchecked((uint)seed))
                throw new InvalidOperationException("Restore scheduling into a fresh planner.");
            var fingerprint = PolicyFingerprint();
            if (!reader.ReadBytes(fingerprint.Length).SequenceEqual(fingerprint))
                throw new InvalidDataException("Planner policy mismatch.");
            int weight = reader.ReadSByte();
            int phase = reader.ReadByte();
            if (weight < -3 || weight > 3 || phase > 3 || (weight == 0 && phase != 0))
                throw new InvalidDataException("Invalid planner preference or comparison phase.");
            schedule = reader.ReadUInt64();
            preference = weight;
            sinceComparison = phase;
        }

        // A deliberate training trial on the last decision. It advances only
        // this Planner, never the Agent, its feedback or its pending advice.
        public PlanRace RunTrial(KLEPAgent agent)
        {
            if (!targetKey.HasValue || !ReferenceEquals(agent?.GuidanceObserver, this) ||
                !agent.LastTrace.DidCompleteObservation)
                throw new InvalidOperationException("A completed decision from this Key planner is required.");
            var decision = agent.LastTrace.Decision;
            var graph = PlanGraph.FromDecision(decision,
                agent.Neuron.GetRootExecutableDefinitionsSnapshot(), targetKey.Value);
            if (graph.Start == graph.Goal) return LastRace = null;
            var eligible = decision.Candidates.Where(c => c.IsEligible && c.Score.HasValue)
                .Select(c => c.StableId).ToArray();
            LastRace = Race(graph, Array.AsReadOnly(eligible), decision.CycleIndex);
            LastRace.IsTrial = true;
            return LastRace;
        }

        public KLEPGuidanceAdvice Observe(KLEPAgentGuidanceContext context)
        {
            LastRace = null;
            var graph = problem(context);
            var request = context.Request;
            if (graph == null || graph.Start == graph.Goal) return null;
            var eligible = context.RootExecutables.Where(d =>
                d.ExecutionMode == KLEPExecutionMode.Solo &&
                request.EligibleExecutableIds.Contains(d.StableId)).ToArray();
            if (eligible.Length == 0) return null;
            LastRace = Race(graph, Array.AsReadOnly(eligible.Select(d => d.StableId).ToArray()),
                request.CycleIndex);
            if (!LastRace.Winner.HasValue) return null;
            var target = eligible.Single(d => d.StableId == LastRace.Route[0].Action);
            var locks = target.ValidationLocks.Concat(target.ExecutionLocks)
                .Select(l => l.StableId).Distinct(StringComparer.Ordinal);
            return new KLEPGuidanceAdvice(StableId, Version, request.CycleIndex, request.Environment,
                target.StableId, locks, polish, request.EvidenceFingerprint);
        }

        private PlanRace Race(PlanGraph graph, IReadOnlyList<string> eligible, long cycle)
        {
            // Only equal rounds train the preference. A head start given
            // to either search never counts as evidence that it was faster.
            bool compare = preference == 0 || sinceComparison >= 3;
            double? draw = compare ? (double?)null : NextDraw();
            bool explore = draw.HasValue && draw.Value < ExplorationChance;
            var visits = new List<PlanVisit>();
            var race = new PlanRace { Cycle = cycle, PreferenceBefore = preference,
                First = (preference < 0) ^ explore ? SearchOrder.BreadthFirst : SearchOrder.DepthFirst,
                FirstQuota = compare ? 1 : 1 + Math.Abs(preference),
                Draw = draw, Exploring = explore, Visits = visits.AsReadOnly(),
                EqualBudget = compare };
            var searches = new IKLEPPlanSearch[2];
            int remaining = stepBudget;
            bool Done(int i) => searches[i]?.Exhausted == true;
            IReadOnlyList<PlanEdge> Advance(int i)
            {
                var worker = searches[i] ??= (i == 0 ? depth : breadth)(graph, eligible, depthLimit);
                if (worker.Exhausted) return null;
                remaining--;
                if (i == 0) race.DepthSteps++;
                else race.BreadthSteps++;
                var route = worker.Step();
                var frontier = worker as FrontierSearch;
                visits.Add(new PlanVisit((SearchOrder)i, frontier?.LastAction ?? "Search step",
                    frontier?.LastState ?? "", route != null));
                if (route == null) return null;
                if (route.Count == 0 || route.Count > depthLimit || !eligible.Contains(route[0].Action))
                    throw new InvalidOperationException("Invalid search result length or first action.");
                string state = graph.Start;
                foreach (var edge in route)
                {
                    if (!graph.From(state).Contains(edge))
                        throw new InvalidOperationException("Search left the supplied graph.");
                    state = edge.To;
                }
                if (state != graph.Goal) throw new InvalidOperationException("Incomplete search result.");
                return Array.AsReadOnly(route.ToArray());
            }

            int first = (int)race.First;
            while (remaining > 0 && !(Done(0) && Done(1)))
            {
                if (compare && remaining == 1 && !Done(0) && !Done(1)) break;
                IReadOnlyList<PlanEdge> a = null;
                int quota = race.FirstQuota;
                for (int i = 0; i < quota && !Done(first) && remaining > 0 && a == null; i++)
                    a = Advance(first);
                var b = (compare || a == null) && remaining > 0 && !Done(1 - first)
                    ? Advance(1 - first) : null;
                if (a == null && b == null) continue;
                race.Tie = a != null && b != null;
                bool useFirst = b == null || (a != null && a.Count <= b.Count);
                race.Route = useFirst ? a : b;
                race.Winner = (SearchOrder)(useFirst ? first : 1 - first);
                if (compare && !race.Tie)
                    preference = Math.Clamp(preference + (race.Winner == SearchOrder.DepthFirst ? 1 : -1), -3, 3);
                break;
            }
            sinceComparison = compare ? 0 : sinceComparison + 1;
            race.PreferenceAfter = preference;
            return race;
        }
    }
}
