using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Emotion;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>
    /// A personal, online comparison of evidence requirements. Fixed alternatives
    /// forecast the same observed reply. The individual's own review keeps its
    /// own beliefs and uses the requirement selected before the reply.
    /// </summary>
    public sealed class KLEPReplyEvidence
    {
        public const int Maximum = KLEPReplyStudy.MaxCases / 2;
        private readonly KLEPReplyReview personal;
        private readonly KLEPReplyReview[] alternatives = new KLEPReplyReview[Maximum+1];
        private readonly KLEPEmotionVector[] forecasts = new KLEPEmotionVector[Maximum+1];
        private readonly double[] loss = new double[Maximum+1];
        private readonly float[] errors = new float[Maximum+1];
        private bool pending;

        public KLEPReplyStudy Current => personal.Current;
        public int Evidence => personal.Evidence;
        public bool Reviewing => personal.Reviewing;
        public int Required { get; private set; }
        public int BestCount { get; private set; } = Maximum+1;
        public int Comparisons { get; private set; }
        public IReadOnlyList<double> Loss { get; }
        public IReadOnlyList<float> LastErrors { get; }

        public KLEPReplyEvidence(KLEPReplyStudy established)
        {
            personal = new KLEPReplyReview(established);
            for (int i = 0; i <= Maximum; i++) alternatives[i] = new KLEPReplyReview(established);
            Loss = Array.AsReadOnly(loss);
            LastErrors = Array.AsReadOnly(errors);
        }

        public KLEPEmotionVector Predict(IReadOnlyList<KLEPKeySnapshot> observed, out bool abstained)
        {
            var prediction = personal.Predict(observed, Required, out abstained);
            for (int i = 0; i <= Maximum; i++)
                forecasts[i] = alternatives[i].Predict(observed, i, out _);
            pending = true;
            return prediction;
        }

        public KLEPReviewResult Settle(KLEPEmotionVector actual)
        {
            if (!pending) throw new InvalidOperationException("Predict before settling a reply.");
            pending = false;
            var suffixes = new Dictionary<int,KLEPReplyStudy>();
            var decision = personal.Settle(actual, suffixes);
            bool disagree = false;
            for (int i = 0; i <= Maximum; i++)
            {
                errors[i] = forecasts[i].DistanceTo(actual);
                loss[i] += errors[i];
                if (!forecasts[i].Equals(forecasts[0])) disagree = true;
                alternatives[i].Settle(actual, suffixes);
            }
            if (disagree) Comparisons++;

            // Keep the incumbent on a tie. Initially no extra contrast is
            // required. Switching standards never installs a competing fit.
            double best = loss.Min();
            BestCount = loss.Count(x => x == best);
            if (loss[Required] > best) Required = Array.IndexOf(loss, best);
            return decision;
        }

        /// <summary>Clear only the comparison record. Keep all fits and open reviews.</summary>
        public void ResetScores()
        {
            if (pending) throw new InvalidOperationException("Settle the pending reply first.");
            Array.Clear(loss, 0, loss.Length);
            Array.Clear(errors, 0, errors.Length);
            Required = Comparisons = 0;
            BestCount = Maximum+1;
        }
    }
}
