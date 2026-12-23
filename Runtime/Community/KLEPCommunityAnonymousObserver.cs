using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Community
{
    /// <summary>Opt-in memory of public attempted executable families and their real consequences.
    /// Admission checks live authority; retained records contain no contributor provenance.</summary>
    public sealed class KLEPCommunityAnonymousObserver
    {
        public const int MaxAttemptsPerEvent = 128;
        public const int MaxFamiliesPerEvent = 64;
        public const int MaxRetainedFamilies = 128;
        private const byte ArchiveKind = 20;
        private const int StampLimit = 1024;

        private readonly KLEPCommunityRoster roster;
        private readonly Func<string, long, KLEPCommunityAnonymousAttempt, bool> attemptPolicy;
        private readonly Func<KLEPCommunityAnonymousEvent, bool> eventPolicy;
        private readonly CommunityInference inference;
        private readonly List<KLEPCommunityAnonymousEvent> events = new();
        private readonly HashSet<string> seen = new(StringComparer.Ordinal);
        private readonly int capacity;
        private long lastObserved = -1, lastForecast = -1;

        public string Id { get; }

        public KLEPCommunityAnonymousObserver(string communityId, KLEPCommunityRoster roster,
            Func<string, long, KLEPCommunityAnonymousAttempt, bool> attemptPolicy,
            Func<KLEPCommunityAnonymousEvent, bool> eventPolicy, IEnumerable<KLEPCommunityOption> options,
            IEnumerable<string> priority = null, int capacity = 128)
        {
            if (!BookFormat.Valid(communityId) || capacity < 1 || capacity > CommunityHistory.MaxCapacity)
                throw new ArgumentException("Invalid anonymous observer identity or capacity.");
            Id = communityId; this.capacity = capacity;
            this.roster = roster ?? throw new ArgumentNullException(nameof(roster));
            this.attemptPolicy = attemptPolicy ?? throw new ArgumentNullException(nameof(attemptPolicy));
            this.eventPolicy = eventPolicy ?? throw new ArgumentNullException(nameof(eventPolicy));
            inference = new CommunityInference(options, priority);
        }

        private bool SourceAllowed(string ownerId, KLEPNeuron source, long tick) =>
            roster.IsBound(ownerId, source) && roster.AllowsAt(Id, ownerId, KLEPCommunityRight.Observe, tick);

        private void Synchronize() => events.RemoveAll(observation => !eventPolicy(observation));

        /// <summary>Admit one whole settled public event. The host may withhold attempts or
        /// the entire event before calling. Duplicate, invalid or unauthorized batches fail atomically.</summary>
        public bool ObserveSettledEvent(string eventId, long tick, string reportingOwnerId, KLEPNeuron reporter,
            KLEPCommunitySituation publicSituation, IEnumerable<KLEPCommunityAnonymousAttempt> attempts,
            int? observedArrivals = null, int? observedDepartures = null, string physicalOutcome = null,
            bool? physicalCompletion = null)
        {
            if (!BookFormat.Valid(eventId) || tick < 0 || tick < lastObserved || tick < lastForecast ||
                (tick == lastObserved && (seen.Count >= StampLimit || seen.Contains(eventId))) ||
                events.Any(e => e.EventId == eventId) || !SourceAllowed(reportingOwnerId, reporter, tick) ||
                publicSituation == null || attempts == null || observedArrivals < 0 || observedDepartures < 0 ||
                (physicalOutcome != null && !BookFormat.Valid(physicalOutcome))) return false;

            var batch = attempts.Take(MaxAttemptsPerEvent + 1).ToArray();
            if (batch.Length > MaxAttemptsPerEvent || batch.Any(a => a == null) ||
                batch.Select(a => a.AttemptId).Distinct(StringComparer.Ordinal).Count() != batch.Length ||
                batch.Select(a => a.Family).Distinct(StringComparer.Ordinal).Count() > MaxFamiliesPerEvent ||
                (batch.Length == 0 && !observedArrivals.HasValue && !observedDepartures.HasValue &&
                physicalOutcome == null && !physicalCompletion.HasValue)) return false;
            foreach (var attempt in batch)
                if (!SourceAllowed(attempt.OwnerId, attempt.Source, tick) || !attemptPolicy(eventId, tick, attempt)) return false;

            var groups = batch.GroupBy(a => a.Family, StringComparer.Ordinal).Select(family =>
                new KLEPCommunityAnonymousFamily(family.Key,
                    family.GroupBy(a => (a.Satisfaction, a.Consequence, a.Successful)).Select(values =>
                        new KLEPCommunityAnonymousConsequence(values.Count(), values.Key.Satisfaction,
                            values.Key.Consequence, values.Key.Successful))));
            var observation = new KLEPCommunityAnonymousEvent(eventId, tick, publicSituation, groups,
                observedArrivals, observedDepartures, physicalOutcome, physicalCompletion);
            if (observation.EncodedSize() > CommunityHistory.MaxRow || !eventPolicy(observation)) return false;
            if (!SourceAllowed(reportingOwnerId, reporter, tick) ||
                batch.Any(a => !SourceAllowed(a.OwnerId, a.Source, tick))) return false;

            Synchronize();
            int retainedFamilies = events.Sum(e => e.Families.Count);
            int remove = 0;
            while (events.Count - remove >= capacity || retainedFamilies + observation.Families.Count > MaxRetainedFamilies)
            {
                if (events[remove].Tick == tick) return false;
                retainedFamilies -= events[remove].Families.Count;
                remove++;
            }
            if (remove > 0) events.RemoveRange(0, remove);
            events.Add(observation);
            if (tick != lastObserved) seen.Clear();
            seen.Add(eventId); lastObserved = tick;
            return true;
        }

        /// <summary>Trusted administrative view, free of applicant identity and membership metadata.</summary>
        public IReadOnlyList<KLEPCommunityAnonymousEvent> Observations()
        {
            Synchronize();
            return Array.AsReadOnly(events.ToArray());
        }

        public bool ForgetEvent(string eventId) => events.RemoveAll(e => e.EventId == eventId) != 0;
        public void Forget() => events.Clear();

        /// <summary>Native recall of observed public family returns, one learned receipt per family
        /// per event. An estimate is advisory and does not represent a shared physical result.</summary>
        public KLEPCommunityMemberForecast Forecast(KLEPCommunitySituation situation, long tick)
        {
            if (situation == null || tick < 0 || tick <= lastObserved || tick < lastForecast)
                throw new InvalidOperationException("Forecast must precede this tick's observed actions.");
            Synchronize();
            var facts = events.SelectMany(e => e.Families.Select(f => new KLEPCommunityObservation(e.EventId,
                e.Tick, Id, Id, f.Family, f.MeanSatisfaction, e.Situation, e.PhysicalOutcome,
                successful: e.PhysicalCompletion)));
            var result = inference.Forecast(facts, situation, tick);
            lastForecast = tick;
            return result;
        }

        public byte[] Save()
        {
            Synchronize();
            return BookFormat.Save(ArchiveKind, w =>
            {
                w.Write(Id); w.Write(capacity); w.Write(lastObserved); w.Write(lastForecast);
                w.Write(seen.Count);
                foreach (string eventId in seen.OrderBy(id => id, StringComparer.Ordinal)) w.Write(eventId);
                var priority = inference.Priority;
                w.Write(priority.Length); foreach (string family in priority) w.Write(family);
                w.Write(events.Count); foreach (var observation in events) observation.Write(w);
            });
        }

        public static KLEPCommunityAnonymousObserver Load(byte[] data, string communityId, KLEPCommunityRoster roster,
            Func<string, long, KLEPCommunityAnonymousAttempt, bool> attemptPolicy,
            Func<KLEPCommunityAnonymousEvent, bool> eventPolicy, IEnumerable<KLEPCommunityOption> options,
            IEnumerable<string> priority = null) => BookFormat.Load(data, ArchiveKind, r =>
        {
            if (BookFormat.Name(r) != communityId) throw new InvalidDataException("Wrong anonymous observation owner.");
            var result = new KLEPCommunityAnonymousObserver(communityId, roster, attemptPolicy, eventPolicy, options,
                priority, r.ReadInt32());
            result.lastObserved = r.ReadInt64(); result.lastForecast = r.ReadInt64();
            if (result.lastObserved < -1 || result.lastForecast < -1) throw new InvalidDataException("Invalid anonymous observation clock.");
            int stampCount = CommunityHistory.Count(r, StampLimit);
            if ((result.lastObserved >= 0) != (stampCount != 0)) throw new InvalidDataException("Invalid anonymous event window.");
            for (int i = 0; i < stampCount; i++)
                if (!result.seen.Add(BookFormat.Name(r))) throw new InvalidDataException("Duplicate anonymous event stamp.");
            var savedPriority = new string[CommunityHistory.Count(r, 64)];
            for (int i = 0; i < savedPriority.Length; i++) savedPriority[i] = BookFormat.Name(r);
            if (!savedPriority.SequenceEqual(result.inference.Priority)) throw new InvalidDataException("Changed anonymous vocabulary or tie order.");
            int count = CommunityHistory.Count(r, result.capacity);
            int familyCount = 0;
            long previous = -1;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                var observation = KLEPCommunityAnonymousEvent.Read(r);
                familyCount += observation.Families.Count;
                if (observation.Tick < previous || observation.Tick > result.lastObserved || !ids.Add(observation.EventId) ||
                    observation.EncodedSize() > CommunityHistory.MaxRow || familyCount > MaxRetainedFamilies ||
                    (observation.Tick == result.lastObserved && !result.seen.Contains(observation.EventId)))
                    throw new InvalidDataException("Invalid archived anonymous observation.");
                result.events.Add(observation);
                previous = observation.Tick;
            }
            result.Synchronize();
            return result;
        });
    }
}
