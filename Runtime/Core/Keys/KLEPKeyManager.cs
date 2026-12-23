using System;
using System.Collections.Generic;

namespace Roll4d4.Klep.Core
{
    /// <summary>
    /// A field label identifies one slot in the Neuron's observation vocabulary.
    /// Different slots can share a domain when their values can be compared.
    /// </summary>
    public sealed class KLEPProperty
    {
        public string KeyId { get; }
        public string Field { get; }
        public string Domain { get; }
        public KLEPKeyValueKind Kind { get; }

        public KLEPProperty(string keyId, string field, string domain, KLEPKeyValueKind kind)
        {
            if (string.IsNullOrWhiteSpace(keyId)) throw new ArgumentException("Missing Key ID.", nameof(keyId));
            if (string.IsNullOrWhiteSpace(field)) throw new ArgumentException("Missing field.", nameof(field));
            if (string.IsNullOrWhiteSpace(domain)) throw new ArgumentException("Missing domain.", nameof(domain));
            if (kind == KLEPKeyValueKind.None || !Enum.IsDefined(typeof(KLEPKeyValueKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            KeyId = keyId;
            Field = field;
            Domain = domain;
            Kind = kind;
        }

        internal bool Matches(KLEPProperty other) => KeyId == other.KeyId && Field == other.Field &&
            Domain == other.Domain && Kind == other.Kind;
    }

    /// <summary>
    /// One observed transition or passive sample (Action is null). Subject is a
    /// stable host identity across reports. An absent field remains unknown.
    /// </summary>
    public sealed class KLEPExperience
    {
        public long Sequence { get; }
        public string Source { get; }
        public string Subject { get; }
        public string Action { get; }
        public KLEPKeyValue Argument { get; }
        public KLEPKeyPayload Before { get; }
        public KLEPKeyPayload After { get; }
        public bool Succeeded { get; }
        public long? BeforeTick { get; }
        public long? AfterTick { get; }

        internal KLEPExperience(long sequence, string source, string subject, string action,
            KLEPKeyPayload before, KLEPKeyPayload after, bool succeeded, KLEPKeyValue argument,
            long? beforeTick, long? afterTick)
        {
            Sequence = sequence;
            Source = source;
            Subject = subject;
            Action = action;
            Before = before;
            After = after;
            Succeeded = succeeded;
            Argument = argument;
            BeforeTick = beforeTick;
            AfterTick = afterTick;
        }
    }

    /// <summary>
    /// Per-Neuron vocabulary and bounded observation history. The host records
    /// observations explicitly. KeyStore remains responsible for live facts.
    /// </summary>
    public sealed partial class KLEPKeyManager
    {
        private readonly Dictionary<string, IReadOnlyList<KLEPProperty>> modules =
            new Dictionary<string, IReadOnlyList<KLEPProperty>>(StringComparer.Ordinal);
        private readonly List<string> moduleOrder = new List<string>();
        private Dictionary<string, KLEPProperty> fields =
            new Dictionary<string, KLEPProperty>(StringComparer.Ordinal);
        private readonly Queue<KLEPExperience> history = new Queue<KLEPExperience>();
        private IReadOnlyList<KLEPExperience> historyView;
        private long sequence;

        public int Capacity { get; }
        public int ModuleCount => modules.Count;
        public IReadOnlyList<KLEPProperty> Properties { get; private set; } = Array.Empty<KLEPProperty>();
        public IReadOnlyList<KLEPExperience> Experiences =>
            historyView ??= Array.AsReadOnly(history.ToArray());

        public KLEPKeyManager(int capacity = 256)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            Capacity = capacity;
        }

        public void RegisterModule(string id, params KLEPProperty[] properties)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Missing module ID.", nameof(id));
            if (properties == null) throw new ArgumentNullException(nameof(properties));
            if (modules.ContainsKey(id)) throw new InvalidOperationException($"Duplicate module '{id}'.");

            // Stage the entire loader before publishing it. An exact declaration
            // shared by independent modules refers to one canonical slot.
            var next = new Dictionary<string, KLEPProperty>(fields, StringComparer.Ordinal);
            var all = new List<KLEPProperty>(Properties);
            var declarations = new List<KLEPProperty>();
            var domains = new Dictionary<string, KLEPKeyValueKind>(StringComparer.Ordinal);
            foreach (var p in Properties) domains[p.Domain] = p.Kind;
            foreach (var p in properties)
            {
                if (p == null) throw new ArgumentException("Missing property.", nameof(properties));
                if (domains.TryGetValue(p.Domain, out var kind) && p.Kind != kind)
                    throw new InvalidOperationException($"Incompatible type for domain '{p.Domain}'.");
                if (next.TryGetValue(p.Field, out var previous))
                {
                    if (!previous.Matches(p))
                        throw new InvalidOperationException($"Conflicting declaration for field '{p.Field}'.");
                    declarations.Add(previous);
                    continue;
                }
                next.Add(p.Field, p);
                all.Add(p);
                declarations.Add(p);
                domains[p.Domain] = p.Kind;
            }

            modules.Add(id, declarations.AsReadOnly());
            moduleOrder.Add(id);
            fields = next;
            Properties = all.AsReadOnly();
        }

        public IReadOnlyList<KLEPProperty> ModuleProperties(string id) => modules[id];

        public bool TryGetProperty(string field, out KLEPProperty property) =>
            fields.TryGetValue(field, out property);

        public bool Compatible(KLEPProperty a, KLEPProperty b) =>
            a != null && b != null && a.Kind == b.Kind && a.Domain == b.Domain &&
            fields.TryGetValue(a.Field, out var left) && left.Matches(a) &&
            fields.TryGetValue(b.Field, out var right) && right.Matches(b);

        /// <summary>
        /// Record an already subject-bound pair of observations. The host supplies
        /// the source and subject. Only declared fields enter this history.
        /// </summary>
        public void Record(string source, string subject, string action, KLEPKeyPayload before,
            KLEPKeyPayload after, bool succeeded, KLEPKeyValue argument = default)
        {
            Append(source, subject, action, Project(before), Project(after), succeeded, argument, null, null);
        }

        /// <summary>
        /// Extract observations from matching Key IDs and an explicit payload
        /// subject. Contradictory reports for one slot require host resolution.
        /// </summary>
        public KLEPKeyPayload Capture(KLEPKeySnapshot snapshot, string subject, string subjectField = "subject")
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (string.IsNullOrWhiteSpace(subject)) throw new ArgumentException("Missing subject.", nameof(subject));
            if (string.IsNullOrWhiteSpace(subjectField))
                throw new ArgumentException("Missing subject field.", nameof(subjectField));
            var result = new Dictionary<string, KLEPKeyValue>(StringComparer.Ordinal);
            foreach (var fact in snapshot.Facts)
            {
                if (!fact.Payload.TryGetText(subjectField, out string owner) || owner != subject) continue;
                foreach (var field in fact.Payload.Fields)
                {
                    if (!fields.TryGetValue(field.Name, out var p) || p.KeyId != fact.KeyId.Value) continue;
                    CheckKind(p, field.Value);
                    if (result.TryGetValue(field.Name, out var prior) && !prior.Equals(field.Value))
                        throw new InvalidOperationException($"Conflicting reports for '{subject}' field '{field.Name}'.");
                    result[field.Name] = field.Value;
                }
            }
            return result.Count == 0 ? KLEPKeyPayload.Empty : new KLEPKeyPayload(result);
        }

