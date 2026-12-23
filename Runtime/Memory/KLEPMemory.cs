using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Emotion;

namespace Roll4d4.Klep.Memory
{
    public sealed class MemoryEpisode
    {
        internal MemoryEpisode(KLEPAgentTickTrace trace, KLEPExecutableStepTrace solo,
            KLEPEmotionSnapshot emotion, bool intense, KLEPOutcome completed)
        {
            Tick = trace.Decision.CycleIndex;
            ObservedAt = Tick;
            Action = solo?.ExecutableStableId;
            State = solo?.State;
            Inputs = completed?.Inputs ?? trace.Decision.KeySnapshot;
            Environment = Inputs == trace.Decision.KeySnapshot ? trace.Environment :
                KLEPKeyEnvironmentSignature.FromSnapshot(Inputs);
            Evidence = Inputs == trace.Decision.KeySnapshot ? trace.EvidenceFingerprint :
                KLEPGuidanceEvidenceFingerprint.FromSnapshot(Inputs);
            Outputs = completed?.Outputs ?? solo?.Outputs ?? Array.Empty<KLEPExecutableOutput>();
            Emotion = emotion;
            Intense = intense;
        }

        internal MemoryEpisode(long tick, long observedAt, string action, KLEPExecutableState? state,
            KLEPKeySnapshot inputs, IReadOnlyList<KLEPExecutableOutput> outputs,
            KLEPEmotionSnapshot emotion, bool intense)
        {
            Tick = tick;
            ObservedAt = observedAt;
            Action = action;
            State = state;
            Inputs = inputs;
            Environment = KLEPKeyEnvironmentSignature.FromSnapshot(inputs);
            Evidence = KLEPGuidanceEvidenceFingerprint.FromSnapshot(inputs);
            Outputs = outputs;
            Emotion = emotion;
            Intense = intense;
        }

        public long Tick { get; }
        // A delayed result can reach memory after a newer action.
        public long ObservedAt { get; }
        public string Action { get; }
        public KLEPExecutableState? State { get; }
        public KLEPKeyEnvironmentSignature Environment { get; }
        public KLEPGuidanceEvidenceFingerprint Evidence { get; }
        public KLEPKeySnapshot Inputs { get; }
        public IReadOnlyList<KLEPExecutableOutput> Outputs { get; }
        public KLEPEmotionSnapshot Emotion { get; }
        public bool Intense { get; }
        public float Swing => Emotion.PositionBefore.DistanceTo(Emotion.Position);

        internal bool Matches(MemoryEpisode other) =>
            Action == other.Action && Environment.Equals(other.Environment);
    }

    public sealed partial class MemoryCluster
    {
        // Keep complete joint outcomes for reappraisal, with bounded detail.
        // Lifetime counts above this window remain useful as descriptive history.
        private readonly Queue<MemoryEpisode> samples = new Queue<MemoryEpisode>();
        internal IEnumerable<MemoryEpisode> Samples => samples;
        // Each episode contributes at most one hit per property, regardless
        // of how many occurrences of that Key were present in the snapshot.
        private readonly Dictionary<(bool output, KLEPKeyScope scope, KLEPKeyId key, string field), long>
            hits = new Dictionary<(bool, KLEPKeyScope, KLEPKeyId, string), long>();

        internal MemoryCluster(long created) { Created = created; }
        public long Created { get; }
        public MemoryEpisode Latest { get; private set; }
        public MemoryEpisode Strongest { get; private set; }
        public long Count { get; private set; }
        public float Heat { get; internal set; }

        internal static float Warm(float heat, MemoryEpisode episode) => Warm(heat,episode.Intense);
        internal static float Warm(float heat, bool intense) =>
            Math.Min(10f, heat + (intense ? 5f : 1f));

        public long PropertyHits(bool output, KLEPKeyScope scope, KLEPKeyId key, string field) =>
            hits.TryGetValue((output, scope, key, field), out long count) ? count : 0;

