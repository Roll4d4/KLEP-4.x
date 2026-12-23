using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Desire
{
    public enum KLEPConfidenceMode { AddAttraction, WeightConsequence, WeightPrediction }

    // The default estimate uses the candidate's own history. A learner can
    // also supply evidence about a relationship observed across Executables.
    public sealed class KLEPExploration : IKLEPDesireEvaluator<KLEPKeySnapshot>
    {
        internal readonly struct Estimate
        {
            internal readonly float Uncertainty, Reduction, Relevance;
            internal readonly string Reason;

            internal Estimate(float uncertainty, float reduction, string reason, float relevance = 1f)
            {
                if (!(uncertainty >= 0 && uncertainty <= 1 && reduction >= 0 && reduction <= uncertainty))
                    throw new ArgumentOutOfRangeException(nameof(reduction));
                if (!(relevance >= 0 && relevance < float.PositiveInfinity))
                    throw new ArgumentOutOfRangeException(nameof(relevance));
                Uncertainty = uncertainty;
                Reduction = reduction;
                Relevance = relevance;
                Reason = reason;
            }
        }

        public sealed class Evidence
        {
            public int Seen { get; }
            public int Samples { get; }
            public MemoryEpisode Latest { get; }
            public float SignedConfidence { get; }
            public KLEPPredictionEvidence Prediction { get; }
            public float? MeasuredProgress { get; }
            private readonly Estimate? estimate;
            public string Reason => estimate?.Reason;
            public float Relevance => estimate?.Relevance ?? 1f;
            public float Uncertainty => estimate?.Uncertainty ?? 1f / (Samples + 1f);
            public float ExpectedReduction => estimate?.Reduction ??
                (Uncertainty - 1f / (Samples + 2f)) / (Seen + 1f) * Math.Max(0f, MeasuredProgress ?? 1f);

            internal Evidence(int seen, float confidence, IEnumerable<MemoryEpisode> episodes,
                Func<IReadOnlyList<MemoryEpisode>, float?> measureProgress, Estimate? estimate,
                KLEPPredictionEvidence prediction)
            {
                this.estimate = estimate;
                Prediction = prediction;
                Seen = seen;
                SignedConfidence = confidence;
                if (measureProgress != null)
                {
                    var history = Array.AsReadOnly(episodes.ToArray());
                    MeasuredProgress = measureProgress(history);
                    if (MeasuredProgress.HasValue && !(MeasuredProgress >= -1f && MeasuredProgress <= 1f))
                        throw new InvalidOperationException("Learning progress must be finite and in [-1, 1].");
                    episodes = history;
                }
                foreach (var episode in episodes)
                {
                    Samples++;
                    Latest = episode;
                }
            }
        }

        private readonly Dictionary<string, int> appearances = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly Dictionary<string, Evidence> readings = new Dictionary<string, Evidence>(StringComparer.Ordinal);
        public IReadOnlyDictionary<string, Evidence> Readings { get; }
        public string EvaluatorId => "klep.uncertainty";
        public string EvaluatorVersion => "1";
        public bool UncertaintyEnabled { get; set; } = true;
        public bool ConfidenceEnabled { get; set; }
        public KLEPConfidenceMode ConfidenceMode { get; set; } = KLEPConfidenceMode.AddAttraction;

        internal bool WeightsConsequences => ConfidenceEnabled && ConfidenceMode == KLEPConfidenceMode.WeightConsequence;
        internal bool WeightsPredictions => ConfidenceEnabled && ConfidenceMode == KLEPConfidenceMode.WeightPrediction;

        // Execution history is signed. A poor track record can damp either
        // direction of a forecast, but must never reverse its meaning.
        internal float ConsequenceWeight(string id) =>
            WeightsPredictions ? readings[id].Prediction.Confidence :
            WeightsConsequences ? Math.Max(0f, readings[id].SignedConfidence) : 1f;

        // Optional normalized reduction in prediction error, based solely on
        // completed outcomes for this candidate. Null keeps the sampling prior.
        // Lack of progress can remove curiosity but cannot penalize other motives.
        public Func<IReadOnlyList<MemoryEpisode>, float?> MeasureProgress { get; set; }
        private readonly Dictionary<string, Func<string, Estimate?>> estimators =
            new Dictionary<string, Func<string, Estimate?>>(StringComparer.Ordinal);
        internal void RegisterEstimator(string owner, Func<string, Estimate?> estimate)
        {
            if (estimate == null) throw new ArgumentNullException(nameof(estimate));
            if (!estimators.TryAdd(owner, estimate))
                throw new InvalidOperationException("Duplicate uncertainty source " + owner);
        }

        internal void UnregisterEstimator(string owner) => estimators.Remove(owner);

        private Estimate? EstimateRelationship(string id)
        {
            Estimate? result = null;
            foreach (var estimate in estimators.Values)
            {
                var candidate = estimate(id);
                if (!candidate.HasValue) continue;
                if (result.HasValue) throw new InvalidOperationException("Conflicting uncertainty estimates for " + id);
                result = candidate;
            }
            return result;
        }
        internal KLEPDesireDefinition<KLEPKeySnapshot> Definition { get; }

        internal KLEPExploration()
        {
            Readings = new ReadOnlyDictionary<string, Evidence>(readings);
            Definition = new KLEPDesireDefinition<KLEPKeySnapshot>(EvaluatorId, EvaluatorVersion, 1f, this);
        }

        internal void BeginDecision() => readings.Clear();

        internal void WriteLearning(System.IO.BinaryWriter w)
        {
            w.Write(UncertaintyEnabled);
            w.Write(ConfidenceEnabled);
            w.Write((int)ConfidenceMode);
            w.Write(appearances.Count);
            foreach (var pair in appearances.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                w.Write(pair.Key);
                w.Write(pair.Value);
            }
        }

        internal void ReadLearning(System.IO.BinaryReader r)
        {
            UncertaintyEnabled = r.ReadBoolean();
            ConfidenceEnabled = r.ReadBoolean();
            ConfidenceMode = (KLEPConfidenceMode)r.ReadInt32();
            if (!Enum.IsDefined(typeof(KLEPConfidenceMode), ConfidenceMode))
                throw new System.IO.InvalidDataException("Invalid confidence mode.");
            for (int n = MemoryCodec.ReadCount(r); n > 0; n--)
            {
                string id = r.ReadString();
                int count = r.ReadInt32();
                if (count < 1 || !appearances.TryAdd(id, count))
                    throw new System.IO.InvalidDataException("Invalid exposure history.");
            }
        }

        internal void Prepare(KLEPAgent agent, KLEPMemory memory, KLEPKeySnapshot keys, List<CandidateEvaluation> candidates)
        {
            foreach (var c in candidates)
            {
                if (!c.IsEligible || c.ScoreEvaluation == null) continue;
                appearances.TryGetValue(c.StableId, out int seen);
                var episodes = memory.CompletedEpisodes(c.StableId);
                var estimate = EstimateRelationship(c.StableId);
                KLEPPredictionEvidence prediction = null;
                if (WeightsPredictions)
                {
                    var retained = episodes.ToArray();
                    episodes = retained;
                    prediction = KLEPPartialRecall.AssessPrediction(retained, keys, memory.QuestionSynthesisEnabled);
                    // More specific learners can still own the uncertainty estimate.
                    estimate ??= new Estimate(1f - prediction.Confidence, prediction.ExpectedReduction,
                        FormattableString.Invariant($"Prediction {prediction.Target ?? "(unmeasured)"}, {prediction.Observations} observations, possible true {prediction.CanBeTrue}, possible false {prediction.CanBeFalse}, over budget {prediction.OverBudget}"));
                }
                readings.Add(c.StableId, new Evidence(seen, agent.PreviewExecutableConfidence(c.StableId),
                    episodes, MeasureProgress, estimate, prediction));
            }
        }

        // This models missing experience, not a probability of failure. Seeing
        // an option without taking it reduces salience but supplies no outcome.
        public KLEPDesireAssessment Evaluate(KLEPKeySnapshot keys, long tick)
        {
            float gap = readings.Count == 0 ? 0 : readings.Values.Average(r => r.Uncertainty);
            return new KLEPDesireAssessment(1f - gap, UncertaintyEnabled ? gap : 0f,
                $"Mean uncertainty across {readings.Count} eligible Executables");
        }

        internal void Apply(KLEPDesireSnapshot snapshot, List<CandidateEvaluation> candidates, float scoreUnit)
        {
            var desire = snapshot.Desires.Single(d => d.DesireStableId == EvaluatorId);
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (!readings.TryGetValue(c.StableId, out var prior)) continue;
                var score = c.ScoreEvaluation;
                if (ConfidenceEnabled && ConfidenceMode == KLEPConfidenceMode.AddAttraction)
                    score = score.WithContribution(KLEPExecutableScoreComponentKind.ExecutionConfidence,
                        "agent.confidence", prior.SignedConfidence, "Signed execution estimate including pending feedback");
                if (UncertaintyEnabled)
                    score = score.WithContribution(KLEPExecutableScoreComponentKind.UncertaintyReduction,
                        EvaluatorId, desire.Weight * desire.Pressure * prior.ExpectedReduction * scoreUnit * prior.Relevance,
                        FormattableString.Invariant($"Pressure {desire.Pressure:R}, {prior.Samples} outcomes, {prior.Seen} prior eligible decisions") +
                        (scoreUnit == 1f ? "" : FormattableString.Invariant($", score unit {scoreUnit:R}")) +
                        (prior.Relevance == 1f ? "" : FormattableString.Invariant($", relevance {prior.Relevance:R}")) +
                        (prior.Reason == null ? "" : FormattableString.Invariant($", uncertainty {prior.Uncertainty:R}, expected reduction {prior.ExpectedReduction:R}. {prior.Reason}")) +
                        (prior.MeasuredProgress.HasValue ?
                            FormattableString.Invariant($", measured progress {prior.MeasuredProgress.Value:R}") : ""));
                candidates[i] = c.WithScore(score);
            }
        }

        internal void CompleteDecision()
        {
            foreach (var pair in readings)
                appearances[pair.Key] = pair.Value.Seen == int.MaxValue ? int.MaxValue : pair.Value.Seen + 1;
        }
    }
}
