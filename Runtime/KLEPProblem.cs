using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;
using Roll4d4.Klep.Planning;

namespace Roll4d4.Klep
{
    /// <summary>
    /// An optional local problem on one character. The plans describe the
    /// declarations at inspection time. Only the character's ordinary Tick
    /// can select a measurement, a proposed program or its eventual use.
    /// </summary>
    public sealed class KLEPProblem
    {
        public KLEPPartialPlan DepthFirst { get; }
        public KLEPPartialPlan BreadthFirst { get; }
        public IReadOnlyList<string> Missing { get; }
        public bool UsedExhaustedFallback { get; }
        public KLEPGapLearner Inquiry { get; internal set; }

        internal KLEPProblem(KLEPCharacter person, string entry, string current, string requested,
            int budget, IEnumerable<string> context, bool allowExhaustedFallback)
        {
            if (string.IsNullOrWhiteSpace(entry) || string.IsNullOrWhiteSpace(current) ||
                string.IsNullOrWhiteSpace(requested))
                throw new ArgumentException("Expected Key IDs for the entry, current and requested states.");
            if (budget < 1) throw new ArgumentOutOfRangeException(nameof(budget));
            var graph = KLEPBlobGraph.FromCharacter(person, context);
            DepthFirst = graph.Inspect(entry, requested, SearchOrder.DepthFirst, budget);
            BreadthFirst = graph.Inspect(entry, requested, SearchOrder.BreadthFirst, budget);
            Missing = KLEPPartialPlan.Candidates(DepthFirst, BreadthFirst, current,
                allowExhaustedFallback, out bool used);
            UsedExhaustedFallback = used;
        }
    }

    public sealed partial class KLEPCharacter
    {
        private readonly Dictionary<string, KLEPGapLearner> investigations =
            new Dictionary<string, KLEPGapLearner>(StringComparer.Ordinal);

        internal readonly KLEPSearchHistory SearchHistory = new KLEPSearchHistory();
        public int SearchReceipts => SearchHistory.Count;

        /// <summary>Detach a local device between decisions. Memory and confirmed
        /// programs remain personal. The host still owns the current world Keys.</summary>
        public bool UnbindProblem(string current)
        {
            if (stepping) throw new InvalidOperationException("Unbind between decisions.");
            if (!investigations.TryGetValue(current, out var learner)) return false;
            learner.Detach();
            return investigations.Remove(current);
        }

        /// <summary>Read the currently declared Solo transitions without opening a device,
        /// issuing a Key, taking a step or calling the guidance observer.</summary>
        public KLEPProblem InspectProblem(string entry, string current, string requested,
            int budget = 64, IEnumerable<string> fixedKeys = null, bool allowExhaustedFallback = false)
        {
            if (stepping) throw new InvalidOperationException("Inspect between decisions.");
            return new KLEPProblem(this, entry, current, requested, budget, fixedKeys, allowExhaustedFallback);
        }

        /// <summary>
        /// Bind one local interface per current Key, between decisions. Use an
        /// independent replayable trial per sample and a separate live endpoint.
        /// ReadKey reports the actual discrete state after each operation.
        /// The host supplies the current Key occurrence separately. A requested
        /// Key scopes this inspection and never becomes a Goal or a score.
        /// </summary>
        public KLEPProblem BindProblem(string entry, string current, string requested,
            IEnumerable<KLEPFragmentPort> controls, Func<int, IKLEPFragmentWorld> trial,
            Func<IKLEPFragmentWorld> live, Func<IKLEPFragmentWorld, string> readKey,
            int budget = 64, bool imagination = true, bool catalogue = false,
            IEnumerable<string> fixedKeys = null, KLEPSearchLimits construction = null,
            bool allowExhaustedFallback = false)
        {
            if (Exploration == null) throw new InvalidOperationException("Enable exploration to investigate.");
            if (catalogue && Routines == null) throw new InvalidOperationException("Configure routine memory first.");
            if (trial == null) throw new ArgumentNullException(nameof(trial));
            if (live == null) throw new ArgumentNullException(nameof(live));
            if (readKey == null) throw new ArgumentNullException(nameof(readKey));
            if (controls == null) throw new ArgumentNullException(nameof(controls));
            var ports = controls.ToArray();
            if (ports.Length == 0 || ports.Any(p => string.IsNullOrWhiteSpace(p.Id)) ||
                ports.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != ports.Length)
                throw new ArgumentException("Supply distinct nonempty controls.", nameof(controls));
            var problem = InspectProblem(entry, current, requested, budget, fixedKeys, allowExhaustedFallback);
            if (investigations.ContainsKey(current))
                throw new InvalidOperationException("This state already has a bound interface.");
            var known = RecallCrossing(current);
            if (problem.Missing.Count == 0 && (known == null || !known.Program.Supports(ports))) return problem;

            // Isolate readiness Locks and exploration estimators for each interface.
            string scope = FormattableString.Invariant($"inquiry/{current.Length}/{current}");
            var learner = new KLEPGapLearner(this, current, problem.Missing, ports,
                sample => new Endpoint(trial(sample), readKey), imagination,
                () => new Endpoint(live(), readKey), catalogue, scope, construction);
            investigations.Add(current, learner);
            problem.Inquiry = learner;
            return problem;
        }

        private sealed class Endpoint : IKLEPGapTrial
        {
            private readonly IKLEPFragmentWorld device;
            private readonly Func<IKLEPFragmentWorld, string> read;
            internal Endpoint(IKLEPFragmentWorld device, Func<IKLEPFragmentWorld, string> read)
            {
                this.device = device ?? throw new InvalidOperationException("A binding returned no device.");
                this.read = read;
            }
            public KLEPKeyPayload Observe() => device.Observe();
            public bool Invoke(string port, int argument) => device.Invoke(port, argument);
            public string Location => read(device);
        }
    }
}
