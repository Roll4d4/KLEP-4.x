using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>
    /// Compare two alternatives using the individual's own paired cost receipts.
    /// Learn which input questions separate their relative costs. The host can
    /// veto impossible requests, but never supplies the result of an untried one.
    /// </summary>
    public sealed partial class KLEPRelevanceInquiry
    {
        private const int MaxCases = 64, MaxTerms = 96, MaxFits = 64;
        private static readonly KLEPDiscoveryPlan.StateComparer Same = new KLEPDiscoveryPlan.StateComparer();
        private readonly KLEPKeyId request;
        private readonly List<KLEPKeyPayload> cases = new List<KLEPKeyPayload>();
        private readonly List<Rule> rules = new List<Rule>();
        private readonly HashSet<KLEPKeyPayload> tried = new HashSet<KLEPKeyPayload>(Same);
        public int Examples => cases.Count;
        public int Tested { get; private set; }
        public bool OverBudget { get; private set; }
        public IReadOnlyList<string> Rules => rules.Select(r => r.Description).ToArray();

        private sealed class Term
        {
            internal readonly string Field;
            internal readonly KLEPKeyValue Literal;
            internal readonly bool Threshold;
            internal ulong Matches;
            internal Term(string field, KLEPKeyValue literal, bool threshold)
            {
                Field = field;
                Literal = literal;
                Threshold = threshold;
            }

            internal bool? Read(KLEPKeyPayload input)
            {
                if (!input.TryGetValue(Field, out var value) || value.Kind != Literal.Kind) return null;
                if (!Threshold) return value.Equals(Literal);
                value.TryGetInteger(out long current);
                Literal.TryGetInteger(out long limit);
                return current <= limit;
            }

            internal string Show(bool invert)
            {
                if (Literal.TryGetBoolean(out _)) return invert ? "!" + Field : Field;
                string op = Threshold ? (invert ? ">" : "≤") : (invert ? "≠" : "=");
                return $"{Field} {op} {Literal}";
            }
        }

        private sealed class Rule
        {
            internal Term A, B;
            internal int Mask;
            internal bool? Ask(KLEPKeyPayload input)
            {
                bool? a = A.Read(input), b = B.Read(input);
                if (!a.HasValue || !b.HasValue) return null;
                int bit = (a.Value ? 2 : 0) + (b.Value ? 1 : 0);
                return (Mask & (1 << bit)) != 0;
            }

            internal string Description => Mask switch
            {
                12 => A.Show(false), 3 => A.Show(true),
                6 => $"({A.Show(false)}) XOR ({B.Show(false)})",
                9 => $"({A.Show(false)}) agrees with ({B.Show(false)})",
                1 or 2 or 4 or 8 => A.Show(Mask <= 2) + " AND " + B.Show(Mask == 1 || Mask == 4),
                _ => A.Show(Mask == 7 || Mask == 11) + " OR " + B.Show(Mask == 7 || Mask == 13)
            };
        }

        private KLEPKeyPayload Input(KLEPKeySnapshot snapshot)
        {
            KLEPKeyPayload found = null;
            foreach (var fact in snapshot.Facts)
                if (fact.KeyId == request)
                {
                    if (found != null) return null;
                    found = fact.Payload;
                }
            return found;
        }

        // Fit only on two actual completed actions at the same input. Compare
        // their mean costs. Equal costs give no directional training signal.
        public KLEPRelevanceInquiry(KLEPMemory memory, string baseline, string alternative,
            KLEPKeyId request, KLEPKeyId receipt, string costField, bool thresholds = true)
        {
            if (memory == null) throw new ArgumentNullException(nameof(memory));
            if (string.IsNullOrWhiteSpace(baseline) || string.IsNullOrWhiteSpace(alternative) ||
                baseline == alternative || string.IsNullOrWhiteSpace(costField))
                throw new ArgumentException("Expected two distinct actions and a measured cost.");
            this.request = request;
            var history = memory.CompletedEpisodes(baseline).Concat(memory.CompletedEpisodes(alternative))
                .Where(e => e.State == KLEPExecutableState.Succeeded).OrderBy(e => e.Tick);
            var groups = history.Select(e => (episode: e, input: Input(e.Inputs)))
                .Where(t => t.input != null).GroupBy(t => t.input, Same);
            ulong answers = 0;
            foreach (var group in groups)
            {
                // One-sided observations can still suggest a measurement.
                // Only paired, contrasting results consume the 64 rule bits.
                if (tried.Count >= 2 * MaxCases) { OverBudget = true; return; }
                tried.Add(group.Key);
                decimal a = 0, b = 0;
                int left = 0, right = 0;
                foreach (var item in group)
                foreach (var output in item.episode.Outputs)
                {
                    if (output.KeyId != receipt || output.Kind == KLEPExecutableOutputKind.Remove) continue;
                    var payload = (output.Target?.Payload ?? output.Definition.DefaultPayload).Merge(output.Payload);
                    if (!payload.TryGetInteger(costField, out long cost)) continue;
                    if (item.episode.Action == baseline) { a += cost; left++; }
                    else { b += cost; right++; }
                }
                RememberCosts(group.Key, a, left, b, right);
                if (left == 0 || right == 0 || a / left == b / right) continue;
                if (cases.Count >= MaxCases) { OverBudget = true; return; }
                if (b / right < a / left) answers |= 1UL << cases.Count;
                cases.Add(group.Key);
            }
            ulong all = cases.Count == 64 ? ulong.MaxValue : (1UL << cases.Count) - 1;
            if (answers == 0 || answers == all) return;
            Fit(answers, all, thresholds);
        }

        private void Fit(ulong answers, ulong all, bool thresholds)
        {
            // One bit per observed case. A question must be readable on every
            // case. The truth tables include both polarities and every joint
            // Boolean function that actually depends on both questions.
            var terms = new List<Term>();
            foreach (var field in cases[0].Fields)
            {
                if (cases.Any(c => !c.TryGetValue(field.Name, out var v) || v.Kind != field.Value.Kind)) continue;
                var values = cases.Select(c => { c.TryGetValue(field.Name, out var v); return v; }).Distinct();
                foreach (var value in values)
                {
                    if (value.TryGetBoolean(out bool flag) && !flag) continue;
                    Add(new Term(field.Name, value, false));
                    if (thresholds && value.Kind == KLEPKeyValueKind.Integer)
                        Add(new Term(field.Name, value, true));
                    if (terms.Count > MaxTerms) { OverBudget = true; return; }
                }
            }

            void Add(Term term)
            {
                for (int i = 0; i < cases.Count; i++)
                    if (term.Read(cases[i]) == true) term.Matches |= 1UL << i;
                if (term.Matches != 0 && term.Matches != all) terms.Add(term);
            }

            void Test(Term a, Term b, int mask, ulong prediction)
            {
                Tested++;
                if ((prediction & all) != answers) return;
                if (rules.Count == MaxFits) { OverBudget = true; rules.Clear(); return; }
                rules.Add(new Rule { A = a, B = b, Mask = mask });
            }

            foreach (var term in terms)
            {
                Test(term, term, 12, term.Matches);
                Test(term, term, 3, ~term.Matches);
                if (OverBudget) { rules.Clear(); return; }
            }
            int[] joint = { 1, 2, 4, 6, 7, 8, 9, 11, 13, 14 };
            for (int i = 0; i < terms.Count; i++)
            for (int j = 0; j < i; j++)
            {
                ulong a = terms[j].Matches, b = terms[i].Matches;
                foreach (int mask in joint)
                {
                    ulong yes = 0;
                    if ((mask & 1) != 0) yes |= ~a & ~b;
                    if ((mask & 2) != 0) yes |= ~a & b;
                    if ((mask & 4) != 0) yes |= a & ~b;
                    if ((mask & 8) != 0) yes |= a & b;
                    Test(terms[j], terms[i], mask, yes);
                    if (OverBudget) return;
                }
            }
        }

        /// <summary>Return true if all surviving explanations favor the alternative.</summary>
        public bool? Predict(KLEPKeyPayload input)
        {
            if (input == null || rules.Count == 0) return null;
            var first = rules[0].Ask(input);
            return first.HasValue && rules.All(r => r.Ask(input) == first) ? first : null;
        }

        // The Agent compares recalled costs. The rule can group memories but
        // cannot add attraction, override a Lock or execute either alternative.
        public float Similarity(KLEPKeySnapshot present, KLEPKeySnapshot past)
        {
            var current = Predict(Input(present));
            return current.HasValue && Predict(Input(past)) == current ? 1f : 0f;
        }

        public sealed class Proposal
        {
            public KLEPKeyPayload Basis { get; }
            public KLEPKeyPayload Input { get; }
            public string Changed { get; }
            public IReadOnlyList<bool> Predictions { get; }
            public int Candidates { get; internal set; }
            public int PairsSeparated { get; }
            internal Proposal(KLEPKeyPayload basis, KLEPKeyPayload input, string field, bool[] predictions, int gain)
            {
                Basis = basis;
                Input = input;
                Changed = field;
                Predictions = Array.AsReadOnly(predictions);
                PairsSeparated = gain;
            }
        }

        /// <summary>Change one observed value and maximize disagreeing rule pairs.</summary>
        public Proposal Propose(Func<KLEPKeyPayload, bool> legal)
        {
            if (legal == null) throw new ArgumentNullException(nameof(legal));
            if (rules.Count < 2) return null;
            var seen = new HashSet<KLEPKeyPayload>(tried, Same);
            int candidates = 0;
            Proposal best = null;
            var fields = rules.SelectMany(r => new[] { r.A.Field, r.B.Field }).Distinct()
                .Select(name => (name, values: cases.Select(c =>
                    { c.TryGetValue(name, out var v); return v; }).Distinct().ToArray())).ToArray();
            foreach (var basis in cases)
            foreach (var (name, values) in fields)
            foreach (var value in values)
            {
                var input = basis.Merge(new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { [name] = value }));
                if (!seen.Add(input) || !legal(input)) continue;
                candidates++;
                var votes = rules.Select(r => r.Ask(input).Value).ToArray();
                int yes = votes.Count(v => v);
                int gain = yes * (votes.Length - yes);
                if (gain > (best?.PairsSeparated ?? 0))
                    best = new Proposal(basis, input, name, votes, gain);
            }
            if (best != null) best.Candidates = candidates;
            return best;
        }
    }
}
