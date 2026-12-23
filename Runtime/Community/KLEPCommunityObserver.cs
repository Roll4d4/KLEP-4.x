using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Community
{
    /// <summary>Passive opt-in observer of permitted member reports. The live Neurons are identity tokens only.
    /// Use a distinct aggregate observer for the group-only information condition.</summary>
    public sealed class KLEPCommunityObserver
    {
        private readonly CommunityInference inference;
        private readonly Func<KLEPCommunityObservation, bool> policy;
        private readonly Dictionary<string, CommunityHistory> histories = new(StringComparer.Ordinal);
        private CommunityHistory collective = new();
        private CommunityEventWindow window = new();
        private readonly int capacity;
        private readonly bool retainDeparted;
        private long lastObserved = -1, lastForecast = -1;
        public string Id { get; }
        public KLEPCommunityRoster Roster { get; }

        public KLEPCommunityObserver(string communityId, KLEPCommunityRoster roster,
            Func<KLEPCommunityObservation, bool> observationPolicy, IEnumerable<KLEPCommunityOption> options,
            int capacity = 128, bool retainDepartedEvidence = false)
        {
            if (!BookFormat.Valid(communityId) || capacity < 1 || capacity > CommunityHistory.MaxCapacity)
                throw new ArgumentException("Invalid community observer bounds or identity.");
            Id = communityId; Roster = roster ?? throw new ArgumentNullException(nameof(roster));
            policy = observationPolicy ?? throw new ArgumentNullException(nameof(observationPolicy));
            inference = new CommunityInference(options); this.capacity = capacity; retainDeparted = retainDepartedEvidence;
        }

        // The current policy is applied on admission, recall, administrative readback and save.
        private void Synchronize()
        {
            foreach (var pair in histories.ToArray())
            {
                var member = Roster.Current(Id, pair.Key);
                if (!retainDeparted && (member == null || member.Revision != pair.Value.Revision)) histories.Remove(pair.Key);
                else
                {
                    pair.Value.Filter(row => policy(row.Fact));
                    pair.Value.SynchronizeForecastMembership(member);
                }
            }
            collective.Filter(row => policy(row.Fact) && (retainDeparted ||
                (Roster.Current(Id, row.Fact.SourceId) is KLEPCommunityRoster.Membership source && source.Revision == row.Revision && source.Role == row.Role && source.Token == row.Token)));
        }

        private int Bytes => collective.Bytes + histories.Values.Sum(h => h.Bytes);
        private bool Accept(KLEPNeuron source, KLEPCommunityObservation fact, string subject)
        {
            return fact != null && fact.SubjectId == subject && fact.Tick >= lastObserved && fact.Tick >= lastForecast &&
                Roster.IsBound(fact.SourceId, source) && Roster.AllowsAt(Id, fact.SourceId, KLEPCommunityRight.Observe, fact.Tick);
        }

        public bool ObserveMember(KLEPNeuron source, KLEPCommunityObservation fact)
        {
            if (fact == null || !Accept(source, fact, fact.SourceId) || !window.CanAdmit(fact, false)) return false;
            Synchronize();
            var member = Roster.Current(Id, fact.SourceId);
            if (member == null) return false;
            bool exists = histories.TryGetValue(fact.SourceId, out var history);
            if (!exists)
            {
                if (histories.Count >= CommunityHistory.MaxMembers) return false;
                history = new CommunityHistory();
            }
            var row = new CommunityHistory.Row(fact, member.Role, member.Token) { Revision = member.Revision };
            if (!policy(row.Fact) || !history.CanAdd(row, capacity, CommunityHistory.MaxBytes - Bytes)) return false;
            history.Add(row, capacity);
            history.Revision = member.Revision;
            if (!exists) histories.Add(fact.SourceId, history);
            lastObserved = fact.Tick;
            window.Admit(fact, false);
            return true;
        }

        /// <summary>Independent collective evidence. Member reports are never implicitly aggregated here.</summary>
        public bool ObserveCollective(string reportingOwnerId, KLEPNeuron source, KLEPCommunityObservation fact)
        {
            if (fact == null || fact.SourceId != reportingOwnerId || !Accept(source, fact, Id) || !window.CanAdmit(fact, true)) return false;
            Synchronize();
            var member = Roster.Current(Id, reportingOwnerId);
            if (member == null) return false;
            var row = new CommunityHistory.Row(fact, member.Role, member.Token) { Revision = member.Revision };
            if (!policy(row.Fact) || !collective.CanAdd(row, capacity, CommunityHistory.MaxBytes - Bytes)) return false;
            collective.Add(row, capacity);
            lastObserved = fact.Tick;
            window.Admit(fact, true);
            return true;
        }

        public bool TryGetCollectiveObservation(string eventId, KLEPCommunityStage stage, out KLEPCommunityObservation fact)
        {
            Synchronize();
            fact = collective.Rows.FirstOrDefault(row => row.Fact.EventId == eventId && row.Fact.Stage == stage)?.Fact;
            return fact != null;
        }

        /// <summary>Administrative view for the trusted designer. No member Neuron receives this history.</summary>
        public IReadOnlyList<KLEPCommunityObservation> MemberObservations(string ownerId)
        {
            Synchronize();
            return Array.AsReadOnly(histories.TryGetValue(ownerId, out var history)
                ? history.Rows.Select(row => row.Fact).ToArray() : Array.Empty<KLEPCommunityObservation>());
        }
        public IReadOnlyList<KLEPCommunityObservation> CollectiveObservations()
        {
            Synchronize();
            return Array.AsReadOnly(collective.Rows.Select(row => row.Fact).ToArray());
        }
        public bool ForgetMember(string ownerId) => ownerId != null && histories.Remove(ownerId);
        public void ForgetCollective() => collective = new CommunityHistory();

        private void CheckForecastTime(long tick)
        {
            if (tick <= lastObserved || tick < lastForecast || tick < 0)
                throw new InvalidOperationException("Forecast must precede this tick's observed actions.");
        }
        private KLEPCommunityMemberForecast Estimate(string ownerId, KLEPCommunitySituation situation, long tick)
        {
            if (situation == null || !Roster.AllowsAt(Id, ownerId, KLEPCommunityRight.Observe, tick))
            {
                if (ownerId != null && histories.TryGetValue(ownerId, out var denied)) denied.ClearForecast();
                return null;
            }
            if (!histories.TryGetValue(ownerId, out var history))
                return inference.Forecast(Enumerable.Empty<KLEPCommunityObservation>(), situation, tick);
            var member = Roster.Current(Id, ownerId);
            history.SynchronizeForecastMembership(member);
            return inference.Forecast(history.Rows.Where(row => row.Role == member.Role).Select(row => row.Fact), situation, tick,
                history.ForecastMemo);
        }
        public KLEPCommunityMemberForecast ForecastMember(string ownerId, KLEPCommunitySituation situation, long tick)
        {
            CheckForecastTime(tick); Synchronize();
            var estimate = Estimate(ownerId, situation, tick);
            lastForecast = tick;
            return estimate;
        }

        // Length prefix avoids any ambiguity between host-authored slot and category names.
        public static string ExpectedKey(string role, string option)
        {
            if (!BookFormat.Valid(role) || !BookFormat.Valid(option)) throw new ArgumentException("Invalid expected key.");
            return FormattableString.Invariant($"{KLEPCommunitySituation.Expected}{role.Length}:{role}{option}");
        }
        private sealed class JointKeys : IKLEPLockKeySource
        {
            private readonly KLEPCommunitySituation shared;
            private readonly HashSet<string> expectations;
            internal JointKeys(KLEPCommunitySituation shared, HashSet<string> expectations)
            { this.shared = shared; this.expectations = expectations; }
            public bool Contains(string key) => shared.Contains(key) || expectations.Contains(key);
        }

        public KLEPCommunityForecast Forecast(IReadOnlyDictionary<string, KLEPCommunitySituation> memberSituations,
            KLEPCommunitySituation sharedSituation, long tick, IEnumerable<KLEPCommunityJointRequirement> requirements)
        {
            CheckForecastTime(tick);
            if (memberSituations == null || sharedSituation == null || requirements == null) throw new ArgumentNullException();
            var members = Roster.Members(Id);
            var rules = requirements.Take(65).ToArray();
            if (members.Count > CommunityHistory.MaxMembers || rules.Length > 64 || rules.Any(r => r == null) ||
                rules.Select(r => r.Id).Distinct(StringComparer.Ordinal).Count() != rules.Length)
                throw new ArgumentException("Exceeded forecast member or rule bounds.");
            Synchronize();
            var estimates = new Dictionary<string, KLEPCommunityMemberForecast>(StringComparer.Ordinal);
            var expectations = new HashSet<string>(StringComparer.Ordinal);
            foreach (string ownerId in members)
            {
                memberSituations.TryGetValue(ownerId, out var situation);
                var estimate = Estimate(ownerId, situation, tick);
                estimates.Add(ownerId, estimate);
                if (estimate?.Selected != null) expectations.Add(ExpectedKey(Roster.Role(Id, ownerId), estimate.Selected));
            }
            var keys = new JointKeys(sharedSituation, expectations);
            var joints = new Dictionary<string, KLEPCommunityJointForecast>(StringComparer.Ordinal);
            bool complete = members.Count != 0 && estimates.Values.All(m => m?.Selected != null);
            foreach (var rule in rules)
            {
                bool? attempt = complete ? rule.Attempt.Evaluate(keys).IsSatisfied : (bool?)null;
                bool? feasible = complete ? attempt.Value && rule.Physical.Evaluate(keys).IsSatisfied : (bool?)null;
                joints.Add(rule.Id, new KLEPCommunityJointForecast(attempt, feasible));
            }
            lastForecast = tick;
            return new KLEPCommunityForecast(tick, estimates, joints);
        }

        public byte[] Save()
        {
            Synchronize();
            return BookFormat.Save(16, w =>
            {
                w.Write(Id); w.Write(capacity); w.Write(lastObserved); w.Write(lastForecast);
                window.Write(w);
                var priority = inference.Priority;
                w.Write(priority.Length); foreach (string option in priority) w.Write(option);
                w.Write(histories.Count);
                foreach (var pair in histories.OrderBy(p => p.Key, StringComparer.Ordinal)) { w.Write(pair.Key); pair.Value.Write(w); }
                collective.Write(w);
            });
        }

        public static KLEPCommunityObserver Load(byte[] data, string communityId, KLEPCommunityRoster roster,
            Func<KLEPCommunityObservation, bool> observationPolicy, IEnumerable<KLEPCommunityOption> options,
            bool retainDepartedEvidence = false) => BookFormat.Load(data, 16, r =>
        {
            if (BookFormat.Name(r) != communityId) throw new InvalidDataException("Wrong community observation owner.");
            var result = new KLEPCommunityObserver(communityId, roster, observationPolicy, options, r.ReadInt32(), retainDepartedEvidence);
            result.lastObserved = r.ReadInt64(); result.lastForecast = r.ReadInt64();
            if (result.lastObserved < -1 || result.lastForecast < -1) throw new InvalidDataException("Invalid observation clock.");
            result.window = CommunityEventWindow.Read(r, result.lastObserved);
            var menu = new string[CommunityHistory.Count(r, 64)];
            for (int i = 0; i < menu.Length; i++) menu[i] = BookFormat.Name(r);
            if (!menu.SequenceEqual(result.inference.Priority)) throw new InvalidDataException("Changed observation vocabulary.");
            int count = CommunityHistory.Count(r, CommunityHistory.MaxMembers), bytes = 0;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                string owner = BookFormat.Name(r);
                if (!seen.Add(owner)) throw new InvalidDataException("Duplicate observation owner.");
                var history = CommunityHistory.Read(r, result.capacity, CommunityHistory.MaxBytes - bytes,
                    row => row.Fact.SubjectId == owner && row.Fact.SourceId == owner && row.Fact.Tick <= result.lastObserved);
                bytes += history.Bytes;
                var member = roster.Current(communityId, owner);
                if (member == null && !retainDepartedEvidence) continue;
                history.Filter(row => observationPolicy(row.Fact) && (retainDepartedEvidence || (row.Role == member.Role && row.Token == member.Token)));
                history.Revision = member?.Revision ?? 0;
                result.histories.Add(owner, history);
            }
            result.collective = CommunityHistory.Read(r, result.capacity, CommunityHistory.MaxBytes - bytes,
                row => row.Fact.SubjectId == communityId && row.Fact.Tick <= result.lastObserved);
            foreach (var row in result.collective.Rows)
                row.Revision = roster.Current(communityId, row.Fact.SourceId)?.Revision ?? 0;
            result.Synchronize();
            return result;
        });
    }
}
