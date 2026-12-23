using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    public enum KLEPQuestionSignal { FirstDirection, CallCount }

    public readonly struct KLEPForecast
    {
        public string Left { get; }
        public string Right { get; }
        public int Value { get; }
        internal KLEPForecast(string left, string right, int value)
        {
            Left = left;
            Right = right;
            Value = value;
        }
    }

    // The question and predictions are frozen before a device is requested.
    // The observations below are attached later, in execution order.
    public sealed class KLEPQuestion
    {
        public KLEPKeyPayload Basis { get; }
        public KLEPKeyPayload Input { get; }
        public string Edited { get; }
        public string Port { get; }
        public KLEPQuestionSignal Signal { get; }
        public IReadOnlyList<KLEPForecast> Forecasts { get; }
        public int PairsSeparated { get; }
        public int Alternatives { get; internal set; }
        public int TiedForBest { get; internal set; } = 1;
        public KLEPAssembledProgram Candidate { get; internal set; }
        public KLEPProgramRun Actual { get; internal set; }
        public KLEPKeyPayload Target { get; internal set; }
        public bool Passed { get; internal set; }
        public KLEPProgramRun Solved { get; internal set; }
        public int? Attempted => Actual == null ? null : (int?)Measure(Actual, Port, Signal);
        public int? Observed => Solved == null ? null : (int?)Measure(Solved, Port, Signal);
        public int Remaining
        {
            get
            {
                var observed = Observed;
                return Forecasts.Count(p => p.Value == observed);
            }
        }

        internal KLEPQuestion(KLEPKeyPayload basis, KLEPKeyPayload input, string edited,
            string port, KLEPQuestionSignal signal, KLEPForecast[] forecasts, int separated)
        {
            Basis = basis;
            Input = input;
            Edited = edited;
            Port = port;
            Signal = signal;
            Forecasts = Array.AsReadOnly(forecasts);
            PairsSeparated = separated;
        }

        internal static int Measure(KLEPProgramRun trace, string port, KLEPQuestionSignal signal) =>
            signal == KLEPQuestionSignal.CallCount ? trace.Calls.Count(c => c.Port == port) :
                trace.Calls.FirstOrDefault(c => c.Port == port).Argument;
    }

    // This component can see only previously successful runs. It has no goal,
    // field labels, world factory, authored practice, or validation inputs.
    internal static class KLEPInquiry
    {
        private sealed class RivalSet
        {
            internal readonly string Port;
            internal readonly KLEPQuestionSignal Signal;
            internal readonly List<(string left, string right)> Rules = new List<(string, string)>();

            internal RivalSet(string port, KLEPQuestionSignal signal, string[] ids,
                IReadOnlyList<KLEPProgramRun> examples)
            {
                Port = port;
                Signal = signal;
                var outcomes = examples.Select(e => KLEPQuestion.Measure(e, port, signal)).ToArray();
                if (outcomes.Contains(0) || outcomes.Distinct().Count() < 2) return;
                for (int a = 0; a < ids.Length; a++)
                for (int b = 0; b < ids.Length; b++)
                {
                    if (a == b || (signal == KLEPQuestionSignal.CallCount && b < a)) continue;
                    bool fits = true;
                    for (int i = 0; i < examples.Count && fits; i++)
                        fits = Predict(examples[i].States[0], ids[a], ids[b]) == outcomes[i];
                    if (fits) Rules.Add((ids[a], ids[b]));
                }
            }

            internal int Predict(KLEPKeyPayload state, string left, string right)
            {
                if (!state.TryGetInteger(left, out long a) || !state.TryGetInteger(right, out long b)) return 0;
                if (Signal == KLEPQuestionSignal.FirstDirection) return a.CompareTo(b);
                // Decimal keeps the full Int64 difference representable.
                return (int)Math.Min(Math.Abs((decimal)a - b), int.MaxValue);
            }
        }

        internal static KLEPQuestion Choose(IReadOnlyList<KLEPProgramRun> examples, out string reason)
        {
            var inputs = examples.Select(e => e.States[0]).ToArray();
            var ids = inputs[0].Fields.Select(f => f.Name)
                .Where(id => inputs.All(s => s.TryGetInteger(id, out _))).ToArray();
            var groups = new List<RivalSet>();
            if (ids.Length > 12)
            {
                reason = "More than 12 shared integer readings. Inquiry limit reached.";
                return null;
            }
            foreach (var port in examples[0].Calls.Select(c => c.Port).Distinct())
            foreach (var signal in new[] { KLEPQuestionSignal.FirstDirection, KLEPQuestionSignal.CallCount })
            {
                var group = new RivalSet(port, signal, ids, examples);
                if (group.Rules.Count > 0) groups.Add(group);
            }

            reason = "No remaining disagreement among the direction and call-count rules tested.";
            if (groups.All(g => g.Rules.Count < 2)) return null;
            var seen = new HashSet<KLEPKeyPayload>(inputs, new KLEPDiscoveryPlan.StateComparer());
            KLEPQuestion best = null;
            long bestCost = long.MaxValue;
            int alternatives = 0;
            foreach (var basis in inputs)
            foreach (var edited in ids)
            foreach (var donor in inputs)
            {
                donor.TryGetValue(edited, out var value);
                var input = basis.Merge(new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { [edited] = value }));
                if (!seen.Add(input)) continue;

                // Stay in the observed nonzero task regime. Rank by number of
                // disagreeing pairs, breaking ties by estimated device calls.
                long cost = 0;
                bool comparable = true;
                foreach (var g in groups)
                {
                    int max = 0;
                    foreach (var rule in g.Rules)
                    {
                        int predicted = g.Predict(input, rule.left, rule.right);
                        if (predicted == 0) { comparable = false; break; }
                        if (g.Signal == KLEPQuestionSignal.CallCount) max = Math.Max(max, predicted);
                    }
                    if (!comparable) break;
                    cost += max;
                }
                if (!comparable) continue;

                foreach (var g in groups)
                {
                    if (g.Rules.Count < 2) continue;
                    var forecasts = g.Rules.Select(r => new KLEPForecast(r.left, r.right,
                        g.Predict(input, r.left, r.right))).ToArray();
                    int pairs = (forecasts.Length * forecasts.Length -
                        forecasts.GroupBy(p => p.Value).Sum(set => set.Count() * set.Count())) / 2;
                    if (pairs == 0) continue;
                    alternatives++;
                    if (best != null && pairs == best.PairsSeparated && cost == bestCost)
                    {
                        best.TiedForBest++;
                        continue;
                    }
                    if (best != null && (pairs < best.PairsSeparated ||
                        (pairs == best.PairsSeparated && cost > bestCost))) continue;
                    bestCost = cost;
                    best = new KLEPQuestion(basis, input, edited, g.Port, g.Signal, forecasts, pairs);
                }
            }

            if (best != null) best.Alternatives = alternatives;
            reason = best == null ? "No new single-field change separates these rules." : null;
            return best;
        }
    }
}
