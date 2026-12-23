using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Desire
{
    // Explicit host policy linking a V2 desire to an observable consequence
    // and/or a preferred emotional position. Evaluators must be pure for a tick.
    public sealed class KLEPPreference : IKLEPDesireEvaluator<KLEPKeySnapshot>
    {
        private readonly Func<KLEPKeySnapshot, KLEPDesireAssessment> present;
        internal readonly Func<KLEPOutcome, float?> SatisfactionAfter;
        internal KLEPDesireDefinition<KLEPKeySnapshot> Definition { get; }
        public string EvaluatorId { get; }
        public string EvaluatorVersion => UseObservedMean ? "observed.1" : "1";
        public KLEPEmotionVector? PreferredEmotion { get; }
        /// <summary>
        /// For repeatable measurements, use the observed mean effect without
        /// two neutral prior samples. Emotional forecasts keep their prior.
        /// </summary>
        public bool UseObservedMean { get; }

        public KLEPPreference(string id, float importance,
            Func<KLEPKeySnapshot, KLEPDesireAssessment> present,
            Func<KLEPOutcome, float?> satisfactionAfter = null,
            KLEPEmotionVector? preferredEmotion = null)
            : this(id, importance, present, satisfactionAfter, preferredEmotion, false) { }

        public KLEPPreference(string id, float importance,
            Func<KLEPKeySnapshot, KLEPDesireAssessment> present, Func<KLEPOutcome, float?> satisfactionAfter,
            KLEPEmotionVector? preferredEmotion, bool useObservedMean)
        {
            EvaluatorId = id;
            this.present = present ?? throw new ArgumentNullException(nameof(present));
            if (satisfactionAfter == null && preferredEmotion == null)
                throw new ArgumentException("Specify an observable condition or an emotional target.");
            SatisfactionAfter = satisfactionAfter;
            PreferredEmotion = preferredEmotion;
            UseObservedMean = useObservedMean;
            Definition = new KLEPDesireDefinition<KLEPKeySnapshot>(id, EvaluatorVersion, importance, this);
        }

        public KLEPDesireAssessment Evaluate(KLEPKeySnapshot context, long desireTick) => present(context);
    }

    public sealed class KLEPBenefit
    {
        internal KLEPBenefit(KLEPDesireStateSnapshot desire, KLEPPreference preference,
            KLEPRecall recall, KLEPEmotionVector baseline, IReadOnlyList<KLEPEmotionVector> positions,
            KLEPForecastHorizon[] horizons)
        {
            Desire = desire;
            PreferredEmotion = preference.PreferredEmotion;
            double effect = 0, progress = 0;
            for (int i = 0; i < recall.Count; i++)
            {
                float? after = preference.SatisfactionAfter?.Invoke(recall.Outcomes[i]);
                if (after.HasValue)
                {
                    if (!(after >= 0f && after <= 1f))
                        throw new InvalidOperationException("Predicted satisfaction must be in [0,1].");
                    Observed++;
                    effect += after.Value - desire.Satisfaction;
                }
                if (PreferredEmotion.HasValue)
                {
                    var target = PreferredEmotion.Value;
                    var without = horizons == null ? baseline : horizons[i].Baseline;
                    progress += without.DistanceTo(target) - positions[i].DistanceTo(target);
                }
            }

            // Unknown measurements abstain. By default two neutral observations
            // limit the impact of a single trial. Score each joint outcome
            // before averaging so opposite impulses cannot masquerade as calm.
            MeanEffect = Observed == 0 ? 0 : (float)(effect / Observed);
            MeanEmotionalBenefit = recall.Count == 0 ? 0 : (float)(progress / recall.Count);
            double forecast = preference.UseObservedMean ? MeanEffect : effect / (Observed + 2);
            Contribution = (float)(desire.Weight * (double)desire.Pressure * recall.Weight *
                (forecast + progress / (recall.Count + 2)));
        }

        public KLEPDesireStateSnapshot Desire { get; }
        public KLEPEmotionVector? PreferredEmotion { get; }
        public int Observed { get; }
        public float MeanEffect { get; }
        public float MeanEmotionalBenefit { get; }
        public float Contribution { get; }
    }

    public sealed class KLEPChoiceForecast
    {
        internal KLEPChoiceForecast(string action, KLEPRecall recall, KLEPEmotionVector baseline,
            KLEPEmotionVector[] impulses, KLEPEmotionVector[] positions, KLEPBenefit[] benefits,
            float confidenceWeight, float scoreUnit, KLEPForecastHorizon[] horizons)
        {
            Action = action;
            Recall = recall;
            Baseline = baseline;
            Horizons = horizons == null ? Array.Empty<KLEPForecastHorizon>() : Array.AsReadOnly(horizons);
            Appraisals = Array.AsReadOnly(impulses);
            Positions = Array.AsReadOnly(positions);
            Benefits = Array.AsReadOnly(benefits);
            UnweightedTotal = benefits.Sum(b => b.Contribution);
            ConfidenceWeight = confidenceWeight;
            ScoreUnit = scoreUnit;
            Total = UnweightedTotal * confidenceWeight * scoreUnit;
        }
        public string Action { get; }
        public KLEPRecall Recall { get; }
        /// <summary>Original next-step baseline. When timing is enabled, use the paired
        /// Horizons[i].Baseline to explain the benefit of Positions[i].</summary>
        public KLEPEmotionVector Baseline { get; }
        public IReadOnlyList<KLEPForecastHorizon> Horizons { get; }
        public IReadOnlyList<KLEPEmotionVector> Appraisals { get; }
        public IReadOnlyList<KLEPEmotionVector> Positions { get; }
        public IReadOnlyList<KLEPBenefit> Benefits { get; }
        public float UnweightedTotal { get; }
        public float ConfidenceWeight { get; }
        public float ScoreUnit { get; }
        public float Total { get; }
    }
}