        internal void Reinforce(MemoryEpisode episode, bool retainDistinctInputs)
        {
            if (samples.Count == 32)
            {
                if (retainDistinctInputs) MakeRoom(episode);
                else samples.Dequeue();
            }
            samples.Enqueue(episode);
            Latest = episode;
            if (Strongest == null || episode.Swing > Strongest.Swing) Strongest = episode;
            Count++;
            Heat = Warm(Heat, episode);
            var cells = new HashSet<(bool, KLEPKeyScope, KLEPKeyId, string)>();
            foreach (var fact in episode.Inputs.Facts)
                foreach (var field in fact.Payload.Fields)
                    cells.Add((false, fact.Scope, fact.KeyId, field.Name));
            foreach (var emitted in episode.Outputs)
            {
                if (emitted.Kind == KLEPExecutableOutputKind.Remove) continue;
                var payload = (emitted.Target?.Payload ?? emitted.Definition.DefaultPayload)
                    .Merge(emitted.Payload);
                foreach (var field in payload.Fields)
                    cells.Add((true, emitted.Scope, emitted.KeyId, field.Name));
            }
            foreach (var cell in cells)
                hits[cell] = hits.TryGetValue(cell, out long n) ? n + 1 : 1;
        }

        // Prefer the oldest observation with newer evidence for the same inputs.
        // If every input is distinct, fall back to the usual oldest-first rule.
        private void MakeRoom(MemoryEpisode incoming)
        {
            var seen = new HashSet<KLEPGuidanceEvidenceFingerprint> { incoming.Evidence };
            var ordered = samples.ToArray();
            int victim = 0;
            for (int i = ordered.Length - 1; i >= 0; i--)
                if (!seen.Add(ordered[i].Evidence)) victim = i;
            samples.Clear();
            for (int i = 0; i < ordered.Length; i++)
                if (i != victim) samples.Enqueue(ordered[i]);
        }
    }

    /// <summary>
    /// Fixed episode ring and a soft long-term target. Cooling is measured in
    /// decisions. A long-running action does not earn repetition every frame.
    /// </summary>
    public sealed partial class KLEPMemory
    {
        private readonly MemoryEpisode[] ring;
        private readonly List<MemoryCluster> archive = new List<MemoryCluster>();
        private readonly int repetitions, freshTicks;
        private readonly float swingThreshold, cooling;
        private int cursor, target;
        private bool attached;

        internal void Attach()
        {
            if (attached) throw new InvalidOperationException("Memory already belongs to a character.");
            attached = true;
        }

        public KLEPMemory(int ringSize = 16, int target = 30, int repetitions = 3,
            int freshTicks = 3, float swingThreshold = .22f, float cooling = .25f)
        {
            if (ringSize < 1) throw new ArgumentOutOfRangeException(nameof(ringSize));
            if (repetitions < 1 || repetitions > ringSize) throw new ArgumentOutOfRangeException(nameof(repetitions));
            if (freshTicks < 1) throw new ArgumentOutOfRangeException(nameof(freshTicks));
            if (!(swingThreshold > 0f && swingThreshold <= .3f)) throw new ArgumentOutOfRangeException(nameof(swingThreshold));
            if (!(cooling > 0 && cooling <= 10)) throw new ArgumentOutOfRangeException(nameof(cooling));
            Target = target;
            this.repetitions = repetitions;
            this.freshTicks = freshTicks;
            this.swingThreshold = swingThreshold;
            this.cooling = cooling;
            ring = new MemoryEpisode[ringSize];
            Archive = archive.AsReadOnly();
        }

        public int Target
        {
            get => target;
            set => target = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }
        public int RecentCount { get; private set; }
        public int Capacity => ring.Length;
        public ReadOnlyCollection<MemoryCluster> Archive { get; }
        public long Tick { get; private set; }
        public int EvictedThisTick { get; private set; }
        public MemoryCluster LastEvicted { get; private set; }
        public MemoryEpisode Recent(int age)
        {
            if (age < 0 || age >= RecentCount) throw new ArgumentOutOfRangeException(nameof(age));
            return ring[(cursor + ring.Length - age - 1) % ring.Length];
        }

        // Opt in per character. The exact fingerprint remains authoritative
        // for guidance, confidence and any context we have encountered before.
        public bool PartialRecallEnabled { get; set; }
        // Only consulted by partial recall after single inputs fail.
        public bool QuestionSynthesisEnabled { get; set; } = true;

        /// <summary>
        /// Optional host policy for the 32 detailed samples in each long-term
        /// cluster. Reapply in the character factory when restoring learning.
        /// The archive size, heat and short-term ring are unchanged.
        /// </summary>
        public bool RetainDistinctInputs { get; set; }

        /// <summary>
        /// Optional last resort when partial recall abstains. Compare the current
        /// inputs with a past context, without seeing the action or its outcome.
        /// Return a similarity in [0,1], with zero for incomparable contexts.
        /// This host policy must be pure and supplied again by the load factory.
        /// </summary>
        public Func<KLEPKeySnapshot, KLEPKeySnapshot, float> FallbackSimilarity { get; set; }

