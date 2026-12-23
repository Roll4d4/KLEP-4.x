using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;

namespace Roll4d4.Klep.Discovery
{
    // One shared overlay of raw input columns. Preserve only which partitions
    // occurred, never a winning feature ID, rule, executable or future answer.
    internal sealed class ReadingOverlay
    {
        private readonly HashSet<uint> partitions = new HashSet<uint>();
        private const uint Mask = (1u << KLEPQuestionProgram.Cases) - 1;

        internal ReadingOverlay(IReadOnlyList<QuestionFrame> frames)
        {
            foreach (var cue in KLEPQuestionProgram.Readings(frames, QuestionRestriction.None))
            {
                uint column = 0;
                int i = KLEPQuestionProgram.Depth;
                for (; i < frames.Count; i++)
                {
                    bool? value = cue.Read(frames[i]);
                    if (!value.HasValue) break;
                    column = (column << 1) | (value.Value ? 1u : 0u);
                }
                if (i == frames.Count)
                {
                    partitions.Add(column);
                    partitions.Add(column ^ Mask);
                }
            }
        }

        internal bool Matches(IEnumerable<bool> bits)
        {
            uint column = 0;
            foreach (bool bit in bits) column = (column << 1) | (bit ? 1u : 0u);
            return partitions.Contains(column & Mask);
        }
    }

    // A field is discovered from an actual device output. Neither the field
    // name nor its index in the payload participates in these estimates.
    public sealed class AttentionField
    {
        private const int Proof = 16;
        private readonly List<bool> labels = new List<bool>();
        private bool zero, one, unproductive, match;
        internal string StudyId { get; }
        internal string QuestionId { get; private set; }
        internal KLEPKeyDefinition Answer { get; }
        internal bool Ready => labels.Count >= KLEPQuestionProgram.Training;
        public string Id { get; }
        public string State { get; private set; } = "Collecting";
        public string Reason { get; private set; } = "Collecting observations.";
        public bool? LastValue { get; private set; }
        public bool? Prediction { get; internal set; }
        public int Searches { get; private set; }
        public int Retentions { get; private set; }
        public int Rejections { get; private set; }
        public int Reuses { get; private set; }
        public int Checks { get; private set; }
        public float Uncertainty { get; private set; }
        public float Opportunity { get; private set; }
        public bool Retained { get; private set; }
        public KLEPQuestionProgram Program { get; private set; }

        internal AttentionField(string id)
        {
            Id = id;
            StudyId = "inquiry.study." + id;
            Answer = new KLEPKeyDefinition(new KLEPKeyId("inquiry.answer." + id), id,
                defaultLifetime: KLEPKeyLifetime.Persistent);
        }

        internal void Record(bool value)
        {
            if (Ready) labels.RemoveAt(0);
            labels.Add(value);
            LastValue = value;
        }

        internal void CompareOverlay(Func<ReadingOverlay> shared)
        {
            match = false;
            if (!Ready || !unproductive) return;
            // Avoid treating a constant cue or a single outlier as new evidence.
            int yes = labels.Skip(KLEPQuestionProgram.Depth).Count(b => b);
            if (yes >= KLEPQuestionProgram.MinGroup && KLEPQuestionProgram.Cases - yes >= KLEPQuestionProgram.MinGroup)
                match = shared().Matches(labels);
        }

        internal void Appraise(bool useOverlay)
        {
            if (!Ready) return;
            int n = KLEPQuestionProgram.Cases;
            int yes = labels.Skip(KLEPQuestionProgram.Depth).Count(bit => bit);
            // Normalized disagreement between pairs of observations, before
            // conditioning on a learned predictor. Verified predictions resolve
            // it until the first actual contradiction.
            Uncertainty = Retained ? 0f : 4f * yes * (n - yes) / (n * n);
            Opportunity = 0;
            if (Program != null)
            {
                State = Retained ? "Retained" : "Testing";
                Reason = Retained ? "A verified explanation still predicts the measurements." :
                    "A draft is already under test. Check its next forecast.";
            }
            else if (Uncertainty == 0)
            {
                State = "Steady";
                Reason = "All recent measurements agree.";
            }
            else if (unproductive && !(useOverlay && match))
            {
                State = "Resting";
                Reason = useOverlay ? "The previous search failed and no new single reading separates the outcomes." :
                    "The previous search failed. Reconsideration through the overlay is off.";
            }
            else
            {
                State = "Open";
                Reason = unproductive ? "A raw reading now separates the outcomes in memory." :
                    Retentions > 0 ? "A verified prediction failed. The relationship is open again." :
                    "Outcomes disagree and no explanation has been tried.";
                Opportunity = Uncertainty;
            }
        }

        internal KLEPExploration.Estimate StudyEstimate() =>
            new KLEPExploration.Estimate(Uncertainty, Opportunity, Reason);

        internal void Study(IReadOnlyList<QuestionFrame> frames)
        {
            Searches++;
            QuestionId = StudyId + ".draft." + Searches;
            var drafts = KLEPQuestionProgram.Fit(frames, labels, QuestionRestriction.None, out _);
            // Most of the training window may predate a surprising event.
            // A replacement must at least explain the newest measurement.
            Program = drafts.FirstOrDefault(p =>
                (p.Ask(frames[frames.Count - 1]) ^ p.Invert) == LastValue);
            unproductive = Program == null;
            match = zero = one = false;
            Checks = 0;
        }

        // Return a transition only when the model actually changes.
        internal string Verify(bool guess, bool actual)
        {
            Prediction = null;
            Checks++;
            zero |= !actual;
            one |= actual;
            if (guess != actual || (!Retained && Checks >= Proof * 2 && !(zero && one)))
            {
                unproductive = !Retained;
                string outcome = Retained ? "Withdrew a retained explanation" : "Rejected a draft";
                Rejections++;
                Program = null;
                Retained = false;
                return outcome + (guess != actual ? " after a wrong forecast." : " for lack of variation.");
            }
            if (Retained) Reuses++;
            else if (Checks >= Proof && zero && one)
            {
                Retained = true;
                Retentions++;
                return $"Retained after {Checks} fresh correct forecasts.";
            }
            return null;
        }
    }
}
