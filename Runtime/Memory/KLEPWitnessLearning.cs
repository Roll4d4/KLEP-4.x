using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Memory
{
    /// <summary>Paired learns transfer from personal trials. SharedContext assumes a common mapping.</summary>
    public enum KLEPWitnessMode { Paired, SharedContext }

    public enum KLEPWitnessRule { None, Constant, ReportedResult, ResultAndMatch, SharedReadings }

    /// <summary>One distinct observed case and, when available, the observer's own later trial.</summary>
    public sealed class KLEPWitnessEvidence
    {
        public string Source { get; }
        public string Via { get; }
        public string CaseId { get; }
        public string Method { get; }
        public long WatchTick { get; }
        public long ObservedAt { get; }
        public bool WitnessedValue { get; }
        public long? PersonalTick { get; }
        public long? PersonalObservedAt { get; }
        public bool? PersonalValue { get; }

        internal KLEPWitnessEvidence(KLEPWitnessLearning.Sample watch, KLEPWitnessLearning.Sample own)
        {
            Source = watch.Source;
            Via = watch.Via;
            CaseId = watch.CaseId;
            Method = watch.Method;
            WatchTick = watch.Episode.Tick;
            ObservedAt = watch.Episode.ObservedAt;
            WitnessedValue = watch.Result;
            PersonalTick = own?.Episode.Tick;
            PersonalObservedAt = own?.Episode.ObservedAt;
            PersonalValue = own?.Result;
        }
    }

    public sealed class KLEPWitnessForecast
    {
        public string Action { get; }
        public string Field { get; }
        public KLEPWitnessMode Mode { get; }
        public KLEPWitnessRule Rule { get; }
        public KLEPTransparencyStatus Status { get; }
        public bool? Prediction { get; }
        public int PairCount { get; }
        public IReadOnlyList<string> Inputs { get; }
        public IReadOnlyList<KLEPWitnessEvidence> Evidence { get; }

        internal KLEPWitnessForecast(string action, string field, KLEPWitnessMode mode,
            KLEPTransparencyStatus status, KLEPWitnessRule rule, bool? prediction, IEnumerable<string> inputs,
            List<KLEPWitnessEvidence> evidence)
        {
            Action = action;
            Field = field;
            Mode = mode;
            Rule = rule;
            Status = status;
            Prediction = prediction;
            PairCount = evidence.Count(e => e.PersonalTick.HasValue);
            Inputs = Array.AsReadOnly(inputs.Distinct(StringComparer.Ordinal)
                .OrderBy(name => name, StringComparer.Ordinal).ToArray());
            Evidence = evidence.AsReadOnly();
        }
    }

    /// <summary>
    /// Stateless configuration. Each query reads only this owner's retained, settled episodes.
    /// A case names a single opportunity. A method identifies the operation under comparison.
    /// </summary>
    public sealed class KLEPWitnessLearning
    {
        public string WatchAction { get; }
        public string Action { get; }
        public KLEPKeyId Context { get; }
        public KLEPKeyId WitnessReceipt { get; }
        public KLEPKeyId PersonalReceipt { get; }
        public int HistoryLimit { get; }

        public KLEPWitnessLearning(string watchAction, string action, KLEPKeyId context,
            KLEPKeyId witnessReceipt, KLEPKeyId personalReceipt, int historyLimit = 64)
        {
            if (string.IsNullOrWhiteSpace(watchAction) || string.IsNullOrWhiteSpace(action) || watchAction == action)
                throw new ArgumentException("Supply distinct watch and work actions.");
            if (string.IsNullOrWhiteSpace(context.Value) || string.IsNullOrWhiteSpace(witnessReceipt.Value) ||
                string.IsNullOrWhiteSpace(personalReceipt.Value) || context == witnessReceipt ||
                context == personalReceipt || witnessReceipt == personalReceipt)
                throw new ArgumentException("Supply distinct context, observation and personal Keys.");
            if (historyLimit < 2 || historyLimit > KLEPTransparencyView.MaxHistory)
                throw new ArgumentOutOfRangeException(nameof(historyLimit));
            WatchAction = watchAction;
            Action = action;
            Context = context;
            WitnessReceipt = witnessReceipt;
            PersonalReceipt = personalReceipt;
            HistoryLimit = historyLimit;
        }

        internal static bool IsIdentity(string name) =>
            name == "case" || name == "method" || name == "source" || name == "via";

        internal static void Validate(string field, KLEPWitnessMode mode)
        {
            if (string.IsNullOrWhiteSpace(field) || IsIdentity(field))
                throw new ArgumentException("Supply a consequence field.", nameof(field));
            if (mode != KLEPWitnessMode.Paired && mode != KLEPWitnessMode.SharedContext)
                throw new ArgumentOutOfRangeException(nameof(mode));
        }

        private static bool Text(KLEPKeyPayload p, string name, out string value) =>
            p.TryGetText(name, out value) && !string.IsNullOrWhiteSpace(value);

        private KLEPKeyPayload Readings(KLEPKeySnapshot keys)
        {
            KLEPKeyPayload found = null;
            foreach (var fact in keys.Facts)
            {
                if (fact.KeyId != Context || fact.Scope != KLEPKeyScope.Local) continue;
                if (found != null) return null;
                found = fact.Payload;
            }
            return found;
        }

        internal sealed class Sample
        {
            internal MemoryEpisode Episode;
            internal string Source, Via, CaseId, Method;
            internal KLEPKeyPayload Readings;
            internal bool Result;

            internal bool SameObservation(Sample other) =>
                Source == other.Source && Result == other.Result &&
                Readings.Fields.Count == other.Readings.Fields.Count &&
                Readings.Fields.All(f => other.Readings.TryGetValue(f.Name, out var v) && v.Equals(f.Value));
        }

        private IEnumerable<Sample> Read(KLEPCharacter person, string method, string field, bool watch, long now)
        {
            var receipt = watch ? WitnessReceipt : PersonalReceipt;
            var episodes = person.Memory.CompletedEpisodes(watch ? WatchAction : Action)
                .Where(e => e.ObservedAt < now).OrderByDescending(e => e.ObservedAt)
                .ThenByDescending(e => e.Tick).Take(HistoryLimit).Reverse();
            foreach (var e in episodes)
            {
                if (watch && e.State != KLEPExecutableState.Succeeded) continue;
                var context = Readings(e.Inputs);
                if (context == null || !Text(context, "method", out var op) || op != method ||
                    !Text(context, "case", out var id)) continue;
                var outputs = e.Outputs.Where(o => o.KeyId == receipt && o.Scope == KLEPKeyScope.Local &&
                    o.Kind != KLEPExecutableOutputKind.Remove).Take(2).ToArray();
                if (outputs.Length != 1 || outputs[0].Payload == null) continue;
                var payload = outputs[0].Payload;
                if (!payload.TryGetBoolean(field, out bool result)) continue;
                string source = null, via = null;
                if (watch)
                {
                    if (!Text(payload, "source", out source) || source == person.Neuron.StableId) continue;
                    if (payload.TryGetValue("via", out _) && (!Text(payload, "via", out via) ||
                        via == person.Neuron.StableId)) continue;
                }
                yield return new Sample { Episode = e, Source = source, Via = via, CaseId = id,
                    Method = method, Readings = context, Result = result };
            }
        }

        // Repeated delivery of one event is never independent support. Conflicting
        // accounts of one case are withheld, even if a later one would fit better.
        private static IEnumerable<Sample> DistinctCases(IEnumerable<Sample> samples)
        {
            foreach (var group in samples.GroupBy(s => s.CaseId, StringComparer.Ordinal))
            {
                var first = group.First();
                if (group.All(first.SameObservation)) yield return first;
            }
        }

        /// <summary>Forecast one Boolean consequence before a choice, without recording experience.</summary>
        public KLEPWitnessForecast Predict(KLEPCharacter person, KLEPKeySnapshot keys, string field,
            KLEPWitnessMode mode = KLEPWitnessMode.Paired)
        {
            if (person == null) throw new ArgumentNullException(nameof(person));
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            person.Neuron.EnsureActive();
            Validate(field, mode);
            var evidence = new List<KLEPWitnessEvidence>();
            var inputs = new List<string>();
            var rule = KLEPWitnessRule.None;
            KLEPWitnessForecast Finish(KLEPTransparencyStatus status, bool? prediction = null) =>
                new KLEPWitnessForecast(Action, field, mode, status, rule, prediction, inputs, evidence);
            var current = Readings(keys);
            if (current == null || !Text(current, "case", out var id) || !Text(current, "method", out var method))
                return Finish(KLEPTransparencyStatus.Uncovered);
            var own = Read(person, method, field, false, keys.Tick).ToArray();
            if (own.Any(s => s.CaseId == id)) return Finish(KLEPTransparencyStatus.Uncovered);
            var watched = DistinctCases(Read(person, method, field, true, keys.Tick)).ToArray();

            if (mode == KLEPWitnessMode.SharedContext)
            {
                foreach (var watch in watched) evidence.Add(new KLEPWitnessEvidence(watch, null));
                var view = new KLEPTransparencyView(watched.Select(w => w.Episode).ToArray(), keys, Context);
                var forecast = view.PredictField(WitnessReceipt, field);
                inputs.AddRange(forecast.Rules.SelectMany(r => r.Inputs).Select(i => i.Field));
                if (forecast.Rules.Count > 0)
                    rule = inputs.Count == 0 ? KLEPWitnessRule.Constant : KLEPWitnessRule.SharedReadings;
                if (!forecast.Known) return Finish(forecast.Status);
                return forecast.Value.TryGetBoolean(out bool value)
                    ? Finish(KLEPTransparencyStatus.Supported, value) : Finish(KLEPTransparencyStatus.Uncovered);
            }

            var trials = DistinctCases(own).ToDictionary(s => s.CaseId, StringComparer.Ordinal);
            var pairs = new List<(Sample watch, Sample trial)>();
            Sample focal = null;
            foreach (var watch in watched)
            {
                if (watch.CaseId == id) { focal = watch; continue; }
                if (!trials.TryGetValue(watch.CaseId, out var trial) ||
                    watch.Episode.ObservedAt >= trial.Episode.Inputs.Tick) continue;
                pairs.Add((watch, trial));
                evidence.Add(new KLEPWitnessEvidence(watch, trial));
            }
            if (focal == null) return Finish(KLEPTransparencyStatus.Uncovered);
            evidence.Add(new KLEPWitnessEvidence(focal, null));
            if (pairs.Count < 2) return Finish(KLEPTransparencyStatus.InsufficientEvidence);

            // Require the whole table, including counterexamples to blind copying.
            // One constant bin, two observed-result bins, or four bins per context field.
            bool? Fit(int bins, string name, KLEPKeyValueKind kind, out bool complete)
            {
                complete = false;
                var counts = new int[bins];
                var results = new bool[bins];
                int Bin(Sample seen, KLEPKeyPayload comparison)
                {
                    if (bins == 1) return 0;
                    int outcome = seen.Result ? 1 : 0;
                    if (bins == 2) return outcome;
                    if (!seen.Readings.TryGetValue(name, out var a) ||
                        !comparison.TryGetValue(name, out var b) || a.Kind != kind || b.Kind != kind) return -1;
                    return 2 * outcome + (a.Equals(b) ? 1 : 0);
                }
                foreach (var pair in pairs)
                {
                    int i = Bin(pair.watch, pair.trial.Readings);
                    if (i < 0 || (counts[i] > 0 && results[i] != pair.trial.Result)) return null;
                    counts[i]++;
                    results[i] = pair.trial.Result;
                }
                if (counts.Any(n => n < 2)) return null;
                complete = true;
                int next = Bin(focal, current);
                return next < 0 ? (bool?)null : results[next];
            }

            for (int bins = 1; bins <= 2; bins++)
            {
                var simple = Fit(bins, null, default, out _);
                if (!simple.HasValue) continue;
                rule = bins == 1 ? KLEPWitnessRule.Constant : KLEPWitnessRule.ReportedResult;
                return Finish(KLEPTransparencyStatus.Supported, simple);
            }
            var fields = pairs[0].trial.Readings.Fields.Where(f => !IsIdentity(f.Name))
                .Take(KLEPTransparencyView.MaxFields + 1).ToArray();
            if (fields.Length > KLEPTransparencyView.MaxFields) return Finish(KLEPTransparencyStatus.FieldLimit);
            var answers = new List<bool?>();
            foreach (var fieldInput in fields)
            {
                var answer = Fit(4, fieldInput.Name, fieldInput.Value.Kind, out bool complete);
                if (!complete) continue;
                inputs.Add(fieldInput.Name);
                answers.Add(answer);
            }
            if (answers.Count == 0) return Finish(KLEPTransparencyStatus.NoConsistentRule);
            rule = KLEPWitnessRule.ResultAndMatch;
            if (answers.Any(a => !a.HasValue)) return Finish(KLEPTransparencyStatus.Uncovered);
            if (answers.Any(a => a != answers[0])) return Finish(KLEPTransparencyStatus.Disagreement);
            return Finish(KLEPTransparencyStatus.Supported, answers[0]);
        }
    }
}
