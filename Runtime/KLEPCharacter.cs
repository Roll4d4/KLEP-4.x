using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Ethics;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep
{
    /// <summary>
    /// One character, stepped explicitly by the game. Use Tick here as the
    /// decision clock so appraisal always follows the completed Agent tick.
    /// </summary>
    public sealed partial class KLEPCharacter
    {
        private static readonly KLEPEmotionConfiguration Axes =
            new KLEPEmotionConfiguration("valence", "arousal", .04f, .3f);

        private readonly KLEPEmotion body = new KLEPEmotion(Axes);
        private readonly Dictionary<string, KLEPPreference> preferences;
        private bool stepping;

        public KLEPCharacter(
            string stableId,
            IKLEPEthicsEvaluator<KLEPAgentTickTrace> ethics = null,
            float guidanceConfidenceThreshold = 0f,
            IKLEPGuidanceObserver observer = null,
            KLEPKeyStore globalKeys = null,
            KLEPMemory memory = null,
            IEnumerable<KLEPPreference> preferences = null,
            IKLEPEthicsEvaluator<KLEPOutcome> outcomeEthics = null,
            bool enableExploration = false)
            : this(new KLEPNeuron(stableId, globalKeys), ethics, guidanceConfidenceThreshold,
                observer, memory, preferences, outcomeEthics, enableExploration) { }

        internal bool IsStepping => stepping;

        internal KLEPCharacter(KLEPNeuron neuron,
            IKLEPEthicsEvaluator<KLEPAgentTickTrace> ethics, float guidanceConfidenceThreshold,
            IKLEPGuidanceObserver observer, KLEPMemory memory, IEnumerable<KLEPPreference> preferences,
            IKLEPEthicsEvaluator<KLEPOutcome> outcomeEthics, bool enableExploration)
        {
            Neuron = neuron;
            string stableId = neuron.StableId;
            var wants = (preferences ?? Array.Empty<KLEPPreference>()).ToArray();
            this.preferences = wants.ToDictionary(p => p.EvaluatorId, StringComparer.Ordinal);
            var definitions = wants.Select(p => p.Definition).ToList();
            if (enableExploration)
            {
                Exploration = new KLEPExploration();
                definitions.Add(Exploration.Definition);
            }
            Desires = new KLEPDesireSystem<KLEPKeySnapshot>(stableId, definitions);
            OutcomeEthics = new KLEPEthics<KLEPOutcome>(outcomeEthics ??
                new KLEPWeightedEthicsEvaluator<KLEPOutcome>(
                    "empty", "1", Axes.AxisXName, Axes.AxisYName, KLEPEmotionVector.Zero));
            if (OutcomeEthics.ExpectedAxisXName != Axes.AxisXName ||
                OutcomeEthics.ExpectedAxisYName != Axes.AxisYName)
                throw new ArgumentException("Outcome ethics must use valence and arousal.", nameof(outcomeEthics));
            Memory = memory ?? new KLEPMemory();
            Ethics = new KLEPEthics<KLEPAgentTickTrace>(ethics ??
                new KLEPWeightedEthicsEvaluator<KLEPAgentTickTrace>(
                    "empty", "1", Axes.AxisXName, Axes.AxisYName, KLEPEmotionVector.Zero));
            if (Ethics.ExpectedAxisXName != Axes.AxisXName ||
                Ethics.ExpectedAxisYName != Axes.AxisYName)
            {
                throw new ArgumentException("Ethics must use valence and arousal.", nameof(ethics));
            }

            Agent = new KLEPAgent(Neuron,
                KLEPAgentConfiguration.ForExecutableConfidence(guidanceConfidenceThreshold),
                observer);
            Memory.Attach();
            Agent.EvaluatePreferences = EvaluatePreferences;
        }

        public KLEPNeuron Neuron { get; }
        public KLEPAgent Agent { get; }
        public KLEPMemory Memory { get; }
        public KLEPDesireSystem<KLEPKeySnapshot> Desires { get; }
        public KLEPExploration Exploration { get; }
        // Opt in to expressing Desire contributions in the current menu's
        // score units. Eligibility, authored scores and feedback stay intact.
        public bool UseRelativeDesireScores { get; set; }
        public float DesireScoreUnit { get; private set; } = 1f;
        public KLEPEthics<KLEPOutcome> OutcomeEthics { get; }
        public KLEPEthicsEvaluation<KLEPOutcome> LastOutcomeAppraisal { get; private set; }
        public IReadOnlyList<KLEPChoiceForecast> Forecasts { get; private set; } =
            Array.Empty<KLEPChoiceForecast>();
        public KLEPEthics<KLEPAgentTickTrace> Ethics { get; }
        public KLEPEthicsEvaluation<KLEPAgentTickTrace> LastAppraisal { get; private set; }
        public KLEPEmotionVector Position => body.Position;
        public KLEPEmotionVector Velocity => body.Velocity;
        public KLEPEmotionSnapshot LastEmotion => body.LastSnapshot;

        // Attached learners consume the same completed episode. Changes to
        // registrations and Keys are staged for the next decision boundary.
        internal event Action<KLEPAgentTickTrace> DecisionCompleted;

        public KLEPAgentTickTrace Tick()
        {
            Neuron.EnsureActive();
            if (stepping)
                throw new InvalidOperationException("Cannot step a character during its own tick.");

            stepping = true;
            try
            {
                Forecasts = Array.Empty<KLEPChoiceForecast>();
                WitnessForecasts = Array.Empty<KLEPWitnessForecast>();
                AssociationForecast = null;
                BeginCommunityDecision();
                DesireScoreUnit = 1f;
                Exploration?.BeginDecision();
                KLEPAgentTickTrace trace = Agent.Tick();
                string id = FormattableString.Invariant($"{Neuron.StableId}/{trace.Decision.CycleIndex}");
                var request = new KLEPEthicsRequest<KLEPAgentTickTrace>(
                    "appraisal/" + id, trace.Decision.CycleIndex,
                    KLEPEmotionInfluenceOrigin.Internal, Axes,
                    new KLEPEthicsContextIdentity(id, "agent.tick", "1"), trace);
                var appraisal = Ethics.Evaluate(request);
                var outcome = Memory.CompleteRun(trace.Decision);
                LastOutcomeAppraisal = outcome == null ? null :
                    Appraise(outcome, trace.Decision.CycleIndex, "actual");
                var snapshot = Advance(body, appraisal.Influence, LastOutcomeAppraisal?.Influence);
                LastAppraisal = appraisal;
                Memory.Observe(trace, snapshot, outcome);
                Exploration?.CompleteDecision();
                DecisionCompleted?.Invoke(trace);
                CompleteCommunityDecision(trace.Decision);
                return trace;
            }
            finally
            {
                stepping = false;
            }
        }

        private string OutcomeId(string action, long tick, string phase) =>
            FormattableString.Invariant($"{Neuron.StableId}/{tick}/{phase}/{action}");

        private KLEPEthicsEvaluation<KLEPOutcome> Appraise(KLEPOutcome outcome, long tick, string phase)
        {
            string id = OutcomeId(outcome.Action, tick, phase);
            return OutcomeEthics.Evaluate(new KLEPEthicsRequest<KLEPOutcome>(
                "outcome/" + id, tick, KLEPEmotionInfluenceOrigin.Internal, Axes,
                new KLEPEthicsContextIdentity(id, "solo.outcome", "1"), outcome));
        }

        private void EvaluatePreferences(KLEPKeySnapshot keys, List<CandidateEvaluation> candidates)
        {
            EvaluatePersonalPreferences(keys, candidates);
            if (witnessValues != null) ApplyWitnessValuations(keys, candidates);
            if (associationModel != null) ApplyAssociationValuation(keys, candidates);
            if (pendingCommunityMessage != null) ApplyCommunityGuidance(keys, candidates);
        }

        private void EvaluatePersonalPreferences(KLEPKeySnapshot keys, List<CandidateEvaluation> candidates)
        {
            // Measure once before any candidate receives a preference. Idle
            // is zero. Without a positive reference keep the native unit.
            if (UseRelativeDesireScores)
            {
                float best = 0f;
                foreach (var c in candidates)
                    if (c.IsEligible && c.ScoreEvaluation != null)
                        best = Math.Max(best, c.ScoreEvaluation.Total);
                if (best > 0f) DesireScoreUnit = best;
            }
            Exploration?.Prepare(Agent, Memory, keys, candidates);
            string id = FormattableString.Invariant($"{Neuron.StableId}/{keys.Tick}");
            var desires = Desires.Observe(new KLEPDesireObservationRequest<KLEPKeySnapshot>(
                id, keys.Tick, "before-choice", new KLEPDesireContextIdentity(id, "keys", "1"), keys));
            Exploration?.Apply(desires, candidates, DesireScoreUnit);
            if (preferences.Count == 0) return;
            var evidence = KLEPGuidanceEvidenceFingerprint.FromSnapshot(keys);
            var neutral = ReplyTiming == null ? null : new KLEPEmotion(Axes, body.Position, body.Velocity, body.Tick);
            var path = neutral == null ? null : new List<KLEPEmotionSnapshot> { Advance(neutral, NeutralInfluence) };
            var baseline = path == null ? Forecast(KLEPEmotionVector.Zero).Position : path[0].Position;
            var forecasts = new List<KLEPChoiceForecast>();
            for (int i = 0; i < candidates.Count; i++)
            {
                var c = candidates[i];
                if (!c.IsEligible || c.ScoreEvaluation == null) continue;
                var recall = Memory.Recall(c.StableId, keys, evidence);
                var impulses = new KLEPEmotionVector[recall.Count];
                var positions = new KLEPEmotionVector[recall.Count];
                var horizons = path == null ? null : new KLEPForecastHorizon[recall.Count];
                for (int j = 0; j < recall.Count; j++)
                {
                    impulses[j] = Appraise(recall.Outcomes[j], keys.Tick, "preview/" + j).Influence.Impulse;
                    if (horizons == null) positions[j] = Forecast(impulses[j]).Position;
                    else horizons[j] = ProjectReply(recall.Outcomes[j], impulses[j], neutral, path, out positions[j]);
                }
                var terms = desires.Desires.Where(d => preferences.ContainsKey(d.DesireStableId))
                    .Select(d => new KLEPBenefit(d, preferences[d.DesireStableId],
                    recall, baseline, positions, horizons)).ToArray();
                var f = new KLEPChoiceForecast(c.StableId, recall, baseline, impulses, positions, terms,
                    Exploration?.ConsequenceWeight(c.StableId) ?? 1f, DesireScoreUnit, horizons);
                forecasts.Add(f);
                string detail = Memory.PartialRecallEnabled
                    ? FormattableString.Invariant($"{recall.Source} recall, weight {recall.Weight:R}, ") : "";
                if (Exploration?.WeightsConsequences == true)
                    detail += FormattableString.Invariant($"forecast {f.UnweightedTotal:R} × execution confidence weight {f.ConfidenceWeight:R}, ");
                if (Exploration?.WeightsPredictions == true)
                    detail += FormattableString.Invariant($"forecast {f.UnweightedTotal:R} × prediction confidence {f.ConfidenceWeight:R}, ");
                if (UseRelativeDesireScores)
                    detail += FormattableString.Invariant($"score unit {DesireScoreUnit:R}, ");
                candidates[i] = c.WithScore(c.ScoreEvaluation.WithBenefit(f.Total, detail +
                    FormattableString.Invariant($"{recall.Count} matching outcomes, expected benefit {f.Total:R}")));
            }
            Forecasts = forecasts.AsReadOnly();
        }

        // As in the dialogue and battle previews, evaluate the same dynamics
        // on a copy. A forecast never changes the live position or momentum.
        public KLEPEmotionSnapshot Forecast(KLEPEmotionVector impulse)
        {
            var copy = new KLEPEmotion(Axes, body.Position, body.Velocity, body.Tick);
            return Advance(copy, new KLEPEmotionInfluence(
                "forecast", KLEPEmotionInfluenceOrigin.Internal, impulse));
        }

        private static KLEPEmotionSnapshot Advance(
            KLEPEmotion target, KLEPEmotionInfluence appraisal, KLEPEmotionInfluence? outcome = null)
        {
            var restoring = new KLEPEmotionVector(
                -.2f * target.Position.X - .65f * target.Velocity.X,
                -.2f * target.Position.Y - .65f * target.Velocity.Y);
            var influences = new List<KLEPEmotionInfluence>
            {
                new KLEPEmotionInfluence("host.return-to-neutral",
                    KLEPEmotionInfluenceOrigin.Internal, restoring),
                appraisal
            };
            if (outcome.HasValue) influences.Add(outcome.Value);
            return target.Advance(checked(target.Tick + 1), influences);
        }
    }
}
