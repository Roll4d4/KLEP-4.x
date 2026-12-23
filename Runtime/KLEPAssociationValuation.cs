using System;
using System.Collections.Generic;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep
{
    public sealed partial class KLEPCharacter
    {
        private KLEPAssociationLearning associationModel;
        private Func<KLEPKeySnapshot, string, KLEPAssociationCandidate> associationProjection;
        private float associationScale;

        public KLEPAssociationForecast AssociationForecast { get; private set; }

        /// <summary>Configure the comparison vocabulary and value conversion between decisions.</summary>
        public void SetAssociationValuation(KLEPAssociationLearning model = null,
            Func<KLEPKeySnapshot, string, KLEPAssociationCandidate> project = null, float scorePerUnit = 1f)
        {
            EnsureBetweenFeatureDecisions();
            if ((model == null) != (project == null) || float.IsNaN(scorePerUnit) || float.IsInfinity(scorePerUnit))
                throw new ArgumentException("Supply a model, projection and finite value together.");
            associationModel = model;
            associationProjection = project;
            associationScale = scorePerUnit;
        }

        private void ApplyAssociationValuation(KLEPKeySnapshot keys, List<CandidateEvaluation> candidates)
        {
            var menu = new Dictionary<string, KLEPAssociationCandidate>(StringComparer.Ordinal);
            bool any = false;
            foreach (var candidate in candidates)
            {
                if (!candidate.IsEligible || candidate.ScoreEvaluation == null) continue;
                var projection = associationProjection(keys, candidate.StableId);
                any |= projection != null;
                menu.Add(candidate.StableId, projection);
            }
            if (!any) return;
            AssociationForecast = associationModel.Predict(this, keys, menu);
            if (AssociationForecast.Status != KLEPAssociationStatus.Supported) return;
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (!AssociationForecast.Predictions.TryGetValue(c.StableId, out var value)) continue;
                var amount = (float)(value * associationScale);
                candidates[i] = c.WithScore(c.ScoreEvaluation.WithContribution(
                    KLEPExecutableScoreComponentKind.ExpectedBenefit, "klep.association", amount,
                    FormattableString.Invariant($"Observed result {value:R}; {AssociationForecast.Rules.Count} smallest fits, {AssociationForecast.ComparedConsequences} consequences")));
            }
        }
    }
}
