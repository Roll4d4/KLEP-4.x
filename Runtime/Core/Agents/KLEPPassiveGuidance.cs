using System;
using System.Linq;

namespace Roll4d4.Klep.Core
{
    public sealed partial class KLEPAgent
    {
        internal bool IsEvaluatingDecision => isTicking;

        /// <summary>
        /// Let a named host policy suggest a Solo on decisions without a guidance
        /// request. The callback reads the current proposal and returns an ID or null.
        /// The Agent binds the advice to this decision only. Replaces any prior policy.
        /// </summary>
        public void SetPassiveGuidance(string sourceId, string version, float polish,
            Func<KLEPAgentTickTrace, string> suggest)
        {
            CheckPassiveConfiguration();
            ValidateStableId(sourceId, nameof(sourceId));
            ValidateStableId(version, nameof(version));
            if (suggest == null) throw new ArgumentNullException(nameof(suggest));
            if (polish <= 0f || float.IsInfinity(polish) || float.IsNaN(polish))
                throw new ArgumentOutOfRangeException(nameof(polish));

            decisionRuntime.Deliberate = proposal =>
            {
                var requested = Deliberate(proposal);
                if (provisional.NeedsGuidance) return requested;

                long cycle = Neuron.CycleIndex;
                string id = suggest(provisional);
                if (Neuron.CycleIndex != cycle)
                    throw new InvalidOperationException("Passive guidance must be read-only.");
                if (string.IsNullOrWhiteSpace(id)) return null;

                var candidate = proposal.Candidates.FirstOrDefault(c => IdComparer.Equals(id, c.StableId));
                if (candidate.ScoreEvaluation == null || !candidate.IsEligible) return null;
                var target = decisionRuntime.GetRootExecutableDefinitionsSnapshot()
                    .FirstOrDefault(d => IdComparer.Equals(id, d.StableId));
                if (target == null || target.ExecutionMode != KLEPExecutionMode.Solo) return null;
                var token = decisionRuntime.GetRootExecutableRegistrationToken(id);
                if (token == null) return null;

                ToFiniteSingle((double)candidate.ScoreEvaluation.Total + polish,
                    "Passive guidance exceeds the finite score range.");
                var locks = target.ExecutionLocks.Concat(target.ValidationLocks)
                    .Select(l => l.StableId).Distinct(IdComparer).OrderBy(x => x, IdComparer);
                var advice = new KLEPGuidanceAdvice("passive." + sourceId, version,
                    proposal.CycleIndex, provisional.Environment, id, locks, polish,
                    provisional.EvidenceFingerprint);
                return advice.BindTargetRegistration(token);
            };
        }

        /// <summary>Return to ordinary request-driven guidance.</summary>
        public void ClearPassiveGuidance()
        {
            CheckPassiveConfiguration();
            decisionRuntime.Deliberate = Deliberate;
        }

        private void CheckPassiveConfiguration()
        {
            if (isTicking)
                throw new InvalidOperationException("Configure guidance between decisions.");
            if (executableValues == null)
                throw new InvalidOperationException("Passive guidance requires executable confidence.");
        }
    }
}
