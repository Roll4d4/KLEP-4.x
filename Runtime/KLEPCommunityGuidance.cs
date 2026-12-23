using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep
{
    public sealed class KLEPCommunityAdjustment
    {
        public string Action { get; }
        public string Lock { get; }
        public float Amount { get; }

        public KLEPCommunityAdjustment(string action, string lockId, float amount)
        {
            if (string.IsNullOrWhiteSpace(action) || string.IsNullOrWhiteSpace(lockId) ||
                float.IsNaN(amount) || float.IsInfinity(amount))
                throw new ArgumentException("Supply an action, Lock and finite signed adjustment.");
            Action = action;
            Lock = lockId;
            Amount = amount;
        }
    }

    public enum KLEPCommunityDeliveryStatus
    {
        Received, WrongRecipient, WrongScope, Expired, AlreadyReceived, InactiveIssuer, Refused
    }

    public sealed class KLEPCommunityMessage
    {
        internal readonly KLEPCharacter Origin, Recipient;
        internal readonly object Window;
        internal bool Received;
        public string Source => Origin.Neuron.StableId;
        public string Target => Recipient.Neuron.StableId;
        public string Scope { get; }
        public string IssuingAction { get; }
        public long IssuedAt { get; }
        public long ExpiresAfter { get; }
        public IReadOnlyList<KLEPCommunityAdjustment> Adjustments { get; }

        internal KLEPCommunityMessage(KLEPCharacter origin, KLEPCharacter target, object window,
            string scope, string action, long issuedAt, long expiresAfter, KLEPCommunityAdjustment[] adjustments)
        {
            Origin = origin;
            Recipient = target;
            Window = window;
            Scope = scope;
            IssuingAction = action;
            IssuedAt = issuedAt;
            ExpiresAfter = expiresAfter;
            Adjustments = Array.AsReadOnly(adjustments);
        }
    }

    public sealed class KLEPCommunityGuidanceTrace
    {
        public KLEPCommunityMessage Message { get; }
        public string Status { get; }
        public IReadOnlyList<KLEPCommunityAdjustment> Applied { get; }

        internal KLEPCommunityGuidanceTrace(KLEPCommunityMessage message, string status,
            List<KLEPCommunityAdjustment> applied)
        {
            Message = message;
            Status = status;
            Applied = applied.AsReadOnly();
        }
    }

    public sealed partial class KLEPCharacter
    {
        public const int MaxCommunityAdjustments = 16;
        public const int MaxCommunityLifetime = 16;
        private HashSet<string> communityIssuingActions;
        private KLEPDecisionTrace communityIssueDecision;
        private bool issuedCommunityMessage;
        private CommunityWindow communityWindow;
        private KLEPCommunityMessage pendingCommunityMessage;

        private sealed class CommunityWindow
        {
            internal string Scope;
            internal KLEPCharacter Issuer;
            internal long Expires;
            internal float Limit;
        }

        public KLEPCommunityGuidanceTrace CommunityGuidance { get; private set; }

        private void EnsureBetweenFeatureDecisions()
        {
            Neuron.EnsureActive();
            if (stepping || Agent.IsEvaluatingDecision)
                throw new InvalidOperationException("Configure or communicate between decisions.");
        }

        /// <summary>Declare which actual completed actions may issue a message. Silence is omitted.</summary>
        public void SetCommunityGuidanceIssuer(params string[] actions)
        {
            EnsureBetweenFeatureDecisions();
            if (actions == null || actions.Length > MaxCommunityAdjustments ||
                actions.Any(string.IsNullOrWhiteSpace) || actions.Distinct(StringComparer.Ordinal).Count() != actions.Length)
                throw new ArgumentException("Supply distinct permitted issuing actions.");
            communityIssuingActions = actions.Length == 0 ? null : new HashSet<string>(actions, StringComparer.Ordinal);
            communityIssueDecision = null;
            issuedCommunityMessage = false;
        }

        /// <summary>Opt in to one scoped message from a specific live issuer. Opens a fresh delivery window.</summary>
        public void OpenCommunityGuidance(string scope, KLEPCharacter issuer, float maxAbsoluteAdjustment,
            int lifetime = 1)
        {
            EnsureBetweenFeatureDecisions();
            if (issuer == null || issuer.Neuron.StableId == Neuron.StableId || string.IsNullOrWhiteSpace(scope) ||
                float.IsNaN(maxAbsoluteAdjustment) || float.IsInfinity(maxAbsoluteAdjustment) ||
                maxAbsoluteAdjustment <= 0 || lifetime < 1 || lifetime > MaxCommunityLifetime)
                throw new ArgumentException("Supply an independent issuer, scope, positive limit and bounded lifetime.");
            issuer.EnsureBetweenFeatureDecisions();
            communityWindow = new CommunityWindow { Scope = scope, Issuer = issuer,
                Expires = checked(Memory.Tick + lifetime), Limit = maxAbsoluteAdjustment };
            pendingCommunityMessage = null;
        }

        /// <summary>Refuse further use of this opportunity, including an already received message.</summary>
        public void CloseCommunityGuidance()
        {
            EnsureBetweenFeatureDecisions();
            communityWindow = null;
            pendingCommunityMessage = null;
        }

        /// <summary>Issue once from a permitted successful choice. The host pays for and transports the message.</summary>
        public KLEPCommunityMessage IssueCommunityGuidance(KLEPCharacter target, string scope,
            params KLEPCommunityAdjustment[] adjustments)
        {
            EnsureBetweenFeatureDecisions();
            if (target == null) throw new ArgumentNullException(nameof(target));
            target.EnsureBetweenFeatureDecisions();
            var decision = communityIssueDecision;
            string selected = decision?.SelectedExecutableId;
            if (issuedCommunityMessage || selected == null || communityIssuingActions == null ||
                !communityIssuingActions.Contains(selected) || decision.Fault != null ||
                !decision.Executions.Any(e => e.Kind == KLEPExecutableStepKind.Solo &&
                    e.ExecutableStableId == selected && e.State == KLEPExecutableState.Succeeded))
                throw new InvalidOperationException("A fresh completed issuing action is required.");
            var window = target.communityWindow;
            if (window == null || window.Issuer != this || window.Scope != scope || target.Memory.Tick >= window.Expires)
                throw new InvalidOperationException("No live addressed opportunity.");
            if (adjustments == null || adjustments.Length == 0 || adjustments.Length > MaxCommunityAdjustments ||
                adjustments.Any(a => a == null) ||
                adjustments.Select(a => (a.Action, a.Lock)).Distinct().Count() != adjustments.Length ||
                adjustments.Sum(a => Math.Abs((double)a.Amount)) > window.Limit)
                throw new ArgumentException("Provide distinct bounded Lock adjustments.");
            issuedCommunityMessage = true;
            return new KLEPCommunityMessage(this, target, window, scope, selected, decision.CycleIndex,
                window.Expires, adjustments.ToArray());
        }

        private static bool IsLive(KLEPCharacter actor)
        {
            try { actor.Neuron.EnsureActive(); return true; }
            catch (ObjectDisposedException) { return false; }
        }

        /// <summary>Accept a transported message once; never import another member's memory.</summary>
        public KLEPCommunityDeliveryStatus ReceiveCommunityGuidance(KLEPCommunityMessage message)
        {
            EnsureBetweenFeatureDecisions();
            if (message == null) throw new ArgumentNullException(nameof(message));
            if (message.Recipient != this) return KLEPCommunityDeliveryStatus.WrongRecipient;
            if (message.Received) return KLEPCommunityDeliveryStatus.AlreadyReceived;
            if (!IsLive(message.Origin)) return KLEPCommunityDeliveryStatus.InactiveIssuer;
            if (Memory.Tick >= message.ExpiresAfter) return KLEPCommunityDeliveryStatus.Expired;
            if (communityWindow == null) return KLEPCommunityDeliveryStatus.Refused;
            if (!ReferenceEquals(communityWindow, message.Window))
                return KLEPCommunityDeliveryStatus.WrongScope;
            if (pendingCommunityMessage != null) return KLEPCommunityDeliveryStatus.Refused;
            message.Received = true;
            pendingCommunityMessage = message;
            return KLEPCommunityDeliveryStatus.Received;
        }

        private void BeginCommunityDecision()
        {
            CommunityGuidance = null;
            communityIssueDecision = null;
            issuedCommunityMessage = false;
            if (communityWindow == null) return;
            if (Memory.Tick < communityWindow.Expires && IsLive(communityWindow.Issuer)) return;
            if (pendingCommunityMessage != null)
                CommunityGuidance = new KLEPCommunityGuidanceTrace(pendingCommunityMessage, "expired or inactive issuer",
                    new List<KLEPCommunityAdjustment>());
            communityWindow = null;
            pendingCommunityMessage = null;
        }

        private void CompleteCommunityDecision(KLEPDecisionTrace decision)
        {
            if (communityIssuingActions != null) communityIssueDecision = decision;
        }

        private void ApplyCommunityGuidance(KLEPKeySnapshot keys, List<CandidateEvaluation> candidates)
        {
            var message = pendingCommunityMessage;
            pendingCommunityMessage = null;
            communityWindow = null; // One opportunity, one application, even if every Lock is blocked.
            var applied = new List<KLEPCommunityAdjustment>();
            if (keys.Tick > message.ExpiresAfter || !IsLive(message.Origin))
            {
                CommunityGuidance = new KLEPCommunityGuidanceTrace(message, "expired or inactive issuer", applied);
                return;
            }
            for (int i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (!candidate.IsEligible || candidate.ScoreEvaluation == null) continue;
                var score = candidate.ScoreEvaluation;
                foreach (var adjustment in message.Adjustments)
                {
                    if (adjustment.Action != candidate.StableId || !score.Components.Any(c =>
                        c.SourceId == adjustment.Lock && (c.Kind == KLEPExecutableScoreComponentKind.ExecutionLock ||
                        c.Kind == KLEPExecutableScoreComponentKind.ValidationLock))) continue;
                    score = score.WithContribution(KLEPExecutableScoreComponentKind.ObserverInfluence,
                        "klep.community", adjustment.Amount, message.Source + "/" + message.Scope + "/" + adjustment.Lock);
                    applied.Add(adjustment);
                }
                candidates[i] = candidate.WithScore(score);
            }
            CommunityGuidance = new KLEPCommunityGuidanceTrace(message,
                applied.Count == 0 ? "no eligible matching Lock" : "applied", applied);
        }
    }
}
