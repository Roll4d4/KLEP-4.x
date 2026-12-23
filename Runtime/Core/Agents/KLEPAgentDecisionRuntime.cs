using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Runtime.ExceptionServices;

namespace Roll4d4.Klep.Core
{
    /// <summary>
    /// Agent-owned deterministic decision state. It settles Tandems, evaluates
    /// and arbitrates Solos, advances lifecycle controllers, and publishes one
    /// inspectable decision trace while the Neuron remains the passive store.
    /// </summary>
    internal sealed class KLEPAgentDecisionRuntime
    {
        private static readonly StringComparer IdComparer = StringComparer.Ordinal;
        private readonly KLEPNeuron neuron;
        // Resolve through the current handle. No reference to recycled
        // working storage may survive on a retired Agent.
        private Dictionary<string, KLEPExecutableBase> executables => neuron.Storage.executables;
        private Dictionary<string, KLEPExecutableRuntime> runtimes => neuron.Storage.runtimes;
        private Dictionary<string, long> restoredRuns => neuron.Storage.restoredRuns;
        private Dictionary<string, KLEPExecutableBase> pendingRegistrations => neuron.Storage.pendingRegistrations;
        private Dictionary<string, string> registrationTenureIds => neuron.Storage.registrationTenureIds;
        private Dictionary<string, string> pendingRegistrationTenureIds => neuron.Storage.pendingRegistrationTenureIds;
        private HashSet<string> pendingRemovals => neuron.Storage.pendingRemovals;
        private string currentSoloExecutableId;
        private bool isTicking;
        internal Action<KLEPKeySnapshot, List<CandidateEvaluation>> EvaluatePreferences;
        internal Func<KLEPDecisionTrace, KLEPGuidanceAdvice> Deliberate;
        private bool explicitRemapRequested = true;
        private KLEPExecutableStructuralMap acceptedStructuralMap;
        private KLEPExecutableStructuralMap lastStructuralMapAttempt;
        private KLEPStructuralMapDecisionTrace currentStructuralMapTrace =
            KLEPStructuralMapDecisionTrace.Empty;

        internal KLEPAgentDecisionRuntime(KLEPNeuron neuron)
        {
            this.neuron = neuron ?? throw new ArgumentNullException(nameof(neuron));
        }

        private string StableId => neuron.StableId;
        private KLEPKeyStore LocalKeyStore => neuron.LocalKeyStore;
        private KLEPKeyStore GlobalKeyStore => neuron.GlobalKeyStore;
        private long CycleIndex
        {
            get => neuron.CycleIndex;
            set => neuron.CycleIndex = value;
        }

        internal string CurrentSoloExecutableId => currentSoloExecutableId;
        // A fresh host stages its catalog before restoring learning. Keep the
        // run numbers available even if saved again before the first Tick.
        internal SortedDictionary<string, long> CaptureRunIndices()
        {
            var indices = new SortedDictionary<string, long>(restoredRuns, IdComparer);
            foreach (var pair in runtimes)
                if (pair.Value.RunIndex > 0 && !pendingRemovals.Contains(pair.Key))
                    indices.Add(pair.Key, pair.Value.RunIndex);
            return indices;
        }

        internal void RestoreRunIndex(string id, long index)
        {
            // Learned executables can bind to the host after LoadLearning.
            // Unmatched counts expire at the first registration boundary.
            restoredRuns.Add(id, index);
        }

        internal KLEPDecisionTrace LastTrace { get; private set; } =
            KLEPDecisionTrace.Empty;
        internal KLEPExecutableStructuralMap AcceptedStructuralMap =>
            acceptedStructuralMap;
        internal KLEPExecutableStructuralMap LastStructuralMapAttempt =>
            lastStructuralMapAttempt;

        internal long NextCycleIndex
        {
            get
            {
                long next = CheckedNextCycle();
                return GlobalKeyStore != null && GlobalKeyStore.LastCommittedTick > next
                    ? GlobalKeyStore.LastCommittedTick
                    : next;
            }
        }

        internal IReadOnlyList<KLEPExecutableDefinition>
            GetRootExecutableDefinitionsSnapshot()
        {
            var definitions = new List<KLEPExecutableDefinition>(executables.Count);
            foreach (KLEPExecutableBase executable in executables.Values)
            {
                definitions.Add(executable.Definition);
            }

            definitions.Sort((left, right) => IdComparer.Compare(
                left.StableId, right.StableId));
            return new ReadOnlyCollection<KLEPExecutableDefinition>(definitions);
        }

        internal IReadOnlyList<KLEPExecutableRuntimeSnapshot>
            GetRootExecutableRuntimeSnapshot()
        {
            var snapshots = new List<KLEPExecutableRuntimeSnapshot>(runtimes.Count);
            foreach (KLEPExecutableRuntime runtime in runtimes.Values)
            {
                snapshots.Add(runtime.CaptureSnapshot(
                    IdComparer.Equals(
                        runtime.Executable.StableId,
                        currentSoloExecutableId)));
            }

            snapshots.Sort((left, right) => IdComparer.Compare(
                left.ExecutableStableId,
                right.ExecutableStableId));
            return new ReadOnlyCollection<KLEPExecutableRuntimeSnapshot>(snapshots);
        }

        internal object GetRootExecutableRegistrationToken(string stableId)
        {
            ValidateStableId(stableId, nameof(stableId));
            return runtimes.TryGetValue(
                stableId, out KLEPExecutableRuntime runtime)
                    ? runtime
                    : null;
        }

        internal KLEPDecisionTrace Tick(
            float certaintyThreshold,
            KLEPGuidanceAdvice guidanceAdvice,
            IKLEPExecutableStructuralObserver structuralObserver,
            IKLEPGoalStructuralSolutionObserver
                goalStructuralSolutionObserver,
            KLEPProjectedSatisfactionPolicy satisfactionPolicy,
            IKLEPCandidateStateProjectionObserver
                candidateStateProjectionObserver,
            IKLEPLearnedDesireSelectionPolicy
                learnedDesireSelectionPolicy)
        {
            if (float.IsNaN(certaintyThreshold) || float.IsInfinity(certaintyThreshold))
            {
                throw new ArgumentOutOfRangeException(nameof(certaintyThreshold));
            }

            if (isTicking)
            {
                throw new InvalidOperationException(
                    $"Agent for Neuron '{StableId}' cannot Tick recursively.");
            }

            isTicking = true;
            currentStructuralMapTrace = KLEPStructuralMapDecisionTrace.Empty;
            var tandemWaves = new List<KLEPTandemWaveTrace>();
            var soloCandidates = new List<CandidateEvaluation>();
            var executionSteps = new List<KLEPExecutableStepTrace>();
            KLEPKeySnapshot initialSnapshot = KLEPKeySnapshot.Empty;
            KLEPKeySnapshot workingSnapshot = KLEPKeySnapshot.Empty;
            string selectedExecutableId = null;
            KLEPGuidanceAdviceApplicationTrace guidanceApplication = null;
            string faultExecutableId = string.Empty;
            KLEPExecutableLifecycleStage faultStage =
                KLEPExecutableLifecycleStage.Tick;

            try
            {
                long nextCycle = ResolveNextCycle();
                ValidateLocalBoundary();
                LocalKeyStore.CommitBoundary(nextCycle);
                CycleIndex = nextCycle;

                initialSnapshot = new KLEPKeySnapshot(
                    CycleIndex, LocalKeyStore, GlobalKeyStore, 0);
                workingSnapshot = initialSnapshot;

                IKLEPExecutableStructuralObserver effectiveStructuralObserver =
                    structuralObserver ?? KLEPBaselineStructuralObserver.Instance;
                PrepareStructuralMap(effectiveStructuralObserver);

                List<KLEPExecutableBase> registrationBoundary =
                    CapturePendingRegistrationBoundary();

                List<CatalogRemovalFault> removalFaults = ApplyRemovals(
                    workingSnapshot,
                    executionSteps);
                if (removalFaults.Count > 0)
                {
                    faultExecutableId =
                        removalFaults[0].ExecutableStableId;
                    faultStage = removalFaults[0].Stage;
                    // Removal callbacks have already begun, so their accepted
                    // catalog sub-boundary cannot be rolled back. Do not let
                    // uninitialized registrations from the same proposal make
                    // the accepted map advertise runtimes that do not exist.
                    if (registrationBoundary.Count > 0)
                    {
                        try
                        {
                            RejectRegistrationBoundary(
                                registrationBoundary,
                                effectiveStructuralObserver);
                        }
                        catch (Exception recoveryFault)
                        {
                            ThrowCatalogRemovalFaults(
                                removalFaults,
                                recoveryFault);
                        }
                    }

                    ThrowCatalogRemovalFaults(removalFaults);
                }

                RearmRegisteredRuntimes();

                List<KLEPExecutionResult> initializationResults;
                try
                {
                    initializationResults = ApplyRegistrations(
                        workingSnapshot,
                        executionSteps,
                        ref faultExecutableId,
                        ref faultStage);
                }
                catch
                {
                    RejectRegistrationBoundary(
                        registrationBoundary,
                        effectiveStructuralObserver);
                    throw;
                }

                if (initializationResults.Count > 0)
                {
                    faultStage = KLEPExecutableLifecycleStage.OutputApplication;
                    bool localChanged;
                    try
                    {
                        localChanged = ApplyOutputs(
                            initializationResults,
                            workingSnapshot);
                    }
                    catch (KLEPOutputBatchException outputFault)
                    {
                        faultExecutableId = outputFault.SourceExecutableId;
                        RejectRegistrationBoundary(
                            registrationBoundary,
                            effectiveStructuralObserver);
                        Rethrow(outputFault.OriginalException);
                        throw new InvalidOperationException(
                            "Unreachable initialization output fault path.");
                    }

                    if (localChanged)
                    {
                        workingSnapshot = new KLEPKeySnapshot(
                            CycleIndex,
                            LocalKeyStore,
                            GlobalKeyStore,
                            workingSnapshot.WaveIndex + 1);
                    }
                }

                List<KLEPExecutableRuntime> ordered = GetRuntimesInStableOrder();
                SettleTandems(
                    ordered,
                    ref workingSnapshot,
                    tandemWaves,
                    executionSteps,
                    ref faultExecutableId,
                    ref faultStage);

                bool soloAdvanced = AdvanceSolo(
                    ordered,
                    initialSnapshot,
                    tandemWaves,
                    workingSnapshot,
                    certaintyThreshold,
                    guidanceAdvice,
                    goalStructuralSolutionObserver ??
                        KLEPBaselineGoalStructuralSolutionObserver.Instance,
                    satisfactionPolicy,
                    candidateStateProjectionObserver,
                    learnedDesireSelectionPolicy,
                    soloCandidates,
                    executionSteps,
                    out selectedExecutableId,
                    out guidanceApplication,
                    ref faultExecutableId,
                    ref faultStage);

                bool isPatient = !soloAdvanced && currentSoloExecutableId == null;
                LastTrace = new KLEPDecisionTrace(
                    CycleIndex,
                    initialSnapshot,
                    workingSnapshot,
                    tandemWaves,
                    soloCandidates,
                    executionSteps,
                    selectedExecutableId,
                    currentSoloExecutableId,
                    isPatient,
                    guidanceApplication,
                    null,
                    GetRootExecutableRuntimeSnapshot(),
                    currentStructuralMapTrace);
                return LastTrace;
            }
            catch (Exception fault)
            {
                KLEPKeySnapshot traceSnapshot =
                    ReferenceEquals(workingSnapshot, KLEPKeySnapshot.Empty)
                        ? initialSnapshot
                        : workingSnapshot;
                if (guidanceAdvice != null && guidanceApplication == null)
                {
                    guidanceApplication =
                        new KLEPGuidanceAdviceApplicationTrace(
                            guidanceAdvice,
                            KLEPGuidanceAdviceApplicationKind
                                .TickFaultedBeforeApplication,
                            KLEPKeyEnvironmentSignature.FromSnapshot(
                                traceSnapshot),
                            KLEPGuidanceEvidenceFingerprint.FromSnapshot(
                                traceSnapshot),
                            null,
                            null);
                }

                LastTrace = new KLEPDecisionTrace(
                    CycleIndex,
                    initialSnapshot,
                    traceSnapshot,
                    tandemWaves,
                    soloCandidates,
                    executionSteps,
                    selectedExecutableId,
                    currentSoloExecutableId,
                    selectedExecutableId == null && currentSoloExecutableId == null,
                    guidanceApplication,
                    new KLEPExecutionFaultTrace(
                        faultExecutableId,
                        faultStage,
                        fault),
                    GetRootExecutableRuntimeSnapshot(),
                    currentStructuralMapTrace);
                throw;
            }
            finally
            {
                isTicking = false;
            }
        }

