using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Core
{
    public enum KLEPKeyEventKind : byte
    {
        Created, AcquiredWithUnknownPast, Copy, Use, Replace, Give, Take, Trade, Removed
    }

    /// <summary>Private world receipt. Never pass this to observers or decision callbacks.</summary>
    public sealed class KLEPKeyEvent
    {
        public KLEPKeyEventKind Kind { get; }
        public long? Time { get; }
        public string Holder { get; }
        public string Detail { get; }
        public bool? Success { get; }
        public long Receipt { get; }
        public KLEPKeyOccurrenceId? Before { get; }
        public KLEPKeyOccurrenceId? After { get; }

        internal KLEPKeyEvent(KLEPKeyEventKind kind, long? time, string holder, string detail,
            KLEPKeyOccurrenceId? before, KLEPKeyOccurrenceId? after, bool? success = null, long receipt = 0)
        {
            Kind = kind;
            Time = time;
            Holder = holder;
            Detail = detail;
            Before = before;
            After = after;
            Success = success;
            Receipt = receipt;
        }
    }

    /// <summary>Detached host view. The first acquisition survives eviction.</summary>
    public sealed class KLEPKeyRecord
    {
        public long Subject { get; }
        public string KeyId { get; }
        public KLEPKeyEvent Origin { get; }
        public long? CopiedFrom { get; }
        public long Omitted { get; }
        public IReadOnlyList<KLEPKeyEvent> Recent { get; }
        public long LastUseReceipt { get; }
        public string Holder { get; }
        public long? Age { get; }

        internal KLEPKeyRecord(long id, string key, KLEPKeyEvent origin, long? parent, long omitted,
            KLEPKeyEvent[] recent, long lastUse, string holder, long? now)
        {
            Subject = id;
            KeyId = key;
            Origin = origin;
            CopiedFrom = parent;
            Omitted = omitted;
            Recent = Array.AsReadOnly(recent);
            LastUseReceipt = lastUse;
            Holder = holder;
            Age = origin.Kind == KLEPKeyEventKind.AcquiredWithUnknownPast ? null : now - origin.Time;
        }
    }

    /// <summary>
    /// One trusted, single-threaded world. Opt in per persistent occurrence.
    /// No histories are added to memories, observed Keys, sharing or valuation.
    /// </summary>
    public sealed partial class KLEPKeyHistory
    {
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        private sealed class Row
        {
            internal long Id, Omitted, LastUse, Parent;
            internal string Key, Holder;
            internal KLEPKeyScope Scope;
            internal KLEPKeyEvent Origin;
            internal Queue<KLEPKeyEvent> Events = new();
            internal byte[] SavedPayload;
            internal KLEPKeyStore Store;
            internal KLEPKeyFact Active;
            internal bool Waiting;

            internal Row Fork()
            {
                var next = (Row)MemberwiseClone();
                next.Events = new Queue<KLEPKeyEvent>(Events);
                next.Waiting = true;
                return next;
            }
        }

        // Two stores may publish at different boundaries. Until both have
        // committed, retain only the pre-transfer state in the public host view.
        private sealed class Delivery
        {
            internal Row Target;
            internal KLEPKeyEventKind Kind;
            internal KLEPKeyOccurrenceId From;
            internal bool Sent, Received;
        }

        private readonly Dictionary<long, Row> records = new();
        private readonly Dictionary<(KLEPKeyStore, KLEPKeyOccurrenceId), Row> live = new();
        private readonly Dictionary<(KLEPKeyStore, KLEPKeyOccurrenceId), Delivery> incoming = new();
        private readonly Dictionary<(KLEPKeyStore, KLEPKeyOccurrenceId), Delivery> outgoing = new();
        private long nextId;
        private int reserved;
        private long? latest;

        public string World { get; }
        public int Capacity { get; }
        public int Window { get; }
        public int Count => records.Count;
        public long? Time { get; private set; }

        public KLEPKeyHistory(string world, int capacity, int window)
        {
            if (!Valid(world)) throw new ArgumentException("Invalid world.", nameof(world));
            if (capacity <= 0 || window <= 0 || (long)capacity * (window + 1L) > 32768)
                throw new ArgumentOutOfRangeException(nameof(capacity), "Allow 1 to 32768 total event slots including origins.");
            World = world;
            Capacity = capacity;
            Window = window;
        }

        private static bool Valid(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 256) return false;
            try { return Utf8.GetByteCount(text) <= 256; }
            catch (EncoderFallbackException) { return false; }
        }

        public void SetTime(long? worldTime)
        {
            if (worldTime < 0 || worldTime < latest) throw new ArgumentOutOfRangeException(nameof(worldTime));
            Time = worldTime;
            latest = Time ?? latest;
        }

        private bool Space => Count + reserved < Capacity && nextId < long.MaxValue;

        internal bool Tracks(KLEPKeyStore store, KLEPKeyOccurrenceId occurrence) =>
            live.ContainsKey((store, occurrence));

        private bool CanBind(KLEPKeyStore store, string holder, KLEPKeyFact fact) =>
            store != null && (store.History == null || store.History == this) &&
            store.OwnsAvailableActivatedFact(fact) && fact.Lifetime == KLEPKeyLifetime.Persistent &&
            Valid(holder) && Valid(fact.KeyId.Value) && !Tracks(store, fact.OccurrenceId);

        private void Bind(Row row, KLEPKeyStore store, KLEPKeyFact fact)
        {
            store.History = this;
            row.Store = store;
            row.Active = fact;
            row.SavedPayload = null;
            live.Add((store, fact.OccurrenceId), row);
        }

        private static KLEPKeyStore StoreFor(KLEPNeuron owner, KLEPKeyFact fact)
        {
            owner.EnsureActive();
            return fact?.Scope == KLEPKeyScope.Global ? owner.GlobalKeyStore : owner.LocalKeyStore;
        }

        private static string HolderFor(KLEPNeuron owner, KLEPKeyStore store) =>
            store?.Scope == KLEPKeyScope.Global ? store.StableId : owner.StableId;

        /// <summary>Mint once at creation, or adopt legacy inventory with an explicit unknown past.</summary>
        public long Start(KLEPNeuron owner, KLEPKeyFact activated, string knownOrigin = null)
        {
            var store = StoreFor(owner, activated);
            string holder = HolderFor(owner, store);
            if (!Space || !CanBind(store, holder, activated) || knownOrigin != null && !Valid(knownOrigin))
                throw new InvalidOperationException("Cannot start this history.");
            var kind = knownOrigin == null ? KLEPKeyEventKind.AcquiredWithUnknownPast : KLEPKeyEventKind.Created;
            var row = new Row
            {
                Id = ++nextId, Key = activated.KeyId.Value, Holder = holder, Scope = store.Scope,
                Origin = new KLEPKeyEvent(kind, Time, holder, knownOrigin ?? "", null, activated.OccurrenceId)
            };
            records.Add(row.Id, row);
            Bind(row, store, activated);
            return row.Id;
        }

        private Row Current(KLEPNeuron owner, KLEPKeyFact fact)
        {
            var store = StoreFor(owner, fact);
            return store != null && fact != null && live.TryGetValue((store, fact.OccurrenceId), out var row) &&
                !row.Waiting && ReferenceEquals(row.Active, fact) ? row : null;
        }

        public long? SubjectOf(KLEPNeuron owner, KLEPKeyFact activated) => Current(owner, activated)?.Id;

        public KLEPKeyRecord Inspect(long subject)
        {
            var row = records[subject];
            return new KLEPKeyRecord(subject, row.Key, row.Origin, row.Parent == 0 ? null : row.Parent,
                row.Omitted, row.Events.ToArray(), row.LastUse, row.Holder, Time);
        }

        /// <summary>Apply a trusted designer projection afresh per observer and purpose. Null means no disclosure.</summary>
        public KLEPKeyPayload Discover(long subject, string observer, string purpose,
            Func<string, string, KLEPKeyRecord, KLEPKeyPayload> project)
        {
            if (project == null || !Valid(observer) || !Valid(purpose) || !records.ContainsKey(subject))
                return null;
            var visible = project(observer, purpose, Inspect(subject));
            return visible?.Count > 0 ? visible : null;
        }

        private void Append(Row row, KLEPKeyEvent entry)
        {
            if (row.Events.Count == Window)
            {
                row.Events.Dequeue();
                if (row.Omitted < long.MaxValue) row.Omitted++;
            }
            row.Events.Enqueue(entry);
        }

        /// <summary>Report an actual settled attempt once, with a strictly increasing receipt per subject.</summary>
        public bool ConfirmUse(KLEPNeuron actor, KLEPKeyFact participant, long receipt, string detail, bool success)
        {
            var row = Current(actor, participant);
            if (row == null || receipt <= row.LastUse || !Valid(detail) || !Valid(actor.StableId) ||
                outgoing.ContainsKey((row.Store, participant.OccurrenceId))) return false;
            row.LastUse = receipt;
            Append(row, new KLEPKeyEvent(KLEPKeyEventKind.Use, Time, actor.StableId, detail,
                participant.OccurrenceId, participant.OccurrenceId, success, receipt));
            return true;
        }

        internal void Replaced(KLEPKeyStore store, KLEPKeyOccurrenceId before, KLEPKeyFact active)
        {
            if (!live.TryGetValue((store, before), out var row)) return;
            if (active.Lifetime != KLEPKeyLifetime.Persistent)
            {
                Removed(store, before);
                return;
            }
            live.Remove((store, before));
            Append(row, new KLEPKeyEvent(KLEPKeyEventKind.Replace, Time, row.Holder, "", before, active.OccurrenceId));
            Bind(row, store, active);
        }

        internal void Removed(KLEPKeyStore store, KLEPKeyOccurrenceId before)
        {
            if (!live.TryGetValue((store, before), out var row)) return;
            live.Remove((store, before));
            Append(row, new KLEPKeyEvent(KLEPKeyEventKind.Removed, Time, row.Holder, "", before, null));
            row.Holder = null;
            row.Active = null;
            row.Store = null;
        }

        /// <summary>Explicitly release one retired record. Subject numbers are never recycled.</summary>
        public bool ForgetRemoved(long subject) =>
            records.TryGetValue(subject, out var row) && row.Holder == null && records.Remove(subject);

        internal bool CanTransfer(KLEPKeyExchangeKind kind, KLEPKeyStore source, KLEPKeyFact fact, KLEPNeuron to)
        {
            if (!live.TryGetValue((source, fact.OccurrenceId), out var row)) return true;
            var other = to.LocalKeyStore.History;
            return !row.Waiting && (other == null || other == this) && Valid(to.StableId) &&
                (kind != KLEPKeyExchangeKind.Copy || Space);
        }

        internal void Stage(KLEPKeyExchangeKind kind, KLEPKeyStore source, KLEPKeyFact fact,
            KLEPNeuron to, KLEPKeyFact pending)
        {
            var from = (source, fact.OccurrenceId);
            if (!live.TryGetValue(from, out var original)) return;
            bool copy = kind == KLEPKeyExchangeKind.Copy;
            var row = copy ? new Row { Id = ++nextId, Parent = original.Id, Key = original.Key } : original.Fork();
            row.Holder = to.StableId;
            var delivery = new Delivery
            {
                Target = row, From = fact.OccurrenceId, Sent = copy,
                Kind = kind switch
                {
                    KLEPKeyExchangeKind.Copy => KLEPKeyEventKind.Copy,
                    KLEPKeyExchangeKind.Give => KLEPKeyEventKind.Give,
                    KLEPKeyExchangeKind.Take => KLEPKeyEventKind.Take,
                    _ => KLEPKeyEventKind.Trade
                }
            };
            if (copy) reserved++;
            else outgoing.Add(from, delivery);
            to.LocalKeyStore.History = this;
            incoming.Add((to.LocalKeyStore, pending.OccurrenceId), delivery);
        }

        internal void Departed(KLEPKeyStore store, KLEPKeyOccurrenceId before)
        {
            var key = (store, before);
            if (!outgoing.TryGetValue(key, out var delivery)) return;
            live.Remove(key);
            outgoing.Remove(key);
            delivery.Sent = true;
            Publish(delivery);
        }

        internal void Delivered(KLEPKeyStore store, KLEPKeyFact active)
        {
            var key = (store, active.OccurrenceId);
            if (!incoming.TryGetValue(key, out var delivery)) return;
            incoming.Remove(key);
            var row = delivery.Target;
            var handoff = new KLEPKeyEvent(delivery.Kind, Time, row.Holder, "", delivery.From, active.OccurrenceId);
            if (delivery.Kind == KLEPKeyEventKind.Copy)
            {
                reserved--;
                row.Origin = handoff;
            }
            else Append(row, handoff);
            Bind(row, store, active);
            delivery.Received = true;
            Publish(delivery);
        }

        private void Publish(Delivery delivery)
        {
            if (!delivery.Sent || !delivery.Received) return;
            delivery.Target.Waiting = false;
            records[delivery.Target.Id] = delivery.Target;
        }
    }
}
