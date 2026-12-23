using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Emotion;

namespace Roll4d4.Klep.Discovery
{
    public enum KLEPReviewResult { Confirmed, Opened, Comparing, Closed, Revised }

    /// <summary>
    /// Tracks a single stream of comparable delayed replies. Only a prediction
    /// made before the answer can displace the individual's established study.
    /// This optional diagnostic does not control the Agent's choice.
    /// </summary>
    public sealed partial class KLEPReplyReview
    {
        private const double Tolerance = .00001;
        private readonly List<QuestionFrame[]> evidence = new List<QuestionFrame[]>();
        private readonly List<KLEPEmotionVector> outcomes = new List<KLEPEmotionVector>();
        private readonly bool requireContrasts;
        private KLEPReplyStudy alternative;
        private KLEPKeySnapshot[] pending;
        private KLEPEmotionVector prediction, rivalPrediction;
        private bool rivalReady;
        private int balance;

        public KLEPReplyStudy Current { get; private set; }
        public int Evidence => evidence.Count;
        public bool Reviewing => Evidence > 0;

        public KLEPReplyReview(KLEPReplyStudy established, bool requireContrasts = false)
        {
            Current = established ?? throw new ArgumentNullException(nameof(established));
            this.requireContrasts = requireContrasts;
            if (established.Rivals != 1)
                throw new ArgumentException("Review needs a single supported explanation.", nameof(established));
        }

        /// <summary>Commit both estimates after the last observation and before receipt.</summary>
        public KLEPEmotionVector Predict(IReadOnlyList<KLEPKeySnapshot> observed, out bool abstained) =>
            Predict(observed, requireContrasts ? 2 : 0, out abstained);

        internal KLEPEmotionVector Predict(IReadOnlyList<KLEPKeySnapshot> observed, int minimum, out bool abstained)
        {
            if (pending != null) throw new InvalidOperationException("A prediction is still awaiting its reply.");
            if (observed == null) throw new ArgumentNullException(nameof(observed));
            if (observed.Count != Current.Steps || observed.Any(s => s == null))
                throw new ArgumentException("Supply the complete interval in order.", nameof(observed));

            prediction = Current.Predict(observed, out abstained);
            rivalReady = alternative != null && alternative.Rivals == 1 && alternative.AllGroupsSupported &&
                alternative.WorstError <= Current.WorstError + Tolerance &&
                (minimum == 0 || Current.HasContrasts(evidence, minimum));
            if (rivalReady)
            {
                rivalPrediction = alternative.Predict(observed, out bool unknown);
                rivalReady = !unknown;
            }
            pending = observed.ToArray();
            return prediction;
        }

        /// <summary>Compare with the measured emotional position once the reply arrives.</summary>
        public KLEPReviewResult Settle(KLEPEmotionVector actual) => Settle(actual, null);

        internal KLEPReviewResult Settle(KLEPEmotionVector actual, Dictionary<int,KLEPReplyStudy> suffixes)
        {
            if (pending == null) throw new InvalidOperationException("Predict before settling a reply.");
            var observed = pending;
            pending = null;
            double limit = Current.WorstError + Tolerance;
            bool unexpected = prediction.DistanceTo(actual) > limit;
            bool opening = !Reviewing;
            if (opening && !unexpected) return KLEPReviewResult.Confirmed;

            // Fit only during a dispute. An isolated miss followed by a return
            // to normal closes it. Repeated misses let contrary evidence build.
            balance += unexpected ? 1 : -1;
            if (balance == 0)
            {
                Clear();
                return KLEPReviewResult.Closed;
            }

            if (unexpected && rivalReady && rivalPrediction.DistanceTo(actual) <= limit)
            {
                // The winning fit excludes the reply that just tested it.
                Current = alternative;
                Clear();
                return KLEPReviewResult.Revised;
            }

            if (Evidence == KLEPReplyStudy.MaxCases)
            {
                evidence.RemoveAt(0);
                outcomes.RemoveAt(0);
            }
            balance = Math.Min(balance, KLEPReplyStudy.MaxCases);
            evidence.Add(observed.Select(KLEPReplyStudy.Frame).ToArray());
            outcomes.Add(actual);
            // Synchronized reviews see every observation. The last N observations
            // are identical for a given N within this single settlement.
            if (Evidence < KLEPReplyStudy.MinCases) alternative = null;
            else if (suffixes == null || !suffixes.TryGetValue(Evidence, out alternative))
            {
                alternative = new KLEPReplyStudy(evidence, outcomes.ToArray(), Current.Records != null);
                if (suffixes != null) suffixes.Add(Evidence, alternative);
            }
            return opening ? KLEPReviewResult.Opened : KLEPReviewResult.Comparing;
        }

        private void Clear()
        {
            evidence.Clear();
            outcomes.Clear();
            alternative = null;
            balance = 0;
        }
    }
}
