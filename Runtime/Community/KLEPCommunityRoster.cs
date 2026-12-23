using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Community
{
    [Flags]
    public enum KLEPCommunityRight
    {
        None = 0, Observe = 1, Catalogue = 2, Propagate = 4, Teach = 8, Use = 16, Report = 32,
        All = Observe | Catalogue | Propagate | Teach | Use | Report
    }

    /// <summary>Explicit host-owned live memberships shared across Community and World purposes.
    /// Stable owner IDs are never inferred from roles, names, proximity or shared work.</summary>
    public sealed class KLEPCommunityRoster
    {
        private const int Limit = 4096;
        private static readonly KLEPCommunityRight[] Purposes = {
            KLEPCommunityRight.Observe, KLEPCommunityRight.Catalogue, KLEPCommunityRight.Propagate,
            KLEPCommunityRight.Teach, KLEPCommunityRight.Use, KLEPCommunityRight.Report
        };
        private readonly Dictionary<string, KLEPNeuron> owners = new(StringComparer.Ordinal);
        private readonly Dictionary<(string Community, string Owner), Membership> memberships = new();
        private long revision;

        internal sealed class Membership
        {
            internal string Role, Token;
            internal KLEPCommunityRight Rights;
            internal long JoinedAt, ChangedAt, Revision;
            internal readonly long[] GrantedAt = new long[Purposes.Length];

            internal void UpdateRights(KLEPCommunityRight rights, long tick, bool newTenure)
            {
                if (newTenure) JoinedAt = tick;
                for (int i = 0; i < Purposes.Length; i++)
                    if (newTenure || ((Rights ^ rights) & Purposes[i]) != 0) GrantedAt[i] = tick;
                Rights = rights;
                ChangedAt = tick;
            }
        }

        private static bool Active(KLEPNeuron neuron)
        {
            if (neuron == null) return false;
            try { neuron.EnsureActive(); return true; }
            catch (ObjectDisposedException) { return false; }
        }

        public bool Bind(string ownerId, KLEPNeuron neuron)
        {
            if (!BookFormat.Valid(ownerId) || !Active(neuron)) return false;
            if (owners.TryGetValue(ownerId, out var existing)) return ReferenceEquals(existing, neuron);
            if (owners.Count >= Limit || owners.Values.Any(n => ReferenceEquals(n, neuron))) return false;
            owners.Add(ownerId, neuron);
            return true;
        }

        public bool IsBound(string ownerId, KLEPNeuron neuron) =>
            ownerId != null && owners.TryGetValue(ownerId, out var bound) && ReferenceEquals(bound, neuron) && Active(bound);

        /// <summary>Unbind after all memberships have been explicitly ended. A restored instance may bind the same owner ID.</summary>
        public bool Unbind(string ownerId) => ownerId != null &&
            !memberships.Keys.Any(k => k.Owner == ownerId) && owners.Remove(ownerId);

        public bool Join(string communityId, string ownerId, string role, KLEPCommunityRight rights, long tick = 0, string membershipToken = null)
        {
            if (!BookFormat.Valid(communityId) || !BookFormat.Valid(ownerId) || !BookFormat.Valid(role) || tick < 0 ||
                (membershipToken != null && !BookFormat.Valid(membershipToken)) || (rights & ~KLEPCommunityRight.All) != 0 || !owners.TryGetValue(ownerId, out var neuron) || !Active(neuron)) return false;
            var key = (communityId, ownerId);
            if (memberships.Any(p => p.Key.Community == communityId && p.Key.Owner != ownerId && p.Value.Role == role)) return false;
            if (memberships.TryGetValue(key, out var existing))
            {
                if (tick < existing.ChangedAt) return false;
                if (existing.Role == role && membershipToken != null && membershipToken != existing.Token) return false;
                if (existing.Role == role && existing.Rights == rights) return true;
                bool newTenure = existing.Role != role;
                if (newTenure)
                {
                    if (membershipToken == existing.Token) return false;
                    existing.Role = role;
                    existing.Token = membershipToken ?? Guid.NewGuid().ToString("N");
                    existing.Revision = checked(++revision);
                }
                existing.UpdateRights(rights, tick, newTenure);
                return true;
            }
            if (memberships.Count >= Limit) return false;
            var member = new Membership { Role = role, Token = membershipToken ?? Guid.NewGuid().ToString("N"), Revision = checked(++revision) };
            member.UpdateRights(rights, tick, true);
            memberships.Add(key, member);
            return true;
        }

        public bool Leave(string communityId, string ownerId) => memberships.Remove((communityId, ownerId));

        internal Membership Current(string communityId, string ownerId) => ownerId != null &&
            owners.TryGetValue(ownerId, out var neuron) && Active(neuron) &&
            memberships.TryGetValue((communityId, ownerId), out var member) ? member : null;

        public bool Allows(string communityId, string ownerId, KLEPCommunityRight right)
        {
            var member = Current(communityId, ownerId);
            return member != null && (right & ~KLEPCommunityRight.All) == 0 && (member.Rights & right) == right;
        }

        public bool AllowsAt(string communityId, string ownerId, KLEPCommunityRight right, long eventTick)
        {
            var member = Current(communityId, ownerId);
            if (member == null || (right & ~KLEPCommunityRight.All) != 0 || (member.Rights & right) != right || eventTick < member.JoinedAt)
                return false;
            for (int i = 0; i < Purposes.Length; i++)
                if ((right & Purposes[i]) != 0 && eventTick < member.GrantedAt[i]) return false;
            return true;
        }

        public string MembershipToken(string communityId, string ownerId) => Current(communityId, ownerId)?.Token;

        public string Role(string communityId, string ownerId) => Current(communityId, ownerId)?.Role;

        public IReadOnlyList<string> Members(string communityId) => Array.AsReadOnly(memberships.Keys
            .Where(k => k.Community == communityId && Current(communityId, k.Owner) != null)
            .Select(k => k.Owner).OrderBy(id => id, StringComparer.Ordinal).ToArray());
    }
}

