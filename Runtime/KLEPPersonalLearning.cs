using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep
{
    /// <summary>An observer's local visit. Never a Key, occurrence, transfer or world identity.</summary>
    public sealed class KLEPEncounter
    {
        internal readonly KLEPPersonalLearning Owner;
        internal readonly string Subject;
        internal KLEPEncounter(KLEPPersonalLearning owner, string subject)
        {
            Owner = owner;
            Subject = subject;
        }

        public IReadOnlyList<KLEPExperience> Observations => Owner.Views(this);
    }

    public enum KLEPRecognitionStatus { Unlearned, Insufficient, Conflict, Ambiguous, Match }

    /// <summary>Counts describe identifying evidence. They do not supply a recall weight or a score.</summary>
    public sealed class KLEPRecognition
    {
        internal readonly KLEPPersonalLearning Owner;
        internal readonly long Sequence;
        internal KLEPRecognition(KLEPPersonalLearning owner, long sequence, KLEPRecognitionStatus status,
            int compared, int remaining, int marks, KLEPEncounter encounter = null)
        {
            Owner = owner;
            Sequence = sequence;
            Status = status;
            Compared = compared;
            Remaining = remaining;
            MatchingMarks = marks;
            Encounter = encounter;
        }

        public KLEPRecognitionStatus Status { get; }
        public int Compared { get; }
        public int Remaining { get; }
        /// <summary>Stable fields in agreement for the single remaining candidate, otherwise zero.</summary>
        public int MatchingMarks { get; }
        public KLEPEncounter Encounter { get; }
    }

    public enum KLEPTransferStatus { Unrecognized, Missing, Unpaired, Conflict, Insufficient, NoContrast, Supported }

    /// <summary>One categorical link learned from an individual's earlier and later actions.</summary>
    public sealed class KLEPTransferForecast
    {
        internal readonly KLEPPersonalLearning Owner;
        internal readonly long Sequence;
        internal readonly long Tick;
        internal KLEPTransferForecast(KLEPPersonalLearning owner, long sequence, long tick,
            string from, string to, KLEPTransferStatus status, string signal, int pairs,
            string prediction, MemoryEpisode[] evidence)
        {
            Owner = owner;
            Sequence = sequence;
            Tick = tick;
            EarlierAction = from;
            Candidate = to;
            Status = status;
            Signal = signal;
            Pairs = pairs;
            Prediction = prediction;
            Evidence = Array.AsReadOnly(evidence ?? Array.Empty<MemoryEpisode>());
        }

        public string EarlierAction { get; }
        public string Candidate { get; }
        public KLEPTransferStatus Status { get; }
        public string Signal { get; }
        public int Pairs { get; }
        public string Prediction { get; }
        /// <summary>Retained candidate outcomes from other encounters with the same earlier signal.</summary>
        public IReadOnlyList<MemoryEpisode> Evidence { get; }
    }

    /// <summary>
    /// Opt-in projections over the owner's bounded subject observations and completed memories.
    /// Registration, evidence and eviction use the original Key Manager and learning save.
    /// </summary>
    public sealed class KLEPPersonalLearning
    {
        private readonly KLEPCharacter person;
        private readonly Dictionary<string, KLEPProperty> marks;
        private readonly string views, links;
        private KLEPKeyManager Manager => person.Neuron.KeyManager;
        private long Sequence => Manager.Experiences.LastOrDefault()?.Sequence ?? 0;

        public KLEPPersonalLearning(KLEPCharacter owner, string marksModule)
        {
            person = owner ?? throw new ArgumentNullException(nameof(owner));
            if (string.IsNullOrWhiteSpace(marksModule)) throw new ArgumentException(nameof(marksModule));
            marks = Manager.ModuleProperties(marksModule).Distinct().ToDictionary(p => p.Field, StringComparer.Ordinal);
            if (marks.Count == 0) throw new ArgumentException("Declare permitted marks.", nameof(marksModule));
            views = "klep.personal.view/" + marksModule;
            links = "klep.personal.link/" + marksModule;
        }

        private KLEPKeyPayload Filter(KLEPKeyPayload visible)
        {
            if (visible == null) throw new ArgumentNullException(nameof(visible));
            var allowed = new Dictionary<string, KLEPKeyValue>(StringComparer.Ordinal);
            foreach (var field in visible.Fields)
            {
                if (!marks.TryGetValue(field.Name, out var property)) continue;
                if (field.Value.Kind != property.Kind) throw new ArgumentException("Unexpected mark type.");
                allowed.Add(field.Name, field.Value);
            }
            return new KLEPKeyPayload(allowed);
        }

        private void BetweenDecisions()
        {
            person.Neuron.EnsureActive();
            if (person.IsStepping || person.Agent.IsEvaluatingDecision || person.Memory.Tick != person.Neuron.CycleIndex)
                throw new InvalidOperationException("Observe between completed character decisions.");
        }

        internal IReadOnlyList<KLEPExperience> Views(KLEPEncounter visit)
        {
            if (visit == null || visit.Owner != this) throw new ArgumentException("Foreign encounter.", nameof(visit));
            return Array.AsReadOnly(Manager.Experiences.Where(e => e.Source == views && e.Subject == visit.Subject).ToArray());
        }

        /// <summary>Extend a visit only while the observer can track the same subject.</summary>
        public KLEPEncounter Observe(KLEPKeyPayload visible, KLEPEncounter continuous = null)
        {
            BetweenDecisions();
            var permitted = Filter(visible);
            if (permitted.Count == 0) throw new ArgumentException("No visible declared marks.", nameof(visible));
            if (continuous != null && Views(continuous).Count == 0)
                throw new InvalidOperationException("Forgotten encounter.");
            var visit = continuous ?? new KLEPEncounter(this, checked(Sequence + 1).ToString(CultureInfo.InvariantCulture));
            Manager.Record(views, visit.Subject, null, null, permitted, true, person.Memory.Tick);
            return visit;
        }

        /// <summary>Link this person's settled experience to a perceived subject. No copy of its reward is kept.</summary>
        public void Remember(KLEPEncounter visit, MemoryEpisode episode)
        {
            BetweenDecisions();
            var first = Views(visit).FirstOrDefault();
            if (first == null || !first.Argument.TryGetInteger(out var start))
                throw new InvalidOperationException("Forgotten encounter.");
            if (episode == null || episode.ObservedAt < start || string.IsNullOrWhiteSpace(episode.Action) ||
                !person.Memory.CompletedEpisodes(episode.Action).Contains(episode))
                throw new ArgumentException("Expected a retained personal result during this visit.", nameof(episode));
            if (Manager.Experiences.Any(e => e.Source == links && e.Argument.TryGetInteger(out long tick) &&
                tick == episode.Tick)) throw new InvalidOperationException("Outcome already attributed.");
            Manager.Record(links, visit.Subject, episode.Action, null, null,
                episode.State == KLEPExecutableState.Succeeded, episode.Tick);
        }

        /// <summary>Compare visible marks with stable fields within each remembered visit. No tie breaking.</summary>
        public KLEPRecognition Recognize(KLEPKeyPayload visible, int minimumMarks, int minimumSightings)
        {
            if (minimumMarks < 1) throw new ArgumentOutOfRangeException(nameof(minimumMarks));
            if (minimumSightings < 1) throw new ArgumentOutOfRangeException(nameof(minimumSightings));
            var fields = Filter(visible).Fields;
            int compared = 0, remaining = 0, matches = 0;
            string possible = null;
            foreach (var group in Manager.Experiences.Where(e => e.Source == views).GroupBy(e => e.Subject))
            {
                if (group.Count() < minimumSightings) continue;
                compared++;
                int agreement = 0;
                bool conflict = false;
                foreach (var field in fields)
                {
                    int count = 0;
                    KLEPKeyValue stable = default;
                    foreach (var sample in group)
                    {
                        if (!sample.After.TryGetValue(field.Name, out var mark)) continue;
                        if (count > 0 && !stable.Equals(mark)) { count = 0; break; }
                        stable = mark;
                        count++;
                    }
                    if (count < minimumSightings) continue;
                    if (!stable.Equals(field.Value)) { conflict = true; break; }
                    agreement++;
                }
                if (conflict) continue;
                // Even a poorly observed visit may still be the subject. Never let
                // missing evidence rule out a competing interpretation.
                remaining++;
                possible = group.Key;
                matches = agreement;
            }
            var status = compared == 0 ? KLEPRecognitionStatus.Unlearned :
                remaining == 0 ? KLEPRecognitionStatus.Conflict :
                fields.Count < minimumMarks ? KLEPRecognitionStatus.Insufficient :
                remaining > 1 ? KLEPRecognitionStatus.Ambiguous :
                matches < minimumMarks ? KLEPRecognitionStatus.Insufficient : KLEPRecognitionStatus.Match;
            return new KLEPRecognition(this, Sequence, status, compared, remaining, remaining == 1 ? matches : 0,
                status == KLEPRecognitionStatus.Match ? new KLEPEncounter(this, possible) : null);
        }

        private Dictionary<string, List<MemoryEpisode>> Related(string action)
        {
            var retained = KLEPLivedExperience.Completed(person.Memory, action).ToDictionary(e => e.Tick);
            var byVisit = new Dictionary<string, List<MemoryEpisode>>(StringComparer.Ordinal);
            foreach (var link in Manager.Experiences)
            {
                if (link.Source != links || link.Action != action ||
                    !link.Argument.TryGetInteger(out var tick) || !retained.TryGetValue(tick, out var episode)) continue;
                if (!byVisit.TryGetValue(link.Subject, out var list)) byVisit.Add(link.Subject, list = new List<MemoryEpisode>());
                list.Add(episode);
            }
            return byVisit;
        }

        public IReadOnlyList<MemoryEpisode> Recall(KLEPEncounter visit, string action)
        {
            person.Neuron.EnsureActive();
            if (visit == null || Views(visit).Count == 0 || !Related(action).TryGetValue(visit.Subject, out var episodes))
                return Array.Empty<MemoryEpisode>();
            return episodes.AsReadOnly();
        }

        /// <summary>
        /// Compare earlier observations with subsequent results on other subjects. The host defines
        /// categorical observations only. Unknown labels, conflicting outcomes and unsupported contrasts abstain.
        /// </summary>
        public KLEPTransferForecast Forecast(KLEPRecognition match, string sourceAction, string targetAction,
            Func<MemoryEpisode, string> predictor, Func<MemoryEpisode, string> outcome, int minimumPairs)
        {
            if (match == null || match.Owner != this || match.Sequence != Sequence)
                throw new ArgumentException("Recognize again with the current personal observations.", nameof(match));
            return Compare(match.Encounter?.Subject, null, sourceAction, targetAction, predictor, outcome, minimumPairs);
        }

        /// <summary>
        /// Use a directly observed personal result when a current encounter need not be recognized.
        /// The host decides whether this earlier outcome is relevant to today's opportunity.
        /// </summary>
        public KLEPTransferForecast ForecastObserved(MemoryEpisode observed, string targetAction,
            Func<MemoryEpisode, string> predictor, Func<MemoryEpisode, string> outcome, int minimumPairs)
        {
            person.Neuron.EnsureActive();
            if (observed == null || string.IsNullOrWhiteSpace(observed.Action) ||
                !person.Memory.CompletedEpisodes(observed.Action).Contains(observed))
                throw new ArgumentException("Expected a retained personal observation.", nameof(observed));
            var link = Manager.Experiences.FirstOrDefault(e => e.Source == links &&
                e.Argument.TryGetInteger(out long tick) && tick == observed.Tick);
            return Compare(link?.Subject, observed, observed.Action, targetAction, predictor, outcome, minimumPairs);
        }

        private KLEPTransferForecast Compare(string subject, MemoryEpisode observed,
            string sourceAction, string targetAction, Func<MemoryEpisode, string> predictor,
            Func<MemoryEpisode, string> outcome, int minimumPairs)
        {
            if (string.IsNullOrWhiteSpace(sourceAction) || string.IsNullOrWhiteSpace(targetAction) ||
                sourceAction == targetAction || predictor == null || outcome == null)
                throw new ArgumentException("Specify distinct actions and both observation rules.");
            if (minimumPairs < 1) throw new ArgumentOutOfRangeException(nameof(minimumPairs));
            long sequence = Sequence, tick = person.Memory.Tick;
            string signal = null;
            int pairs = 0;
            KLEPTransferForecast Result(KLEPTransferStatus status, string prediction = null, MemoryEpisode[] evidence = null)
                => new KLEPTransferForecast(this, sequence, tick, sourceAction,
                    targetAction, status, signal, pairs, prediction, evidence);
            if (subject == null && observed == null) return Result(KLEPTransferStatus.Unrecognized);
            var earlier = Related(sourceAction);
            List<MemoryEpisode> here;
            if (observed != null) here = new List<MemoryEpisode> { observed };
            else if (!earlier.TryGetValue(subject, out here)) return Result(KLEPTransferStatus.Missing);
            var remembered = here.Select(predictor).Distinct(StringComparer.Ordinal).ToArray();
            if (remembered.Any(string.IsNullOrWhiteSpace)) return Result(KLEPTransferStatus.Missing);
            if (remembered.Length != 1) return Result(KLEPTransferStatus.Conflict);
            signal = remembered[0];

            var labels = new Dictionary<string, string>(StringComparer.Ordinal);
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            var examples = new List<MemoryEpisode>();
            foreach (var record in Related(targetAction).OrderBy(g => g.Value[0].Tick))
            {
                if (record.Key == subject) continue;
                if (!earlier.TryGetValue(record.Key, out var before) || before.Count != 1 ||
                    record.Value.Count != 1 || before[0].ObservedAt >= record.Value[0].Tick)
                    return Result(KLEPTransferStatus.Unpaired);
                string feature = predictor(before[0]), result = outcome(record.Value[0]);
                if (string.IsNullOrWhiteSpace(feature) || string.IsNullOrWhiteSpace(result))
                    return Result(KLEPTransferStatus.Missing);
                if (labels.TryGetValue(feature, out var known) && result != known)
                    return Result(KLEPTransferStatus.Conflict);
                labels[feature] = result;
                counts[feature] = counts.TryGetValue(feature, out int n) ? n + 1 : 1;
                if (feature == signal) examples.Add(record.Value[0]);
                pairs++;
            }
            if (!labels.ContainsKey(signal) || counts.Values.Any(n => n < minimumPairs))
                return Result(KLEPTransferStatus.Insufficient);
            if (labels.Values.Distinct(StringComparer.Ordinal).Count() < 2)
                return Result(KLEPTransferStatus.NoContrast);
            return Result(KLEPTransferStatus.Supported, labels[signal], examples.ToArray());
        }

        /// <summary>Use in SetActionValuation. Fall back only when ordinary recall has no estimate.</summary>
        public KLEPActionValue Value(KLEPTransferForecast forecast, KLEPKeySnapshot keys, string candidateAction)
        {
            if (forecast == null || forecast.Owner != this || forecast.Sequence != Sequence ||
                forecast.Tick != person.Memory.Tick)
                throw new ArgumentException("Refresh this individual's forecast.", nameof(forecast));
            if (forecast.Status != KLEPTransferStatus.Supported || forecast.Candidate != candidateAction) return null;
            return person.TransferValue(keys, forecast);
        }
    }

    public sealed partial class KLEPCharacter
    {
        internal KLEPActionValue TransferValue(KLEPKeySnapshot keys, KLEPTransferForecast transfer)
        {
            if (!stepping || keys == null || keys.Tick != Desires.CurrentTick)
                throw new InvalidOperationException("Evaluate during this character's action valuation.");
            var ordinary = Forecasts.FirstOrDefault(f => f.Action == transfer.Candidate);
            if (ordinary == null || ordinary.Recall.Count != 0 || ordinary.Recall.Source == KLEPRecallSource.Ambiguous)
                return null;
            var recall = new KLEPRecall(transfer.Evidence);
            var positions = new KLEPEmotionVector[recall.Count];
            var neutral = ReplyTiming == null ? null : new KLEPEmotion(Axes, body.Position, body.Velocity, body.Tick);
            var path = neutral == null ? null : new List<KLEPEmotionSnapshot> { Advance(neutral, NeutralInfluence) };
            var horizons = neutral == null ? null : new KLEPForecastHorizon[recall.Count];
            for (int i = 0; i < recall.Count; ++i)
            {
                var impulse = Appraise(recall.Outcomes[i], keys.Tick, "transfer/" + i).Influence.Impulse;
                if (horizons == null) positions[i] = Forecast(impulse).Position;
                else horizons[i] = ProjectReply(recall.Outcomes[i], impulse, neutral, path, out positions[i]);
            }
            var total = ordinary.Benefits.Sum(b => new KLEPBenefit(b.Desire, preferences[b.Desire.DesireStableId],
                recall, ordinary.Baseline, positions, horizons).Contribution);
            return new KLEPActionValue(total * ordinary.ConfidenceWeight * ordinary.ScoreUnit,
                FormattableString.Invariant($"Personal transfer from {recall.Count} paired results"));
        }
    }
}