        public KLEPRecall Recall(string action, KLEPKeySnapshot inputs)
        {
            if (string.IsNullOrWhiteSpace(action)) throw new ArgumentException(nameof(action));
            return Recall(action, inputs, KLEPGuidanceEvidenceFingerprint.FromSnapshot(inputs));
        }

        internal KLEPRecall Recall(string action, KLEPKeySnapshot inputs, KLEPGuidanceEvidenceFingerprint evidence)
        {
            var exact = CompletedEpisodes(action, evidence);
            if (!PartialRecallEnabled || exact.Any()) return new KLEPRecall(exact);
            var history = CompletedEpisodes(action).ToArray();
            var partial = KLEPPartialRecall.Select(history, inputs, QuestionSynthesisEnabled);
            var compare = FallbackSimilarity;
            if (partial.Count != 0 || compare == null) return partial;

            // Keep ties together. Never pick a favorable outcome among equally
            // similar memories. Discount the resulting forecast by similarity.
            var nearest = new List<MemoryEpisode>();
            float best = 0;
            foreach (var episode in history)
            {
                float similarity = compare(inputs, episode.Inputs);
                if (!(similarity >= 0 && similarity <= 1))
                    throw new InvalidOperationException("Memory similarity must be in [0,1].");
                if (similarity <= 0 || similarity < best) continue;
                if (similarity > best) nearest.Clear();
                nearest.Add(episode);
                best = similarity;
            }
            return nearest.Count == 0 ? partial :
                new KLEPRecall(nearest, KLEPRecallSource.Provisional, best);
        }

        // Familiarity follows the Executable across contexts. Deduplicate
        // overlaps between stores before building any forecast.
        internal IEnumerable<MemoryEpisode> CompletedEpisodes(string action,
            KLEPGuidanceEvidenceFingerprint evidence = null)
        {
            var episodes = new SortedDictionary<long, MemoryEpisode>();
            void Include(MemoryEpisode e)
            {
                if (e.Action == action && (evidence == null || e.Evidence.Equals(evidence)) &&
                    (e.State == KLEPExecutableState.Succeeded || e.State == KLEPExecutableState.Failed))
                    episodes[e.Tick] = e;
            }
            for (int i = 0; i < RecentCount; i++) Include(Recent(i));
            foreach (var c in archive)
                if (c.Latest.Action == action)
                    foreach (var sample in c.Samples) Include(sample);
            return episodes.Values;
        }
        public bool Fresh(MemoryCluster cluster) => Tick - cluster.Latest.ObservedAt < freshTicks;
        public bool Hot(MemoryCluster cluster) => cluster.Heat >= 4f;

        internal float Cool(float heat, long elapsed) => Math.Max(0f, heat - elapsed * cooling);

        /// <summary>
        /// Replay heat for each observed value of an input field. The archive
        /// groups by Key environment, so a cluster may span multiple subjects.
        /// Use only retained episodes and warm each value once per completion.
        /// By default cool on every decision. An optional set of clock actions
        /// counts only retained completions of those actions as elapsed time.
        /// This query never reinforces a memory or changes eviction priority.
        /// </summary>
        public IReadOnlyDictionary<KLEPKeyValue, float> PropertyHeat(string action, KLEPKeyId key, string field,
            IEnumerable<string> clockActions = null)
        {
            if (string.IsNullOrWhiteSpace(action)) throw new ArgumentException("Missing action.", nameof(action));
            if (string.IsNullOrWhiteSpace(field)) throw new ArgumentException("Missing property.", nameof(field));
            var clock = clockActions?.Distinct(StringComparer.Ordinal).ToArray();
            if (clock != null && !clock.Contains(action))
                throw new ArgumentException("The encounter clock must include the measured action.", nameof(clockActions));
            var events = clock == null ? CompletedEpisodes(action) : clock.SelectMany(id => CompletedEpisodes(id));
            var levels = new Dictionary<KLEPKeyValue, (float heat, long observed)>();
            var seen = new HashSet<KLEPKeyValue>();
            long now = 0;
            foreach (var episode in events.OrderBy(e => e.ObservedAt).ThenBy(e => e.Tick))
            {
                now = clock == null ? episode.ObservedAt : now + 1;
                if (episode.Action != action) continue;
                seen.Clear();
                foreach (var fact in episode.Inputs.Facts)
                {
                    if (fact.KeyId != key || !fact.Payload.TryGetValue(field, out var value) || !seen.Add(value)) continue;
                    levels.TryGetValue(value, out var prior);
                    float remaining = Cool(prior.heat, now - prior.observed);
                    levels[value] = (MemoryCluster.Warm(remaining, episode), now);
                }
            }
            long end = clock == null ? Tick : now;
            return levels.ToDictionary(p => p.Key, p => Cool(p.Value.heat, end - p.Value.observed));
        }

