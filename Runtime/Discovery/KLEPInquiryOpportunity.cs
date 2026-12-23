using System;
using System.Collections.Generic;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    public sealed partial class KLEPRelevanceInquiry
    {
        // Keep one estimate per input. Repeated observations update its price
        // without turning a single context into multiple independent examples.
        private readonly List<KLEPKeyPayload> unfinished = new List<KLEPKeyPayload>();
        private readonly Dictionary<KLEPKeyPayload, (bool left, bool right)> measured =
            new Dictionary<KLEPKeyPayload, (bool, bool)>(Same);
        private float leftCost, rightCost, difference;
        private int leftCount, rightCount, pairs;

        private void RememberCosts(KLEPKeyPayload input, decimal a, int left, decimal b, int right)
        {
            if (left + right == 0) return;
            measured.Add(input, (left > 0, right > 0));
            float x = left == 0 ? 0 : (float)(a / left);
            float y = right == 0 ? 0 : (float)(b / right);
            if (left > 0) { leftCount++; leftCost += x; }
            if (right > 0) { rightCount++; rightCost += y; }
            if (left == 0 || right == 0) unfinished.Add(input);
            else { pairs++; difference += Math.Abs(x - y); }
        }

        public sealed class Opportunity
        {
            public KLEPKeyPayload Trip { get; }
            public KLEPKeyPayload Test { get; }
            public string Reason { get; }
            public float Uncertainty { get; }
            public float ActReduction { get; }
            public float StudyReduction { get; }
            public float EstimatedCost { get; }
            public float Stake { get; }
            internal float Price => EstimatedCost / Math.Max(1f, Stake);

            internal Opportunity(KLEPKeyPayload trip, KLEPKeyPayload test, string reason,
                float uncertainty, float act, float study, float cost, float stake)
            {
                Trip = trip;
                Test = test;
                Reason = reason;
                Uncertainty = uncertainty;
                ActReduction = act;
                StudyReduction = study;
                EstimatedCost = cost;
                Stake = stake;
            }
        }

        // Equal prior weight per fitting explanation. A split m : n-m
        // eliminates an expected 2m(n-m)/n² of the fits. Share the credit
        // between the measurements still needed to make a comparison.
        private float Reduction(KLEPKeyPayload input, float uncertainty)
        {
            measured.TryGetValue(input, out var known);
            if (known.left && known.right) return 0;
            int needed = known.left || known.right ? 1 : 2;
            int n = rules.Count;
            if (n == 0) return uncertainty / (pairs + 2f) / needed;
            int yes = 0;
            foreach (var rule in rules)
            {
                bool? vote = rule.Ask(input);
                if (!vote.HasValue) return 0;
                if (vote.Value) yes++;
            }
            return 2f * yes * (n - yes) / (n * n) / needed;
        }

        /// <summary>Price a single extra measurement against learning from the pending request.
        /// Uses positive, comparable cost units. Expected reuse is an assumption, not a forecast
        /// from future requests. The caller supplies only feasibility for alternative inputs.</summary>
        public Opportunity Consider(KLEPKeyPayload trip, Func<KLEPKeyPayload, bool> legal, int uses)
        {
            if (trip == null) throw new ArgumentNullException(nameof(trip));
            if (legal == null) throw new ArgumentNullException(nameof(legal));
            if (uses < 1) throw new ArgumentOutOfRangeException(nameof(uses));
            int count = leftCount + rightCount;
            float usual = count == 0 ? 1f : Math.Max(1f, (leftCost + rightCost) / count);
            float stake = uses * (pairs > 0 ? difference / pairs : usual);
            float uncertainty = rules.Count == 0 ? 1f / (pairs + 1f) : 1f - 1f / rules.Count;
            float act = Reduction(trip, uncertainty);
            float Cost(KLEPKeyPayload input)
            {
                measured.TryGetValue(input, out var known);
                if (known.left && !known.right && rightCount > 0) return Math.Max(1f, rightCost / rightCount);
                if (known.right && !known.left && leftCount > 0) return Math.Max(1f, leftCost / leftCount);
                return usual;
            }

            // The request itself is always available. Testing it in isolation
            // buys no extra information over serving it directly.
            var best = new Opportunity(trip, trip, "Same evidence as acting", uncertainty, act, act, Cost(trip), stake);
            void Offer(KLEPKeyPayload test, string why)
            {
                float gain = Reduction(test, uncertainty);
                if (gain <= act) return;
                var next = new Opportunity(trip, test, why, uncertainty, act, gain, Cost(test), stake);
                if (best.StudyReduction <= act || uncertainty * (gain - best.StudyReduction) > next.Price - best.Price)
                    best = next;
            }

            // A proposal we cannot retain could be offered forever. Once the
            // evidence table fills, leave the ordinary request on both sides.
            if (tried.Count == 2 * MaxCases || cases.Count == MaxCases) return best;
            foreach (var input in unfinished)
                if (legal(input)) Offer(input, "One cost missing");
            var novel = Propose(legal);
            if (novel != null) Offer(novel.Input, "Change " + novel.Changed + " to split the rules");
            return best;
        }
    }
}
