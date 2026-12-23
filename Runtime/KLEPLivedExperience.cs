using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep
{
    /// <summary>A read-only projection from selected personal, completed episodes.</summary>
    public sealed class KLEPExperienceForecast
    {
        internal KLEPExperienceForecast(KLEPBenefit benefit, KLEPEmotionVector baseline,
            KLEPEmotionVector[] impulses, KLEPEmotionVector[] positions, float heat)
        {
            Benefit = benefit;
            Baseline = baseline;
            Impulses = Array.AsReadOnly(impulses);
            Positions = Array.AsReadOnly(positions);
            Heat = heat;
        }
        public KLEPBenefit Benefit { get; }
        public KLEPEmotionVector Baseline { get; }
        public IReadOnlyList<KLEPEmotionVector> Impulses { get; }
        public IReadOnlyList<KLEPEmotionVector> Positions { get; }
        public float Heat { get; }
        /// <summary>Only positive expected enjoyment diminishes. An adverse forecast retains its meaning.</summary>
        public float Satiation => -Math.Max(0, Benefit.Contribution) * Heat / 10;
        public float Total => Benefit.Contribution + Satiation;
    }

    /// <summary>Opt-in queries for experiential benefit and heat. The host selects what is an experience.</summary>
    public static class KLEPLivedExperience
    {
        /// <summary>Read the individual's retained, completed episodes, without counting pending consequences or refreshing recall.</summary>
        public static IReadOnlyList<MemoryEpisode> Completed(KLEPMemory memory, string action)
        {
            if (memory == null) throw new ArgumentNullException(nameof(memory));
            if (string.IsNullOrWhiteSpace(action)) throw new ArgumentException("Specify an action.", nameof(action));
            return Array.AsReadOnly(memory.CompletedEpisodes(action).ToArray());
        }

        private static MemoryEpisode[] Personal(KLEPMemory memory, IEnumerable<MemoryEpisode> episodes)
        {
            if (memory == null) throw new ArgumentNullException(nameof(memory));
            if (episodes == null) throw new ArgumentNullException(nameof(episodes));
            var selected = episodes.ToArray();
            if (selected.Any(e => e == null || string.IsNullOrWhiteSpace(e.Action)) || selected.Select(e => e.Tick).Distinct().Count() != selected.Length)
                throw new ArgumentException("Supply distinct completed episodes.", nameof(episodes));
            foreach (var group in selected.GroupBy(e => e.Action, StringComparer.Ordinal))
            {
                var retained = new HashSet<MemoryEpisode>(memory.CompletedEpisodes(group.Key));
                if (group.Any(e => !retained.Contains(e)))
                    throw new ArgumentException("Every selected episode must be retained by this individual.", nameof(episodes));
            }
            return selected;
        }

        /// <summary>Replay a chosen lived clock in observation order. A null group cools without warming.</summary>
        public static IReadOnlyDictionary<string, float> Heat(KLEPMemory memory, IEnumerable<MemoryEpisode> clock,
            Func<MemoryEpisode, string> group)
        {
            if (group == null) throw new ArgumentNullException(nameof(group));
            var result = new Dictionary<string, float>(StringComparer.Ordinal);
            foreach (var episode in Personal(memory, clock).OrderBy(e => e.ObservedAt).ThenBy(e => e.Tick))
            {
                foreach (var key in result.Keys.ToArray()) result[key] = memory.Cool(result[key], 1);
                string id = group(episode);
                if (id == null) continue;
                if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Specify a nonempty experience group.", nameof(group));
                result.TryGetValue(id, out float prior);
                result[id] = MemoryCluster.Warm(prior, episode);
            }
            return new ReadOnlyDictionary<string, float>(result);
        }

        /// <summary>Retrieve the recorded outcome appraisal, including a neutral settlement.</summary>
        public static KLEPEmotionVector OutcomeImpulse(MemoryEpisode episode)
        {
            if (episode == null) throw new ArgumentNullException(nameof(episode));
            return episode.Emotion.Influences.Single(i => i.SourceId.StartsWith("outcome/", StringComparison.Ordinal)).Impulse;
        }

        /// <summary>Use ordinary native benefit math with a host-chosen emotional preference and personal recall grouping.</summary>
        public static KLEPExperienceForecast Enjoyment(KLEPCharacter person, KLEPPreference preference,
            KLEPDesireAssessment assessment, IEnumerable<MemoryEpisode> episodes, float heat)
        {
            if (person == null) throw new ArgumentNullException(nameof(person));
            if (preference == null || !preference.PreferredEmotion.HasValue || preference.SatisfactionAfter != null)
                throw new ArgumentException("Supply an emotional-only preference.", nameof(preference));
            if (assessment == null) throw new ArgumentNullException(nameof(assessment));
            if (!(heat >= 0 && heat <= 10)) throw new ArgumentOutOfRangeException(nameof(heat));
            var selected = Personal(person.Memory, episodes);
            var def = preference.Definition;
            var desire = new KLEPDesireStateSnapshot(def.StableId, def.Version, def.EvaluatorId, def.EvaluatorVersion, def.Weight, assessment);
            var baseline = person.Forecast(KLEPEmotionVector.Zero).Position;
            var impulses = selected.Select(OutcomeImpulse).ToArray();
            var projected = new Dictionary<KLEPEmotionVector, KLEPEmotionVector>();
            var positions = impulses.Select(impulse =>
            {
                if (!projected.TryGetValue(impulse, out var position))
                    projected.Add(impulse, position = person.Forecast(impulse).Position);
                return position;
            }).ToArray();
            var benefit = new KLEPBenefit(desire, preference, new KLEPRecall(selected), baseline, positions, null);
            return new KLEPExperienceForecast(benefit, baseline, impulses, positions, heat);
        }
    }
}


