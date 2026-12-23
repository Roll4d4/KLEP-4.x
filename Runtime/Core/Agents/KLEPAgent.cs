using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Roll4d4.Klep.Core
{
    /// <summary>
    /// One decision owner over a passive Neuron. The Agent owns arbitration,
    /// lifecycle progress, confidence learning, and optional Observer use.
    /// </summary>
    public sealed partial class KLEPAgent
    {
        private static readonly StringComparer IdComparer = StringComparer.Ordinal;
        private readonly KLEPAgentDecisionRuntime decisionRuntime;
        private readonly IKLEPExecutableStructuralObserver structuralObserver;
        private readonly IKLEPGoalStructuralSolutionObserver
            goalStructuralSolutionObserver;
        private readonly IKLEPCandidateStateProjectionObserver
            candidateStateProjectionObserver;
        private readonly KLEPProjectedSatisfactionPolicy satisfactionPolicy;
        private readonly IKLEPLearnedDesireSelectionPolicy
            learnedDesireSelectionPolicy;

        private readonly Dictionary<KLEPKeyEnvironmentSignature, StateRecord> states =
            new Dictionary<KLEPKeyEnvironmentSignature, StateRecord>();
        // V4 shares only learned values across environments. Keep evidence,
        // visit counts and advice bound to the actual observed situation.
        private readonly StateRecord executableValues;
        private readonly HashSet<(KLEPKeyScope, KLEPKeyId, string, KLEPKeyValueKind)> knownFeatures =
            new HashSet<(KLEPKeyScope, KLEPKeyId, string, KLEPKeyValueKind)>();
        private readonly Dictionary<RunKey, ActiveRun> activeRuns =
            new Dictionary<RunKey, ActiveRun>();
        private readonly List<PendingOutcome> pendingOutcomes =
            new List<PendingOutcome>();
        private KLEPKeyEnvironmentSignature lastBoundaryEnvironment =
            KLEPKeyEnvironmentSignature.Empty;
        private float lastBoundaryBestEligibleQValue;
        private bool hasBoundaryEnvironment;
        private long lastObservedNeuronCycle;
        private long agentTickOrdinal;
        private bool isTicking;
        private KLEPGuidanceAdvice pendingGuidanceAdvice;
        private KLEPKeyEnvironmentSignature lastConsultedEnvironment;
        private KLEPGuidanceEvidenceFingerprint
            lastConsultedEvidenceFingerprint;
        private readonly List<string> lastConsultedEligibleIds =
            new List<string>();
        private readonly string guidanceObserverStableId;
        private readonly string guidanceObserverVersion;
        private bool hasOpenGuidanceConsultation;

        public KLEPAgent(
            KLEPNeuron neuron,
            KLEPAgentConfiguration configuration = null)
            : this(neuron, configuration, null)
        {
        }

        public KLEPAgent(
            KLEPNeuron neuron,
            KLEPAgentConfiguration configuration,
            IKLEPGuidanceObserver guidanceObserver)
            : this(
                neuron,
                configuration,
                guidanceObserver,
                guidanceObserver as IKLEPExecutableStructuralObserver,
                null)
        {
        }

        public KLEPAgent(
            KLEPNeuron neuron,
            KLEPAgentConfiguration configuration,
            IKLEPGuidanceObserver guidanceObserver,
            IKLEPExecutableStructuralObserver structuralObserver,
            KLEPProjectedSatisfactionPolicy satisfactionPolicy,
            IKLEPCandidateStateProjectionObserver
                candidateStateProjectionObserver = null,
            IKLEPLearnedDesireSelectionPolicy
                learnedDesireSelectionPolicy = null,
            IKLEPGoalStructuralSolutionObserver
                goalStructuralSolutionObserver = null)
        {
            Neuron = neuron ?? throw new ArgumentNullException(nameof(neuron));
            IntentionState = new KLEPIntentionState(Neuron.StableId);
            Configuration = configuration ?? KLEPAgentConfiguration.Default;
            if (Configuration.UsesExecutableConfidence)
            {
                executableValues = new StateRecord(KLEPKeyEnvironmentSignature.Empty);
            }
            if (guidanceObserver != null)
            {
                string observerStableId = guidanceObserver.StableId;
                string observerVersion = guidanceObserver.Version;
                ValidateStableId(observerStableId, nameof(guidanceObserver));
                ValidateStableId(observerVersion, nameof(guidanceObserver));
                guidanceObserverStableId = observerStableId;
                guidanceObserverVersion = observerVersion;
            }

            GuidanceObserver = guidanceObserver;
            this.structuralObserver = structuralObserver ??
                KLEPBaselineStructuralObserver.Instance;
            this.goalStructuralSolutionObserver =
                goalStructuralSolutionObserver ??
                structuralObserver as IKLEPGoalStructuralSolutionObserver ??
                guidanceObserver as IKLEPGoalStructuralSolutionObserver ??
                KLEPBaselineGoalStructuralSolutionObserver.Instance;
            this.candidateStateProjectionObserver =
                candidateStateProjectionObserver ??
                structuralObserver as IKLEPCandidateStateProjectionObserver ??
                guidanceObserver as IKLEPCandidateStateProjectionObserver ??
                KLEPBaselineCandidateStateProjectionObserver.Instance;
            this.satisfactionPolicy = satisfactionPolicy;
            this.learnedDesireSelectionPolicy = learnedDesireSelectionPolicy;
            ValidateStableId(
                this.structuralObserver.StableId,
                nameof(structuralObserver));
            ValidateStableId(
                this.structuralObserver.Version,
                nameof(structuralObserver));
            ValidateStableId(
                this.goalStructuralSolutionObserver.StableId,
                nameof(goalStructuralSolutionObserver));
            ValidateStableId(
                this.goalStructuralSolutionObserver.Version,
                nameof(goalStructuralSolutionObserver));
            ValidateStableId(
                this.candidateStateProjectionObserver.StableId,
                nameof(candidateStateProjectionObserver));
            ValidateStableId(
                this.candidateStateProjectionObserver.Version,
                nameof(candidateStateProjectionObserver));
            if (this.learnedDesireSelectionPolicy != null)
            {
                ValidateStableId(
                    this.learnedDesireSelectionPolicy.StableId,
                    nameof(learnedDesireSelectionPolicy));
                ValidateStableId(
                    this.learnedDesireSelectionPolicy.Version,
                    nameof(learnedDesireSelectionPolicy));
                ValidateStableId(
                    this.learnedDesireSelectionPolicy.BindingFingerprint,
                    nameof(learnedDesireSelectionPolicy));
            }
            Neuron.ClaimDecisionOwner(this);
            decisionRuntime = new KLEPAgentDecisionRuntime(Neuron);
            if (executableValues != null) decisionRuntime.Deliberate = Deliberate;
            lastObservedNeuronCycle = Neuron.CycleIndex;
        }

        public KLEPNeuron Neuron { get; }
        public KLEPAgentConfiguration Configuration { get; }
        public IKLEPGuidanceObserver GuidanceObserver { get; }
        public IKLEPExecutableStructuralObserver StructuralObserver =>
            structuralObserver;
        public IKLEPGoalStructuralSolutionObserver
            GoalStructuralSolutionObserver =>
                goalStructuralSolutionObserver;
        public IKLEPCandidateStateProjectionObserver
            CandidateStateProjectionObserver =>
                candidateStateProjectionObserver;
        public KLEPProjectedSatisfactionPolicy SatisfactionPolicy =>
            satisfactionPolicy;
        public IKLEPLearnedDesireSelectionPolicy LearnedDesireSelectionPolicy =>
            learnedDesireSelectionPolicy;
        public KLEPIntentionState IntentionState { get; }
        public KLEPExecutableStructuralMap ExecutableMap =>
            decisionRuntime.AcceptedStructuralMap;
        public KLEPExecutableStructuralMap LastExecutableMapAttempt =>
            decisionRuntime.LastStructuralMapAttempt;
        public KLEPGuidanceAdvice PendingGuidanceAdvice => pendingGuidanceAdvice;
        public KLEPAgentTickTrace LastTrace { get; private set; } =
            KLEPAgentTickTrace.Empty;
        public string CurrentSoloExecutableId =>
            decisionRuntime.CurrentSoloExecutableId;

        public IReadOnlyList<KLEPExecutableRuntimeSnapshot>
            GetRootExecutableRuntimeSnapshot()
        {
            return decisionRuntime.GetRootExecutableRuntimeSnapshot();
        }

        private KLEPAgentTickTrace provisional;
        private KLEPGuidanceAdvice immediateAdvice;
        private bool consulted;

        internal Action<KLEPKeySnapshot, List<CandidateEvaluation>> EvaluatePreferences
        {
            set => decisionRuntime.EvaluatePreferences = value;
        }

        private KLEPGuidanceAdvice Deliberate(KLEPDecisionTrace proposal)
        {
            provisional = Assess(proposal, IntentionState.Snapshot);
            consulted = ShouldConsultObserver(provisional);
            if (!consulted) return null;
            immediateAdvice = PrepareGuidanceAdvice(provisional);
            RememberGuidanceConsultation(provisional.GuidanceRequest);
            return immediateAdvice;
        }

        private KLEPAgentTickTrace Assess(KLEPDecisionTrace decision, KLEPIntentionSnapshot intention)
        {
            KLEPKeyEnvironmentSignature observed =
                KLEPKeyEnvironmentSignature.FromSnapshot(decision.KeySnapshot);
            KLEPGuidanceEvidenceFingerprint evidenceFingerprint =
                KLEPGuidanceEvidenceFingerprint.FromSnapshot(
                    decision.KeySnapshot);
            StateRecord state = GetOrCreateState(observed);
            if (state.VisitCount == long.MaxValue)
            {
                throw new InvalidOperationException(
                    "The Agent environment visit count is exhausted.");
            }

            List<string> eligibleIds = GetActionableSoloIds(decision);
            List<KLEPAgentLearningUpdate> updates =
                FinalizePendingOutcomes(state, eligibleIds);

            long priorVisits = state.VisitCount;
            float familiarity = CalculateFamiliarity(priorVisits);
            float bestEligibleQ = GetBestEligibleQ(executableValues ?? state, eligibleIds, true);
            float? selectedConfidence = SelectedConfidence(decision);
            float confidence = CalculateConfidence(familiarity, bestEligibleQ, selectedConfidence);
            bool isNewEnvironment = priorVisits == 0;
            string[] unfamiliar = ObserveFeatures(decision.KeySnapshot);
            // Preserve the signed estimate. A new feature warrants one
            // consultation even for a previously reliable Executable.
            if (unfamiliar.Length > 0) confidence = 0f;

            KLEPGuidanceRequest guidanceRequest =
                confidence <= Configuration.GuidanceConfidenceThreshold
                    ? new KLEPGuidanceRequest(
                        decision.CycleIndex,
                        state.Environment,
                        evidenceFingerprint,
                        confidence,
                        Configuration.GuidanceConfidenceThreshold,
                        isNewEnvironment,
                        eligibleIds,
                        unfamiliar)
                    : null;

            return new KLEPAgentTickTrace(decision, intention, state.Environment,
                priorVisits, priorVisits + 1, familiarity, bestEligibleQ, confidence,
                isNewEnvironment, false, updates, false, null, guidanceRequest, selectedConfidence);
        }

        public KLEPAgentTickTrace Tick()
        {
            if (isTicking)
            {
                throw new InvalidOperationException("A KLEPAgent cannot Tick recursively.");
            }

            if (Neuron.CycleIndex != lastObservedNeuronCycle)
            {
                throw new InvalidOperationException(
                    $"Neuron '{Neuron.StableId}' advanced outside its Agent. " +
                    "Once attached, KLEPAgent.Tick must be its sole Tick path.");
            }

            if (agentTickOrdinal == long.MaxValue)
            {
                throw new InvalidOperationException(
                    "The Agent Tick ordinal is exhausted.");
            }

            Neuron.EnterAgentDecisionBoundary(this);
            isTicking = true;
            try
            {
                provisional = null;
                immediateAdvice = null;
                consulted = false;
                long neuronCycleBeforeTick = Neuron.CycleIndex;
                KLEPGuidanceAdvice offeredAdvice = pendingGuidanceAdvice;
                pendingGuidanceAdvice = null;
                KLEPDecisionTrace decision;
                try
                {
                    decision = decisionRuntime.Tick(
                        Configuration.ActionCertaintyThreshold,
                        offeredAdvice,
                        structuralObserver,
                        goalStructuralSolutionObserver,
                        satisfactionPolicy,
                        candidateStateProjectionObserver,
                        learnedDesireSelectionPolicy);
                    agentTickOrdinal++;
                    lastObservedNeuronCycle = decision.CycleIndex;
                }
                catch
                {
                    bool didAdvanceNeuronCycle =
                        Neuron.CycleIndex != neuronCycleBeforeTick;
                    if (didAdvanceNeuronCycle)
                    {
                        agentTickOrdinal++;
                    }

                    lastObservedNeuronCycle = Neuron.CycleIndex;
                    ObserveFaultedExecutions(decisionRuntime.LastTrace);
                    KLEPIntentionSnapshot faultIntention = didAdvanceNeuronCycle
                        ? IntentionState.Observe(
                            agentTickOrdinal,
                            decisionRuntime.LastTrace)
                        : IntentionState.CaptureWithoutTransition(
                            agentTickOrdinal,
                            decisionRuntime.LastTrace.CycleIndex);
                    LastTrace = BuildFaultTrace(
                        decisionRuntime.LastTrace,
                        faultIntention);
                    if (!ReferenceEquals(
                            decisionRuntime.LastTrace.KeySnapshot,
                            KLEPKeySnapshot.Empty))
                    {
                        RememberBoundary(LastTrace);
                    }

                    throw;
                }

                KLEPIntentionSnapshot intention = IntentionState.Observe(
                    agentTickOrdinal,
                    decision);

                // V4 already assessed the same settled snapshot before committing.
                // A structural Goal that completed from facts needed no arbitration.
                var assessment = provisional ?? Assess(decision, intention);
                var state = GetOrCreateState(assessment.Environment);
                long priorVisits = assessment.PriorVisitCount;
                float familiarity = assessment.Familiarity;
                float bestEligibleQ = assessment.BestEligibleQValue;
                float confidence = assessment.Confidence;
                bool isNewEnvironment = assessment.IsNewEnvironment;
                var updates = assessment.LearningUpdates;
                var guidanceRequest = assessment.GuidanceRequest;
                float? selectedConfidence = SelectedConfidence(decision);

                QueueCurrentOutcomes(decision, state.Environment);
                state.VisitCount = checked(state.VisitCount + 1);

                if (executableValues != null)
                {
                    LastTrace = new KLEPAgentTickTrace(decision, intention, state.Environment,
                        priorVisits, state.VisitCount, familiarity, bestEligibleQ, confidence,
                        isNewEnvironment, true, updates, consulted, immediateAdvice,
                        provisional?.GuidanceRequest, selectedConfidence,
                        provisional?.Decision.SelectedExecutableId);
                    RememberBoundary(LastTrace);
                    provisional = null;
                    return LastTrace;
                }

                KLEPAgentTickTrace completedTrace = new KLEPAgentTickTrace(
                    decision,
                    intention,
                    state.Environment,
                    priorVisits,
                    state.VisitCount,
                    familiarity,
                    bestEligibleQ,
                    confidence,
                    isNewEnvironment,
                    true,
                    updates,
                    false,
                    null,
                    guidanceRequest,
                    selectedConfidence);

                if (!ShouldConsultObserver(completedTrace))
                {
                    LastTrace = completedTrace;
                    RememberBoundary(LastTrace);
                    return LastTrace;
                }

                RememberGuidanceConsultation(guidanceRequest);
                LastTrace = new KLEPAgentTickTrace(
                    decision,
                    intention,
                    state.Environment,
                    priorVisits,
                    state.VisitCount,
                    familiarity,
                    bestEligibleQ,
                    confidence,
                    isNewEnvironment,
                    true,
                    updates,
                    true,
                    null,
                    guidanceRequest,
                    selectedConfidence);
                RememberBoundary(LastTrace);

                KLEPGuidanceAdvice prepared = PrepareGuidanceAdvice(LastTrace);
                pendingGuidanceAdvice = prepared;
                LastTrace = new KLEPAgentTickTrace(
                    decision,
                    intention,
                    state.Environment,
                    priorVisits,
                    state.VisitCount,
                    familiarity,
                    bestEligibleQ,
                    confidence,
                    isNewEnvironment,
                    true,
                    updates,
                    true,
                    prepared,
                    guidanceRequest,
                    selectedConfidence);
                RememberBoundary(LastTrace);
                return LastTrace;
            }
            finally
            {
                isTicking = false;
                Neuron.ExitAgentDecisionBoundary(this);
            }
        }

        internal KLEPAgentTickTrace TickWithPreparedGuidance(
            KLEPGuidanceAdvice guidanceAdvice)
        {
            if (guidanceAdvice == null)
            {
                throw new ArgumentNullException(nameof(guidanceAdvice));
            }

            if (pendingGuidanceAdvice != null)
            {
                throw new InvalidOperationException(
                    "The Agent already has prepared guidance for its next Tick.");
            }

            pendingGuidanceAdvice = guidanceAdvice;
            return Tick();
        }

        public float GetQValue(
            KLEPKeyEnvironmentSignature environment,
            string executableStableId)
        {
            if (environment == null)
            {
                throw new ArgumentNullException(nameof(environment));
            }

            ValidateStableId(executableStableId, nameof(executableStableId));
            StateRecord state = executableValues;
            if (state == null && !states.TryGetValue(environment, out state))
            {
                return 0f;
            }

            return state.Actions.TryGetValue(executableStableId, out ActionRecord action)
                ? action.QValue
                : 0f;
        }

        // Candidate scoring precedes Assess. In Executable confidence mode
        // the discount is zero, so the last Solo reward (including Feed/Hurt)
        // is the entire target. Leave the sample and its trace for Assess.
        internal float PreviewExecutableConfidence(string id)
        {
            if (executableValues == null || Configuration.DiscountFactor != 0f)
                throw new InvalidOperationException("Preview requires zero-discount Executable confidence.");

            float value = GetQValue(KLEPKeyEnvironmentSignature.Empty, id);
            foreach (PendingOutcome pending in pendingOutcomes)
            {
                if (IdComparer.Equals(pending.ExecutableStableId, id))
                    value = UpdatedQ(value, pending.Reward);
            }
            return value;
        }

        private string[] ObserveFeatures(KLEPKeySnapshot snapshot)
        {
            if (executableValues == null) return Array.Empty<string>();
            List<string> added = null;
            foreach (var fact in snapshot.Facts)
            {
                if (knownFeatures.Add((fact.Scope, fact.KeyId, null, KLEPKeyValueKind.None)))
                    (added ??= new List<string>()).Add($"{fact.Scope}:{fact.KeyId}");
                foreach (var field in fact.Payload.Fields)
                {
                    if (knownFeatures.Add((fact.Scope, fact.KeyId, field.Name, field.Value.Kind)))
                        (added ??= new List<string>()).Add(
                            $"{fact.Scope}:{fact.KeyId}.{field.Name} ({field.Value.Kind})");
                }
            }
            if (added == null) return Array.Empty<string>();
            added.Sort(StringComparer.Ordinal);
            return added.ToArray();
        }

        private float? SelectedConfidence(KLEPDecisionTrace decision)
        {
            if (executableValues == null || decision.SelectedExecutableId == null)
            {
                return null;
            }

            return GetQValue(KLEPKeyEnvironmentSignature.Empty, decision.SelectedExecutableId);
        }

        // A game may know that a technically successful action ended badly.
        // Override its pending sample once, never reward the same run twice.
        public void Feed(KLEPAgentTickTrace tick) => SetFeedback(tick, 1f);
        public void Hurt(KLEPAgentTickTrace tick) => SetFeedback(tick, -1f);

        private void SetFeedback(KLEPAgentTickTrace tick, float reward)
        {
            if (isTicking || executableValues == null || !ReferenceEquals(tick, LastTrace) ||
                !tick.DidCompleteObservation || pendingOutcomes.Count != 1 ||
                pendingOutcomes[0].ExecutableStableId != tick.Decision.SelectedExecutableId)
            {
                throw new InvalidOperationException(
                    "Feedback requires this Agent's latest completed Solo run in Executable confidence mode.");
            }

            pendingOutcomes[0].OverrideReward(reward);
        }

        public void RequestExecutableRemap()
        {
            if (isTicking)
            {
                throw new InvalidOperationException(
                    "An Executable remap cannot be requested during Agent.Tick.");
            }

            decisionRuntime.RequestStructuralRemap();
        }

        public long GetVisitCount(KLEPKeyEnvironmentSignature environment)
        {
            if (environment == null)
            {
                throw new ArgumentNullException(nameof(environment));
            }

            return states.TryGetValue(environment, out StateRecord state)
                ? state.VisitCount
                : 0;
        }

        public IReadOnlyList<KLEPAgentExperience> GetExperienceSnapshot()
        {
            var snapshot = new List<KLEPAgentExperience>();
            IEnumerable<StateRecord> records = executableValues == null
                ? states.Values
                : new[] { executableValues };
            foreach (StateRecord state in records)
            {
                foreach (KeyValuePair<string, ActionRecord> pair in state.Actions)
                {
                    snapshot.Add(new KLEPAgentExperience(
                        state.Environment,
                        pair.Key,
                        pair.Value.QValue,
                        pair.Value.SampleCount));
                }
            }

            snapshot.Sort((left, right) =>
            {
                int environmentComparison =
                    left.Environment.CompareTo(right.Environment);
                return environmentComparison != 0
                    ? environmentComparison
                    : IdComparer.Compare(
                        left.ExecutableStableId,
                        right.ExecutableStableId);
            });
            return new ReadOnlyCollection<KLEPAgentExperience>(snapshot);
        }

        private KLEPGuidanceAdvice PrepareGuidanceAdvice(
            KLEPAgentTickTrace trace)
        {
            if (GuidanceObserver == null || !trace.NeedsGuidance)
            {
                return null;
            }

            IReadOnlyList<KLEPExecutableDefinition> roots =
                Neuron.GetRootExecutableDefinitionsSnapshot();
            var context = new KLEPAgentGuidanceContext(
                trace,
                roots,
                GetExperienceSnapshot(),
                Configuration.ActionCertaintyThreshold);

            ValidateObserverIdentity();
            long cycleBeforeObservation = Neuron.CycleIndex;
            KLEPGuidanceAdvice advice = GuidanceObserver.Observe(context);
            ValidateObserverIdentity();
            if (Neuron.CycleIndex != cycleBeforeObservation)
            {
                throw new InvalidOperationException(
                    "Observer code advanced the Neuron. Observer callbacks " +
                    "must be read-only.");
            }

            if (advice == null)
            {
                return null;
            }

            if (!IdComparer.Equals(
                    advice.ObserverStableId, guidanceObserverStableId) ||
                !IdComparer.Equals(
                    advice.ObserverVersion, guidanceObserverVersion))
            {
                throw new InvalidOperationException(
                    "Observer advice provenance does not match the injected Observer.");
            }

            KLEPGuidanceRequest request = trace.GuidanceRequest;
            if (advice.RequestCycleIndex != request.CycleIndex ||
                !advice.Environment.Equals(request.Environment))
            {
                throw new InvalidOperationException(
                    "Observer advice must retain the exact guidance cycle and environment.");
            }

            advice = advice.BindEvidenceFingerprint(
                request.EvidenceFingerprint);

            bool wasEligible = false;
            for (int index = 0;
                 index < request.EligibleExecutableIds.Count;
                 index++)
            {
                if (IdComparer.Equals(
                        request.EligibleExecutableIds[index],
                        advice.TargetExecutableId))
                {
                    wasEligible = true;
                    break;
                }
            }

            if (!wasEligible)
            {
                throw new InvalidOperationException(
                    "Observer advice may target only an eligible root Solo.");
            }

            KLEPExecutableDefinition target = null;
            for (int index = 0; index < roots.Count; index++)
            {
                if (IdComparer.Equals(
                        roots[index].StableId,
                        advice.TargetExecutableId))
                {
                    target = roots[index];
                    break;
                }
            }

            if (target == null || target.ExecutionMode != KLEPExecutionMode.Solo)
            {
                throw new InvalidOperationException(
                    "Observer advice must target a registered root Solo Executable.");
            }

            for (int index = 0; index < advice.PolishedLockIds.Count; index++)
            {
                if (!DefinitionContainsLock(
                        target, advice.PolishedLockIds[index]))
                {
                    throw new InvalidOperationException(
                        $"Observer advice cites unknown Lock " +
                        $"'{advice.PolishedLockIds[index]}' on " +
                        $"'{target.StableId}'.");
                }
            }

            int authoredLockCount = CountDistinctLocks(target);
            if (advice.PolishedLockIds.Count != authoredLockCount)
            {
                throw new InvalidOperationException(
                    $"Observer advice for '{target.StableId}' must cite every " +
                    "authored validation and execution Lock exactly once.");
            }

            CandidateEvaluation targetCandidate = default;
            bool foundTargetCandidate = false;
            for (int index = 0; index < trace.Decision.Candidates.Count; index++)
            {
                CandidateEvaluation candidate = trace.Decision.Candidates[index];
                if (IdComparer.Equals(candidate.StableId, target.StableId))
                {
                    targetCandidate = candidate;
                    foundTargetCandidate = true;
                    break;
                }
            }

            if (!foundTargetCandidate ||
                !targetCandidate.IsEligible ||
                !targetCandidate.Score.HasValue)
            {
                throw new InvalidOperationException(
                    "Observer advice target lost its eligible authored score.");
            }

            double effectiveScore =
                (double)targetCandidate.Score.Value + advice.ScoreDelta;
            if (double.IsNaN(effectiveScore) ||
                double.IsInfinity(effectiveScore) ||
                effectiveScore > float.MaxValue ||
                effectiveScore < -float.MaxValue)
            {
                throw new InvalidOperationException(
                    $"Observer advice for '{target.StableId}' exceeds the " +
                    "finite executable score range.");
            }

            object registrationToken =
                decisionRuntime.GetRootExecutableRegistrationToken(target.StableId);
            if (registrationToken == null)
            {
                throw new InvalidOperationException(
                    $"Observer advice target '{target.StableId}' lost its " +
                    "root registration before advice could be prepared.");
            }

            return advice.BindTargetRegistration(registrationToken);
        }

        private void ValidateObserverIdentity()
        {
            if (!IdComparer.Equals(
                    guidanceObserverStableId,
                    GuidanceObserver.StableId) ||
                !IdComparer.Equals(
                    guidanceObserverVersion,
                    GuidanceObserver.Version))
            {
                throw new InvalidOperationException(
                    $"Guidance Observer '{guidanceObserverStableId}' changed " +
                    "its stable ID or version after Agent registration.");
            }
        }

        private bool ShouldConsultObserver(KLEPAgentTickTrace trace)
        {
            if (!trace.NeedsGuidance)
            {
                ResetGuidanceConsultationEpisode();
                return false;
            }

            if (GuidanceObserver == null)
            {
                return false;
            }

            KLEPGuidanceRequest request = trace.GuidanceRequest;
            return request.UnfamiliarEvidence.Count > 0 ||
                   !hasOpenGuidanceConsultation ||
                   !lastConsultedEnvironment.Equals(request.Environment) ||
                   !lastConsultedEvidenceFingerprint.Equals(
                       request.EvidenceFingerprint) ||
                   !SameIds(
                       lastConsultedEligibleIds,
                       request.EligibleExecutableIds) ||
                   trace.LearningUpdates.Count > 0 ||
                   trace.Decision.GuidanceAdvice?.Kind ==
                       KLEPGuidanceAdviceApplicationKind
                           .TargetRegistrationChanged;
        }

        private void RememberGuidanceConsultation(KLEPGuidanceRequest request)
        {
            lastConsultedEnvironment = request.Environment;
            lastConsultedEvidenceFingerprint =
                request.EvidenceFingerprint;
            lastConsultedEligibleIds.Clear();
            for (int index = 0;
                 index < request.EligibleExecutableIds.Count;
                 index++)
            {
                lastConsultedEligibleIds.Add(
                    request.EligibleExecutableIds[index]);
            }

            hasOpenGuidanceConsultation = true;
        }

        private void ResetGuidanceConsultationEpisode()
        {
            lastConsultedEnvironment = null;
            lastConsultedEvidenceFingerprint = null;
            lastConsultedEligibleIds.Clear();
            hasOpenGuidanceConsultation = false;
        }

        private static bool SameIds(
            IReadOnlyList<string> left,
            IReadOnlyList<string> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            for (int index = 0; index < left.Count; index++)
            {
                if (!IdComparer.Equals(left[index], right[index]))
                {
                    return false;
                }
            }

            return true;
        }

        private static int CountDistinctLocks(
            KLEPExecutableDefinition definition)
        {
            var ids = new HashSet<string>(IdComparer);
            for (int index = 0;
                 index < definition.ValidationLocks.Count;
                 index++)
            {
                ids.Add(definition.ValidationLocks[index].StableId);
            }

            for (int index = 0;
                 index < definition.ExecutionLocks.Count;
                 index++)
            {
                ids.Add(definition.ExecutionLocks[index].StableId);
            }

            return ids.Count;
        }

        private static bool DefinitionContainsLock(
            KLEPExecutableDefinition definition,
            string lockId)
        {
            for (int index = 0; index < definition.ValidationLocks.Count; index++)
            {
                if (IdComparer.Equals(
                        definition.ValidationLocks[index].StableId, lockId))
                {
                    return true;
                }
            }

            for (int index = 0; index < definition.ExecutionLocks.Count; index++)
            {
                if (IdComparer.Equals(
                        definition.ExecutionLocks[index].StableId, lockId))
                {
                    return true;
                }
            }

            return false;
        }

        private float UpdatedQ(float previousQ, double targetValue)
        {
            double updatedValue = previousQ +
                (double)Configuration.LearningRate *
                (targetValue - previousQ);
            return ToFiniteSingle(
                updatedValue,
                "The Agent Q update exceeded its finite range.");
        }

        private List<KLEPAgentLearningUpdate> FinalizePendingOutcomes(
            StateRecord nextState,
            IReadOnlyList<string> nextEligibleIds)
        {
            var updates = new List<KLEPAgentLearningUpdate>(pendingOutcomes.Count);
            if (pendingOutcomes.Count == 0)
            {
                return updates;
            }

            pendingOutcomes.Sort(PendingOutcome.Compare);
            float nextBestQ = GetBestEligibleQ(executableValues ?? nextState, nextEligibleIds, false);
            var commits = new List<LearningCommit>();
            foreach (PendingOutcome pending in pendingOutcomes)
            {
                if (!states.TryGetValue(
                        pending.Environment, out StateRecord startState))
                {
                    throw new InvalidOperationException(
                        "A pending Agent outcome lost its starting environment.");
                }

                LearningCommit commit = FindOrCreateCommit(
                    commits,
                    executableValues ?? startState,
                    pending.ExecutableStableId);
                float previousQ = commit.QValue;
                double discount = Math.Pow(
                    Configuration.DiscountFactor,
                    pending.ElapsedTicks);
                double bootstrapValue = discount * nextBestQ;
                float bootstrap = ToFiniteSingle(
                    bootstrapValue,
                    "The Agent Q bootstrap exceeded its finite range.");
                double targetValue =
                    (double)pending.Reward + bootstrapValue;
                float target = ToFiniteSingle(
                    targetValue,
                    "The Agent Q target exceeded its finite range.");
                float updated = UpdatedQ(previousQ, targetValue);
                long sampleCount = checked(commit.SampleCount + 1);

                commit.QValue = updated;
                commit.SampleCount = sampleCount;
                updates.Add(new KLEPAgentLearningUpdate(
                    startState.Environment,
                    nextState.Environment,
                    pending.ExecutableStableId,
                    pending.RunIndex,
                    pending.ElapsedTicks,
                    pending.Outcome,
                    pending.Reward,
                    previousQ,
                    nextBestQ,
                    bootstrap,
                    target,
                    updated,
                    sampleCount));
            }

            // No learning state is mutated until every update in the batch has
            // been calculated and validated.
            foreach (LearningCommit commit in commits)
            {
                ActionRecord action = commit.Action ??
                    commit.State.GetOrCreateAction(commit.ExecutableStableId);
                action.QValue = commit.QValue;
                action.SampleCount = commit.SampleCount;
            }

            pendingOutcomes.Clear();
            return updates;
        }

        private void QueueCurrentOutcomes(
            KLEPDecisionTrace decision,
            KLEPKeyEnvironmentSignature environment)
        {
            foreach (KLEPExecutableStepTrace step in decision.Executions)
            {
                KLEPExecutionResult result = step.Result;
                var runKey = new RunKey(result.ExecutableStableId, result.RunIndex);

                if (step.Kind == KLEPExecutableStepKind.Solo)
                {
                    if (!activeRuns.TryGetValue(runKey, out ActiveRun active))
                    {
                        active = new ActiveRun(
                            environment,
                            result.ExecutableStableId,
                            result.RunIndex,
                            agentTickOrdinal);
                        activeRuns.Add(runKey, active);
                    }

                    if (result.State == KLEPExecutableState.Succeeded)
                    {
                        QueueOutcome(
                            active,
                            agentTickOrdinal,
                            KLEPAgentLearningOutcome.Succeeded,
                            Configuration.SuccessReward);
                        activeRuns.Remove(runKey);
                    }
                    else if (result.State == KLEPExecutableState.Failed)
                    {
                        QueueOutcome(
                            active,
                            agentTickOrdinal,
                            KLEPAgentLearningOutcome.Failed,
                            Configuration.FailureReward);
                        activeRuns.Remove(runKey);
                    }
                    else if (result.IsTerminal)
                    {
                        activeRuns.Remove(runKey);
                    }

                    continue;
                }

                if (step.Kind != KLEPExecutableStepKind.Cancellation ||
                    !activeRuns.TryGetValue(runKey, out ActiveRun cancelled))
                {
                    continue;
                }

                if (result.ExitReason == KLEPExecutableExitReason.Interrupted)
                {
                    QueueOutcome(
                        cancelled,
                        agentTickOrdinal,
                        KLEPAgentLearningOutcome.Interrupted,
                        Configuration.InterruptionReward);
                }

                activeRuns.Remove(runKey);
            }
        }

        private void QueueOutcome(
            ActiveRun active,
            long endTickOrdinal,
            KLEPAgentLearningOutcome outcome,
            float reward)
        {
            if (executableValues != null && outcome == KLEPAgentLearningOutcome.Interrupted)
            {
                return;
            }

            long elapsedTicks = checked(
                endTickOrdinal - active.StartTickOrdinal + 1);
            if (elapsedTicks <= 0)
            {
                throw new InvalidOperationException(
                    "An Agent run ended before its recorded starting Tick.");
            }

            pendingOutcomes.Add(new PendingOutcome(
                active.Environment,
                active.ExecutableStableId,
                active.RunIndex,
                elapsedTicks,
                outcome,
                reward));
        }

        private KLEPAgentTickTrace BuildFaultTrace(
            KLEPDecisionTrace decision,
            KLEPIntentionSnapshot intention)
        {
            if (ReferenceEquals(
                    decision.KeySnapshot,
                    KLEPKeySnapshot.Empty) &&
                hasBoundaryEnvironment)
            {
                long retainedVisits = GetVisitCount(lastBoundaryEnvironment);
                float retainedFamiliarity =
                    CalculateFamiliarity(retainedVisits);
                return new KLEPAgentTickTrace(
                    decision,
                    intention,
                    lastBoundaryEnvironment,
                    retainedVisits,
                    retainedVisits,
                    retainedFamiliarity,
                    lastBoundaryBestEligibleQValue,
                    CalculateConfidence(retainedFamiliarity, lastBoundaryBestEligibleQValue, null),
                    retainedVisits == 0,
                    false,
                    Array.Empty<KLEPAgentLearningUpdate>(),
                    false,
                    null,
                    null);
            }

            KLEPKeyEnvironmentSignature environment =
                KLEPKeyEnvironmentSignature.FromSnapshot(decision.KeySnapshot);
            bool known = states.TryGetValue(environment, out StateRecord state);
            long visits = known ? state.VisitCount : 0;
            List<string> eligibleIds = GetActionableSoloIds(decision);
            float familiarity = CalculateFamiliarity(visits);
            float bestQ = known || executableValues != null
                ? GetBestEligibleQ(executableValues ?? state, eligibleIds, true)
                : 0f;
            float? selectedConfidence = SelectedConfidence(decision);
            float confidence = CalculateConfidence(familiarity, bestQ, selectedConfidence);
            return new KLEPAgentTickTrace(
                decision,
                intention,
                known ? state.Environment : environment,
                visits,
                visits,
                familiarity,
                bestQ,
                confidence,
                !known,
                false,
                Array.Empty<KLEPAgentLearningUpdate>(),
                false,
                null,
                null,
                selectedConfidence);
        }

        private void RememberBoundary(KLEPAgentTickTrace trace)
        {
            lastBoundaryEnvironment = trace.Environment;
            lastBoundaryBestEligibleQValue = trace.BestEligibleQValue;
            hasBoundaryEnvironment = true;
        }

        private void ObserveFaultedExecutions(KLEPDecisionTrace decision)
        {
            foreach (KLEPExecutableStepTrace step in decision.Executions)
            {
                KLEPExecutionResult result = step.Result;
                var runKey = new RunKey(
                    result.ExecutableStableId,
                    result.RunIndex);

                if (step.Kind == KLEPExecutableStepKind.Cancellation &&
                    activeRuns.TryGetValue(runKey, out ActiveRun cancelled))
                {
                    // A challenger can fault after the Neuron has already
                    // committed this interruption. Preserve that valid sample;
                    // the faulting challenger itself remains unsampled.
                    if (result.ExitReason == KLEPExecutableExitReason.Interrupted)
                    {
                        QueueOutcome(
                            cancelled,
                            agentTickOrdinal,
                            KLEPAgentLearningOutcome.Interrupted,
                            Configuration.InterruptionReward);
                    }

                    activeRuns.Remove(runKey);
                }
                else if (step.Kind == KLEPExecutableStepKind.Solo &&
                         result.IsTerminal)
                {
                    activeRuns.Remove(runKey);
                }
            }
        }

        private static LearningCommit FindOrCreateCommit(
            List<LearningCommit> commits,
            StateRecord state,
            string executableStableId)
        {
            foreach (LearningCommit candidate in commits)
            {
                if (ReferenceEquals(candidate.State, state) &&
                    IdComparer.Equals(
                        candidate.ExecutableStableId,
                        executableStableId))
                {
                    return candidate;
                }
            }

            state.Actions.TryGetValue(
                executableStableId, out ActionRecord existing);
            var created = new LearningCommit(
                state,
                executableStableId,
                existing,
                existing?.QValue ?? 0f,
                existing?.SampleCount ?? 0);
            commits.Add(created);
            return created;
        }

        private float CalculateFamiliarity(long priorVisits)
        {
            if (priorVisits <= 0)
            {
                return 0f;
            }

            return priorVisits / (priorVisits + Configuration.FamiliarityScale);
        }

        private float CalculateConfidence(
            float familiarity, float bestEligibleQ, float? selectedConfidence)
        {
            if (executableValues != null)
            {
                // Guidance uses [0,1]. Keep negative experience in the trace.
                return Math.Max(0f, selectedConfidence ?? 0f);
            }

            float normalized = bestEligibleQ <= 0f
                ? 0f
                : bestEligibleQ / Configuration.PositiveQBound;
            if (normalized > 1f)
            {
                normalized = 1f;
            }

            return familiarity * normalized;
        }

        private static List<string> GetActionableSoloIds(KLEPDecisionTrace decision)
        {
            var actionable = new List<string>();
            foreach (CandidateEvaluation candidate in decision.Candidates)
            {
                // Lock eligibility remains truthful evidence even when a
                // structural Goal has no adoptable route (or its target is
                // already factual). Only candidates that passed every
                // pre-scoring adoption gate have a score and may participate
                // in Q bootstrap, confidence, or Observer guidance.
                if (candidate.IsEligible && candidate.Score.HasValue)
                {
                    actionable.Add(candidate.StableId);
                }
            }

            return actionable;
        }

        private static float GetBestEligibleQ(
            StateRecord state,
            IReadOnlyList<string> eligibleIds,
            bool positiveOnly)
        {
            if (eligibleIds.Count == 0)
            {
                return 0f;
            }

            float best = float.NegativeInfinity;
            foreach (string executableId in eligibleIds)
            {
                float qValue = state.Actions.TryGetValue(
                    executableId, out ActionRecord action)
                    ? action.QValue
                    : 0f;
                if (qValue > best)
                {
                    best = qValue;
                }
            }

            return positiveOnly && best < 0f ? 0f : best;
        }

        private StateRecord GetOrCreateState(
            KLEPKeyEnvironmentSignature environment)
        {
            if (!states.TryGetValue(environment, out StateRecord state))
            {
                state = new StateRecord(environment);
                states.Add(environment, state);
            }

            return state;
        }

        private static void ValidateStableId(string value, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException(
                    "A non-empty stable Executable ID is required.",
                    parameterName);
            }
        }

        private static float ToFiniteSingle(double value, string message)
        {
            if (double.IsNaN(value) ||
                double.IsInfinity(value) ||
                value > float.MaxValue ||
                value < -float.MaxValue)
            {
                throw new InvalidOperationException(message);
            }

            return (float)value;
        }

        private sealed class StateRecord
        {
            internal StateRecord(KLEPKeyEnvironmentSignature environment)
            {
                Environment = environment;
            }

            internal KLEPKeyEnvironmentSignature Environment { get; }
            internal long VisitCount { get; set; }
            internal Dictionary<string, ActionRecord> Actions { get; } =
                new Dictionary<string, ActionRecord>(IdComparer);

            internal ActionRecord GetOrCreateAction(string executableStableId)
            {
                if (!Actions.TryGetValue(executableStableId, out ActionRecord action))
                {
                    action = new ActionRecord();
                    Actions.Add(executableStableId, action);
                }

                return action;
            }
        }

        private sealed class ActionRecord
        {
            internal float QValue { get; set; }
            internal long SampleCount { get; set; }
        }

        private sealed class LearningCommit
        {
            internal LearningCommit(
                StateRecord state,
                string executableStableId,
                ActionRecord action,
                float qValue,
                long sampleCount)
            {
                State = state;
                ExecutableStableId = executableStableId;
                Action = action;
                QValue = qValue;
                SampleCount = sampleCount;
            }

            internal StateRecord State { get; }
            internal string ExecutableStableId { get; }
            internal ActionRecord Action { get; }
            internal float QValue { get; set; }
            internal long SampleCount { get; set; }
        }

        private readonly struct RunKey : IEquatable<RunKey>
        {
            internal RunKey(string executableStableId, long runIndex)
            {
                ExecutableStableId = executableStableId;
                RunIndex = runIndex;
            }

            internal string ExecutableStableId { get; }
            internal long RunIndex { get; }
            public bool Equals(RunKey other) =>
                RunIndex == other.RunIndex &&
                IdComparer.Equals(ExecutableStableId, other.ExecutableStableId);
            public override bool Equals(object obj) =>
                obj is RunKey other && Equals(other);
            public override int GetHashCode()
            {
                unchecked
                {
                    return (IdComparer.GetHashCode(ExecutableStableId) * 397) ^
                        RunIndex.GetHashCode();
                }
            }
        }

        private sealed class ActiveRun
        {
            internal ActiveRun(
                KLEPKeyEnvironmentSignature environment,
                string executableStableId,
                long runIndex,
                long startTickOrdinal)
            {
                Environment = environment;
                ExecutableStableId = executableStableId;
                RunIndex = runIndex;
                StartTickOrdinal = startTickOrdinal;
            }

            internal KLEPKeyEnvironmentSignature Environment { get; }
            internal string ExecutableStableId { get; }
            internal long RunIndex { get; }
            internal long StartTickOrdinal { get; }
        }

        private sealed class PendingOutcome
        {
            internal PendingOutcome(
                KLEPKeyEnvironmentSignature environment,
                string executableStableId,
                long runIndex,
                long elapsedTicks,
                KLEPAgentLearningOutcome outcome,
                float reward)
            {
                Environment = environment;
                ExecutableStableId = executableStableId;
                RunIndex = runIndex;
                ElapsedTicks = elapsedTicks;
                Outcome = outcome;
                Reward = reward;
            }

            internal KLEPKeyEnvironmentSignature Environment { get; }
            internal string ExecutableStableId { get; }
            internal long RunIndex { get; }
            internal long ElapsedTicks { get; }
            internal KLEPAgentLearningOutcome Outcome { get; }
            internal float Reward { get; private set; }
            private bool hasFeedback;

            internal void OverrideReward(float reward)
            {
                if (hasFeedback)
                {
                    throw new InvalidOperationException("This run already received feedback.");
                }

                Reward = reward;
                hasFeedback = true;
            }

            internal static int Compare(PendingOutcome left, PendingOutcome right)
            {
                int environmentComparison =
                    left.Environment.CompareTo(right.Environment);
                if (environmentComparison != 0)
                {
                    return environmentComparison;
                }

                int executableComparison = IdComparer.Compare(
                    left.ExecutableStableId,
                    right.ExecutableStableId);
                return executableComparison != 0
                    ? executableComparison
                    : left.RunIndex.CompareTo(right.RunIndex);
            }
        }
    }
}
