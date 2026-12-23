using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Desire
{
    /// <summary>Optional projection for a one-decision action with a separate reply.
    /// Supply the same policy in the load factory. The evidence lives in memory.</summary>
    public sealed class KLEPReplyTiming
    {
        public const int MaximumDelay = 64;
        public static KLEPReplyTiming Observed { get; } = new KLEPReplyTiming(null);
        public static KLEPReplyTiming Fixed(int interveningDecisions)
        {
            if (interveningDecisions < 0 || interveningDecisions > MaximumDelay)
                throw new ArgumentOutOfRangeException(nameof(interveningDecisions));
            return new KLEPReplyTiming(interveningDecisions);
        }

        internal readonly int? FixedDelay;
        private KLEPReplyTiming(int? delay) => FixedDelay = delay;
    }

    public readonly struct KLEPForecastHorizon
    {
        internal KLEPForecastHorizon(long? observed, int steps, KLEPEmotionVector baseline)
        {
            ObservedDelay = observed;
            NeutralSteps = steps;
            Baseline = baseline;
        }

        /// <summary>Intervening decisions in this remembered reply, if available.</summary>
        public long? ObservedDelay { get; }
        /// <summary>Projected emotion advances before applying this sample's impulse.</summary>
        public int NeutralSteps { get; }
        /// <summary>Position at the same horizon with the impulse withheld.</summary>
        public KLEPEmotionVector Baseline { get; }
    }
}

namespace Roll4d4.Klep
{
    using Desire;

    public sealed partial class KLEPCharacter
    {
        /// <summary>Null preserves next-step scoring. Assumes neutral intervening
        /// decisions and no other out-of-band responses before the anticipated reply.</summary>
        public KLEPReplyTiming ReplyTiming { get; set; }

        private static string ReceiptPhase(long issuedAt) =>
            FormattableString.Invariant($"receipt/{issuedAt}");

        // The reaction's provenance survives save/load. A timeout, explicit
        // closure or ordinary execution has no such appraisal, even when its
        // decision timestamps coincide with a possible immediate reply.
        private long? ObservedReplyDelay(KLEPOutcome outcome)
        {
            var episode = outcome.RecalledEpisode;
            if (episode == null || episode.Outputs.Count != 1) return null;
            string id = "outcome/" + OutcomeId(episode.Action, episode.ObservedAt, ReceiptPhase(episode.Tick));
            return episode.Emotion.Influences.Any(i => i.SourceId == id)
                ? episode.ObservedAt - episode.Tick : (long?)null;
        }

        // Share one neutral trajectory across every candidate and sample in
        // this decision. Its first entry is the ordinary next-step baseline.
        private KLEPForecastHorizon ProjectReply(KLEPOutcome outcome, KLEPEmotionVector impulse,
            KLEPEmotion neutral, List<KLEPEmotionSnapshot> path, out KLEPEmotionVector position)
        {
            long? observed = ObservedReplyDelay(outcome);
            int steps = 0;
            if (observed.HasValue)
            {
                int delay = ReplyTiming.FixedDelay ?? (int)Math.Min(observed.Value, KLEPReplyTiming.MaximumDelay);
                steps = 1 + delay; // Delivery advances emotion before even a same-decision receipt.
            }
            while (path.Count <= steps)
                path.Add(Advance(neutral, NeutralInfluence));
            if (steps == 0) position = Forecast(impulse).Position;
            else
            {
                var at = path[steps - 1];
                position = Advance(new KLEPEmotion(Axes, at.Position, at.Velocity, at.Tick),
                    new KLEPEmotionInfluence("forecast", KLEPEmotionInfluenceOrigin.Internal, impulse)).Position;
            }
            return new KLEPForecastHorizon(observed, steps, path[steps].Position);
        }

        private static readonly KLEPEmotionInfluence NeutralInfluence =
            new KLEPEmotionInfluence("forecast", KLEPEmotionInfluenceOrigin.Internal, KLEPEmotionVector.Zero);
    }
}
