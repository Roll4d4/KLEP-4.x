using System;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep
{
    /// <summary>A pre-decision estimate for one previously tried context.</summary>
    public readonly struct KLEPRetryValue
    {
        public KLEPTrialSummary Evidence { get; }
        public double AgedProbability { get; }
        public KLEPInspectionValue Value { get; }
        public bool WorthRetrying => Value.Net > 0;

        internal KLEPRetryValue(KLEPTrialSummary evidence, double aged, KLEPInspectionValue value)
        {
            Evidence = evidence;
            AgedProbability = aged;
            Value = value;
        }
    }

    /// <summary>Optional, personal budget gate for passive planning in one scope.
    /// No access to hidden results, no change to requested guidance or Agent confidence.</summary>
    public sealed class KLEPPlannerAttention
    {
        private const byte Format = 4;
        private readonly KLEPCharacter owner;
        public string Scope { get; }
        public double Threshold { get; }
        public double EstimatedLoss { get; private set; }
        public long LastTick { get; private set; }
        public long Observations { get; private set; }
        public bool ShouldPlan => EstimatedLoss > Threshold;

        public KLEPPlannerAttention(KLEPCharacter owner, string scope, double threshold, double initialLoss = .5)
        {
            this.owner = owner ?? throw new ArgumentNullException(nameof(owner));
            owner.Neuron.EnsureActive();
            if (!KLEPRetainedAssociation.Name(scope) || !KLEPRetainedAssociation.Name(owner.Neuron.StableId))
                throw new ArgumentException("Provide short, stable owner and scope identifiers.");
            Scope = scope;
            Threshold = Unit(threshold, nameof(threshold));
            EstimatedLoss = Unit(initialLoss, nameof(initialLoss));
        }

        private static double Unit(double n, string name) => n >= 0 && n <= 1
            ? n : throw new ArgumentOutOfRangeException(name);

        /// <summary>Settle once in opportunity order between ticks. Supply the normalized
        /// loss of the original proposal, or null if the evidence cannot judge it.</summary>
        public bool TryObserve(long tick, double? proposalLoss)
        {
            owner.Neuron.EnsureActive();
            if (owner.IsStepping || owner.Agent.IsEvaluatingDecision || tick <= LastTick || tick > owner.Memory.Tick)
                return false;
            if (proposalLoss.HasValue)
            {
                double loss = Unit(proposalLoss.Value, nameof(proposalLoss));
                EstimatedLoss = (2 * EstimatedLoss + loss) / 3;
                ++Observations;
            }
            LastTick = tick;
            return true;
        }

        /// <summary>Optional independent reason to recheck. The current yield estimate
        /// drifts toward .5 only for comparable passes. The saved estimate stays intact.
        /// A missing, retired, foreign or untried context abstains.</summary>
        public bool TryPriceRetry(KLEPRetainedAssociation association, KLEPKeyPayload fields,
            double retentionPerPass, double gainOnSuccess, double attemptCost, out KLEPRetryValue retry,
            double futureUses = 0)
        {
            retry = default;
            Unit(retentionPerPass, nameof(retentionPerPass));
            if (association == null || association.Scope != Scope ||
                !association.TryRead(owner, fields, out var evidence) || evidence.Trials == 0) return false;
            double aged = .5 + (evidence.ExpectedSuccess - .5) * Math.Pow(retentionPerPass, evidence.Skipped);
            var value = KLEPOpportunityValue.Inspection(aged, evidence.RepeatProbability,
                gainOnSuccess, attemptCost, futureUses);
            retry = new KLEPRetryValue(evidence, aged, value);
            return true;
        }

        /// <summary>Configure one read-only passive policy between decisions. A host may
        /// supply a cheaper alternative to projection when the loss estimate is low.
        /// Passing null for the alternative means observe only. Request-driven guidance
        /// still has priority. Replaces any previous passive policy on this Agent.</summary>
        public void SetPassiveGuidance(string sourceId, string version, float polish,
            Func<KLEPAgentTickTrace, string> plan, Func<KLEPAgentTickTrace, string> whenQuiet = null)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            owner.Neuron.EnsureActive();
            if (owner.IsStepping)
                throw new InvalidOperationException("Configure passive guidance between decisions.");
            owner.Agent.SetPassiveGuidance(sourceId, version, polish,
                proposal => ShouldPlan ? plan(proposal) : whenQuiet?.Invoke(proposal));
        }

        /// <summary>Save beside the matching character checkpoint. Delegates are host code.</summary>
        public byte[] Save() => BookFormat.Save(Format, w =>
        {
            w.Write(owner.Neuron.StableId);
            w.Write(Scope);
            w.Write(KLEPRetainedAssociation.Checkpoint(owner));
            w.Write(Threshold);
            w.Write(EstimatedLoss);
            w.Write(LastTick);
            w.Write(Observations);
        });

        public static KLEPPlannerAttention Load(KLEPCharacter owner, string scope, byte[] data) =>
            BookFormat.Load(data, Format, r =>
            {
                if (owner == null || r.ReadString() != owner.Neuron.StableId || r.ReadString() != scope ||
                    !r.ReadBytes(32).SequenceEqual(KLEPRetainedAssociation.Checkpoint(owner)))
                    throw new InvalidDataException("Mismatched attention owner, scope or checkpoint.");
                var state = new KLEPPlannerAttention(owner, scope, r.ReadDouble(), r.ReadDouble())
                {
                    LastTick = r.ReadInt64(),
                    Observations = r.ReadInt64()
                };
                if (state.LastTick < 0 || state.LastTick > owner.Memory.Tick ||
                    state.Observations < 0 || state.Observations > state.LastTick)
                    throw new InvalidDataException("Invalid observation count.");
                return state;
            });
    }
}