        // The root can publish declared outputs while Running. Keep the
        // original inputs and those emissions together until that run ends.
        private KLEPKeySnapshot runStart;
        private string runningId;
        private long runIndex;
        private readonly List<KLEPExecutableOutput> runningOutputs = new List<KLEPExecutableOutput>();

        internal KLEPOutcome CompleteRun(KLEPDecisionTrace decision)
        {
            var solo = decision.Executions.FirstOrDefault(s => s.Kind == KLEPExecutableStepKind.Solo);
            if (solo == null || solo.ExecutableStableId != runningId || solo.Result.RunIndex != runIndex ||
                decision.Executions.Any(s => s.Kind == KLEPExecutableStepKind.Cancellation &&
                    s.ExecutableStableId == runningId))
            {
                runningOutputs.Clear();
                runStart = null;
            }
            if (solo == null) return null;
            if (solo.State == KLEPExecutableState.Running)
            {
                runStart ??= decision.KeySnapshot;
                runningId = solo.ExecutableStableId;
                runIndex = solo.Result.RunIndex;
                // Bound intermediate detail even for an indefinitely running Solo.
                foreach (var output in solo.Outputs)
                {
                    if (runningOutputs.Count == 64) runningOutputs.RemoveAt(0);
                    runningOutputs.Add(output);
                }
                return null;
            }
            if (solo.State != KLEPExecutableState.Succeeded && solo.State != KLEPExecutableState.Failed)
                return null;
            var completed = new KLEPOutcome(solo.ExecutableStableId, solo.State,
                runStart ?? decision.KeySnapshot, runningOutputs.Count == 0 ? solo.Outputs :
                Array.AsReadOnly(runningOutputs.Concat(solo.Outputs).ToArray()));
            runStart = null;
            runningOutputs.Clear();
            return completed;
        }

        internal void Observe(KLEPAgentTickTrace trace, KLEPEmotionSnapshot emotion, KLEPOutcome completed)
        {
            long now = trace.Decision.CycleIndex;
            if (now <= Tick) throw new InvalidOperationException("Memory requires its own character clock.");
            foreach (var cluster in archive)
                cluster.Heat = Cool(cluster.Heat, now - Tick);
            Tick = now;
            ExpireConsequences();
            var solo = trace.Decision.Executions.FirstOrDefault(s => s.Kind == KLEPExecutableStepKind.Solo);
            bool intense = emotion.PositionBefore.DistanceTo(emotion.Position) >= swingThreshold;
            if (intense || solo?.State == KLEPExecutableState.Succeeded ||
                solo?.State == KLEPExecutableState.Failed)
            {
                var episode = new MemoryEpisode(trace, solo, emotion, intense, completed);
                if (!Defer(episode)) Record(episode);
            }
            Prune();
        }

        private void Record(MemoryEpisode episode)
        {
            ring[cursor] = episode;
            cursor = (cursor + 1) % ring.Length;
            RecentCount = Math.Min(RecentCount + 1, ring.Length);
            var cluster = archive.Find(c => c.Latest.Matches(episode));
            if (cluster != null)
            {
                cluster.Reinforce(episode, RetainDistinctInputs);
                return;
            }

            int matches = 0;
            for (int i = 0; i < RecentCount; i++)
                if (episode.Matches(Recent(i))) matches++;
            if (!episode.Intense && matches < repetitions) return;
            cluster = new MemoryCluster(Tick);
            for (int i = RecentCount - 1; i >= 0; i--)
                if (episode.Matches(Recent(i))) cluster.Reinforce(Recent(i), RetainDistinctInputs);
            archive.Add(cluster);
        }

        private void Prune()
        {
            LastEvicted = null;
            EvictedThisTick = 0;
            while (archive.Count > Target)
            {
                MemoryCluster victim = null;
                foreach (var c in archive)
                {
                    if (Fresh(c) || Hot(c)) continue;
                    if (victim == null || c.Heat < victim.Heat ||
                        (c.Heat == victim.Heat && c.Latest.ObservedAt < victim.Latest.ObservedAt))
                        victim = c;
                }
                if (victim == null) break;
                archive.Remove(victim);
                LastEvicted = victim;
                EvictedThisTick++;
            }
        }
    }
}