        internal void RequestStructuralRemap()
        {
            if (isTicking)
            {
                throw new InvalidOperationException(
                    "An Executable remap cannot be requested during Agent.Tick.");
            }

            explicitRemapRequested = true;
        }

        private void PrepareStructuralMap(
            IKLEPExecutableStructuralObserver structuralObserver)
        {
            bool hasChanges = neuron.HasPendingCatalogChanges;
            KLEPStructuralMapTrigger trigger = acceptedStructuralMap == null
                ? KLEPStructuralMapTrigger.InitialCatalog
                : hasChanges
                    ? KLEPStructuralMapTrigger.RevisionChanged
                    : explicitRemapRequested
                        ? KLEPStructuralMapTrigger.ExplicitRemap
                        : KLEPStructuralMapTrigger.UnchangedReuse;
            string observerId = string.Empty;
            string observerVersion = string.Empty;
            KLEPExecutableCatalogSnapshot snapshot = null;
            KLEPExecutableStructuralMap observed = null;

            try
            {
                observerId = RequireObserverIdentity(
                    structuralObserver.StableId,
                    "Structural Observer stable ID");
                observerVersion = RequireObserverIdentity(
                    structuralObserver.Version,
                    "Structural Observer version");

                if (trigger == KLEPStructuralMapTrigger.UnchangedReuse)
                {
                    currentStructuralMapTrace =
                        new KLEPStructuralMapDecisionTrace(
                            observerId,
                            observerVersion,
                            trigger,
                            KLEPStructuralMapDisposition.Reused,
                            acceptedStructuralMap.Snapshot,
                            null,
                            acceptedStructuralMap,
                            false,
                            null);
                    return;
                }

                long proposedRevision = neuron.GetProposedCatalogRevision();
                IReadOnlyList<KLEPExecutableCatalogRoot> roots =
                    neuron.CaptureProposedCatalogRoots();
                snapshot = KLEPExecutableStructuralMapper.Capture(
                    neuron.FormatCatalogRevision(proposedRevision),
                    roots);
                currentStructuralMapTrace =
                    new KLEPStructuralMapDecisionTrace(
                        observerId,
                        observerVersion,
                        trigger,
                        KLEPStructuralMapDisposition.NotReached,
                        snapshot,
                        null,
                        acceptedStructuralMap,
                        false,
                        null);

                observed = structuralObserver.ObserveStructure(snapshot);
                if (!StringComparer.Ordinal.Equals(
                        observerId, structuralObserver.StableId) ||
                    !StringComparer.Ordinal.Equals(
                        observerVersion, structuralObserver.Version))
                {
                    throw new InvalidOperationException(
                        $"Structural Observer '{observerId}' changed identity " +
                        "during catalog assessment.");
                }

                ValidateStructuralAssessment(snapshot, observed);
                lastStructuralMapAttempt = observed;
                explicitRemapRequested = false;

                if (!observed.IsValid)
                {
                    if (hasChanges)
                    {
                        neuron.RejectProposedCatalogChanges();
                    }

                    if (acceptedStructuralMap == null)
                    {
                        KLEPExecutableCatalogSnapshot currentSnapshot =
                            KLEPExecutableStructuralMapper.Capture(
                                neuron.FormatCatalogRevision(
                                    neuron.CatalogRevision),
                                neuron.CaptureProposedCatalogRoots());
                        KLEPExecutableStructuralMap current =
                            structuralObserver.ObserveStructure(currentSnapshot);
                        if (!StringComparer.Ordinal.Equals(
                                observerId, structuralObserver.StableId) ||
                            !StringComparer.Ordinal.Equals(
                                observerVersion, structuralObserver.Version))
                        {
                            throw new InvalidOperationException(
                                $"Structural Observer '{observerId}' changed " +
                                "identity while recovering the active catalog.");
                        }

                        ValidateStructuralAssessment(currentSnapshot, current);
                        if (!current.IsValid)
                        {
                            throw new InvalidOperationException(
                                "The active Executable catalog has no valid " +
                                "structural map.");
                        }

                        acceptedStructuralMap = current;
                    }

                    currentStructuralMapTrace =
                        new KLEPStructuralMapDecisionTrace(
                            observerId,
                            observerVersion,
                            trigger,
                            KLEPStructuralMapDisposition.Rejected,
                            snapshot,
                            observed,
                            acceptedStructuralMap,
                            hasChanges,
                            null);
                    return;
                }

                if (hasChanges)
                {
                    neuron.AcceptProposedCatalogRevision(proposedRevision);
                }

                acceptedStructuralMap = observed;
                currentStructuralMapTrace =
                    new KLEPStructuralMapDecisionTrace(
                        observerId,
                        observerVersion,
                        trigger,
                        KLEPStructuralMapDisposition.Accepted,
                        snapshot,
                        observed,
                        acceptedStructuralMap,
                        false,
                        null);
            }
            catch (Exception fault)
            {
                currentStructuralMapTrace =
                    new KLEPStructuralMapDecisionTrace(
                        observerId,
                        observerVersion,
                        trigger,
                        KLEPStructuralMapDisposition.Faulted,
                        snapshot,
                        observed,
                        acceptedStructuralMap,
                        false,
                        new KLEPStructuralMapFaultTrace(fault));
                throw;
            }
        }

        private static void ValidateStructuralAssessment(
            KLEPExecutableCatalogSnapshot requested,
            KLEPExecutableStructuralMap observed)
        {
            if (observed == null)
            {
                throw new InvalidOperationException(
                    "A Structural Observer returned no catalog assessment.");
            }

            if (!StringComparer.Ordinal.Equals(
                    requested.ProposedCatalogRevision,
                    observed.Snapshot.ProposedCatalogRevision) ||
                !requested.Fingerprint.Equals(observed.Fingerprint))
            {
                throw new InvalidOperationException(
                    "A Structural Observer returned an assessment for a " +
                    "different catalog revision or graph fingerprint.");
            }
        }

        private static string RequireObserverIdentity(
            string value,
            string description)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidOperationException(
                    description + " cannot be empty.");
            }

