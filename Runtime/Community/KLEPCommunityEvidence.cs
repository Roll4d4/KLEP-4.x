using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Community
{
    public enum KLEPCommunityStage
    {
        Eligibility, IntendedContribution, JointAttempt, Command, Execution, Settled, Reuse, Refused, CapabilityGap
    }

    /// <summary>The host's permitted current public cues and observable Keys.</summary>
    public sealed class KLEPCommunitySituation : IKLEPLockKeySource
    {
        internal const string Cue = "community.observation.cue", Receipt = "community.observation.receipt";
        internal const string Expected = "community.observation.expect/";
        private readonly HashSet<string> keys;
        public KLEPKeyPayload Board { get; }
        public IReadOnlyList<string> AvailableKeys { get; }

        public KLEPCommunitySituation(KLEPKeyPayload board, IEnumerable<string> availableKeys = null)
        {
            Board = board ?? throw new ArgumentNullException(nameof(board));
            if (board.Count > 32 || board.Fields.Any(f => !BookFormat.Valid(f.Name) ||
                (f.Value.TryGetText(out var text) && text.Length > 256))) throw new ArgumentException("Public cue is too large.");
            var values = (availableKeys ?? Array.Empty<string>()).Take(65).ToArray();
            if (values.Length > 64 || values.Any(k => !BookFormat.Valid(k) || k == Cue || k == Receipt ||
                k.StartsWith(Expected, StringComparison.Ordinal))) throw new ArgumentException("Invalid public Keys.");
            keys = new HashSet<string>(values, StringComparer.Ordinal);
            AvailableKeys = Array.AsReadOnly(keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        }
        public bool Contains(string stableKeyId) => stableKeyId == Cue || keys.Contains(stableKeyId);
    }

    /// <summary>An already observed host report. Stage and provenance are independent of the learned category.</summary>
    public sealed class KLEPCommunityObservation
    {
        public string EventId { get; }
        public long Tick { get; }
        public string SourceId { get; }
        public string SubjectId { get; }
        public string Option { get; }
        public float? Satisfaction { get; }
        public KLEPCommunitySituation Situation { get; }
        public string Completed { get; }
        public KLEPCommunityStage Stage { get; }
        public bool? Successful { get; }
        public string ObservedRole { get; private set; }
        public string MembershipToken { get; private set; }

        internal KLEPCommunityObservation WithRole(string role, string token) => new KLEPCommunityObservation(EventId, Tick, SourceId, SubjectId,
            Option, Satisfaction, Situation, Completed, Stage, Successful) { ObservedRole = role, MembershipToken = token };

        public KLEPCommunityObservation(string eventId, long tick, string sourceId, string subjectId, string option,
            float? satisfaction, KLEPCommunitySituation situation, string completed,
            KLEPCommunityStage stage = KLEPCommunityStage.Settled, bool? successful = null)
        {
            if (!BookFormat.Valid(eventId) || tick < 0 || !BookFormat.Valid(sourceId) || !BookFormat.Valid(subjectId) ||
                !BookFormat.Valid(option) || (completed != null && !BookFormat.Valid(completed)) ||
                (satisfaction.HasValue && (float.IsNaN(satisfaction.Value) || satisfaction < 0 || satisfaction > 1)) ||
                !Enum.IsDefined(typeof(KLEPCommunityStage), stage)) throw new ArgumentException("Invalid community observation.");
            EventId = eventId; Tick = tick; SourceId = sourceId; SubjectId = subjectId; Option = option;
            Satisfaction = satisfaction; Situation = situation ?? throw new ArgumentNullException(nameof(situation));
            Completed = completed; Stage = stage; Successful = successful;
        }
    }

    public sealed class KLEPCommunityOption
    {
        public string Id { get; }
        public IReadOnlyList<KLEPLock> Locks { get; }
        public KLEPCommunityOption(string id, params KLEPLock[] locks)
        {
            if (!BookFormat.Valid(id) || locks == null || locks.Length > 64 || locks.Any(l => l == null))
                throw new ArgumentException("Invalid community option.");
            Id = id; Locks = Array.AsReadOnly(locks.Select(l => new KLEPLock(l.StableId, l.DisplayName, l.Expression)).ToArray());
        }
    }

    public sealed class KLEPCommunityCandidate
    {
        public string Option { get; }
        public bool Eligible { get; }
        public float? Score { get; }
        internal KLEPCommunityCandidate(string option, bool eligible, float? score)
        { Option = option; Eligible = eligible; Score = score; }
    }

    public sealed class KLEPCommunityMemberForecast
    {
        public string Selected { get; }
        public int EvidenceCount { get; }
        public long Tick { get; }
        public IReadOnlyList<KLEPCommunityCandidate> Candidates { get; }
        internal KLEPCommunityMemberForecast(string selected, int evidenceCount, long tick, KLEPCommunityCandidate[] candidates)
        { Selected = selected; EvidenceCount = evidenceCount; Tick = tick; Candidates = Array.AsReadOnly(candidates); }
    }

    /// <summary>The host supplies both rules. No physical work is simulated by this forecast.</summary>
    public sealed class KLEPCommunityJointRequirement
    {
        public string Id { get; }
        public KLEPLock Attempt { get; }
        public KLEPLock Physical { get; }
        public KLEPCommunityJointRequirement(string id, KLEPLock attempt, KLEPLock physical)
        {
            if (!BookFormat.Valid(id)) throw new ArgumentException("Invalid joint requirement.");
            Id = id; Attempt = attempt ?? throw new ArgumentNullException(nameof(attempt));
            Physical = physical ?? throw new ArgumentNullException(nameof(physical));
        }
    }

    public sealed class KLEPCommunityJointForecast
    {
        public bool? Attempt { get; }
        public bool? Feasible { get; }
        internal KLEPCommunityJointForecast(bool? attempt, bool? feasible) { Attempt = attempt; Feasible = feasible; }
    }

    public sealed class KLEPCommunityForecast
    {
        public long Tick { get; }
        public IReadOnlyDictionary<string, KLEPCommunityMemberForecast> Members { get; }
        public IReadOnlyDictionary<string, KLEPCommunityJointForecast> Joints { get; }
        internal KLEPCommunityForecast(long tick, Dictionary<string, KLEPCommunityMemberForecast> members,
            Dictionary<string, KLEPCommunityJointForecast> joints)
        {
            Tick = tick;
            Members = new System.Collections.ObjectModel.ReadOnlyDictionary<string, KLEPCommunityMemberForecast>(members);
            Joints = new System.Collections.ObjectModel.ReadOnlyDictionary<string, KLEPCommunityJointForecast>(joints);
        }
    }
}
