using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Community
{
    /// <summary>Actual public commitment performed by the host. A rejection has no resource debit.</summary>
    public sealed class KLEPCommunityCommitment
    {
        public bool Executed { get; }
        public IReadOnlyDictionary<string, long> Resources { get; }

        public KLEPCommunityCommitment(bool executed, IReadOnlyDictionary<string, long> resources = null)
        {
            var copy = new SortedDictionary<string, long>(StringComparer.Ordinal);
            if (resources != null)
                foreach (var item in resources)
                {
                    if (copy.Count == 16 || !BookFormat.Valid(item.Key) || item.Value <= 0 || !executed)
                        throw new ArgumentException("Invalid committed public resource.");
                    copy.Add(item.Key, item.Value);
                }
            Executed = executed;
            Resources = new ReadOnlyDictionary<string, long>(copy);
        }

        internal void Write(BinaryWriter w)
        {
            w.Write(Executed);
            w.Write(Resources.Count);
            foreach (var pair in Resources) { w.Write(pair.Key); w.Write(pair.Value); }
        }

        internal static KLEPCommunityCommitment Read(BinaryReader r)
        {
            bool executed = r.ReadBoolean();
            var resources = new Dictionary<string, long>(StringComparer.Ordinal);
            for (int n = CommunityHistory.Count(r, 16); n > 0; n--)
                resources.Add(BookFormat.Name(r), r.ReadInt64());
            return new KLEPCommunityCommitment(executed, resources);
        }
    }

    /// <summary>The Community's own observed material consequence and participation. Null means unknown.</summary>
    public sealed class KLEPCommunityActivityOutcome
    {
        public float? Satisfaction { get; }
        public int? Arrivals { get; }
        public int? TimelyContributions { get; }
        public bool? Sufficient { get; }
        public bool? PhysicalCompletion { get; }

        public KLEPCommunityActivityOutcome(float? satisfaction = null, int? arrivals = null,
            int? timelyContributions = null, bool? sufficient = null, bool? physicalCompletion = null)
        {
            if ((satisfaction.HasValue && !(satisfaction >= 0 && satisfaction <= 1)) ||
                arrivals < 0 || timelyContributions < 0 ||
                (arrivals.HasValue && timelyContributions.HasValue && timelyContributions > arrivals) ||
                (sufficient == false && physicalCompletion == true))
                throw new ArgumentException("Invalid activity outcome.");
            Satisfaction = satisfaction;
            Arrivals = arrivals;
            TimelyContributions = timelyContributions;
            Sufficient = sufficient;
            PhysicalCompletion = physicalCompletion;
        }

        internal KLEPKeyPayload Payload()
        {
            var fields = new Dictionary<string, KLEPKeyValue>(StringComparer.Ordinal);
            if (Satisfaction.HasValue) fields.Add("satisfaction", Satisfaction.Value);
            if (Arrivals.HasValue) fields.Add("arrivals", Arrivals.Value);
            if (TimelyContributions.HasValue) fields.Add("timely", TimelyContributions.Value);
            if (Sufficient.HasValue) fields.Add("sufficient", Sufficient.Value);
            if (PhysicalCompletion.HasValue) fields.Add("completed", PhysicalCompletion.Value);
            return new KLEPKeyPayload(fields);
        }

        internal void Write(BinaryWriter w)
        {
            w.Write(Satisfaction.HasValue);
            if (Satisfaction.HasValue) w.Write(Satisfaction.Value);
            w.Write(Arrivals.HasValue);
            if (Arrivals.HasValue) w.Write(Arrivals.Value);
            w.Write(TimelyContributions.HasValue);
            if (TimelyContributions.HasValue) w.Write(TimelyContributions.Value);
            w.Write(Sufficient.HasValue);
            if (Sufficient.HasValue) w.Write(Sufficient.Value);
            w.Write(PhysicalCompletion.HasValue);
            if (PhysicalCompletion.HasValue) w.Write(PhysicalCompletion.Value);
        }

        internal static KLEPCommunityActivityOutcome Read(BinaryReader r) => new KLEPCommunityActivityOutcome(
            r.ReadBoolean() ? r.ReadSingle() : (float?)null,
            r.ReadBoolean() ? r.ReadInt32() : (int?)null,
            r.ReadBoolean() ? r.ReadInt32() : (int?)null,
            r.ReadBoolean() ? r.ReadBoolean() : (bool?)null,
            r.ReadBoolean() ? r.ReadBoolean() : (bool?)null);
    }

    public sealed class KLEPCommunityParticipationMeasure
    {
        public double? Value { get; }
        public int Observed { get; }
        internal KLEPCommunityParticipationMeasure(double? value, int observed)
        { Value = value; Observed = observed; }
    }

    /// <summary>Conditional estimates from the Community's native recall of its own previous activity outcomes.</summary>
    public sealed class KLEPCommunityParticipationEstimate
    {
        public string Activity { get; }
        public long Tick { get; }
        public KLEPRecallSource Source { get; }
        public KLEPCommunityParticipationMeasure Arrivals { get; }
        public KLEPCommunityParticipationMeasure TimelyContributions { get; }
        public KLEPCommunityParticipationMeasure Sufficient { get; }
        public KLEPCommunityParticipationMeasure PhysicalCompletion { get; }

        internal KLEPCommunityParticipationEstimate(string activity, long tick, KLEPRecall recall, KLEPKeyId receipt)
        {
            Activity = activity; Tick = tick; Source = recall?.Source ?? KLEPRecallSource.None;
            KLEPCommunityParticipationMeasure Measure(string field, bool frequency)
            {
                var rows = recall?.Properties.Where(p => p.Key == receipt && p.Field == field).ToArray();
                if (rows == null || rows.Length == 0) return new KLEPCommunityParticipationMeasure(null, 0);
                double total = 0;
                foreach (var row in rows)
                {
                    if (frequency && row.Value.TryGetBoolean(out bool value)) total += value ? row.Hits : 0;
                    else if (!frequency && row.Value.TryGetInteger(out long number)) total += (double)number * row.Hits;
                    else throw new InvalidDataException("Unexpected activity observation property.");
                }
                return new KLEPCommunityParticipationMeasure(total / rows[0].Observed, rows[0].Observed);
            }
            Arrivals = Measure("arrivals", false);
            TimelyContributions = Measure("timely", false);
            Sufficient = Measure("sufficient", true);
            PhysicalCompletion = Measure("completed", true);
        }
    }

    public sealed class KLEPCommunityActivityRecord
    {
        public string EventId { get; }
        public long Tick { get; }
        public string Selected { get; }
        public KLEPCommunityCommitment Commitment { get; }
        // Null until a successful commitment is settled, or forever if it was not executed.
        public long? SettledAt { get; }
        public KLEPCommunityActivityOutcome Outcome { get; }
        internal KLEPCommunityActivityRecord(string id, long tick, string selected, KLEPCommunityCommitment commitment,
            long? settledAt = null, KLEPCommunityActivityOutcome outcome = null)
        { EventId = id; Tick = tick; Selected = selected; Commitment = commitment; SettledAt = settledAt; Outcome = outcome; }

        internal KLEPCommunityActivityRecord Settle(long tick, KLEPCommunityActivityOutcome outcome) =>
            new KLEPCommunityActivityRecord(EventId, Tick, Selected, Commitment, tick, outcome);

        internal void Write(BinaryWriter w)
        {
            w.Write(EventId); w.Write(Tick); w.Write(Selected != null);
            if (Selected != null) w.Write(Selected);
            Commitment.Write(w);
            w.Write(SettledAt.HasValue);
            if (SettledAt.HasValue) w.Write(SettledAt.Value);
            w.Write(Outcome != null);
            Outcome?.Write(w);
        }

        internal static KLEPCommunityActivityRecord Read(BinaryReader r) => new KLEPCommunityActivityRecord(
            BookFormat.Name(r), r.ReadInt64(), r.ReadBoolean() ? BookFormat.Name(r) : null,
            KLEPCommunityCommitment.Read(r), r.ReadBoolean() ? r.ReadInt64() : (long?)null,
            r.ReadBoolean() ? KLEPCommunityActivityOutcome.Read(r) : null);
    }

    public sealed class KLEPCommunityActivityDecision
    {
        public KLEPCommunityActivityRecord Activity { get; }
        public IReadOnlyList<KLEPCommunityCandidate> Candidates { get; }
        public KLEPCommunityParticipationEstimate Participation { get; }
        internal KLEPCommunityActivityDecision(KLEPCommunityActivityRecord activity, KLEPCommunityCandidate[] candidates,
            KLEPCommunityParticipationEstimate participation)
        { Activity = activity; Candidates = Array.AsReadOnly(candidates); Participation = participation; }
    }
}
