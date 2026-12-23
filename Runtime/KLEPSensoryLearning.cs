using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep
{
    public enum KLEPSensoryStatus { Quiet, Ambiguous, Insufficient, Conflict, NoContrast, Supported }

    /// <summary>An association estimate. Only settling an actual observation can advance Emotion.</summary>
    public sealed class KLEPSensoryResponse
    {
        internal KLEPSensoryResponse(KLEPSensoryStatus status, KLEPKeyId? cue = null, int samples = 0,
            int comparisons = 0, double contrast = 0)
        {
            Status = status;
            Cue = cue;
            Samples = samples;
            Comparisons = comparisons;
            Contrast = contrast;
        }

        public KLEPSensoryStatus Status { get; }
        public KLEPKeyId? Cue { get; }
        public int Samples { get; }
        public int Comparisons { get; }
        public double Contrast { get; }
        public int Sign => Status == KLEPSensoryStatus.Supported ? Math.Sign(Contrast) : 0;
    }

    /// <summary>
    /// Contrast retained, externally caused appraisals during a sensory observation with the same activity
    /// in the absence of the declared cues. Contact responses use a separate receipt and cannot train this rule.
    /// </summary>
    public sealed class KLEPSensoryLearning
    {
        public const string CueField = "klep.sensory.cue";
        public const string ResponseField = "klep.sensory.response";
        public const string AmbiguousField = "klep.sensory.ambiguous";
        private readonly KLEPCharacter person;
        private readonly string exposure;
        private readonly KLEPKeyId external, contact, sampled;
        private readonly HashSet<KLEPKeyId> cues;
        private readonly int minimumSamples;
        private readonly float minimumContrast;

        public KLEPSensoryLearning(KLEPCharacter owner, string exposureAction, KLEPKeyId externalResult,
            KLEPKeyId contactResult, KLEPKeyId sampleConfirmed, IEnumerable<KLEPKeyId> signals,
            int minimumSamples, float minimumContrast)
        {
            person = owner ?? throw new ArgumentNullException(nameof(owner));
            owner.Neuron.EnsureActive();
            if (string.IsNullOrWhiteSpace(exposureAction) || externalResult == default || contactResult == default ||
                sampleConfirmed == default || externalResult == contactResult || sampleConfirmed == externalResult ||
                sampleConfirmed == contactResult) throw new ArgumentException("Specify distinct sensory roles.");
            cues = new HashSet<KLEPKeyId>(signals ?? throw new ArgumentNullException(nameof(signals)));
            if (cues.Count == 0 || cues.Contains(default) || cues.Contains(sampleConfirmed) ||
                cues.Contains(externalResult) || cues.Contains(contactResult))
                throw new ArgumentException("Specify distinct cue IDs.", nameof(signals));
            if (minimumSamples < 1) throw new ArgumentOutOfRangeException(nameof(minimumSamples));
            if (!(minimumContrast >= 0f && minimumContrast <= 2f))
                throw new ArgumentOutOfRangeException(nameof(minimumContrast));
            exposure = exposureAction;
            external = externalResult;
            contact = contactResult;
            sampled = sampleConfirmed;
            this.minimumSamples = minimumSamples;
            this.minimumContrast = minimumContrast;
        }

        // A fresh factual confirmation distinguishes a quiet sample from a
        // sensor that never ran. A stale persistent flag cannot confirm a scan.
        private bool Sampled(KLEPKeySnapshot keys) =>
            keys.Facts.Any(f => f.KeyId == sampled && f.Lifetime == KLEPKeyLifetime.OneCycle);

        private bool SingleCue(KLEPKeySnapshot keys, out KLEPKeyId? cue)
        {
            cue = null;
            foreach (var fact in keys.Facts)
            {
                if (!cues.Contains(fact.KeyId)) continue;
                if (cue.HasValue && cue.Value != fact.KeyId) return false;
                cue = fact.KeyId;
            }
            return true;
        }

        /// <summary>Query without simulating contact, moving mood or adding training evidence.</summary>
        public KLEPSensoryResponse Association(KLEPKeyId cue)
        {
            person.Neuron.EnsureActive();
            if (!cues.Contains(cue)) throw new ArgumentException("Unknown cue.", nameof(cue));
            var present = new List<double>();
            var quiet = new List<double>();
            foreach (var episode in KLEPLivedExperience.Completed(person.Memory, exposure))
            {
                // Require an explicit, isolated external outcome. Missing sensors, compound cues,
                // closed or unanswered requests and the learner's own responses teach nothing.
                if (!Sampled(episode.Inputs) || !SingleCue(episode.Inputs, out var seen) ||
                    episode.Outputs.Count != 1 || episode.Outputs[0].Kind != KLEPExecutableOutputKind.Add ||
                    episode.Outputs[0].KeyId != external || (seen.HasValue && seen.Value != cue)) continue;
                if (episode.Outputs[0].Payload?.TryGetValue(ResponseField, out _) == true) continue;
                (seen.HasValue ? present : quiet).Add(KLEPLivedExperience.OutcomeImpulse(episode).X);
            }
            if (present.Count < minimumSamples || quiet.Count < minimumSamples)
                return new KLEPSensoryResponse(KLEPSensoryStatus.Insufficient, cue, present.Count, quiet.Count);
            double contrast = present.Average() - quiet.Average();
            // Opposite observations must not become an apparently reliable response through averaging.
            var status = present.Min() < quiet.Max() && present.Max() > quiet.Min() ? KLEPSensoryStatus.Conflict :
                contrast == 0 || Math.Abs(contrast) < minimumContrast ? KLEPSensoryStatus.NoContrast :
                KLEPSensoryStatus.Supported;
            return new KLEPSensoryResponse(status, cue, present.Count, quiet.Count, contrast);
        }

        /// <summary>
        /// Credit an observed contact or confirmed absence to the actual pending action. The host chooses
        /// which journey produced this sample and supplies ordinary outcome ethics for the signed response.
        /// </summary>
        public KLEPSensoryResponse SettleContact(KLEPPendingConsequence receipt)
        {
            person.Neuron.EnsureActive();
            if (receipt == null || receipt.Result.Id != contact ||
                !ReferenceEquals(person.Memory.FindPending(receipt.Id), receipt))
                throw new ArgumentException("Expected this character's open contact receipt.", nameof(receipt));
            var decision = person.Agent.LastTrace.Decision;
            if (person.IsStepping || person.Agent.IsEvaluatingDecision || decision == null || decision.Fault != null ||
                decision.CycleIndex != person.Memory.Tick || decision.CycleIndex < receipt.IssuedAt ||
                decision.KeySnapshot == null || !Sampled(decision.KeySnapshot) ||
                person.SensorySettlementTick == decision.CycleIndex)
                throw new InvalidOperationException("Expected a completed, confirmed sensory observation.");
            var response = !SingleCue(decision.KeySnapshot, out var cue)
                ? new KLEPSensoryResponse(KLEPSensoryStatus.Ambiguous)
                : cue.HasValue ? Association(cue.Value) : new KLEPSensoryResponse(KLEPSensoryStatus.Quiet);
            var result = new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue>
            {
                [CueField] = response.Cue?.Value ?? string.Empty,
                [ResponseField] = response.Sign,
                [AmbiguousField] = response.Status == KLEPSensoryStatus.Ambiguous
            });
            if (!person.TryResolveConsequence(receipt.Id, result))
                throw new InvalidOperationException("Contact receipt expired.");
            person.SensorySettlementTick = decision.CycleIndex;
            return response;
        }
    }

    public sealed partial class KLEPCharacter
    {
        // Like LastTrace, this guard is local to a live decision. A restored
        // character must observe a new sample before settling any open journey.
        internal long SensorySettlementTick { get; set; }
    }
}
