using System;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep
{
    /// <summary>One host estimate in the same units as the candidate score.</summary>
    public sealed class KLEPActionValue
    {
        public KLEPActionValue(float amount, string explanation)
        {
            if (float.IsNaN(amount) || float.IsInfinity(amount))
                throw new ArgumentOutOfRangeException(nameof(amount));
            if (string.IsNullOrWhiteSpace(explanation))
                throw new ArgumentException("Explain the estimate.", nameof(explanation));
            Amount = amount;
            Explanation = explanation;
        }

        public float Amount { get; }
        public string Explanation { get; }
    }

    public sealed partial class KLEPCharacter
    {
        /// <summary>
        /// Add one signed estimate to each eligible scored Solo after ordinary preferences.
        /// Return null to abstain for one candidate. Pass null to remove the callback.
        /// Configure between ticks and rebind in the character factory on restore.
        /// </summary>
        public void SetActionValuation(Func<KLEPKeySnapshot, string, KLEPActionValue> evaluate)
        {
            if (stepping || Agent.IsEvaluatingDecision)
                throw new InvalidOperationException("Configure valuation between decisions.");
            if (evaluate == null)
            {
                Agent.EvaluatePreferences = EvaluatePreferences;
                return;
            }

            Agent.EvaluatePreferences = (keys, candidates) =>
            {
                EvaluatePreferences(keys, candidates);
                for (int i = 0; i < candidates.Count; i++)
                {
                    var candidate = candidates[i];
                    if (!candidate.IsEligible || candidate.ScoreEvaluation == null) continue;
                    var value = evaluate(keys, candidate.StableId);
                    if (value == null) continue;
                    var scored = candidate.ScoreEvaluation.WithContribution(
                        KLEPExecutableScoreComponentKind.ExpectedBenefit,
                        "host.action-value", value.Amount, value.Explanation);
                    candidates[i] = candidate.WithScore(scored);
                }
            };
        }
    }
}
