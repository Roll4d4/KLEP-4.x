using System;
using System.Collections.Generic;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep
{
    /// <summary>
    /// Snapshot of one individual's recent receipts, newest settlement first.
    /// The host interprets results and identifies any practice the individual saw.
    /// Reading refreshes no memory and grants no access to the observed practice.
    /// </summary>
    public sealed class KLEPPracticeEvidence
    {
        private readonly Dictionary<string, (int Count, double Sum)> own = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> seen = new(StringComparer.Ordinal);
        private readonly List<(int Rank, string Action, float Value)> recent = new();

        private KLEPPracticeEvidence() { }

        /// <summary>
        /// Reserve the scoped Key exclusively for delayed receipts. Use pure decoders.
        /// A null result skips this outcome. Zero counts. A null observation skips
        /// the independent witness stream. Both streams are bounded by the recent ring.
        /// </summary>
        public static KLEPPracticeEvidence Read(KLEPMemory memory, KLEPKeyId receipt,
            Func<KLEPKeyPayload, float?> result, Func<KLEPKeyPayload, string> observed = null,
            int recentLimit = int.MaxValue, int perActionLimit = int.MaxValue,
            int observedLimit = int.MaxValue, KLEPKeyScope scope = KLEPKeyScope.Local)
        {
            if (memory == null) throw new ArgumentNullException(nameof(memory));
            if (string.IsNullOrWhiteSpace(receipt.Value)) throw new ArgumentException("Specify a receipt Key.", nameof(receipt));
            if (result == null) throw new ArgumentNullException(nameof(result));
            if (recentLimit < 0) throw new ArgumentOutOfRangeException(nameof(recentLimit));
            if (perActionLimit < 0) throw new ArgumentOutOfRangeException(nameof(perActionLimit));
            if (observedLimit < 0) throw new ArgumentOutOfRangeException(nameof(observedLimit));
            if (scope != KLEPKeyScope.Local && scope != KLEPKeyScope.Global)
                throw new ArgumentOutOfRangeException(nameof(scope));

            var evidence = new KLEPPracticeEvidence();
            int rank = 0;
            for (int age = 0; age < memory.RecentCount; ++age)
            {
                bool takeOwn = rank < recentLimit && perActionLimit > 0;
                bool takeSeen = observed != null && evidence.ObservedCount < observedLimit;
                if (!takeOwn && !takeSeen) break;
                var episode = memory.Recent(age);
                if (episode.State != KLEPExecutableState.Succeeded || episode.ObservedAt > memory.Tick ||
                    string.IsNullOrWhiteSpace(episode.Action) || episode.Outputs.Count == 0) continue;

                // TryResolveConsequence appends exactly one observation to the original outputs.
                int last = episode.Outputs.Count - 1;
                var output = episode.Outputs[last];
                if (output.KeyId != receipt || output.Scope != scope || output.Kind != KLEPExecutableOutputKind.Add ||
                    output.SourceExecutableId != episode.Action || output.Payload == null || output.Payload.Fields.Count == 0)
                    continue;
                for (int i = 0; i < last; ++i)
                    if (episode.Outputs[i].KeyId == receipt && episode.Outputs[i].Scope == scope)
                        throw new InvalidOperationException("The receipt Key must be unique within an episode.");

                if (takeOwn && result(output.Payload) is float value)
                {
                    RequireFinite(value, nameof(result));
                    string action = episode.Action;
                    evidence.own.TryGetValue(action, out var tally);
                    if (tally.Count < perActionLimit)
                    {
                        evidence.own[action] = (tally.Count + 1, tally.Sum + value);
                        evidence.recent.Add((rank, action, value));
                    }
                    ++rank; // A per-action cap cannot make an older result more recent.
                }
                if (takeSeen && observed(output.Payload) is string practice)
                {
                    if (string.IsNullOrWhiteSpace(practice))
                        throw new ArgumentException("Return a practice ID or null.", nameof(observed));
                    evidence.seen[practice] = evidence.Observed(practice) + 1;
                    ++evidence.ObservedCount;
                }
            }
            return evidence;
        }

        public int ObservedCount { get; private set; }
        public int Observed(string practice) => seen.TryGetValue(practice, out int count) ? count : 0;
        public int Count(string action) => own.TryGetValue(action, out var tally) ? tally.Count : 0;
        public double Total(string action) => own.TryGetValue(action, out var tally) ? tally.Sum : 0;

        /// <summary>Smoothed mean, with the same explicit host prior available for any action including silence.</summary>
        public float Estimate(string action, float priorValue, float priorWeight)
        {
            RequireFinite(priorValue, nameof(priorValue));
            RequireFinite(priorWeight, nameof(priorWeight));
            if (priorWeight <= 0) throw new ArgumentOutOfRangeException(nameof(priorWeight));
            own.TryGetValue(action, out var tally);
            return (float)((tally.Sum + (double)priorValue * priorWeight) / (tally.Count + (double)priorWeight));
        }

        /// <summary>
        /// Weight by position among all decoded personal results before the per-action cap.
        /// A different action occupies its own position. Older positions have weight zero.
        /// </summary>
        public float WeightedTotal(string action, params float[] weights)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (weights == null) throw new ArgumentNullException(nameof(weights));
            foreach (float weight in weights) RequireFinite(weight, nameof(weights));
            double sum = 0;
            foreach (var row in recent)
            {
                if (row.Rank >= weights.Length) break;
                if (row.Action == action) sum += (double)row.Value * weights[row.Rank];
            }
            if (sum < -float.MaxValue || sum > float.MaxValue)
                throw new OverflowException("Practice value exceeds the score range.");
            return (float)sum;
        }

        private static void RequireFinite(float value, string parameter)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new ArgumentOutOfRangeException(parameter);
        }
    }
}
