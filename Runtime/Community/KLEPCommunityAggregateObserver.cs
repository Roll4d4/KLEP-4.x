using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Roll4d4.Klep.Community
{
    /// <summary>Independent aggregate-only control. Receives already projected collective reports and has no roster or member history.</summary>
    public sealed class KLEPCommunityAggregateObserver
    {
        private readonly CommunityInference inference;
        private readonly Func<KLEPCommunityObservation, bool> policy;
        private CommunityHistory history = new();
        private CommunityEventWindow window = new();
        private readonly int capacity;
        private long lastObserved = -1, lastForecast = -1;
        public string Id { get; }

        public KLEPCommunityAggregateObserver(string communityId, Func<KLEPCommunityObservation, bool> observationPolicy,
            IEnumerable<KLEPCommunityOption> options, IEnumerable<string> priority, int capacity = 128)
        {
            if (!BookFormat.Valid(communityId) || capacity < 1 || capacity > CommunityHistory.MaxCapacity || priority == null)
                throw new ArgumentException("Invalid aggregate observer.");
            Id = communityId;
            policy = observationPolicy ?? throw new ArgumentNullException(nameof(observationPolicy));
            inference = new CommunityInference(options, priority); this.capacity = capacity;
        }
        private bool Valid(KLEPCommunityObservation fact) => fact != null && fact.SubjectId == Id && fact.SourceId == Id;
        public bool Observe(KLEPCommunityObservation fact)
        {
            if (!Valid(fact) || fact.Tick < lastObserved || fact.Tick < lastForecast || !window.CanAdmit(fact, true)) return false;
            // No automatic projection or access to members, even if their names appear in the host's world.
            var row = new CommunityHistory.Row(fact, Id, Id);
            if (!policy(row.Fact) || !history.CanAdd(row, capacity, CommunityHistory.MaxBytes - history.Bytes)) return false;
            history.Add(row, capacity); lastObserved = fact.Tick; window.Admit(fact, true);
            return true;
        }
        public KLEPCommunityMemberForecast Forecast(KLEPCommunitySituation situation, long tick)
        {
            if (situation == null || tick < 0 || tick <= lastObserved || tick < lastForecast)
                throw new InvalidOperationException("Forecast must precede this tick's observed actions.");
            var estimate = inference.Forecast(history.Rows.Where(r => policy(r.Fact)).Select(r => r.Fact), situation, tick, history.ForecastMemo);
            lastForecast = tick;
            return estimate;
        }
        public int Count => history.Rows.Count(r => policy(r.Fact));
        public byte[] Save() => BookFormat.Save(18, w =>
        {
            w.Write(Id); w.Write(capacity); w.Write(lastObserved); w.Write(lastForecast);
            window.Write(w);
            var priority = inference.Priority;
            w.Write(priority.Length); foreach (string option in priority) w.Write(option);
            history.Filter(row => policy(row.Fact));
            history.Write(w);
        });
        public static KLEPCommunityAggregateObserver Load(byte[] data, string communityId,
            Func<KLEPCommunityObservation, bool> observationPolicy, IEnumerable<KLEPCommunityOption> options,
            IEnumerable<string> priority) => BookFormat.Load(data, 18, r =>
        {
            if (BookFormat.Name(r) != communityId) throw new InvalidDataException("Wrong aggregate observation owner.");
            var result = new KLEPCommunityAggregateObserver(communityId, observationPolicy, options, priority, r.ReadInt32());
            result.lastObserved = r.ReadInt64(); result.lastForecast = r.ReadInt64();
            if (result.lastObserved < -1 || result.lastForecast < -1) throw new InvalidDataException("Invalid aggregate observation clock.");
            result.window = CommunityEventWindow.Read(r, result.lastObserved);
            var savedPriority = new string[CommunityHistory.Count(r, 64)];
            for (int i = 0; i < savedPriority.Length; i++) savedPriority[i] = BookFormat.Name(r);
            if (!savedPriority.SequenceEqual(result.inference.Priority)) throw new InvalidDataException("Changed aggregate vocabulary or tie order.");
            result.history = CommunityHistory.Read(r, result.capacity, CommunityHistory.MaxBytes,
                row => result.Valid(row.Fact) && row.Role == communityId && row.Token == communityId && row.Fact.Tick <= result.lastObserved);
            result.history.Filter(row => observationPolicy(row.Fact));
            return result;
        });
    }
}
