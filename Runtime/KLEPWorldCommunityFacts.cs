using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Community
{
    public enum KLEPWorldFactKind { Outcome, CapabilityGap }

    /// <summary>A deliberately small disclosure. No member profile, route review,
    /// score, intention, private context, or provider data belongs here.</summary>
    public sealed class KLEPWorldFact
    {
        public KLEPWorldFactKind Kind { get; }
        public string EventId { get; }
        public string Topic { get; }
        public long Tick { get; }
        public bool? Successful { get; }
        public string Community { get; }

        internal KLEPWorldFact(KLEPWorldFactKind kind, string eventId, string topic, long tick,
            bool? success, string community)
        {
            if (tick < 0 || !Enum.IsDefined(typeof(KLEPWorldFactKind), kind) ||
                (kind == KLEPWorldFactKind.Outcome) != success.HasValue)
                throw new ArgumentException("Invalid World observation.");
            Kind = kind;
            EventId = KLEPContract.Name(eventId);
            Topic = KLEPContract.Name(topic);
            Tick = tick;
            Successful = success;
            Community = KLEPContract.Name(community);
        }
    }

    public sealed partial class KLEPWorldNeuron
    {
        public const int MaxCommunityFacts = 512;
        // No allocation with the feature disabled or before an admitted disclosure.
        private Dictionary<(KLEPWorldFactKind, string), KLEPWorldFact> communityFacts;

        /// <summary>Trusted host view of already disclosed historical facts. A fact
        /// does not establish permission, modify a member, or create a World request.</summary>
        public IReadOnlyList<KLEPWorldFact> AdministrativeCommunityFacts => communityFacts == null ?
            Array.Empty<KLEPWorldFact>() : communityFacts.Values.OrderBy(f => f.Tick)
                .ThenBy(f => f.Kind).ThenBy(f => f.EventId, StringComparer.Ordinal).ToArray();

        private bool MayReport(string community, KLEPNeuron reporter, KLEPCommunityRight additional)
        {
            var roster = Catalogue.Roster;
            return roster != null && Active(reporter) && roster.IsBound(reporter.StableId, reporter) &&
                roster.AllowsAt(community, reporter.StableId,
                    additional | KLEPCommunityRight.Report | KLEPCommunityRight.Propagate, Now);
        }

        private bool Admit(KLEPNeuron reporter, KLEPWorldFact fact)
        {
            if (!policy.MayDisclose(reporter.StableId, fact.Community, fact)) return false;
            // Different observers of the same physical event share the host's
            // world-wide stable event identity. Never overwrite first attribution.
            var key = (fact.Kind, fact.EventId);
            if (communityFacts == null) communityFacts = new();
            if (communityFacts.Count >= MaxCommunityFacts || communityFacts.ContainsKey(key)) return false;
            communityFacts.Add(key, fact);
            return true;
        }

        /// <summary>Host attests to an actually settled physical result. The event
        /// ID must be canonical across every observer of that same occurrence.</summary>
        public bool ReportOutcome(string community, KLEPNeuron reporter, string eventId, string topic,
            long tick, bool successful)
        {
            if (!BookFormat.Valid(eventId) || !BookFormat.Valid(topic) || tick != Now ||
                !BookFormat.Valid(community) || !MayReport(community, reporter, KLEPCommunityRight.None))
                return false;
            return Admit(reporter, new KLEPWorldFact(KLEPWorldFactKind.Outcome, eventId,
                topic, tick, successful, community));
        }

        /// <summary>Forward only a retained, explicitly classified collective settlement
        /// from this world's own roster. Never forward the constituent observations.</summary>
        public bool ReportOutcome(KLEPCommunityObserver observer, KLEPNeuron reporter, string eventId)
        {
            if (observer == null || !ReferenceEquals(observer.Roster, Catalogue.Roster) ||
                !BookFormat.Valid(eventId) || !MayReport(observer.Id, reporter, KLEPCommunityRight.Observe) ||
                !observer.TryGetCollectiveObservation(eventId, KLEPCommunityStage.Settled, out var fact) ||
                !fact.Successful.HasValue) return false;
            if (!BookFormat.Valid(fact.Option) || fact.Tick < 0 || fact.Tick > Now) return false;
            return Admit(reporter, new KLEPWorldFact(KLEPWorldFactKind.Outcome, eventId,
                fact.Option, fact.Tick, fact.Successful.Value, observer.Id));
        }

        /// <summary>Disclose a functional gap after current legitimate, voluntary, ordinary
        /// search exhaustion and exact design approval. This is separate from Ask.</summary>
        public bool ReportGap(string community, string eventId, KLEPNeed need)
        {
            if (need == null || !BookFormat.Valid(eventId) || !BookFormat.Valid(community) ||
                !MayReport(community, need.Requester, KLEPCommunityRight.None) ||
                need.Contract.Prompt.PrivateContext != null || !policy.Current(need.Contract) ||
                !policy.Permitted(need.Owner, need.Contract) ||
                need.Contract.Reach == KLEPReach.Requester ||
                (need.Contract.Reach == KLEPReach.Communities && !need.Contract.Audience.Contains(community)))
                return false;
            var review = policy.Review(need, Now);
            if (review == null || !review.Exhausted || !policy.Approve(need, review, Now) ||
                !Catalogue.DependenciesAllowed(need.Contract, need.Owner,
                    KLEPCommunityRight.Report | KLEPCommunityRight.Propagate, need.Requester)) return false;
            return Admit(need.Requester, new KLEPWorldFact(KLEPWorldFactKind.CapabilityGap, eventId,
                need.Contract.Prompt.Ability, Now, null, community));
        }

        /// <summary>Separate bounded companion to the unchanged World checkpoint.
        /// Save and restore alongside the world at the same game tick.</summary>
        public byte[] SaveCommunityFacts() => BookFormat.Save(19, w =>
        {
            w.Write(World);
            w.Write(Now);
            var facts = AdministrativeCommunityFacts;
            w.Write(facts.Count);
            foreach (var fact in facts)
            {
                w.Write((byte)fact.Kind);
                w.Write(fact.EventId);
                w.Write(fact.Topic);
                w.Write(fact.Tick);
                if (fact.Kind == KLEPWorldFactKind.Outcome) w.Write(fact.Successful.Value);
                w.Write(fact.Community);
            }
        });

        public void RestoreCommunityFacts(byte[] checkpoint)
        {
            if (Catalogue.Roster == null || communityFacts?.Count > 0)
                throw new InvalidOperationException("Restore into an empty, roster-enabled world.");
            var restored = BookFormat.Load(checkpoint, 19, r =>
            {
                if (BookFormat.Name(r) != World || r.ReadInt64() != Now)
                    throw new InvalidDataException("Community facts belong to a different world or checkpoint.");
                int count = r.ReadInt32();
                if (count < 0 || count > MaxCommunityFacts) throw new InvalidDataException("Invalid fact count.");
                var facts = new Dictionary<(KLEPWorldFactKind, string), KLEPWorldFact>();
                for (int i = 0; i < count; i++)
                {
                    var kind = (KLEPWorldFactKind)r.ReadByte();
                    string id = BookFormat.Name(r), topic = BookFormat.Name(r);
                    long tick = r.ReadInt64();
                    bool? success = kind == KLEPWorldFactKind.Outcome ? r.ReadBoolean() : (bool?)null;
                    var fact = new KLEPWorldFact(kind, id, topic, tick, success, BookFormat.Name(r));
                    if (tick > Now || !facts.TryAdd((kind, id), fact))
                        throw new InvalidDataException("Invalid or duplicate community fact.");
                }
                return facts;
            });
            communityFacts = restored;
        }
    }
}
