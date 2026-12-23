using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Memory
{
    public enum KLEPContextWindow { All, ConsistentRecent }

    public enum KLEPContextStatus
    {
        Missing, InvalidEvidence, Capacity, Conflict, Thin, Disagreement, Supported
    }

    public sealed class KLEPContextFit
    {
        public IReadOnlyList<string> Fields { get; }
        public int Support { get; }
        public double? Prediction { get; }

        internal KLEPContextFit(string[] fields, int support, double? prediction)
        {
            Fields = Array.AsReadOnly(fields);
            Support = support;
            Prediction = prediction;
        }
    }

    /// <summary>Compare exact constant, single-field and two-field explanations of personal observations.
    /// Tied explanations must all have enough matching observations and give the same answer.</summary>
    public sealed class KLEPContextComparison
    {
        public const int MaxFields = 10;
        public const int MaxEpisodes = 2048;
        public KLEPContextStatus Status { get; }
        public int Observations { get; }
        public int Retained { get; }
        public long OldestRetainedTick { get; }
        public IReadOnlyList<KLEPContextFit> Fits { get; }
        public double? Estimate { get; }

        private KLEPContextComparison(KLEPContextStatus status, int observations = 0, int retained = 0,
            long oldestTick = 0, List<KLEPContextFit> fits = null)
        {
            Status = status;
            Observations = observations;
            Retained = retained;
            OldestRetainedTick = oldestTick;
            Fits = (fits ?? new List<KLEPContextFit>()).AsReadOnly();
            if (status == KLEPContextStatus.Supported) Estimate = Fits[0].Prediction;
        }

        /// <summary>Return null from observe to exclude unrelated work. Read only settled responses.
        /// Selected episodes must contain one local input occurrence of keyId.</summary>
        public static KLEPContextComparison Read(KLEPMemory memory, KLEPKeyId keyId, KLEPKeyPayload current,
            IEnumerable<string> candidateFields, Func<MemoryEpisode, double?> observe,
            int minimumSupport, KLEPContextWindow window) =>
            Compare(memory, keyId, current, candidateFields,
                observe ?? throw new ArgumentNullException(nameof(observe)), null, minimumSupport, window);

        /// <summary>Count the decisions in each completed run of an observed marker. The current
        /// input can close the last run, but never counts as a past observation.</summary>
        public static KLEPContextComparison Duration(KLEPMemory memory, KLEPKeyId keyId, KLEPKeyPayload current,
            IEnumerable<string> candidateFields, string boundaryField, int minimumSupport, KLEPContextWindow window) =>
            Compare(memory, keyId, current, candidateFields, null,
                boundaryField ?? throw new ArgumentNullException(nameof(boundaryField)), minimumSupport, window);

        private static bool Name(string field) => !string.IsNullOrWhiteSpace(field) && field.Length <= 256;

        private static bool Field(KLEPKeyPayload fields, string name, out KLEPKeyValue value) =>
            fields.TryGetValue(name, out value) && (!value.TryGetText(out string text) || text.Length <= 256);

        private static KLEPContextComparison Compare(KLEPMemory memory, KLEPKeyId keyId, KLEPKeyPayload current,
            IEnumerable<string> candidateFields, Func<MemoryEpisode, double?> observe, string boundary,
            int minimumSupport, KLEPContextWindow window)
        {
            if (memory == null) throw new ArgumentNullException(nameof(memory));
            if (current == null) throw new ArgumentNullException(nameof(current));
            if (candidateFields == null) throw new ArgumentNullException(nameof(candidateFields));
            if (minimumSupport < 1 || minimumSupport > MaxEpisodes)
                throw new ArgumentOutOfRangeException(nameof(minimumSupport));
            if (window != KLEPContextWindow.All && window != KLEPContextWindow.ConsistentRecent)
                throw new ArgumentOutOfRangeException(nameof(window));
            string[] names = candidateFields.Take(MaxFields + 1).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            if (!Name(keyId.Value) || names.Length == 0 || names.Length > MaxFields || names.Any(n => !Name(n)) ||
                names.Distinct(StringComparer.Ordinal).Count() != names.Length ||
                (boundary != null && (!Name(boundary) || names.Contains(boundary))))
                throw new ArgumentException("Use distinct bounded cues and a separate run marker.");
            if (memory.RecentCount > MaxEpisodes) return new KLEPContextComparison(KLEPContextStatus.Capacity);

            KLEPKeyValue[] Decode(KLEPKeyPayload fields)
            {
                var cues = new KLEPKeyValue[names.Length];
                for (int i = 0; i < names.Length; ++i)
                    if (!Field(fields, names[i], out cues[i])) return null;
                return cues;
            }
            KLEPContextComparison Invalid() => new KLEPContextComparison(KLEPContextStatus.InvalidEvidence);
            var query = Decode(current);
            if (query == null) return Invalid();
            var rows = new List<(long Tick, KLEPKeyValue[] Cues, double Result)>();
            int length = 0;
            long previousTick = 0;
            KLEPKeyValue marker = default;
            KLEPKeyValue[] previous = null;
            bool startKnown = false;
            for (int age = memory.RecentCount - 1; age >= 0; --age)
            {
                var episode = memory.Recent(age);
                if (episode.ObservedAt > memory.Tick || (episode.State != KLEPExecutableState.Succeeded &&
                    episode.State != KLEPExecutableState.Failed))
                {
                    if (boundary != null) return Invalid();
                    continue;
                }
                double? result = observe?.Invoke(episode);
                if (boundary == null && !result.HasValue) continue;
                KLEPKeyPayload payload = null;
                foreach (var fact in episode.Inputs.Facts)
                {
                    if (fact.Scope != KLEPKeyScope.Local || fact.KeyId != keyId) continue;
                    if (payload != null) return Invalid();
                    payload = fact.Payload;
                }
                if (payload == null) return Invalid();
                var cues = Decode(payload);
                if (cues == null) return Invalid();
                if (boundary == null)
                {
                    if (double.IsInfinity(result.Value) || double.IsNaN(result.Value)) return Invalid();
                    rows.Add((episode.Tick, cues, result.Value));
                    continue;
                }

                // Durations need a continuous view. Never turn a partial oldest run
                // into a short completed one when the ring has wrapped.
                if (episode.ObservedAt != episode.Tick || (length > 0 && episode.Tick != previousTick + 1) ||
                    !Field(payload, boundary, out var next)) return Invalid();
                if (length == 0) startKnown = episode.Tick == 1;
                else if (!marker.Equals(next))
                {
                    if (startKnown) rows.Add((previousTick, previous, length));
                    startKnown = true;
                    length = 0;
                }
                else if (!previous.SequenceEqual(cues)) return Invalid();
                ++length;
                marker = next;
                previous = cues;
                previousTick = episode.Tick;
            }
            if (boundary != null)
            {
                if (!Field(current, boundary, out var next) || previousTick != memory.Tick) return Invalid();
                if (length > 0 && !marker.Equals(next))
                {
                    if (startKnown) rows.Add((previousTick, previous, length));
                }
                else if (length > 0 && !previous.SequenceEqual(query)) return Invalid();
            }
            if (rows.Count == 0) return new KLEPContextComparison(KLEPContextStatus.Missing);

            int best = 0;
            var fits = new List<KLEPContextFit>();
            var answers = new Dictionary<(KLEPKeyValue, KLEPKeyValue), double>();
            void Fit(int a, int b)
            {
                (KLEPKeyValue, KLEPKeyValue) Cell(KLEPKeyValue[] cues) =>
                    (a < 0 ? default : cues[a], b < 0 ? default : cues[b]);
                answers.Clear();
                var target = Cell(query);
                int count = 0, matches = 0;
                for (int i = rows.Count - 1; i >= 0; --i)
                {
                    var cell = Cell(rows[i].Cues);
                    if (answers.TryGetValue(cell, out double prior) && prior != rows[i].Result) break;
                    answers[cell] = rows[i].Result;
                    if (cell.Equals(target)) ++matches;
                    ++count;
                }
                if (count < best || (window == KLEPContextWindow.All && count != rows.Count)) return;
                if (count > best) { best = count; fits.Clear(); }
                string[] fields = a < 0 ? Array.Empty<string>() :
                    b < 0 ? new[] { names[a] } : new[] { names[a], names[b] };
                fits.Add(new KLEPContextFit(fields, matches, matches == 0 ? (double?)null : answers[target]));
            }
            Fit(-1, -1);
            for (int a = 0; a < names.Length; ++a)
            {
                Fit(a, -1);
                for (int b = a + 1; b < names.Length; ++b) Fit(a, b);
            }
            var status = fits.Count == 0 ? KLEPContextStatus.Conflict :
                fits.Any(f => f.Support < minimumSupport) ? KLEPContextStatus.Thin :
                fits.Any(f => f.Prediction != fits[0].Prediction) ? KLEPContextStatus.Disagreement :
                KLEPContextStatus.Supported;
            return new KLEPContextComparison(status, rows.Count, best,
                best == 0 ? 0 : rows[rows.Count - best].Tick, fits);
        }
    }
}
