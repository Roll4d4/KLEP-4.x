using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Community
{
    /// <summary>A transient host attestation of one actually settled attempt. Source identity and
    /// the nonpersonal attempt ID are used for admission only and never enter anonymous memory.</summary>
    public sealed class KLEPCommunityAnonymousAttempt
    {
        public string AttemptId { get; }
        public string OwnerId { get; }
        public KLEPNeuron Source { get; }
        public string Family { get; }
        public float? Satisfaction { get; }
        public string Consequence { get; }
        public bool? Successful { get; }

        public KLEPCommunityAnonymousAttempt(string attemptId, string ownerId, KLEPNeuron source,
            string family, float? satisfaction = null, string consequence = null, bool? successful = null)
        {
            if (!BookFormat.Valid(attemptId) || !BookFormat.Valid(ownerId) || !BookFormat.Valid(family) ||
                (consequence != null && !BookFormat.Valid(consequence)) ||
                (satisfaction.HasValue && (float.IsNaN(satisfaction.Value) || satisfaction < 0 || satisfaction > 1)))
                throw new ArgumentException("Invalid anonymous attempt.");
            AttemptId = attemptId; OwnerId = ownerId; Source = source ?? throw new ArgumentNullException(nameof(source));
            Family = family; Satisfaction = satisfaction == 0f ? 0f : satisfaction;
            Consequence = consequence; Successful = successful;
        }
    }

    /// <summary>Multiplicity of an identical observable consequence within one public family.</summary>
    public sealed class KLEPCommunityAnonymousConsequence
    {
        public int Count { get; }
        public float? Satisfaction { get; }
        public string Consequence { get; }
        public bool? Successful { get; }

        internal KLEPCommunityAnonymousConsequence(int count, float? satisfaction, string consequence, bool? successful)
        {
            if (count < 1 || count > KLEPCommunityAnonymousObserver.MaxAttemptsPerEvent ||
                (consequence != null && !BookFormat.Valid(consequence)) ||
                (satisfaction.HasValue && (float.IsNaN(satisfaction.Value) || satisfaction < 0 || satisfaction > 1)))
                throw new ArgumentException("Invalid anonymous consequence.");
            Count = count; Satisfaction = satisfaction == 0f ? 0f : satisfaction;
            Consequence = consequence; Successful = successful;
        }
    }

    public sealed class KLEPCommunityAnonymousFamily
    {
        public string Family { get; }
        public int AttemptCount { get; }
        public int ObservedReturnCount { get; }
        public float? MeanSatisfaction { get; }
        public IReadOnlyList<KLEPCommunityAnonymousConsequence> Consequences { get; }

        internal KLEPCommunityAnonymousFamily(string family, IEnumerable<KLEPCommunityAnonymousConsequence> consequences)
        {
            if (!BookFormat.Valid(family)) throw new ArgumentException("Invalid anonymous family.");
            Family = family;
            var ordered = consequences.OrderBy(c => c.Satisfaction).ThenBy(c => c.Consequence, StringComparer.Ordinal)
                .ThenBy(c => c.Successful).ToArray();
            AttemptCount = ordered.Sum(c => c.Count);
            if (AttemptCount < 1 || AttemptCount > KLEPCommunityAnonymousObserver.MaxAttemptsPerEvent ||
                ordered.Select(c => (c.Satisfaction, c.Consequence, c.Successful)).Distinct().Count() != ordered.Length)
                throw new ArgumentException("Invalid anonymous family count.");
            var returned = ordered.Where(c => c.Satisfaction.HasValue);
            ObservedReturnCount = returned.Sum(c => c.Count);
            MeanSatisfaction = ObservedReturnCount == 0 ? (float?)null :
                (float)(returned.Sum(c => (double)c.Satisfaction.Value * c.Count) / ObservedReturnCount);
            Consequences = Array.AsReadOnly(ordered);
        }
    }

    /// <summary>One public event, with anonymous groups of actual attempted executable families
    /// and at most one shared physical result. Any omitted observations remain unknown.</summary>
    public sealed class KLEPCommunityAnonymousEvent
    {
        public string EventId { get; }
        public long Tick { get; }
        public KLEPCommunitySituation Situation { get; }
        public int ObservedAttemptCount { get; }
        public int? ObservedArrivals { get; }
        public int? ObservedDepartures { get; }
        public string PhysicalOutcome { get; }
        public bool? PhysicalCompletion { get; }
        public IReadOnlyList<KLEPCommunityAnonymousFamily> Families { get; }

        internal KLEPCommunityAnonymousEvent(string eventId, long tick, KLEPCommunitySituation situation,
            IEnumerable<KLEPCommunityAnonymousFamily> families, int? observedArrivals, int? observedDepartures,
            string physicalOutcome, bool? physicalCompletion)
        {
            if (!BookFormat.Valid(eventId) || tick < 0 || observedArrivals < 0 || observedDepartures < 0 ||
                (physicalOutcome != null && !BookFormat.Valid(physicalOutcome)))
                throw new ArgumentException("Invalid anonymous event.");
            EventId = eventId; Tick = tick; Situation = situation ?? throw new ArgumentNullException(nameof(situation));
            var ordered = families.OrderBy(f => f.Family, StringComparer.Ordinal).ToArray();
            ObservedAttemptCount = ordered.Sum(f => f.AttemptCount);
            if (ordered.Length > KLEPCommunityAnonymousObserver.MaxFamiliesPerEvent ||
                ordered.Select(f => f.Family).Distinct(StringComparer.Ordinal).Count() != ordered.Length ||
                ObservedAttemptCount > KLEPCommunityAnonymousObserver.MaxAttemptsPerEvent ||
                (ordered.Length == 0 && !observedArrivals.HasValue && !observedDepartures.HasValue &&
                physicalOutcome == null && !physicalCompletion.HasValue))
                throw new ArgumentException("Anonymous event has invalid or no observations.");
            ObservedArrivals = observedArrivals; ObservedDepartures = observedDepartures;
            PhysicalOutcome = physicalOutcome; PhysicalCompletion = physicalCompletion;
            Families = Array.AsReadOnly(ordered);
        }

        internal int EncodedSize()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            Write(writer);
            return checked((int)stream.Length);
        }

        internal void Write(BinaryWriter w)
        {
            w.Write(EventId); w.Write(Tick);
            w.Write(ObservedArrivals.HasValue); if (ObservedArrivals.HasValue) w.Write(ObservedArrivals.Value);
            w.Write(ObservedDepartures.HasValue); if (ObservedDepartures.HasValue) w.Write(ObservedDepartures.Value);
            w.Write(PhysicalOutcome != null); if (PhysicalOutcome != null) w.Write(PhysicalOutcome);
            w.Write(PhysicalCompletion.HasValue); if (PhysicalCompletion.HasValue) w.Write(PhysicalCompletion.Value);
            w.Write(Situation.Board.Count);
            foreach (var field in Situation.Board.Fields)
            {
                w.Write(field.Name); w.Write((byte)field.Value.Kind);
                switch (field.Value.Kind)
                {
                    case KLEPKeyValueKind.Boolean: field.Value.TryGetBoolean(out bool b); w.Write(b); break;
                    case KLEPKeyValueKind.Integer: field.Value.TryGetInteger(out long i); w.Write(i); break;
                    case KLEPKeyValueKind.Number: field.Value.TryGetNumber(out double d); w.Write(d); break;
                    case KLEPKeyValueKind.Text: field.Value.TryGetText(out string s); w.Write(s); break;
                    default: throw new InvalidDataException("Unknown anonymous cue value.");
                }
            }
            w.Write(Situation.AvailableKeys.Count);
            foreach (string key in Situation.AvailableKeys) w.Write(key);
            w.Write(Families.Count);
            foreach (var family in Families)
            {
                w.Write(family.Family); w.Write(family.Consequences.Count);
                foreach (var consequence in family.Consequences)
                {
                    w.Write(consequence.Count);
                    w.Write(consequence.Satisfaction.HasValue);
                    if (consequence.Satisfaction.HasValue) w.Write(consequence.Satisfaction.Value);
                    w.Write(consequence.Consequence != null);
                    if (consequence.Consequence != null) w.Write(consequence.Consequence);
                    w.Write(consequence.Successful.HasValue);
                    if (consequence.Successful.HasValue) w.Write(consequence.Successful.Value);
                }
            }
        }

        internal static KLEPCommunityAnonymousEvent Read(BinaryReader r)
        {
            string eventId = BookFormat.Name(r);
            long tick = r.ReadInt64();
            int? arrivals = r.ReadBoolean() ? r.ReadInt32() : (int?)null;
            int? departures = r.ReadBoolean() ? r.ReadInt32() : (int?)null;
            string physical = r.ReadBoolean() ? BookFormat.Name(r) : null;
            bool? completion = r.ReadBoolean() ? r.ReadBoolean() : (bool?)null;
            var fields = new Dictionary<string, KLEPKeyValue>(StringComparer.Ordinal);
            int fieldCount = CommunityHistory.Count(r, 32);
            for (int i = 0; i < fieldCount; i++)
            {
                string field = BookFormat.Name(r);
                KLEPKeyValue value = (KLEPKeyValueKind)r.ReadByte() switch
                {
                    KLEPKeyValueKind.Boolean => KLEPKeyValue.FromBoolean(r.ReadBoolean()),
                    KLEPKeyValueKind.Integer => KLEPKeyValue.FromInteger(r.ReadInt64()),
                    KLEPKeyValueKind.Number => KLEPKeyValue.FromNumber(r.ReadDouble()),
                    KLEPKeyValueKind.Text => KLEPKeyValue.FromText(r.ReadString()),
                    _ => throw new InvalidDataException("Unknown anonymous cue value.")
                };
                fields.Add(field, value);
            }
            var keys = new string[CommunityHistory.Count(r, 64)];
            for (int i = 0; i < keys.Length; i++) keys[i] = BookFormat.Name(r);
            if (keys.Distinct(StringComparer.Ordinal).Count() != keys.Length)
                throw new InvalidDataException("Duplicate anonymous cue Key.");
            var families = new KLEPCommunityAnonymousFamily[CommunityHistory.Count(r, KLEPCommunityAnonymousObserver.MaxFamiliesPerEvent)];
            int remaining = KLEPCommunityAnonymousObserver.MaxAttemptsPerEvent;
            for (int i = 0; i < families.Length; i++)
            {
                string family = BookFormat.Name(r);
                var consequences = new KLEPCommunityAnonymousConsequence[CommunityHistory.Count(r, remaining)];
                for (int j = 0; j < consequences.Length; j++)
                {
                    int count = r.ReadInt32();
                    if (count < 1 || count > remaining) throw new InvalidDataException("Invalid anonymous consequence count.");
                    float? value = r.ReadBoolean() ? r.ReadSingle() : (float?)null;
                    string result = r.ReadBoolean() ? BookFormat.Name(r) : null;
                    bool? success = r.ReadBoolean() ? r.ReadBoolean() : (bool?)null;
                    consequences[j] = new KLEPCommunityAnonymousConsequence(count, value, result, success);
                    remaining -= count;
                }
                families[i] = new KLEPCommunityAnonymousFamily(family, consequences);
            }
            return new KLEPCommunityAnonymousEvent(eventId, tick,
                new KLEPCommunitySituation(new KLEPKeyPayload(fields), keys), families, arrivals, departures, physical, completion);
        }
    }
}
