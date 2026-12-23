using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Memory
{
    public enum KLEPTransparencyStatus
    {
        Supported, InsufficientEvidence, NoConsistentRule, Uncovered, Disagreement, FieldLimit
    }

    /// <summary>One minimal explanation. Support contains the original action ticks.</summary>
    public sealed class KLEPTransparencyRule
    {
        public IReadOnlyList<(KLEPKeyScope Scope, KLEPKeyId Key, string Field)> Inputs { get; }
        public bool CopiesValue { get; }
        public KLEPKeyValue Value { get; }
        public IReadOnlyList<long> Support { get; }

        internal KLEPTransparencyRule((KLEPKeyScope, KLEPKeyId, string)[] inputs,
            bool copy, KLEPKeyValue value, long[] support)
        {
            Inputs = Array.AsReadOnly(inputs);
            CopiesValue = copy;
            Value = value;
            Support = Array.AsReadOnly(support);
        }
    }

    /// <summary>A forecast of one observed consequence. Unknown is never a negative observation.</summary>
    public sealed class KLEPTransparencyPrediction
    {
        public KLEPTransparencyStatus Status { get; }
        public bool Known => Status == KLEPTransparencyStatus.Supported;
        public KLEPKeyValue Value { get; }
        public int Observations { get; }
        public IReadOnlyList<KLEPTransparencyRule> Rules { get; }

        internal KLEPTransparencyPrediction(KLEPTransparencyStatus status, int observations,
            List<KLEPTransparencyRule> rules)
        {
            Status = status;
            Observations = observations;
            Rules = rules.AsReadOnly();
            Value = Known ? rules[0].Value : default;
        }
    }

    public sealed partial class KLEPMemory
    {
        /// <summary>
        /// Read a bounded view over this individual's settled experiences of one action.
        /// Later arrivals count by observation time. Reading never heats or edits the archive.
        /// Rebuild the view for a new choice or after a receipt arrives.
        /// </summary>
        public KLEPTransparencyView Transparencies(string action, KLEPKeySnapshot current,
            int historyLimit = 64)
        {
            if (string.IsNullOrWhiteSpace(action)) throw new ArgumentException("Missing action.", nameof(action));
            if (current == null) throw new ArgumentNullException(nameof(current));
            if (historyLimit < 2 || historyLimit > KLEPTransparencyView.MaxHistory)
                throw new ArgumentOutOfRangeException(nameof(historyLimit));
            var episodes = CompletedEpisodes(action).OrderByDescending(e => e.ObservedAt)
                .ThenByDescending(e => e.Tick).Take(historyLimit).Reverse().ToArray();
            return new KLEPTransparencyView(episodes, current);
        }
    }

    /// <summary>
    /// Each query fits a separate explanation over the same observations. No learned
    /// value is emitted as a real Key or receipt. The host chooses what to value.
    /// </summary>
    public sealed class KLEPTransparencyView
    {
        public const int MaxHistory = 256;
        public const int MaxFields = 32;
        public IReadOnlyList<MemoryEpisode> Episodes { get; }
        private readonly Row[] inputs;
        private readonly Row current;

        private sealed class Row : Dictionary<(KLEPKeyScope Scope, KLEPKeyId Key, string Field), KLEPKeyValue>
        {
            internal Row(KLEPKeySnapshot snapshot, KLEPKeyId? witnessContext)
            {
                foreach (var fact in snapshot.Facts)
                {
                    if (witnessContext.HasValue && (fact.Scope != KLEPKeyScope.Local ||
                        fact.KeyId != witnessContext.Value)) continue;
                    foreach (var field in fact.Payload.Fields)
                    {
                        if (witnessContext.HasValue && KLEPWitnessLearning.IsIdentity(field.Name)) continue;
                        var key = (fact.Scope, fact.KeyId, field.Name);
                        // Two inconsistent occurrences cannot supply a unique measurement.
                        this[key] = TryGetValue(key, out var old) && !old.Equals(field.Value)
                            ? default : field.Value;
                    }
                }
            }

            internal KLEPKeyValue Read((KLEPKeyScope, KLEPKeyId, string) key) =>
                TryGetValue(key, out var value) ? value : default;
        }

        internal KLEPTransparencyView(MemoryEpisode[] episodes, KLEPKeySnapshot prompt,
            KLEPKeyId? witnessContext = null)
        {
            Episodes = Array.AsReadOnly(episodes);
            inputs = episodes.Select(e => new Row(e.Inputs, witnessContext)).ToArray();
            current = new Row(prompt, witnessContext);
        }

        /// <summary>Forecast execution status, which is separate from receipt contents.</summary>
        public KLEPTransparencyPrediction PredictExecution() =>
            Fit(Episodes.Select(e => KLEPKeyValue.FromBoolean(e.State == KLEPExecutableState.Succeeded)).ToArray());

        /// <summary>Forecast a typed field conditional on it being observed. Missing data stays unknown.</summary>
        public KLEPTransparencyPrediction PredictField(KLEPKeyId key, string field,
            KLEPKeyScope scope = KLEPKeyScope.Local)
        {
            if (string.IsNullOrWhiteSpace(key.Value)) throw new ArgumentException("Missing Key.", nameof(key));
            if (string.IsNullOrWhiteSpace(field)) throw new ArgumentException("Missing field.", nameof(field));
            if (scope != KLEPKeyScope.Local && scope != KLEPKeyScope.Global)
                throw new ArgumentOutOfRangeException(nameof(scope));
            KLEPKeyValue Read(MemoryEpisode e)
            {
                var outcome = new KLEPOutcome(e.Action, e.State.Value, e.Inputs, e.Outputs);
                KLEPKeyValue value = default;
                foreach (var item in outcome.Fields())
                {
                    if (item.scope != scope || item.key != key || item.field.Name != field) continue;
                    if (value.Kind != KLEPKeyValueKind.None && !value.Equals(item.field.Value)) return default;
                    value = item.field.Value;
                }
                return value;
            }
            return Fit(Episodes.Select(Read).ToArray());
        }

        private KLEPTransparencyPrediction Fit(KLEPKeyValue[] labels)
        {
            var rows = Enumerable.Range(0, labels.Length)
                .Where(i => labels[i].Kind != KLEPKeyValueKind.None).ToArray();
            var rules = new List<KLEPTransparencyRule>();
            KLEPTransparencyPrediction Result(KLEPTransparencyStatus status) =>
                new KLEPTransparencyPrediction(status, rows.Length, rules);
            if (rows.Length < 2) return Result(KLEPTransparencyStatus.InsufficientEvidence);
            var first = rows[0];
            long Tick(int i) => Episodes[i].Tick;
            if (rows.All(i => labels[i].Equals(labels[first])))
            {
                rules.Add(new KLEPTransparencyRule(Array.Empty<(KLEPKeyScope, KLEPKeyId, string)>(),
                    false, labels[first], rows.Select(Tick).ToArray()));
                return Result(KLEPTransparencyStatus.Supported);
            }

            // Only inputs measured on every labelled row can explain the full sample.
            // Include predictors missing from today's prompt so they can veto a guess.
            var fields = inputs[first].Keys
                .Where(k => rows.All(i => inputs[i].Read(k).Kind != KLEPKeyValueKind.None)
                    && rows.Any(i => !inputs[i].Read(k).Equals(inputs[first].Read(k))))
                .Take(MaxFields + 1).OrderBy(k => k.Scope).ThenBy(k => k.Key)
                .ThenBy(k => k.Field, StringComparer.Ordinal).ToArray();
            if (fields.Length > MaxFields) return Result(KLEPTransparencyStatus.FieldLimit);

            var groups = new Dictionary<(KLEPKeyValue, KLEPKeyValue), (KLEPKeyValue label, int count)>();
            void Test(int a, int b = -1)
            {
                var keys = b < 0 ? new[] { fields[a] } : new[] { fields[a], fields[b] };
                if (b < 0 && rows.All(i => labels[i].Kind == labels[first].Kind &&
                    inputs[i].Read(fields[a]).Equals(labels[i])))
                {
                    // Varying labels rule out the degenerate constant copy.
                    var next = current.Read(fields[a]);
                    rules.Add(new KLEPTransparencyRule(keys, true,
                        next.Kind == labels[first].Kind ? next : default, rows.Select(Tick).ToArray()));
                    return;
                }
                (KLEPKeyValue, KLEPKeyValue) Group(Row row) =>
                    (row.Read(fields[a]), b < 0 ? default : row.Read(fields[b]));
                groups.Clear();
                foreach (int i in rows)
                {
                    var key = Group(inputs[i]);
                    if (groups.TryGetValue(key, out var g) && !g.label.Equals(labels[i])) return;
                    groups[key] = (labels[i], g.count + 1);
                }
                foreach (var group in groups.Values)
                    if (group.count < 2) return;
                var now = Group(current);
                groups.TryGetValue(now, out var found);
                rules.Add(new KLEPTransparencyRule(keys, false, found.label,
                    rows.Where(i => Group(inputs[i]).Equals(now)).Select(Tick).ToArray()));
            }
            for (int a = 0; a < fields.Length; a++) Test(a);
            if (rules.Count == 0)
                for (int a = 0; a < fields.Length; a++)
                    for (int b = a + 1; b < fields.Length; b++) Test(a, b);
            if (rules.Count == 0) return Result(KLEPTransparencyStatus.NoConsistentRule);
            if (rules.Any(r => r.Value.Kind == KLEPKeyValueKind.None))
                return Result(KLEPTransparencyStatus.Uncovered);
            return Result(rules.Any(r => !r.Value.Equals(rules[0].Value))
                ? KLEPTransparencyStatus.Disagreement : KLEPTransparencyStatus.Supported);
        }
    }
}
