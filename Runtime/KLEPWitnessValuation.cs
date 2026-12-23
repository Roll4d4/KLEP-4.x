using System;
using System.Collections.Generic;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep
{
    /// <summary>Personal value of one predicted Boolean consequence in native score units.</summary>
    public sealed class KLEPWitnessValuation
    {
        public KLEPWitnessLearning Model { get; }
        public string Field { get; }
        public float TrueAmount { get; }
        public float FalseAmount { get; }
        public KLEPWitnessMode Mode { get; }

        public KLEPWitnessValuation(KLEPWitnessLearning model, string field, float trueAmount,
            float falseAmount, KLEPWitnessMode mode = KLEPWitnessMode.Paired)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            KLEPWitnessLearning.Validate(field, mode);
            if (float.IsNaN(trueAmount) || float.IsInfinity(trueAmount))
                throw new ArgumentOutOfRangeException(nameof(trueAmount));
            if (float.IsNaN(falseAmount) || float.IsInfinity(falseAmount))
                throw new ArgumentOutOfRangeException(nameof(falseAmount));
            Field = field;
            TrueAmount = trueAmount;
            FalseAmount = falseAmount;
            Mode = mode;
        }
    }

    public sealed partial class KLEPCharacter
    {
        private Dictionary<string, KLEPWitnessValuation> witnessValues;

        /// <summary>Includes abstentions for eligible, bound actions at the last decision.</summary>
        public IReadOnlyList<KLEPWitnessForecast> WitnessForecasts { get; private set; } =
            Array.Empty<KLEPWitnessForecast>();

        /// <summary>Replace all bindings between decisions. Pass no arguments to clear.</summary>
        public void SetWitnessValuation(params KLEPWitnessValuation[] bindings)
        {
            if (stepping || Agent.IsEvaluatingDecision)
                throw new InvalidOperationException("Configure valuation between decisions.");
            if (bindings == null) throw new ArgumentNullException(nameof(bindings));
            var next = new Dictionary<string, KLEPWitnessValuation>(StringComparer.Ordinal);
            foreach (var binding in bindings)
            {
                if (binding == null || next.ContainsKey(binding.Model.Action))
                    throw new ArgumentException("Supply one valuation per action.", nameof(bindings));
                next.Add(binding.Model.Action, binding);
            }
            witnessValues = next.Count == 0 ? null : next;
        }

        private void ApplyWitnessValuations(KLEPKeySnapshot keys, List<CandidateEvaluation> candidates)
        {
            var forecasts = new List<KLEPWitnessForecast>();
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (!c.IsEligible || c.ScoreEvaluation == null ||
                    !witnessValues.TryGetValue(c.StableId, out var binding)) continue;
                var f = binding.Model.Predict(this, keys, binding.Field, binding.Mode);
                forecasts.Add(f);
                if (!f.Prediction.HasValue) continue;
                float amount = f.Prediction.Value ? binding.TrueAmount : binding.FalseAmount;
                var explanation = FormattableString.Invariant(
                    $"{f.Mode} witness forecast for {f.Field} = {f.Prediction.Value}, {f.Rule}, {f.Evidence.Count} cases, {f.PairCount} pairs");
                candidates[i] = c.WithScore(c.ScoreEvaluation.WithContribution(
                    KLEPExecutableScoreComponentKind.ExpectedBenefit, "klep.witness", amount, explanation));
            }
            WitnessForecasts = forecasts.AsReadOnly();
        }
    }
}