        public void RecordSnapshots(string source, string subject, string action, KLEPKeySnapshot before,
            KLEPKeySnapshot after, bool succeeded, KLEPKeyValue argument = default, string subjectField = "subject")
        {
            var first = Capture(before, subject, subjectField);
            var last = Capture(after, subject, subjectField);
            if (before.Tick > after.Tick || (before.Tick == after.Tick && before.WaveIndex > after.WaveIndex))
                throw new ArgumentException("Observations are out of order.", nameof(after));
            Append(source, subject, action, first, last, succeeded, argument, before.Tick, after.Tick);
        }

        private KLEPKeyPayload Project(KLEPKeyPayload payload)
        {
            if (payload == null || payload.Count == 0) return KLEPKeyPayload.Empty;
            var count = 0;
            foreach (var field in payload.Fields)
            {
                if (!fields.TryGetValue(field.Name, out var p)) continue;
                CheckKind(p, field.Value);
                count++;
            }
            if (count == payload.Count) return payload;
            if (count == 0) return KLEPKeyPayload.Empty;
            var result = new Dictionary<string, KLEPKeyValue>(StringComparer.Ordinal);
            foreach (var field in payload.Fields)
                if (fields.ContainsKey(field.Name)) result.Add(field.Name, field.Value);
            return new KLEPKeyPayload(result);
        }

        private static void CheckKind(KLEPProperty p, KLEPKeyValue value)
        {
            if (p.Kind != value.Kind)
                throw new ArgumentException($"Field '{p.Field}' expected {p.Kind}, got {value.Kind}.");
        }

        private void Append(string source, string subject, string action, KLEPKeyPayload before,
            KLEPKeyPayload after, bool succeeded, KLEPKeyValue argument, long? beforeTick, long? afterTick)
        {
            if (string.IsNullOrWhiteSpace(source)) throw new ArgumentException("Missing source.", nameof(source));
            if (string.IsNullOrWhiteSpace(subject)) throw new ArgumentException("Missing subject.", nameof(subject));
            if (action != null && string.IsNullOrWhiteSpace(action))
                throw new ArgumentException("An action ID must be nonempty or null.", nameof(action));
            var row = new KLEPExperience(checked(++sequence), source, subject, action, before, after,
                succeeded, argument, beforeTick, afterTick);
            if (history.Count == Capacity) history.Dequeue();
            history.Enqueue(row);
            historyView = null;
        }
    }
}