            return value;
        }

        private List<KLEPExecutableBase>
            CapturePendingRegistrationBoundary()
        {
            var stableIds = new List<string>(pendingRegistrations.Keys);
            stableIds.Sort(IdComparer);
            var registrations = new List<KLEPExecutableBase>(stableIds.Count);
            foreach (string stableId in stableIds)
            {
                registrations.Add(pendingRegistrations[stableId]);
            }

            return registrations;
        }

        private List<CatalogRemovalFault> ApplyRemovals(
            KLEPKeySnapshot snapshot,
            List<KLEPExecutableStepTrace> executionSteps)
        {
            var removalIds = new List<string>(pendingRemovals);
            removalIds.Sort(IdComparer);
            pendingRemovals.Clear();
            var faults = new List<CatalogRemovalFault>();

            foreach (string stableId in removalIds)
            {
                string removalFaultExecutableId = stableId;
                KLEPExecutableLifecycleStage removalFaultStage =
                    KLEPExecutableLifecycleStage.Exit;
                if (runtimes.TryGetValue(
                        stableId, out KLEPExecutableRuntime runtime))
                {
                    try
                    {
                        if (runtime.TryCancel(
                                snapshot,
                                snapshot.WaveIndex,
                                KLEPExecutableExitReason.Removed,
                                out KLEPExecutionResult cancelled))
                        {
                            executionSteps.Add(new KLEPExecutableStepTrace(
                                KLEPExecutableStepKind.Cancellation,
                                cancelled));
                        }
                    }
                    catch (Exception fault)
                    {
                        AddFaultResult(runtime, executionSteps,
                            KLEPExecutableStepKind.Cancellation);
                        removalFaultStage = runtime.LastFaultStage ??
                            removalFaultStage;
                        removalFaultExecutableId =
                            runtime.LastFaultExecutableId ??
                            removalFaultExecutableId;
                        faults.Add(new CatalogRemovalFault(
                            fault,
                            removalFaultExecutableId,
                            removalFaultStage));
                    }
                }

                if (executables.TryGetValue(
                        stableId, out KLEPExecutableBase removedExecutable))
                {
                    removedExecutable.ReleaseNeuronOwnership(StableId);
                }

                runtimes.Remove(stableId);
                if (executables.Remove(stableId))
                {
                    registrationTenureIds.Remove(stableId);
                }
                if (IdComparer.Equals(currentSoloExecutableId, stableId))
                {
                    currentSoloExecutableId = null;
                }
            }

            return faults;
        }

        private List<KLEPExecutionResult> ApplyRegistrations(
            KLEPKeySnapshot snapshot,
            List<KLEPExecutableStepTrace> executionSteps,
            ref string faultExecutableId,
            ref KLEPExecutableLifecycleStage faultStage)
        {
            var registrations = new List<KeyValuePair<string, KLEPExecutableBase>>(
                pendingRegistrations);
            registrations.Sort((left, right) =>
                IdComparer.Compare(left.Key, right.Key));
            var stagedTenures = new Dictionary<string, string>(
                pendingRegistrationTenureIds,
                IdComparer);
            pendingRegistrations.Clear();
            pendingRegistrationTenureIds.Clear();

            var results = new List<KLEPExecutionResult>(registrations.Count);
            foreach (KeyValuePair<string, KLEPExecutableBase> registration in registrations)
            {
                faultExecutableId = registration.Key;
                faultStage = KLEPExecutableLifecycleStage.Initialize;
                restoredRuns.TryGetValue(registration.Key, out long previous);
                var runtime = new KLEPExecutableRuntime(registration.Value, previous);
                registration.Value.ClaimNeuronOwnership(StableId);
                try
                {
                    executables.Add(registration.Key, registration.Value);
                    runtimes.Add(registration.Key, runtime);
                    KLEPExecutionResult result = runtime.Initialize(
                        StableId, snapshot, snapshot.WaveIndex);
                    results.Add(result);
                    registrationTenureIds[registration.Key] =
                        stagedTenures[registration.Key];
                    executionSteps.Add(new KLEPExecutableStepTrace(
                        KLEPExecutableStepKind.Initialization,
                        result));
                }
                catch
                {
                    AddFaultResult(runtime, executionSteps,
                        KLEPExecutableStepKind.Initialization);
                    faultStage = runtime.LastFaultStage ?? faultStage;
                    faultExecutableId = runtime.LastFaultExecutableId ??
                        faultExecutableId;
                    runtimes.Remove(registration.Key);
                    executables.Remove(registration.Key);
                    registrationTenureIds.Remove(registration.Key);
                    registration.Value.ReleaseNeuronOwnership(StableId);
                    throw;
                }
            }

            restoredRuns.Clear();
            return results;
        }

        private void SettleTandems(
            IReadOnlyList<KLEPExecutableRuntime> ordered,
            ref KLEPKeySnapshot snapshot,
            List<KLEPTandemWaveTrace> waveTraces,
            List<KLEPExecutableStepTrace> allSteps,
            ref string faultExecutableId,
            ref KLEPExecutableLifecycleStage faultStage)
        {
            var tandems = new List<KLEPExecutableRuntime>();
            foreach (KLEPExecutableRuntime runtime in ordered)
            {
                if (runtime.Executable.ExecutionMode == KLEPExecutionMode.Tandem)
                {
                    tandems.Add(runtime);
                }
            }

            if (tandems.Count == 0)
            {
                return;
            }

            var processed = new HashSet<string>(IdComparer);
            while (processed.Count < tandems.Count)
            {
                KLEPKeySnapshot inputSnapshot = snapshot;
                var evaluations = new List<CandidateEvaluation>();
                var eligible = new List<KLEPExecutableRuntime>();
                var waveSteps = new List<KLEPExecutableStepTrace>();
                var outputResults = new List<KLEPExecutionResult>();

                foreach (KLEPExecutableRuntime runtime in tandems)
                {
                    string stableId = runtime.Executable.StableId;
                    if (processed.Contains(stableId))
                    {
                        continue;
                    }

                    KLEPEligibility eligibility =
                        runtime.Executable.EvaluateEligibility(inputSnapshot);
                    evaluations.Add(new CandidateEvaluation(
                        stableId, eligibility, null));
                    if (eligibility.IsEligible)
                    {
                        eligible.Add(runtime);
                        continue;
                    }

                    if (runtime.State == KLEPExecutableState.Running)
                    {
                        faultExecutableId = stableId;
                        faultStage = KLEPExecutableLifecycleStage.Exit;
                        try
                        {
                            if (runtime.TryCancel(
                                    inputSnapshot,
                                    inputSnapshot.WaveIndex,
                                    KLEPExecutableExitReason.LocksClosed,
                                    out KLEPExecutionResult cancelled))
                            {
                                var step = new KLEPExecutableStepTrace(
                                    KLEPExecutableStepKind.Cancellation,
                                    cancelled);
                                waveSteps.Add(step);
                                allSteps.Add(step);
                            }
                        }
                        catch
                        {
                            AddFaultResult(runtime, waveSteps,
                                KLEPExecutableStepKind.Cancellation);
                            AddLastStepOnce(waveSteps, allSteps);
                            faultStage = runtime.LastFaultStage ?? faultStage;
                            faultExecutableId = runtime.LastFaultExecutableId ??
                                faultExecutableId;
                            throw;
                        }

                        // A cancelled Tandem cannot re-enter this top-level Tick.
                        processed.Add(stableId);
                    }
                }

                if (eligible.Count == 0)
                {
                    waveTraces.Add(new KLEPTandemWaveTrace(
                        inputSnapshot,
                        evaluations,
                        waveSteps,
                        inputSnapshot,
                        false,
                        KLEPTandemWaveTermination.NoEligibleTandem));
                    break;
                }

                foreach (KLEPExecutableRuntime runtime in eligible)
                {
                    string stableId = runtime.Executable.StableId;
                    faultExecutableId = stableId;
                    faultStage = runtime.State == KLEPExecutableState.Idle
                        ? KLEPExecutableLifecycleStage.Enter
                        : KLEPExecutableLifecycleStage.Tick;
                    try
                    {
                        KLEPExecutionResult result = runtime.Advance(
                            inputSnapshot, inputSnapshot.WaveIndex);
                        outputResults.Add(result);
                        var step = new KLEPExecutableStepTrace(
                            KLEPExecutableStepKind.Tandem,
                            result);
                        waveSteps.Add(step);
                        allSteps.Add(step);
                    }
                    catch (Exception fault)
                    {
                        AddFaultResult(runtime, waveSteps,
                            KLEPExecutableStepKind.Tandem);
                        AddLastStepOnce(waveSteps, allSteps);
                        faultStage = runtime.LastFaultStage ?? faultStage;
                        faultExecutableId = runtime.LastFaultExecutableId ??
                            faultExecutableId;
                        try
                        {
                            AbortRunningWavePeers(
                                outputResults,
                                inputSnapshot,
                                waveSteps,
                                allSteps,
                                exceptExecutableId: stableId);
                        }
                        catch (Exception unwindFault)
                        {
                            throw new AggregateException(
                                "A Tandem faulted and an earlier wave peer also " +
                                "faulted while unwinding.",
                                fault,
                                unwindFault);
                        }

                        throw;
                    }

                    processed.Add(stableId);
                }

                faultStage = KLEPExecutableLifecycleStage.OutputApplication;
                bool localChanged;
                try
                {
                    localChanged = ApplyOutputs(outputResults, inputSnapshot);
                }
                catch (KLEPOutputBatchException outputFault)
                {
                    faultExecutableId = outputFault.SourceExecutableId;
                    KLEPExecutableRuntime faultingRuntime = FindRuntime(
                        outputFault.RootExecutableId);
                    Exception effectiveFault = outputFault.OriginalException;
                    try
                    {
                        AbortRunningWavePeers(
                            outputResults,
                            inputSnapshot,
                            waveSteps,
                            allSteps,
                            exceptExecutableId: outputFault.RootExecutableId);
                    }
                    catch (Exception unwindFault)
                    {
                        effectiveFault = new AggregateException(
                            "An output batch faulted and a Tandem peer also " +
                            "faulted while unwinding.",
                            outputFault.OriginalException,
                            unwindFault);
                    }

                    try
                    {
                        faultingRuntime.FaultAfterOutputApplication(
                            inputSnapshot,
                            inputSnapshot.WaveIndex,
                            effectiveFault,
                            outputFault.SourceExecutableId);
                    }
                    catch
                    {
                        AddFaultResult(
                            faultingRuntime,
                            waveSteps,
                            KLEPExecutableStepKind.Tandem);
                        AddLastStepOnce(waveSteps, allSteps);
                        faultStage = faultingRuntime.LastFaultStage ?? faultStage;
                        faultExecutableId =
                            faultingRuntime.LastFaultExecutableId ?? faultExecutableId;
                        throw;
                    }

                    throw new InvalidOperationException(
                        "Unreachable Tandem output fault path.");
                }
                if (localChanged)
                {
                    snapshot = new KLEPKeySnapshot(
                        CycleIndex,
                        LocalKeyStore,
                        GlobalKeyStore,
                        inputSnapshot.WaveIndex + 1);
                }

                KLEPTandemWaveTermination termination;
                if (processed.Count == tandems.Count)
                {
                    termination = KLEPTandemWaveTermination.AllTandemsProcessed;
                }
                else if (localChanged)
                {
                    termination = KLEPTandemWaveTermination.LocalStateChanged;
                }
                else
                {
                    termination = KLEPTandemWaveTermination.NoLocalStateChange;
                }

                waveTraces.Add(new KLEPTandemWaveTrace(
                    inputSnapshot,
                    evaluations,
                    waveSteps,
                    snapshot,
                    localChanged,
                    termination));

                if (!localChanged || processed.Count == tandems.Count)
                {
                    break;
                }
            }

        }

        private bool AdvanceSolo(
            IReadOnlyList<KLEPExecutableRuntime> ordered,
            KLEPKeySnapshot initialSnapshot,
            List<KLEPTandemWaveTrace> tandemWaves,
            KLEPKeySnapshot snapshot,
            float certaintyThreshold,
            KLEPGuidanceAdvice guidanceAdvice,
            IKLEPGoalStructuralSolutionObserver
                goalStructuralSolutionObserver,
            KLEPProjectedSatisfactionPolicy satisfactionPolicy,
            IKLEPCandidateStateProjectionObserver
                candidateStateProjectionObserver,
            IKLEPLearnedDesireSelectionPolicy
                learnedDesireSelectionPolicy,
            List<CandidateEvaluation> candidates,
            List<KLEPExecutableStepTrace> allSteps,
            out string selectedExecutableId,
            out KLEPGuidanceAdviceApplicationTrace guidanceApplication,
            ref string faultExecutableId,
            ref KLEPExecutableLifecycleStage faultStage)
        {
            selectedExecutableId = null;
            guidanceApplication = null;
            KLEPExecutableRuntime currentAtBoundary = null;
            if (currentSoloExecutableId != null)
            {
                for (int index = 0; index < ordered.Count; index++)
                {
                    KLEPExecutableRuntime candidate = ordered[index];
                    if (IdComparer.Equals(
                            candidate.Executable.StableId,
                            currentSoloExecutableId) &&
                        candidate.State == KLEPExecutableState.Running)
                    {
                        currentAtBoundary = candidate;
                        break;
                    }
                }
            }

            // Factual target evidence concludes the already-running outer Goal
            // before another Solo can be selected. The delegated root remains
            // nested evidence and is cancelled only if it was still Running.
            if (currentAtBoundary != null &&
                currentAtBoundary.IsStructuralGoal &&
                currentAtBoundary.StructuralGoalTargetKeyId.HasValue &&
                snapshot.Contains(
                    currentAtBoundary.StructuralGoalTargetKeyId.Value))
            {
                faultExecutableId = currentAtBoundary.Executable.StableId;
                faultStage = KLEPExecutableLifecycleStage.Exit;
                try
                {
                    if (!currentAtBoundary.TryCompleteStructuralGoal(
                            snapshot,
                            snapshot.WaveIndex,
                            out KLEPExecutionResult completed))
                    {
                        throw new InvalidOperationException(
                            $"Structural Goal '{currentAtBoundary.Executable.StableId}' " +
                            "could not complete from its factual target boundary.");
                    }

                    allSteps.Add(new KLEPExecutableStepTrace(
                        KLEPExecutableStepKind.Solo,
                        completed));
                    selectedExecutableId =
                        currentAtBoundary.Executable.StableId;
                    currentSoloExecutableId = null;
                    return true;
                }
                catch
                {
                    AddFaultResult(
                        currentAtBoundary,
                        allSteps,
                        KLEPExecutableStepKind.Solo);
                    faultStage = currentAtBoundary.LastFaultStage ?? faultStage;
                    faultExecutableId =
                        currentAtBoundary.LastFaultExecutableId ??
                        faultExecutableId;
                    currentSoloExecutableId = null;
                    throw;
                }
            }

            string leasedRootId = currentAtBoundary == null
                ? null
                : currentAtBoundary.ActiveStructuralStepExecutableId;
            var solos = new List<KLEPExecutableRuntime>();
            var candidateById = new Dictionary<string, CandidateEvaluation>(IdComparer);
            var structurallyUnadoptable = new HashSet<string>(IdComparer);
            foreach (KLEPExecutableRuntime runtime in ordered)
            {
                if (runtime.Executable.ExecutionMode != KLEPExecutionMode.Solo)
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(leasedRootId) &&
                    IdComparer.Equals(
                        runtime.Executable.StableId, leasedRootId))
                {
                    // This exact root is being advanced only through the outer
                    // Goal lease. Omitting it prevents a second selection and a
                    // duplicate top-level learning identity.
                    continue;
                }

                solos.Add(runtime);
                KLEPEligibility eligibility =
                    runtime.Executable.EvaluateEligibility(snapshot);
                KLEPExecutableScoreEvaluation score = null;
                bool structurallyAdoptable = true;
                if (runtime.IsStructuralGoal)
                {
                    KLEPKeyId target =
                        runtime.StructuralGoalTargetKeyId.Value;
                    if (snapshot.Contains(target))
                    {
                        structurallyAdoptable = false;
                    }
                    else if (eligibility.IsEligible)
                    {
                        faultExecutableId = runtime.Executable.StableId;
                        faultStage = KLEPExecutableLifecycleStage
                            .StructuralSolutionEvaluation;
                        structurallyAdoptable = EnsureStructuralSolution(
                            runtime,
                            snapshot,
                            goalStructuralSolutionObserver,
                            allSteps,
                            ref faultExecutableId,
                            ref faultStage);
                    }

                    if (!structurallyAdoptable)
                    {
                        structurallyUnadoptable.Add(
                            runtime.Executable.StableId);
                    }
                }

                if (eligibility.IsEligible && structurallyAdoptable)
                {
                    try
                    {
                        score = runtime.Executable.EvaluateScore(snapshot);
                    }
                    catch
                    {
                        faultExecutableId = runtime.Executable.StableId;
                        faultStage =
                            KLEPExecutableLifecycleStage.AttractionEvaluation;
                        throw;
                    }

                    if (satisfactionPolicy != null &&
                        satisfactionPolicy.Desires.Count > 0)
                    {
                        try
                        {
                            score = ApplyProjectedSatisfaction(
                                runtime.Executable,
                                snapshot,
                                score,
                                satisfactionPolicy,
                                candidateStateProjectionObserver);
                        }
                        catch
                        {
                            faultExecutableId = runtime.Executable.StableId;
                            faultStage = KLEPExecutableLifecycleStage
                                .ProjectedSatisfactionEvaluation;
                            throw;
                        }
                    }
                }
                var candidate = new CandidateEvaluation(
                    runtime.Executable.StableId,
                    eligibility,
                    score);
                candidates.Add(candidate);
                candidateById.Add(candidate.StableId, candidate);
            }

            if (learnedDesireSelectionPolicy != null)
            {
                try
                {
                    ApplyLearnedDesireExpectations(
                        snapshot,
                        learnedDesireSelectionPolicy,
                        solos,
                        candidates,
                        candidateById,
                        structurallyUnadoptable);
                }
                catch
                {
                    for (int index = 0; index < candidates.Count; index++)
                    {
                        if (candidates[index].IsEligible)
                        {
                            faultExecutableId = candidates[index].StableId;
                            break;
                        }
                    }

                    faultStage = KLEPExecutableLifecycleStage
                        .LearnedDesireExpectationEvaluation;
                    throw;
                }
            }

            try
            {
                if (EvaluatePreferences != null)
                {
                    EvaluatePreferences(snapshot, candidates);
                    foreach (var c in candidates) candidateById[c.StableId] = c;
                }
                if (Deliberate != null)
                {
                    var leader = SelectLeader(solos, candidateById, currentAtBoundary, certaintyThreshold);
                    var proposal = new KLEPDecisionTrace(CycleIndex, initialSnapshot,
                        snapshot, tandemWaves, candidates, allSteps, leader?.Executable.StableId,
                        currentSoloExecutableId, leader == null, null, null,
                        GetRootExecutableRuntimeSnapshot(), currentStructuralMapTrace);
                    guidanceAdvice = Deliberate(proposal);
                }
                ApplyGuidanceAdvice(
                    snapshot,
                    guidanceAdvice,
                    solos,
                    candidates,
                    candidateById,
                    out guidanceApplication);
            }
            catch
            {
                if (guidanceAdvice != null)
                {
                    faultExecutableId = guidanceAdvice.TargetExecutableId;
                    faultStage =
                        KLEPExecutableLifecycleStage.AttractionEvaluation;
                }

                throw;
            }

            KLEPExecutableRuntime current = null;
            if (currentSoloExecutableId != null)
            {
                foreach (KLEPExecutableRuntime runtime in solos)
                {
                    if (IdComparer.Equals(
                            runtime.Executable.StableId,
                            currentSoloExecutableId) &&
                        runtime.State == KLEPExecutableState.Running)
                    {
                        current = runtime;
                        break;
                    }
                }

                if (current == null)
                {
                    currentSoloExecutableId = null;
                }
            }

            if (current != null)
            {
                CandidateEvaluation currentCandidate =
                    candidateById[current.Executable.StableId];
                KLEPExecutableExitReason? cancelReason = null;
                if (!currentCandidate.IsEligible)
                {
                    cancelReason = KLEPExecutableExitReason.LocksClosed;
                }
                else if (!currentCandidate.Score.HasValue ||
                         currentCandidate.Score.Value <= certaintyThreshold)
                {
                    cancelReason = KLEPExecutableExitReason.BelowThreshold;
                }

                if (cancelReason.HasValue)
                {
                    CancelSolo(
                        current,
                        snapshot,
                        cancelReason.Value,
                        allSteps,
                        ref faultExecutableId,
                        ref faultStage);
                    current = null;
                    currentSoloExecutableId = null;
                }
            }

            var selected = SelectLeader(solos, candidateById, current, certaintyThreshold);

            if (current != null && selected != null &&
                !ReferenceEquals(current, selected))
            {
                CancelSolo(
                    current,
                    snapshot,
                    KLEPExecutableExitReason.Interrupted,
                    allSteps,
                    ref faultExecutableId,
                    ref faultStage);
                currentSoloExecutableId = null;
            }

            if (selected == null)
            {
                return false;
            }

            selectedExecutableId = selected.Executable.StableId;
            faultExecutableId = selectedExecutableId;
            faultStage = selected.State == KLEPExecutableState.Idle
                ? KLEPExecutableLifecycleStage.Enter
                : KLEPExecutableLifecycleStage.Tick;
            KLEPExecutionResult selectedResult;
            try
            {
                selectedResult = selected.Advance(snapshot, snapshot.WaveIndex);
                allSteps.Add(new KLEPExecutableStepTrace(
                    KLEPExecutableStepKind.Solo,
                    selectedResult));
            }
            catch
            {
                AddFaultResult(selected, allSteps, KLEPExecutableStepKind.Solo);
                faultStage = selected.LastFaultStage ?? faultStage;
                faultExecutableId = selected.LastFaultExecutableId ??
                    faultExecutableId;
                currentSoloExecutableId = null;
                throw;
            }

            // Solo output is deliberately left staged. It becomes visible at
            // the following top-level Local boundary, never in this snapshot.
            faultStage = KLEPExecutableLifecycleStage.OutputApplication;
            try
            {
                ApplyOutputs(
                    new[] { selectedResult },
                    snapshot,
                    publishLocalWithinBoundary: false);
            }
            catch (KLEPOutputBatchException outputFault)
            {
                faultExecutableId = outputFault.SourceExecutableId;
                currentSoloExecutableId = null;
                try
                {
                    selected.FaultAfterOutputApplication(
                        snapshot,
                        snapshot.WaveIndex,
                        outputFault.OriginalException,
                        outputFault.SourceExecutableId);
                }
                catch
                {
                    AddFaultResult(
                        selected,
                        allSteps,
                        KLEPExecutableStepKind.Solo);
                    faultStage = selected.LastFaultStage ?? faultStage;
                    faultExecutableId =
                        selected.LastFaultExecutableId ?? faultExecutableId;
                    throw;
                }

                throw new InvalidOperationException(
                    "Unreachable Solo output fault path.");
            }

            currentSoloExecutableId =
                selectedResult.State == KLEPExecutableState.Running
                    ? selectedExecutableId
                    : null;
            return true;
        }

        private bool EnsureStructuralSolution(
            KLEPExecutableRuntime goalRuntime,
            KLEPKeySnapshot snapshot,
            IKLEPGoalStructuralSolutionObserver solutionObserver,
            List<KLEPExecutableStepTrace> allSteps,
            ref string faultExecutableId,
            ref KLEPExecutableLifecycleStage faultStage)
        {
            if (goalRuntime == null || !goalRuntime.IsStructuralGoal)
            {
                throw new ArgumentException(
                    "Structural solution preparation requires a structural Goal " +
                    "runtime.",
                    nameof(goalRuntime));
            }

            if (solutionObserver == null)
            {
                throw new ArgumentNullException(nameof(solutionObserver));
            }

            if (acceptedStructuralMap == null ||
                !acceptedStructuralMap.IsValid ||
                !acceptedStructuralMap.TryGetExecutable(
                    goalRuntime.Executable.StableId,
                    out KLEPExecutableStructuralNode goalNode) ||
                !goalNode.IsStructuralGoal ||
                !goalNode.IsRoot)
            {
                throw new InvalidOperationException(
                    $"Structural Goal '{goalRuntime.Executable.StableId}' is " +
                    "missing from the valid accepted structural map.");
            }

            string providerStableId = RequireObserverIdentity(
                solutionObserver.StableId,
                "Goal structural-solution provider stable ID");
            string providerVersion = RequireObserverIdentity(
                solutionObserver.Version,
                "Goal structural-solution provider version");
            var request = new KLEPGoalStructuralSolutionRequest(
                goalRuntime.Executable.StableId,
                goalNode.RootTenureId,
                goalRuntime.StructuralGoalTargetKeyId.Value);

            KLEPGoalStructuralSolution cached =
                goalRuntime.StructuralSolution;
            if (cached != null &&
                StructuralSolutionBindingMatches(
                    cached,
                    request,
                    providerStableId,
                    providerVersion,
                    out List<KLEPExecutableRuntime> ignoredBindings))
            {
                if (!IdComparer.Equals(
                        providerStableId, solutionObserver.StableId) ||
                    !IdComparer.Equals(
                        providerVersion, solutionObserver.Version))
                {
                    throw new InvalidOperationException(
                        $"Goal structural-solution provider '{providerStableId}' " +
                        "changed identity while cached evidence was validated.");
                }

                return cached.HasExecutableSolution;
            }

            // A stale route cannot remain live. Cancelling the outer Goal also
            // unwinds its exact active lease before the evidence is replaced.
            bool cancelledThisTick = false;
            if (goalRuntime.State == KLEPExecutableState.Running)
            {
                CancelSolo(
                    goalRuntime,
                    snapshot,
                    KLEPExecutableExitReason.Interrupted,
                    allSteps,
                    ref faultExecutableId,
                    ref faultStage);
                if (IdComparer.Equals(
                        currentSoloExecutableId,
                        goalRuntime.Executable.StableId))
                {
                    currentSoloExecutableId = null;
                }

                cancelledThisTick = true;
            }

            faultExecutableId = goalRuntime.Executable.StableId;
            faultStage = KLEPExecutableLifecycleStage
                .StructuralSolutionEvaluation;
            goalRuntime.ClearStructuralSolution();
            KLEPGoalStructuralSolution observed =
                solutionObserver.ObserveGoalStructuralSolution(
                    acceptedStructuralMap,
                    request);
            if (!IdComparer.Equals(
                    providerStableId, solutionObserver.StableId) ||
                !IdComparer.Equals(
                    providerVersion, solutionObserver.Version))
            {
                throw new InvalidOperationException(
                    $"Goal structural-solution provider '{providerStableId}' " +
                    "changed identity during its query.");
            }

            ValidateStructuralSolution(
                observed,
                request,
                providerStableId,
                providerVersion,
                out List<KLEPExecutableRuntime> stepRuntimes);
            goalRuntime.InstallStructuralSolution(observed, stepRuntimes);
            return observed.HasExecutableSolution && !cancelledThisTick;
        }

        private void ValidateStructuralSolution(
            KLEPGoalStructuralSolution solution,
            KLEPGoalStructuralSolutionRequest request,
            string providerStableId,
            string providerVersion,
            out List<KLEPExecutableRuntime> stepRuntimes)
        {
            if (solution == null)
            {
                throw new InvalidOperationException(
                    "A Goal structural-solution provider returned no evidence.");
            }

            if (!Enum.IsDefined(
                    typeof(KLEPGoalStructuralSolutionDisposition),
                    solution.Disposition) ||
                !StructuralSolutionBindingMatches(
                    solution,
                    request,
                    providerStableId,
                    providerVersion,
                    out stepRuntimes))
            {
                throw new InvalidOperationException(
                    "A Goal structural-solution provider returned stale, " +
                    "malformed, or differently bound evidence.");
            }
        }

        private bool StructuralSolutionBindingMatches(
            KLEPGoalStructuralSolution solution,
            KLEPGoalStructuralSolutionRequest request,
            string providerStableId,
            string providerVersion,
            out List<KLEPExecutableRuntime> stepRuntimes)
        {
            stepRuntimes = new List<KLEPExecutableRuntime>();
            if (solution == null || solution.Provenance == null ||
                !IdComparer.Equals(
                    providerStableId,
                    solution.Provenance.ProviderStableId) ||
                !IdComparer.Equals(
                    providerVersion,
                    solution.Provenance.ProviderVersion) ||
                !IdComparer.Equals(
                    acceptedStructuralMap.Snapshot.ProposedCatalogRevision,
                    solution.Provenance.CatalogRevision) ||
                !acceptedStructuralMap.Fingerprint.Equals(
                    solution.Provenance.CatalogFingerprint) ||
                !IdComparer.Equals(
                    request.RequestingGoalStableId,
                    solution.Provenance.RequestingGoalStableId) ||
                !IdComparer.Equals(
                    request.RequestingGoalTenureId,
                    solution.Provenance.RequestingGoalTenureId) ||
                request.TargetKeyId != solution.Provenance.TargetKeyId)
            {
                return false;
            }

            if (!solution.HasExecutableSolution)
            {
                return solution.Steps.Count == 0;
            }

            if (solution.Steps.Count == 0 ||
                solution.Cost == null ||
                solution.Cost.DistinctStepCount != solution.Steps.Count ||
                string.IsNullOrWhiteSpace(solution.CanonicalRoute))
            {
                return false;
            }

            var seenSteps = new HashSet<string>(IdComparer);
            bool routeNamesTarget = false;
            for (int index = 0; index < solution.Steps.Count; index++)
            {
                KLEPGoalStructuralSolutionStep step = solution.Steps[index];
                if (step == null || step.StepIndex != index ||
                    !seenSteps.Add(step.ExecutableStableId) ||
                    !acceptedStructuralMap.TryGetExecutable(
                        step.ExecutableStableId,
                        out KLEPExecutableStructuralNode node) ||
                    !IdComparer.Equals(step.Path, node.Path) ||
                    !node.IsRoot ||
                    node.IsGoalRecipe ||
                    node.ExecutionMode != KLEPExecutionMode.Solo ||
                    !IdComparer.Equals(node.RootTenureId, step.RootTenureId) ||
                    !registrationTenureIds.TryGetValue(
                        step.ExecutableStableId,
                        out string activeTenure) ||
                    !IdComparer.Equals(activeTenure, step.RootTenureId) ||
                    !runtimes.TryGetValue(
                        step.ExecutableStableId,
                        out KLEPExecutableRuntime runtime) ||
                    runtime.Executable is KLEPGoal)
                {
                    stepRuntimes.Clear();
                    return false;
                }

                for (int outputIndex = 0;
                     outputIndex < step.RequiredOutputKeyIds.Count;
                     outputIndex++)
                {
                    KLEPKeyId requiredOutput =
                        step.RequiredOutputKeyIds[outputIndex];
                    bool declared = false;
                    for (int declaredIndex = 0;
                         declaredIndex < node.GuaranteedDeclaredOutputs.Count;
                         declaredIndex++)
                    {
                        if (node.GuaranteedDeclaredOutputs[declaredIndex].KeyId ==
                            requiredOutput)
                        {
                            declared = true;
                            break;
                        }
                    }

                    if (!declared)
                    {
                        stepRuntimes.Clear();
                        return false;
                    }

                    routeNamesTarget |= requiredOutput == request.TargetKeyId;
                }

                stepRuntimes.Add(runtime);
            }

            return routeNamesTarget;
        }

        private KLEPExecutableScoreEvaluation ApplyProjectedSatisfaction(
            KLEPExecutableBase executable,
            KLEPKeySnapshot currentSnapshot,
            KLEPExecutableScoreEvaluation authoredScore,
            KLEPProjectedSatisfactionPolicy policy,
            IKLEPCandidateStateProjectionObserver projectionObserver)
        {
            if (acceptedStructuralMap == null ||
                !acceptedStructuralMap.IsValid)
            {
                throw new InvalidOperationException(
                    "Projected satisfaction requires one valid accepted " +
                    "Executable structural map.");
            }

            if (!acceptedStructuralMap.TryGetExecutable(
                    executable.StableId,
                    out KLEPExecutableStructuralNode node) ||
                !node.IsRoot)
            {
                throw new InvalidOperationException(
                    $"Executable '{executable.StableId}' is missing from the " +
                    "accepted root-candidate map.");
            }

            if (projectionObserver == null)
            {
                throw new InvalidOperationException(
                    "Projected satisfaction requires an explicit or " +
                    "baseline candidate-state projection Observer.");
            }

            string observerId = RequireObserverIdentity(
                projectionObserver.StableId,
                "Candidate-state projection Observer stable ID");
            string observerVersion = RequireObserverIdentity(
                projectionObserver.Version,
                "Candidate-state projection Observer version");
            var request = new KLEPCandidateStateProjectionRequest(
                acceptedStructuralMap.Snapshot.ProposedCatalogRevision,
                acceptedStructuralMap.Fingerprint,
                executable.StableId,
                node.RootTenureId,
                currentSnapshot,
                KLEPCandidateStateProjectionHorizon.SuccessfulRunCompletion);
            KLEPCandidateStateProjection projection =
                projectionObserver.ProjectCandidateState(request);
            if (!StringComparer.Ordinal.Equals(
                    observerId, projectionObserver.StableId) ||
                !StringComparer.Ordinal.Equals(
                    observerVersion, projectionObserver.Version))
            {
                throw new InvalidOperationException(
                    $"Candidate-state projection Observer '{observerId}' " +
                    "changed identity during projection.");
            }

            ValidateCandidateStateProjection(
                request,
                projection,
                observerId,
                observerVersion);
            KLEPProjectedSatisfactionEvaluation evaluation =
                policy.Evaluate(request, projection);
            return authoredScore.WithProjectedSatisfaction(evaluation);
        }

        private void ApplyLearnedDesireExpectations(
            KLEPKeySnapshot snapshot,
            IKLEPLearnedDesireSelectionPolicy policy,
            IReadOnlyList<KLEPExecutableRuntime> solos,
            List<CandidateEvaluation> candidates,
            Dictionary<string, CandidateEvaluation> candidateById,
            ISet<string> structurallyUnadoptable)
        {
            var requested = new List<KLEPLearnedDesireSelectionCandidate>();
            for (int index = 0; index < solos.Count; index++)
            {
                KLEPExecutableRuntime runtime = solos[index];
                CandidateEvaluation candidate =
                    candidateById[runtime.Executable.StableId];
                if (!candidate.IsEligible ||
                    (structurallyUnadoptable != null &&
                     structurallyUnadoptable.Contains(candidate.StableId)))
                {
                    continue;
                }

                if (candidate.ScoreEvaluation == null)
                {
                    throw new InvalidOperationException(
                        $"Eligible candidate '{candidate.StableId}' has no score.");
                }

                if (acceptedStructuralMap == null ||
                    !acceptedStructuralMap.IsValid ||
                    !acceptedStructuralMap.TryGetExecutable(
                        candidate.StableId,
                        out KLEPExecutableStructuralNode node) ||
                    !node.IsRoot)
                {
                    throw new InvalidOperationException(
                        $"Eligible candidate '{candidate.StableId}' is missing " +
                        "from the valid accepted root map.");
                }

                requested.Add(new KLEPLearnedDesireSelectionCandidate(
                    candidate.StableId,
                    node.RootTenureId,
                    candidate.Score.Value,
                    IdComparer.Equals(
                        candidate.StableId, currentSoloExecutableId) &&
                    runtime.State == KLEPExecutableState.Running));
            }

            // The optional authority is not consulted when Core has nothing
            // already eligible for it to compare.
            if (requested.Count == 0)
            {
                return;
            }

            string policyId = RequireObserverIdentity(
                policy.StableId,
                "Learned Desire selection policy stable ID");
            string policyVersion = RequireObserverIdentity(
                policy.Version,
                "Learned Desire selection policy version");
            string bindingFingerprint = RequireObserverIdentity(
                policy.BindingFingerprint,
                "Learned Desire selection binding fingerprint");
            var request = new KLEPLearnedDesireSelectionRequest(
                policyId,
                policyVersion,
                bindingFingerprint,
                acceptedStructuralMap,
                snapshot,
                requested);

            KLEPLearnedDesireSelectionBatch batch = policy.Evaluate(request);
            if (!IdComparer.Equals(policyId, policy.StableId) ||
                !IdComparer.Equals(policyVersion, policy.Version) ||
                !IdComparer.Equals(
                    bindingFingerprint, policy.BindingFingerprint))
            {
                throw new InvalidOperationException(
                    $"Learned Desire policy '{policyId}' changed identity or " +
                    "bindings during evaluation.");
            }

            ValidateLearnedDesireBatch(request, batch);

            // Build every adjusted score before publishing any of them into the
            // candidate set. Overflow or malformed evidence therefore faults
            // the whole batch without a partially influenced trace.
            var adjusted = new List<CandidateEvaluation>(requested.Count);
            for (int index = 0; index < requested.Count; index++)
            {
                KLEPLearnedDesireSelectionCandidate requestedCandidate =
                    requested[index];
                CandidateEvaluation original =
                    candidateById[requestedCandidate.ExecutableStableId];
                KLEPLearnedDesireCandidateEvaluation boundEvaluation =
                    batch.Candidates[index].BindAgentEvidence(request);
                KLEPExecutableScoreEvaluation score = original.ScoreEvaluation
                    .WithLearnedDesireExpectation(boundEvaluation);
                adjusted.Add(original.WithScore(score));
            }

            for (int index = 0; index < adjusted.Count; index++)
            {
                CandidateEvaluation value = adjusted[index];
                candidateById[value.StableId] = value;
                for (int candidateIndex = 0;
                     candidateIndex < candidates.Count;
                     candidateIndex++)
                {
                    if (IdComparer.Equals(
                            candidates[candidateIndex].StableId,
                            value.StableId))
                    {
                        candidates[candidateIndex] = value;
                        break;
                    }
                }
            }
        }

        private static void ValidateLearnedDesireBatch(
            KLEPLearnedDesireSelectionRequest request,
            KLEPLearnedDesireSelectionBatch batch)
        {
            if (batch == null)
            {
                throw new InvalidOperationException(
                    "A learned Desire policy returned no result batch.");
            }

            if (!IdComparer.Equals(
                    request.PolicyStableId, batch.PolicyStableId) ||
                !IdComparer.Equals(
                    request.PolicyVersion, batch.PolicyVersion) ||
                !IdComparer.Equals(
                    request.BindingFingerprint, batch.BindingFingerprint) ||
                !IdComparer.Equals(
                    request.CatalogRevision, batch.CatalogRevision) ||
                !request.CatalogFingerprint.Equals(batch.CatalogFingerprint) ||
                !request.CurrentEvidenceFingerprint.Equals(
                    batch.CurrentEvidenceFingerprint))
            {
                throw new InvalidOperationException(
                    "A learned Desire result batch was bound to a different " +
                    "policy, binding set, catalog, or Key snapshot.");
            }

            if (batch.Candidates.Count != request.Candidates.Count)
            {
                throw new InvalidOperationException(
                    "A learned Desire result batch was not complete for the " +
                    "ordered eligible candidate set.");
            }

            for (int index = 0; index < request.Candidates.Count; index++)
            {
                KLEPLearnedDesireSelectionCandidate expected =
                    request.Candidates[index];
                KLEPLearnedDesireCandidateEvaluation actual =
                    batch.Candidates[index];
                if (!IdComparer.Equals(
                        request.PolicyStableId, actual.PolicyStableId) ||
                    !IdComparer.Equals(
                        request.PolicyVersion, actual.PolicyVersion) ||
                    !IdComparer.Equals(
                        request.BindingFingerprint,
                        actual.BindingFingerprint) ||
                    !batch.EvidenceFrame.Equals(actual.EvidenceFrame) ||
                    !IdComparer.Equals(
                        expected.ExecutableStableId,
                        actual.TargetExecutableId) ||
                    !IdComparer.Equals(
                        expected.RootTenureId,
                        actual.TargetRootTenureId) ||
                    expected.PrePolicyScore != actual.PrePolicyScore ||
                    expected.IsCurrentRunning != actual.WasCurrentRunning ||
                    float.IsNaN(actual.ScoreContribution) ||
                    float.IsInfinity(actual.ScoreContribution))
                {
                    throw new InvalidOperationException(
                        $"Learned Desire result {index} did not exactly match " +
                        "its requested policy, binding, root, tenure, or score.");
                }

                if (actual.Disposition !=
                    KLEPLearnedDesireCandidateDisposition.Unbound)
                {
                    if (!request.AcceptedStructuralMap.TryGetExecutable(
                            actual.EffectSourceExecutableId,
                            out KLEPExecutableStructuralNode effectSource) ||
                        !IdComparer.Equals(
                            expected.RootTenureId,
                            effectSource.RootTenureId))
                    {
                        throw new InvalidOperationException(
                            $"Learned Desire result '{actual.TargetExecutableId}' " +
                            "used an effect source outside its accepted root tenure.");
                    }
                }

                double tracedContribution = 0d;
                for (int desireIndex = 0;
                     desireIndex < actual.Desires.Count;
                     desireIndex++)
                {
                    KLEPLearnedDesireContributionTrace desire =
                        actual.Desires[desireIndex];
                    if (desire.LearnedRevision !=
                        actual.EvidenceFrame.CriticRevision)
                    {
                        throw new InvalidOperationException(
                            "A learned Desire term used a different critic revision.");
                    }

                    float contribution = ValidateLearnedDesireTerm(desire);
                    if (float.IsNaN(contribution) ||
                        float.IsInfinity(contribution))
                    {
                        throw new InvalidOperationException(
                            "A learned Desire term was not finite.");
                    }

                    tracedContribution += contribution;
                    if (double.IsNaN(tracedContribution) ||
                        double.IsInfinity(tracedContribution) ||
                        tracedContribution > float.MaxValue ||
                        tracedContribution < -float.MaxValue)
                    {
                        throw new InvalidOperationException(
                            "Learned Desire terms exceeded the finite score range.");
                    }
                }

                if ((float)tracedContribution != actual.ScoreContribution)
                {
                    throw new InvalidOperationException(
                        $"Learned Desire result '{actual.TargetExecutableId}' " +
                        "did not equal the sum of its per-Desire terms.");
                }
            }
        }

        private static float ValidateLearnedDesireTerm(
            KLEPLearnedDesireContributionTrace desire)
        {
            bool mustAbstain;
            switch (desire.Disposition)
            {
                case KLEPLearnedDesireContributionDisposition.Applied:
                    if (desire.Support <= 0 ||
                        desire.Confidence <= 0f ||
                        desire.CurrentWeight <= 0f ||
                        desire.CurrentPressure <= 0f ||
                        desire.SelectionScale <= 0f)
                    {
                        throw new InvalidOperationException(
                            "An applied learned Desire term lacks positive " +
                            "support, confidence, weight, pressure, or scale.");
                    }

                    mustAbstain = false;
                    break;
                case KLEPLearnedDesireContributionDisposition.UnknownEvidence:
                    if (desire.Support != 0)
                    {
                        throw new InvalidOperationException(
                            "Unknown learned Desire evidence cannot claim support.");
                    }

                    mustAbstain = true;
                    break;
                case KLEPLearnedDesireContributionDisposition.ZeroWeight:
                    if (desire.CurrentWeight != 0f)
                    {
                        throw new InvalidOperationException(
                            "A zero-weight abstention must carry zero weight.");
                    }

                    mustAbstain = true;
                    break;
                case KLEPLearnedDesireContributionDisposition.ZeroPressure:
                    if (desire.CurrentPressure != 0f)
                    {
                        throw new InvalidOperationException(
                            "A zero-pressure abstention must carry zero pressure.");
                    }

                    mustAbstain = true;
                    break;
                case KLEPLearnedDesireContributionDisposition.ZeroConfidence:
                    if (desire.Confidence != 0f)
                    {
                        throw new InvalidOperationException(
                            "A zero-confidence abstention must carry zero confidence.");
                    }

                    mustAbstain = true;
                    break;
                case KLEPLearnedDesireContributionDisposition.ZeroScale:
                    if (desire.SelectionScale != 0f)
                    {
                        throw new InvalidOperationException(
                            "A zero-scale abstention must carry zero scale.");
                    }

                    mustAbstain = true;
                    break;
                default:
                    throw new InvalidOperationException(
                        "A learned Desire term has an unknown disposition.");
            }

            if (mustAbstain)
            {
                if (desire.ScoreContribution != 0f)
                {
                    throw new InvalidOperationException(
                        "A learned Desire abstention must contribute exactly zero.");
                }

                return 0f;
            }

            double calculated =
                (double)desire.SelectionScale * desire.CurrentWeight *
                desire.CurrentPressure * desire.Confidence * desire.MeanEffect;
            if (double.IsNaN(calculated) ||
                double.IsInfinity(calculated) ||
                calculated > float.MaxValue ||
                calculated < -float.MaxValue)
            {
                throw new InvalidOperationException(
                    "A learned Desire term exceeded the finite score range.");
            }

            float expected = (float)calculated;
            if (expected != desire.ScoreContribution)
            {
                throw new InvalidOperationException(
                    "A learned Desire term does not match the accepted " +
                    "scale * weight * pressure * confidence * mean formula.");
            }

            return expected;
        }

        private static void ValidateCandidateStateProjection(
            KLEPCandidateStateProjectionRequest request,
            KLEPCandidateStateProjection projection,
            string observerId,
            string observerVersion)
        {
            if (projection == null)
            {
                throw new InvalidOperationException(
                    "A candidate-state projection Observer returned no result.");
            }

            if (!StringComparer.Ordinal.Equals(
                    observerId, projection.ProjectorStableId) ||
                !StringComparer.Ordinal.Equals(
                    observerVersion, projection.ProjectorVersion))
            {
                throw new InvalidOperationException(
                    "Candidate-state projection provenance does not match " +
                    "the injected Observer.");
            }

            if (!StringComparer.Ordinal.Equals(
                    request.CatalogRevision, projection.CatalogRevision) ||
                !request.CatalogFingerprint.Equals(
                    projection.CatalogFingerprint) ||
                !StringComparer.Ordinal.Equals(
                    request.TargetExecutableId,
                    projection.TargetExecutableId) ||
                !StringComparer.Ordinal.Equals(
                    request.TargetRootTenureId,
                    projection.TargetRootTenureId) ||
                !request.CurrentEvidenceFingerprint.Equals(
                    projection.CurrentEvidenceFingerprint) ||
                request.Horizon != projection.Horizon)
            {
                throw new InvalidOperationException(
                    "A candidate-state projection was stale or bound to a " +
                    "different catalog, root tenure, current evidence, or horizon.");
            }
        }

        private static KLEPExecutableRuntime SelectLeader(
            List<KLEPExecutableRuntime> solos, Dictionary<string, CandidateEvaluation> byId,
            KLEPExecutableRuntime current, float threshold)
        {
            // Stable order breaks ties unless the current running Solo ties.
            KLEPExecutableRuntime best = null;
            float score = threshold;
            foreach (var runtime in solos)
            {
                var candidate = byId[runtime.Executable.StableId];
                if (!candidate.IsEligible || !candidate.Score.HasValue || candidate.Score.Value <= threshold)
                    continue;
                if (candidate.Score.Value > score ||
                    (candidate.Score.Value == score && ReferenceEquals(current, runtime)))
                {
                    best = runtime;
                    score = candidate.Score.Value;
                }
            }
            return best;
        }

        private static void ApplyGuidanceAdvice(
            KLEPKeySnapshot snapshot,
            KLEPGuidanceAdvice advice,
            IReadOnlyList<KLEPExecutableRuntime> solos,
            List<CandidateEvaluation> candidates,
            Dictionary<string, CandidateEvaluation> candidateById,
            out KLEPGuidanceAdviceApplicationTrace application)
        {
            application = null;
            if (advice == null)
            {
                return;
            }

            KLEPKeyEnvironmentSignature observed =
                KLEPKeyEnvironmentSignature.FromSnapshot(snapshot);
            KLEPGuidanceEvidenceFingerprint observedEvidence =
                KLEPGuidanceEvidenceFingerprint.FromSnapshot(snapshot);
            if (!advice.Environment.Equals(observed))
            {
                application = new KLEPGuidanceAdviceApplicationTrace(
                    advice,
                    KLEPGuidanceAdviceApplicationKind.StaleEnvironment,
                    observed,
                    observedEvidence,
                    null,
                    null);
                return;
            }

            if (advice.EvidenceFingerprint != null &&
                !advice.EvidenceFingerprint.Equals(observedEvidence))
            {
                application = new KLEPGuidanceAdviceApplicationTrace(
                    advice,
                    KLEPGuidanceAdviceApplicationKind.StaleEvidence,
                    observed,
                    observedEvidence,
                    null,
                    null);
                return;
            }

            if (!candidateById.TryGetValue(
                    advice.TargetExecutableId, out CandidateEvaluation target))
            {
                application = new KLEPGuidanceAdviceApplicationTrace(
                    advice,
                    KLEPGuidanceAdviceApplicationKind.TargetMissing,
                    observed,
                    observedEvidence,
                    null,
                    null);
                return;
            }

            if (!target.IsEligible || target.ScoreEvaluation == null)
            {
                application = new KLEPGuidanceAdviceApplicationTrace(
                    advice,
                    KLEPGuidanceAdviceApplicationKind.TargetIneligible,
                    observed,
                    observedEvidence,
                    target.Score,
                    null);
                return;
            }

            if (advice.TargetRegistrationToken != null)
            {
                KLEPExecutableRuntime currentRegistration = null;
                for (int index = 0; index < solos.Count; index++)
                {
                    if (IdComparer.Equals(
                            solos[index].Executable.StableId,
                            advice.TargetExecutableId))
                    {
                        currentRegistration = solos[index];
                        break;
                    }
                }

                if (!ReferenceEquals(
                        advice.TargetRegistrationToken,
                        currentRegistration))
                {
                    application = new KLEPGuidanceAdviceApplicationTrace(
                        advice,
                        KLEPGuidanceAdviceApplicationKind
                            .TargetRegistrationChanged,
                        observed,
                        observedEvidence,
                        target.Score,
                        null);
                    return;
                }
            }

            float preObserverScore = target.Score.Value;
            KLEPExecutableScoreEvaluation influenced =
                target.ScoreEvaluation.WithObserverInfluence(
                    advice.ObserverStableId,
                    advice.ScoreDelta);
            CandidateEvaluation adjusted = target.WithScore(influenced);
            candidateById[advice.TargetExecutableId] = adjusted;
            for (int index = 0; index < candidates.Count; index++)
            {
                if (IdComparer.Equals(
                        candidates[index].StableId,
                        advice.TargetExecutableId))
                {
                    candidates[index] = adjusted;
                    break;
                }
            }

            application = new KLEPGuidanceAdviceApplicationTrace(
                advice,
                KLEPGuidanceAdviceApplicationKind.Applied,
                observed,
                observedEvidence,
                preObserverScore,
                influenced.Total);
        }

        private void CancelSolo(
            KLEPExecutableRuntime runtime,
            KLEPKeySnapshot snapshot,
            KLEPExecutableExitReason reason,
            List<KLEPExecutableStepTrace> allSteps,
            ref string faultExecutableId,
            ref KLEPExecutableLifecycleStage faultStage)
        {
            faultExecutableId = runtime.Executable.StableId;
            faultStage = KLEPExecutableLifecycleStage.Exit;
            try
            {
                if (runtime.TryCancel(
                        snapshot,
                        snapshot.WaveIndex,
                        reason,
                        out KLEPExecutionResult result))
                {
                    allSteps.Add(new KLEPExecutableStepTrace(
                        KLEPExecutableStepKind.Cancellation,
                        result));
                }
            }
            catch
            {
                AddFaultResult(runtime, allSteps,
                    KLEPExecutableStepKind.Cancellation);
                faultStage = runtime.LastFaultStage ?? faultStage;
                faultExecutableId = runtime.LastFaultExecutableId ??
                    faultExecutableId;
                if (IdComparer.Equals(
                        currentSoloExecutableId,
                        runtime.Executable.StableId))
                {
                    currentSoloExecutableId = null;
                }

                throw;
            }
        }

        private bool ApplyOutputs(
            IEnumerable<KLEPExecutionResult> results,
            KLEPKeySnapshot inputSnapshot,
            bool publishLocalWithinBoundary = true)
        {
            var outputs = new List<BufferedOutput>();
            foreach (KLEPExecutionResult result in results)
            {
                foreach (KLEPExecutableOutput output in result.Outputs)
                {
                    outputs.Add(new BufferedOutput(
                        result.ExecutableStableId,
                        output));
                }
            }

            if (outputs.Count == 0)
            {
                return false;
            }

            BufferedOutput current = outputs[0];
            try
            {
                var targetedFacts = new HashSet<KLEPKeyOccurrenceId>();
                var additionScopes = new Dictionary<KLEPKeyId, KLEPKeyScope>();
                var allocations = new Dictionary<KLEPKeyStore, int>();
                foreach (BufferedOutput buffered in outputs)
                {
                    current = buffered;
                    KLEPExecutableOutput output = buffered.Output;
                    KLEPKeyStore store = GetStore(output.Scope);
                    if (output.Kind == KLEPExecutableOutputKind.Remove ||
                        output.Kind == KLEPExecutableOutputKind.Replace)
                    {
                        if (!store.CanStageExact(output.Target) ||
                            !SnapshotContainsExact(inputSnapshot, output.Target))
                        {
                            throw new InvalidOperationException(
                                $"Executable '{output.SourceExecutableId}' cannot " +
                                $"{output.Kind} Key occurrence " +
                                $"'{output.Target.OccurrenceId}' because it is not " +
                                "an exact available fact owned by the target store.");
                        }

                        if (!targetedFacts.Add(output.Target.OccurrenceId))
                        {
                            throw new InvalidOperationException(
                                $"One output batch targets Key occurrence " +
                                $"'{output.Target.OccurrenceId}' more than once. " +
                                "Conflicting exact-fact operations are not applied.");
                        }
                    }

                    if (output.Kind == KLEPExecutableOutputKind.Add)
                    {
                        ValidateNoCrossScopeCollision(
                            output,
                            inputSnapshot,
                            additionScopes);
                    }

                    if (output.Kind == KLEPExecutableOutputKind.Add ||
                        output.Kind == KLEPExecutableOutputKind.Replace)
                    {
                        allocations.TryGetValue(store, out int count);
                        allocations[store] = count + 1;
                    }
                }

                foreach (KeyValuePair<KLEPKeyStore, int> allocation in allocations)
                {
                    if (!allocation.Key.CanAllocateOccurrences(allocation.Value))
                    {
                        throw new InvalidOperationException(
                            $"KeyStore '{allocation.Key.StableId}' cannot allocate " +
                            $"{allocation.Value} output occurrences.");
                    }
                }

                KLEPKeyStore.PendingCheckpoint localCheckpoint =
                    LocalKeyStore.CapturePendingCheckpoint();
                KLEPKeyStore.PendingCheckpoint globalCheckpoint =
                    GlobalKeyStore?.CapturePendingCheckpoint();
                bool hasLocalOutput = false;
                try
                {
                    foreach (BufferedOutput buffered in outputs)
                    {
                        current = buffered;
                        KLEPExecutableOutput output = buffered.Output;
                        KLEPKeyStore store = GetStore(output.Scope);
                        switch (output.Kind)
                        {
                            case KLEPExecutableOutputKind.Add:
                                store.CreateAndStage(
                                    output.Definition,
                                    output.Payload,
                                    sourceId: output.SourceExecutableId);
                                break;

                            case KLEPExecutableOutputKind.Remove:
                                if (!store.StageRemove(output.Target))
                                {
                                    throw new InvalidOperationException(
                                        $"Key occurrence " +
                                        $"'{output.Target.OccurrenceId}' could not " +
                                        "be staged for exact removal.");
                                }

                                break;

                            case KLEPExecutableOutputKind.Replace:
                                store.ReplaceAndStage(
                                    output.Target,
                                    output.Payload,
                                    sourceId: output.SourceExecutableId);
                                break;

                            default:
                                throw new InvalidOperationException(
                                    $"Unknown Executable output kind " +
                                    $"'{output.Kind}'.");
                        }

                        if (output.Scope == KLEPKeyScope.Local)
                        {
                            hasLocalOutput = true;
                        }
                    }

                    return publishLocalWithinBoundary && hasLocalOutput &&
                        LocalKeyStore.CommitWithinBoundary(CycleIndex);
                }
                catch
                {
                    LocalKeyStore.RestorePendingCheckpoint(localCheckpoint);
                    if (GlobalKeyStore != null)
                    {
                        GlobalKeyStore.RestorePendingCheckpoint(globalCheckpoint);
                    }

                    throw;
                }
            }
            catch (KLEPOutputBatchException)
            {
                throw;
            }
            catch (Exception fault)
            {
                throw new KLEPOutputBatchException(
                    current.RootExecutableId,
                    current.Output.SourceExecutableId,
                    fault);
            }
        }

        private void ValidateNoCrossScopeCollision(
            KLEPExecutableOutput output,
            KLEPKeySnapshot inputSnapshot,
            Dictionary<KLEPKeyId, KLEPKeyScope> additionScopes)
        {
            if (additionScopes.TryGetValue(
                    output.KeyId, out KLEPKeyScope batchScope) &&
                batchScope != output.Scope)
            {
                throw new InvalidOperationException(
                    $"Output batch adds Key '{output.KeyId}' in both Local and " +
                    "Global scope.");
            }

            additionScopes[output.KeyId] = output.Scope;
            foreach (KLEPKeyFact fact in inputSnapshot.Facts)
            {
                if (fact.KeyId == output.KeyId && fact.Scope != output.Scope)
                {
                    throw new InvalidOperationException(
                        $"Executable '{output.SourceExecutableId}' cannot add " +
                        $"{output.Scope} Key '{output.KeyId}' while the same stable " +
                        $"Key ID is visible as {fact.Scope}.");
                }
            }

            KLEPKeyStore oppositeStore = output.Scope == KLEPKeyScope.Local
                ? GlobalKeyStore
                : LocalKeyStore;
            if (oppositeStore != null &&
                oppositeStore.HasPendingAddition(output.KeyId))
            {
                throw new InvalidOperationException(
                    $"Executable '{output.SourceExecutableId}' cannot add " +
                    $"{output.Scope} Key '{output.KeyId}' while an opposite-scope " +
                    "occurrence is already pending.");
            }
        }

        private void RejectRegistrationBoundary(
            IEnumerable<KLEPExecutableBase> registrations,
            IKLEPExecutableStructuralObserver structuralObserver)
        {
            var rejectedIds = new HashSet<string>(IdComparer);
            foreach (KLEPExecutableBase registration in registrations)
            {
                if (registration == null ||
                    !rejectedIds.Add(registration.StableId))
                {
                    continue;
                }

                if (executables.TryGetValue(
                        registration.StableId,
                        out KLEPExecutableBase executable) &&
                    ReferenceEquals(executable, registration))
                {
                    executable.ReleaseNeuronOwnership(StableId);
                    executables.Remove(registration.StableId);
                    registrationTenureIds.Remove(registration.StableId);
                }
                else
                {
                    registration.ReleaseNeuronOwnership(StableId);
                }

                runtimes.Remove(registration.StableId);
                if (IdComparer.Equals(
                        currentSoloExecutableId,
                        registration.StableId))
                {
                    currentSoloExecutableId = null;
                }
            }

            KLEPStructuralMapDecisionTrace attemptedTrace =
                currentStructuralMapTrace;
            neuron.RejectProposedCatalogChanges();
            // The proposal was already accepted structurally, but its runtime
            // registration boundary did not commit. Until the actual catalog
            // is observed again, no assessment is trusted as active.
            acceptedStructuralMap = null;
            KLEPExecutableStructuralMap recovered;
            try
            {
                recovered = ObserveActiveStructuralMap(structuralObserver);
            }
            catch (Exception fault)
            {
                currentStructuralMapTrace =
                    new KLEPStructuralMapDecisionTrace(
                        attemptedTrace.ObserverStableId,
                        attemptedTrace.ObserverVersion,
                        KLEPStructuralMapTrigger.RegistrationRollbackRecovery,
                        KLEPStructuralMapDisposition.Faulted,
                        attemptedTrace.RequestedCatalog,
                        attemptedTrace.AttemptedAssessment,
                        null,
                        false,
                        new KLEPStructuralMapFaultTrace(fault));
                throw;
            }

            if (!recovered.IsValid)
            {
                var fault = new InvalidOperationException(
                    "Rejecting an Executable registration boundary left no " +
                    "valid structural map for the active catalog.");
                currentStructuralMapTrace =
                    new KLEPStructuralMapDecisionTrace(
                        attemptedTrace.ObserverStableId,
                        attemptedTrace.ObserverVersion,
                        KLEPStructuralMapTrigger.RegistrationRollbackRecovery,
                        KLEPStructuralMapDisposition.Faulted,
                        attemptedTrace.RequestedCatalog,
                        attemptedTrace.AttemptedAssessment,
                        null,
                        false,
                        new KLEPStructuralMapFaultTrace(fault));
                throw fault;
            }

            acceptedStructuralMap = recovered;
            explicitRemapRequested = false;
            currentStructuralMapTrace =
                new KLEPStructuralMapDecisionTrace(
                    attemptedTrace.ObserverStableId,
                    attemptedTrace.ObserverVersion,
                    KLEPStructuralMapTrigger.RegistrationRollbackRecovery,
                    KLEPStructuralMapDisposition.Rejected,
                    attemptedTrace.RequestedCatalog,
                    attemptedTrace.AttemptedAssessment,
                    recovered,
                    true,
                    null);
        }

        private KLEPExecutableStructuralMap ObserveActiveStructuralMap(
            IKLEPExecutableStructuralObserver structuralObserver)
        {
            KLEPExecutableCatalogSnapshot snapshot =
                KLEPExecutableStructuralMapper.Capture(
                    neuron.FormatCatalogRevision(neuron.CatalogRevision),
                    neuron.CaptureProposedCatalogRoots());
            string observerId = RequireObserverIdentity(
                structuralObserver.StableId,
                "Structural Observer stable ID");
            string observerVersion = RequireObserverIdentity(
                structuralObserver.Version,
                "Structural Observer version");
            KLEPExecutableStructuralMap observed =
                structuralObserver.ObserveStructure(snapshot);
            if (!StringComparer.Ordinal.Equals(
                    observerId, structuralObserver.StableId) ||
                !StringComparer.Ordinal.Equals(
                    observerVersion, structuralObserver.Version))
            {
                throw new InvalidOperationException(
                    $"Structural Observer '{observerId}' changed identity " +
                    "while recovering a rejected registration boundary.");
            }

            ValidateStructuralAssessment(snapshot, observed);
            return observed;
        }

        private void AbortRunningWavePeers(
            IEnumerable<KLEPExecutionResult> results,
            KLEPKeySnapshot snapshot,
            List<KLEPExecutableStepTrace> waveSteps,
            List<KLEPExecutableStepTrace> allSteps,
            string exceptExecutableId)
        {
            var unwindFaults = new List<Exception>();
            foreach (KLEPExecutionResult result in results)
            {
                if (IdComparer.Equals(
                        result.ExecutableStableId,
                        exceptExecutableId))
                {
                    continue;
                }

                KLEPExecutableRuntime runtime = FindRuntime(
                    result.ExecutableStableId);
                if (runtime.State != KLEPExecutableState.Running)
                {
                    continue;
                }

                try
                {
                    if (runtime.TryCancel(
                            snapshot,
                            snapshot.WaveIndex,
                            KLEPExecutableExitReason.WaveAborted,
                            out KLEPExecutionResult cancelled))
                    {
                        var step = new KLEPExecutableStepTrace(
                            KLEPExecutableStepKind.Cancellation,
                            cancelled);
                        waveSteps.Add(step);
                        allSteps.Add(step);
                    }
                }
                catch (Exception fault)
                {
                    if (runtime.LastResult != null)
                    {
                        var step = new KLEPExecutableStepTrace(
                            KLEPExecutableStepKind.Cancellation,
                            runtime.LastResult);
                        waveSteps.Add(step);
                        allSteps.Add(step);
                    }

                    unwindFaults.Add(fault);
                }
            }

            if (unwindFaults.Count == 1)
            {
                Rethrow(unwindFaults[0]);
            }

            if (unwindFaults.Count > 1)
            {
                throw new AggregateException(
                    "Several Tandem peers faulted while an aborted wave unwound.",
                    unwindFaults);
            }
        }

        private KLEPExecutableRuntime FindRuntime(string executableStableId)
        {
            if (string.IsNullOrWhiteSpace(executableStableId) ||
                !runtimes.TryGetValue(
                    executableStableId, out KLEPExecutableRuntime runtime))
            {
                throw new InvalidOperationException(
                    $"Agent for Neuron '{StableId}' does not own Executable runtime " +
                    $"'{executableStableId}'.");
            }

            return runtime;
        }

        private void RearmRegisteredRuntimes()
        {
            foreach (KLEPExecutableRuntime runtime in runtimes.Values)
            {
                runtime.Rearm(CycleIndex);
            }
        }

        private List<KLEPExecutableRuntime> GetRuntimesInStableOrder()
        {
            var ordered = new List<KLEPExecutableRuntime>(runtimes.Values);
            ordered.Sort((left, right) => IdComparer.Compare(
                left.Executable.StableId,
                right.Executable.StableId));
            return ordered;
        }

        private long ResolveNextCycle()
        {
            long minimumNextCycle = CheckedNextCycle();
            if (GlobalKeyStore == null)
            {
                return minimumNextCycle;
            }

            if (GlobalKeyStore.LastCommittedTick < minimumNextCycle)
            {
                throw new InvalidOperationException(
                    $"Global KeyStore '{GlobalKeyStore.StableId}' is at boundary " +
                    $"{GlobalKeyStore.LastCommittedTick}, but Neuron '{StableId}' needs " +
                    $"at least boundary {minimumNextCycle}. Commit the shared Global " +
                    "store in the world/coordinator before ticking this Neuron.");
            }

            return GlobalKeyStore.LastCommittedTick;
        }

        private void ValidateLocalBoundary()
        {
            long expectedLocalBoundary = CycleIndex == 0 ? -1 : CycleIndex;
            if (LocalKeyStore.LastCommittedTick != expectedLocalBoundary)
            {
                throw new InvalidOperationException(
                    $"Neuron '{StableId}' expected its Local KeyStore at boundary " +
                    $"{expectedLocalBoundary}, but found " +
                    $"{LocalKeyStore.LastCommittedTick}. Only the Neuron may advance " +
                    "its Local KeyStore.");
            }
        }

        private static bool SnapshotContainsExact(
            KLEPKeySnapshot snapshot,
            KLEPKeyFact target)
        {
            foreach (KLEPKeyFact fact in snapshot.Facts)
            {
                if (fact.OccurrenceId == target.OccurrenceId &&
                    fact.KeyId == target.KeyId &&
                    fact.Scope == target.Scope)
                {
                    return true;
                }
            }

            return false;
        }

        private static void AddFaultResult(
            KLEPExecutableRuntime runtime,
            List<KLEPExecutableStepTrace> destination,
            KLEPExecutableStepKind kind)
        {
            if (runtime.LastResult != null)
            {
                destination.Add(new KLEPExecutableStepTrace(
                    kind, runtime.LastResult));
            }
        }

        private static void AddLastStepOnce(
            List<KLEPExecutableStepTrace> source,
            List<KLEPExecutableStepTrace> destination)
        {
            if (source.Count == 0)
            {
                return;
            }

            KLEPExecutableStepTrace last = source[source.Count - 1];
            if (destination.Count == 0 ||
                !ReferenceEquals(destination[destination.Count - 1], last))
            {
                destination.Add(last);
            }
        }

        private static void ValidateStableId(string stableId, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(stableId))
            {
                throw new ArgumentException(
                    "A non-empty stable ID is required.", parameterName);
            }
        }

        private void ValidateCanInitialize(KLEPKeyDefinition definition)
        {
            if (CycleIndex != 0)
            {
                throw new InvalidOperationException(
                    "Initial keys can only be supplied before the first Tick.");
            }

            if (definition == null)
            {
                throw new ArgumentNullException(nameof(definition));
            }

            KLEPKeyStore store = GetStore(definition.Scope);
            if (store.Scope == KLEPKeyScope.Global && store.LastCommittedTick >= 0)
            {
                throw new InvalidOperationException(
                    $"Global KeyStore '{store.StableId}' has already committed " +
                    $"boundary {store.LastCommittedTick}. Initial Global Keys must " +
                    "be staged before the world begins; use AddKey for later " +
                    "Global emissions.");
            }
        }

        private long CheckedNextCycle()
        {
            if (CycleIndex == long.MaxValue)
            {
                throw new InvalidOperationException(
                    $"Neuron '{StableId}' exhausted its cycle counter.");
            }

            return CycleIndex + 1;
        }

        private KLEPKeyStore GetStore(KLEPKeyScope scope)
        {
            if (scope == KLEPKeyScope.Local)
            {
                return LocalKeyStore;
            }

            return GlobalKeyStore ?? throw new InvalidOperationException(
                $"Neuron '{StableId}' requires an explicitly injected Global " +
                "KeyStore before it can add, remove, or replace Global Keys.");
        }

        private void EnsureExternalMutationAllowed()
        {
            if (isTicking)
            {
                throw new InvalidOperationException(
                    "Direct Key mutation is not allowed during Agent.Tick. " +
                    "Executable callbacks must emit buffered operations through " +
                    "their lifecycle context.");
            }
        }

        private static void Rethrow(Exception fault)
        {
            ExceptionDispatchInfo.Capture(fault).Throw();
        }

        private static void ThrowCatalogRemovalFaults(
            IReadOnlyList<CatalogRemovalFault> faults,
            Exception recoveryFault = null)
        {
            if (faults == null || faults.Count == 0)
            {
                if (recoveryFault != null)
                {
                    Rethrow(recoveryFault);
                }

                return;
            }

            if (faults.Count == 1 && recoveryFault == null)
            {
                Rethrow(faults[0].Exception);
                throw new InvalidOperationException(
                    "Unreachable catalog-removal fault path.");
            }

            var exceptions = new List<Exception>(
                faults.Count + (recoveryFault == null ? 0 : 1));
            foreach (CatalogRemovalFault fault in faults)
            {
                exceptions.Add(fault.Exception);
            }

            if (recoveryFault != null)
            {
                exceptions.Add(recoveryFault);
            }

            throw new AggregateException(
                "Several root Executables faulted while an accepted catalog " +
                "removal boundary was reconciled, or its active map recovery " +
                "also faulted.",
                exceptions);
        }

        private readonly struct CatalogRemovalFault
        {
            internal CatalogRemovalFault(
                Exception exception,
                string executableStableId,
                KLEPExecutableLifecycleStage stage)
            {
                Exception = exception ??
                    throw new ArgumentNullException(nameof(exception));
                ExecutableStableId = executableStableId ?? string.Empty;
                Stage = stage;
            }

            internal Exception Exception { get; }
            internal string ExecutableStableId { get; }
            internal KLEPExecutableLifecycleStage Stage { get; }
        }

        private readonly struct BufferedOutput
        {
            internal BufferedOutput(
                string rootExecutableId,
                KLEPExecutableOutput output)
            {
                RootExecutableId = rootExecutableId ?? string.Empty;
                Output = output ?? throw new ArgumentNullException(nameof(output));
            }

            internal string RootExecutableId { get; }
            internal KLEPExecutableOutput Output { get; }
        }

        private sealed class KLEPOutputBatchException : Exception
        {
            internal KLEPOutputBatchException(
                string rootExecutableId,
                string sourceExecutableId,
                Exception originalException)
                : base(originalException == null ? string.Empty : originalException.Message,
                    originalException)
            {
                RootExecutableId = rootExecutableId ?? string.Empty;
                SourceExecutableId = sourceExecutableId ?? RootExecutableId;
                OriginalException = originalException ??
                    throw new ArgumentNullException(nameof(originalException));
            }

            internal string RootExecutableId { get; }
            internal string SourceExecutableId { get; }
            internal Exception OriginalException { get; }
        }
    }
}
