using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Memory
{
    public enum KLEPAssociationStatus
    {
        Supported, InsufficientEvidence, MalformedEvidence, ConflictingReport,
        ComparisonLimit, NoConsistentRule, Uncovered, Disagreement
    }

    public sealed class KLEPAssociationCandidate
    {
        public string Location { get; }
        public KLEPKeyPayload Fields { get; }

        public KLEPAssociationCandidate(string location, KLEPKeyPayload fields)
        {
            if (string.IsNullOrWhiteSpace(location)) throw new ArgumentException("Missing location.");
            Location = location;
            Fields = fields ?? throw new ArgumentNullException(nameof(fields));
        }
    }

    public sealed class KLEPAssociationEvidence
    {
        public string Source { get; }
        public string EarlierEvent { get; }
        public string LaterEvent { get; }
        public string EarlierVia { get; }
        public string LaterVia { get; }
        public string Location { get; }
        public long EarlierTick { get; }
        public long EarlierObservedAt { get; }
        public long LaterTick { get; }
        public long LaterObservedAt { get; }
        public KLEPKeyPayload EarlierFields { get; }
        public double Result { get; }
        internal int[] Codes { get; }

        internal KLEPAssociationEvidence(KLEPAssociationLearning.Observation earlier,
            KLEPAssociationLearning.Observation later)
        {
            Source = earlier.Source;
            EarlierEvent = earlier.Id;
            LaterEvent = later.Id;
            EarlierVia = earlier.Via;
            LaterVia = later.Via;
            Location = earlier.Location;
            EarlierTick = earlier.Tick;
            EarlierObservedAt = earlier.Observed;
            LaterTick = later.Tick;
            LaterObservedAt = later.Observed;
            EarlierFields = earlier.Payload;
            Result = later.Result;
            Codes = earlier.Codes;
        }
    }

    public sealed class KLEPAssociationRule
    {
        public int Lag { get; }
        public string Location { get; }
        public IReadOnlyList<string> Fields { get; }
        public IReadOnlyList<KLEPAssociationEvidence> Evidence { get; }
        public IReadOnlyDictionary<string, int> Support { get; }
        public IReadOnlyDictionary<string, double> Predictions { get; }

        internal KLEPAssociationRule(int lag, string location, string[] fields,
            IReadOnlyList<KLEPAssociationEvidence> evidence, Dictionary<string, int> support,
            Dictionary<string, double> predictions)
        {
            Lag = lag;
            Location = location;
            Fields = Array.AsReadOnly(fields);
            Evidence = evidence;
            Support = new ReadOnlyDictionary<string, int>(support);
            Predictions = new ReadOnlyDictionary<string, double>(predictions);
        }
    }

    public sealed class KLEPAssociationForecast
    {
        public KLEPAssociationStatus Status { get; }
        public int EarlierCount { get; }
        public int LaterCount { get; }
        public int ComparedConsequences { get; }
        public int TriedTables { get; }
        public IReadOnlyList<KLEPAssociationRule> Rules { get; }
        public IReadOnlyDictionary<string, double> Predictions { get; }

        internal KLEPAssociationForecast(KLEPAssociationStatus status, int earlier, int later,
            int compared, int tried, List<KLEPAssociationRule> rules, Dictionary<string, double> predictions)
        {
            Status = status;
            EarlierCount = earlier;
            LaterCount = later;
            ComparedConsequences = compared;
            TriedTables = tried;
            Rules = rules.AsReadOnly();
            Predictions = new ReadOnlyDictionary<string, double>(predictions);
        }
    }

    /// <summary>Bounded search of retained, public event receipts. No stored model or world access.</summary>
    public sealed class KLEPAssociationLearning
    {
        public const int MaxHistory = 2048;
        public const int MaxFields = 10;
        public const int MaxLocations = 8;
        public const int MaxOptions = 32;
        private readonly string observationAction, consequenceAction, resultField;
        private readonly KLEPKeyId observationReceipt, consequenceReceipt;
        private readonly string[] fields;
        private readonly int historyLimit, maxLag, maxSubset, minSupport;

        public KLEPAssociationLearning(string observationAction, KLEPKeyId observationReceipt,
            string consequenceAction, KLEPKeyId consequenceReceipt, string resultField,
            IEnumerable<string> candidateFields, int historyLimit = 256, int maxLag = 4,
            int maxSubset = 5, int minSupport = 2)
        {
            bool Reserved(string s) => s == "source" || s == "via" || s == "event" || s == "location";
            if (string.IsNullOrWhiteSpace(observationAction) || string.IsNullOrWhiteSpace(consequenceAction) ||
                observationAction == consequenceAction || string.IsNullOrWhiteSpace(observationReceipt.Value) ||
                string.IsNullOrWhiteSpace(consequenceReceipt.Value) || observationReceipt == consequenceReceipt ||
                string.IsNullOrWhiteSpace(resultField) || Reserved(resultField))
                throw new ArgumentException("Supply distinct observation and consequence channels and a result field.");
            fields = (candidateFields ?? throw new ArgumentNullException(nameof(candidateFields)))
                .Take(MaxFields + 1).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            if (fields.Length > MaxFields || fields.Any(f => string.IsNullOrWhiteSpace(f) || Reserved(f) ||
                f == resultField) || fields.Distinct(StringComparer.Ordinal).Count() != fields.Length)
                throw new ArgumentException("Supply unique comparison fields, excluding provenance and the result.");
            if (historyLimit < 2 || historyLimit > MaxHistory || maxLag < 1 || maxLag > 4 ||
                maxSubset < 0 || maxSubset > 5 || minSupport < 2 || minSupport > 16)
                throw new ArgumentOutOfRangeException("Invalid association search limits.");
            this.observationAction = observationAction;
            this.observationReceipt = observationReceipt;
            this.consequenceAction = consequenceAction;
            this.consequenceReceipt = consequenceReceipt;
            this.resultField = resultField;
            this.historyLimit = historyLimit;
            this.maxLag = maxLag;
            this.maxSubset = maxSubset;
            this.minSupport = minSupport;
        }

        internal sealed class Observation
        {
            internal string Source, Id, Via, Location;
            internal long Tick, Observed;
            internal KLEPKeyPayload Payload;
            internal double Result;
            internal bool Earlier;
            internal int[] Codes;

            internal bool Same(Observation other) =>
                Earlier == other.Earlier && Payload.Fields.Where(f => f.Name != "via").Count() ==
                other.Payload.Fields.Where(f => f.Name != "via").Count() &&
                Payload.Fields.Where(f => f.Name != "via").All(f =>
                    other.Payload.TryGetValue(f.Name, out var v) && v.Equals(f.Value));
        }

        private static bool Text(KLEPKeyPayload p, string key, out string value) =>
            p.TryGetText(key, out value) && !string.IsNullOrWhiteSpace(value);

        private KLEPAssociationStatus Read(KLEPCharacter person, long now, List<Observation> events)
        {
            var seen = new Dictionary<(string, string), Observation>();
            // Recent ring is ordered by settlement; scan a bounded number of entries.
            int count = Math.Min(historyLimit, person.Memory.RecentCount);
            for (int age = count - 1; age >= 0; age--)
            {
                var e = person.Memory.Recent(age);
                bool earlier = e.Action == observationAction;
                if ((!earlier && e.Action != consequenceAction) || e.ObservedAt >= now ||
                    e.State != KLEPExecutableState.Succeeded) continue;
                var receipts = e.Outputs.Where(o => o.KeyId == (earlier ? observationReceipt : consequenceReceipt) &&
                    o.Scope == KLEPKeyScope.Local && o.Kind != KLEPExecutableOutputKind.Remove).Take(2).ToArray();
                if (receipts.Length == 0) continue;
                if (receipts.Length != 1 || receipts[0].Payload == null) return KLEPAssociationStatus.MalformedEvidence;
                var p = receipts[0].Payload;
                var o = new Observation { Earlier = earlier, Payload = p, Tick = e.Tick, Observed = e.ObservedAt };
                if (!Text(p, "source", out o.Source) || !Text(p, "event", out o.Id) ||
                    (p.TryGetValue("via", out _) && !Text(p, "via", out o.Via)) ||
                    (earlier ? !Text(p, "location", out o.Location) : !p.TryGetNumber(resultField, out o.Result)))
                    return KLEPAssociationStatus.MalformedEvidence;
                var id = (o.Source, o.Id);
                if (seen.TryGetValue(id, out var previous))
                {
                    if (!previous.Same(o)) return KLEPAssociationStatus.ConflictingReport;
                    continue;
                }
                seen.Add(id, o);
                events.Add(o);
            }
            return KLEPAssociationStatus.Supported;
        }

        private sealed class Alignment
        {
            internal int Lag;
            internal string Location;
            internal IReadOnlyList<KLEPAssociationEvidence> Pairs;
        }

        // Intern each typed value once per forecast. With at most 2048 retained
        // observations, a field's nonzero code fits in twelve bits. Five fields
        // therefore fit in a collision-free 60-bit group key. Zero means absent
        // or unobserved, and cannot be mistaken for a measured field value.
        private int[] Encode(KLEPKeyPayload payload, Dictionary<KLEPKeyValue, int>[] vocabulary, bool learn)
        {
            var codes = new int[fields.Length];
            for (int i = 0; i < fields.Length; i++)
            {
                if (!payload.TryGetValue(fields[i], out var value)) continue;
                var words = vocabulary[i];
                if (!words.TryGetValue(value, out int code) && learn)
                {
                    code = words.Count + 1;
                    words.Add(value, code);
                }
                codes[i] = code;
            }
            return codes;
        }

        private static bool TryGroup(int[] values, int[] selected, out ulong group)
        {
            group = 0;
            foreach (int index in selected)
            {
                int code = values[index];
                if (code == 0) return false;
                group = (group << 12) | (uint)code;
            }
            return true;
        }

        private sealed class ConsequenceHistory
        {
            internal Observation Outcome;
            internal readonly List<Observation> Latest = new List<Observation>();
            internal readonly Dictionary<string, Observation> Locations =
                new Dictionary<string, Observation>(StringComparer.Ordinal);
        }

        /// <summary>All offered candidates must have agreeing support under every smallest fit.</summary>
        public KLEPAssociationForecast Predict(KLEPCharacter person, KLEPKeySnapshot keys,
            IReadOnlyDictionary<string, KLEPAssociationCandidate> menu)
        {
            if (person == null || keys == null || menu == null) throw new ArgumentNullException();
            person.Neuron.EnsureActive();
            var events = new List<Observation>();
            var rules = new List<KLEPAssociationRule>();
            int earlierCount = 0, laterCount = 0, compared = 0, tried = 0;
            KLEPAssociationForecast Finish(KLEPAssociationStatus status, Dictionary<string, double> values = null) =>
                new KLEPAssociationForecast(status, earlierCount, laterCount, compared, tried, rules,
                    values ?? new Dictionary<string, double>());
            if (menu.Count < 2 || menu.Count > MaxOptions || menu.Values.Any(v => v == null))
                return Finish(KLEPAssociationStatus.Uncovered);
            var read = Read(person, keys.Tick, events);
            if (read != KLEPAssociationStatus.Supported) return Finish(read);
            var earlier = events.Where(e => e.Earlier).OrderByDescending(e => e.Tick).ToArray();
            var later = events.Where(e => !e.Earlier).OrderBy(e => e.Tick).ToArray();
            earlierCount = earlier.Length;
            laterCount = later.Length;
            var places = earlier.Select(e => e.Location).Distinct(StringComparer.Ordinal).OrderBy(s => s,
                StringComparer.Ordinal).ToArray();
            if (places.Length > MaxLocations) return Finish(KLEPAssociationStatus.ComparisonLimit);
            // Use precisely the same later receipts for every alignment. A location
            // with missing antecedents cannot rescue a fit by dropping hard rows.
            var histories = new List<ConsequenceHistory>();
            foreach (var outcome in later)
            {
                var history = new ConsequenceHistory { Outcome = outcome };
                foreach (var observation in earlier)
                {
                    if (observation.Source != outcome.Source || observation.Tick >= outcome.Tick ||
                        observation.Observed >= outcome.Tick) continue;
                    if (history.Latest.Count < maxLag) history.Latest.Add(observation);
                    if (!history.Locations.ContainsKey(observation.Location))
                        history.Locations.Add(observation.Location, observation);
                    if (history.Latest.Count == maxLag && history.Locations.Count == places.Length) break;
                }
                if (history.Latest.Count == maxLag) histories.Add(history);
            }
            compared = histories.Count;
            if (compared < minSupport) return Finish(KLEPAssociationStatus.InsufficientEvidence);

            var vocabulary = fields.Select(_ => new Dictionary<KLEPKeyValue, int>()).ToArray();
            foreach (var observation in earlier) observation.Codes = Encode(observation.Payload, vocabulary, true);
            var menuCodes = menu.ToDictionary(c => c.Key, c => Encode(c.Value.Fields, vocabulary, false),
                StringComparer.Ordinal);
            var alignments = new List<Alignment>();
            void Add(int lag, string place)
            {
                var pairs = new List<KLEPAssociationEvidence>();
                var usedEarlier = new HashSet<(string, string)>();
                foreach (var row in histories)
                {
                    var antecedent = place == null ? row.Latest[lag - 1] :
                        (row.Locations.TryGetValue(place, out var atLocation) ? atLocation : null);
                    if (antecedent == null || !usedEarlier.Add((antecedent.Source, antecedent.Id))) return;
                    pairs.Add(new KLEPAssociationEvidence(antecedent, row.Outcome));
                }
                alignments.Add(new Alignment { Lag = lag, Location = place, Pairs = pairs.AsReadOnly() });
            }
            for (int lag = 1; lag <= maxLag; lag++) Add(lag, null);
            foreach (var place in places) Add(0, place);

            var table = new Dictionary<ulong, (double value, int count)>();
            for (int size = 0; size <= Math.Min(maxSubset, fields.Length) && rules.Count == 0; size++)
            {
                for (int mask = 0; mask < (1 << fields.Length); mask++)
                {
                    var selected = Enumerable.Range(0, fields.Length).Where(i => (mask & (1 << i)) != 0).ToArray();
                    if (selected.Length != size) continue;
                    foreach (var alignment in alignments)
                    {
                        tried++;
                        table.Clear();
                        bool consistent = true;
                        foreach (var pair in alignment.Pairs)
                        {
                            if (!TryGroup(pair.Codes, selected, out ulong group) ||
                                (table.TryGetValue(group, out var old) && old.value != pair.Result))
                            {
                                consistent = false;
                                break;
                            }
                            table.TryGetValue(group, out var bin);
                            table[group] = (pair.Result, bin.count + 1);
                        }
                        if (!consistent || table.Values.Any(v => v.count < minSupport)) continue;
                        var answers = new Dictionary<string, double>(StringComparer.Ordinal);
                        var support = new Dictionary<string, int>(StringComparer.Ordinal);
                        foreach (var candidate in menu)
                        {
                            if (alignment.Lag > 1 || (alignment.Location != null &&
                                candidate.Value.Location != alignment.Location)) continue;
                            if (!TryGroup(menuCodes[candidate.Key], selected, out ulong group) ||
                                !table.TryGetValue(group, out var bin)) continue;
                            answers.Add(candidate.Key, bin.value);
                            support.Add(candidate.Key, bin.count);
                        }
                        rules.Add(new KLEPAssociationRule(alignment.Lag, alignment.Location, selected.Select(i => fields[i]).ToArray(),
                            alignment.Pairs, support, answers));
                    }
                }
            }
            if (rules.Count == 0) return Finish(KLEPAssociationStatus.NoConsistentRule);
            if (rules.Any(r => r.Predictions.Count != menu.Count)) return Finish(KLEPAssociationStatus.Uncovered);
            var first = rules[0].Predictions;
            if (rules.Any(r => first.Any(v => r.Predictions[v.Key] != v.Value)))
                return Finish(KLEPAssociationStatus.Disagreement);
            return Finish(KLEPAssociationStatus.Supported, first.ToDictionary(v => v.Key, v => v.Value));
        }
    }
}
