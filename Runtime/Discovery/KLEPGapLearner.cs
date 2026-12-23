using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;

namespace Roll4d4.Klep.Discovery
{
    // The only success evidence is the location the world actually reports.
    // No target register values, path, landing selector or state writer.
    public interface IKLEPGapTrial : IKLEPFragmentWorld
    {
        string Location { get; }
    }

    // One local inquiry. Each new transition costs an Agent decision. Previous
    // calls can be reproduced on a fresh trial to test one more possibility.
    public sealed partial class KLEPGapLearner
    {
        private const int Examples = 3, Proof = 3, DepthLimit = 5, ProbeLimit = 192;
        private readonly string Assemble, Evolve, Check, scope;
        private readonly KLEPSearchLimits construction;
        private (string key, string landing, KLEPFragmentSearch method, string source)? sighting;
        private bool detached;
        private int liveCalls;
        private readonly KLEPCharacter character;
        private readonly string origin;
        private readonly HashSet<string> entrances;
        private readonly IReadOnlyList<KLEPFragmentPort> ports;
        private readonly Func<int, IKLEPGapTrial> open;
        private readonly Func<IKLEPGapTrial> live;
        private readonly bool catalogue;
        private readonly Dictionary<string, KLEPFragmentCall> probes = new Dictionary<string, KLEPFragmentCall>();
        private readonly Dictionary<string, int> attempts = new Dictionary<string, int>();
        private readonly Dictionary<string, KLEPKeyFact> permissions = new Dictionary<string, KLEPKeyFact>();
        private readonly HashSet<string> triedHere = new HashSet<string>();
        private readonly List<KLEPProgramRun> witnesses = new List<KLEPProgramRun>();
        private readonly Queue<KLEPProgramRun> frontier = new Queue<KLEPProgramRun>();
        private readonly KLEPDiscoveryPlan.StateComparer same = new KLEPDiscoveryPlan.StateComparer();
        private readonly HashSet<KLEPKeyPayload> seen;
        private readonly KLEPKeyDefinition measured = Key("gap.measurement");
        private readonly KLEPKeyDefinition draft = Key("gap.draft");
        private readonly KLEPKeyDefinition checkedKey = Key("gap.checked");
        private int nextUnseen = Examples;
        private int counterexample;
        private bool NeedEvidence => WitnessCount < Examples + Corrections;
        private bool installed;
        private KLEPAssembledProgram proposal;
        public KLEPSearchWork Work { get; private set; }
        public KLEPSearchChoice SearchChoice { get; private set; }
        public int VerificationCalls { get; private set; }
        private readonly KLEPLearnedCrossing recalled;
        private int liveUses;
        public bool Restored => recalled != null;
        public string Landing { get; private set; }
        public int Probes { get; private set; }
        public int DeviceCalls { get; private set; }
        public int Tests { get; private set; }
        public int Reuses { get; private set; }
        public int Searches { get; private set; }
        public int Corrections { get; private set; }
        public int InstructionsTried { get; private set; }
        public int WitnessCount => witnesses.Count;
        public bool FoundWitness { get; private set; }
        public IReadOnlyList<KLEPProgramRun> Witnesses => witnesses.AsReadOnly();
        public KLEPAssembledProgram Program => recalled?.Program ?? proposal;
        public KLEPProgramRun LastRun { get; private set; }
        public KLEPExecutableBase Crossing { get; private set; }
        public string LastEvent { get; private set; }
        public string Failure { get; private set; }
        public bool Retained { get; private set; }
        /// <summary>Content ID after a verified live use and successful local admission.</summary>
        public string RoutineId { get; private set; }
        public int UnrelatedLandings { get; private set; }
        public bool HasGap => entrances.Count != 0;
        public bool CanAssemble => Ready(Assemble) || (Evolve!=null && Ready(Evolve));
        public bool IsProbe(string id) => id != null && probes.ContainsKey(id);

        /// <summary>Call between decisions during a local encounter, only when the
        /// other individual's demonstration is visible. Stage at most one live
        /// success before the first quote. The observer still has to establish
        /// its own trace pattern and landing. No program or receipt is copied.</summary>
        public bool TryObserveSearch(KLEPGapLearner other, bool methodVisible = true) =>
            TryObserveSearch(other, methodVisible, sourceVisible: false);

        /// <summary>When the demonstrator is identifiable, the observer can
        /// compare this example with personal attempts after earlier sightings
        /// of the same individual. The host controls local visibility.</summary>
        public bool TryObserveSearch(KLEPGapLearner other, bool methodVisible, bool sourceVisible)
        {
            if (!methodVisible || other == null || detached || Restored || Failure != null ||
                Evolve == null || SearchChoice != null || sighting.HasValue ||
                !construction.UsesAdaptiveRecall)
                return false;
            if (other.detached || other.Restored || other.live == null || other.SearchChoice?.Success != true ||
                other.character.Neuron.StableId == character.Neuron.StableId ||
                other.origin != origin || !entrances.Contains(other.Landing) || !ports.SequenceEqual(other.ports))
                return false;
            var method = other.SearchChoice.Selected.Value;
            if (method != KLEPFragmentSearch.ExactTrace && method != KLEPFragmentSearch.Genetic) return false;
            sighting = (other.SearchChoice.Key, other.Landing, method,
                sourceVisible ? other.character.Neuron.StableId : null);
            return true;
        }

        private static KLEPKeyDefinition Key(string id) => new KLEPKeyDefinition(new KLEPKeyId(id), id);
        private static KLEPKeyPayload Value(string name, KLEPKeyValue value) =>
            new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { [name] = value });

        private sealed class Operation : KLEPExecutableBase
        {
            private readonly Func<KLEPExecutionContext, bool> run;
            internal Operation(string id, string from, KLEPKeyDefinition output, Func<KLEPExecutionContext, bool> run,
                bool requiresEvidence = false)
                : base(new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action,
                    validationLocks: new[] { new KLEPLock(id + ".from", from, new KLEPKeyPresent(from)) },
                    executionLocks: requiresEvidence ? new[] {
                        new KLEPLock(id + ".evidence", "Ready for this inquiry", new KLEPKeyPresent(id + ".ready")) } : null,
                    declaredOutputs: output == null ? null : new[] { output })) => this.run = run;

            protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) =>
                run(context) ? KLEPExecutableTickStatus.Succeeded : KLEPExecutableTickStatus.Failed;
        }

        public KLEPGapLearner(KLEPCharacter character, string origin, IEnumerable<string> missingProducers,
            IReadOnlyList<KLEPFragmentPort> ports, Func<int, IKLEPGapTrial> open, bool imagination = false)
            : this(character, origin, missingProducers, ports, open, imagination, null, false, "gap") { }

        internal KLEPGapLearner(KLEPCharacter character, string origin, IEnumerable<string> missingProducers,
            IReadOnlyList<KLEPFragmentPort> ports, Func<int, IKLEPGapTrial> open, bool imagination,
            Func<IKLEPGapTrial> live, bool catalogue, string scope, KLEPSearchLimits construction = null)
        {
            this.construction=construction;
            this.scope=scope;
            bool learned=construction?.Strategy==KLEPFragmentSearch.Learned;
            Work = construction == null || learned ? null : new KLEPSearchWork(construction);
            this.live = live;
            this.catalogue = catalogue;
            // Stable IDs settle ties in the Agent. Counterbalance this order
            // independently of the searcher's random stream and the observations.
            bool first=learned && new Random(construction.Seed ^ 0x47ac).Next(2)==0;
            Assemble = scope + ".assemble" + (learned ? (first ? ".0.trace" : ".1.trace") : "");
            Evolve = learned ? scope + ".assemble" + (first ? ".1.genetic" : ".0.genetic") : null;
            Check = scope + ".verify";
            Imagine = scope + ".imagine";
            TestIdea = scope + ".test.projection";
            this.character = character;
            this.origin = origin;
            this.ports = ports;
            this.open = open;
            this.imagination = imagination;
            entrances = new HashSet<string>(missingProducers, StringComparer.Ordinal);
            seen = new HashSet<KLEPKeyPayload>(same);
            if (character.Exploration == null) throw new ArgumentException("Enable exploration on the character.");
            character.Exploration.RegisterEstimator(scope, Estimate);
            character.DecisionCompleted += AfterDecision;
            var previous = character.RecallCrossing(origin);
            // Paired frontiers gate a new investigation. A learned action
            // already has a Lock and a proposed output of its own.
            if (previous != null && previous.Program.Supports(ports))
            {
                recalled = previous;
                Landing = previous.Landing;
                liveUses = previous.LiveUses;
                nextUnseen = previous.NextSample;
                Retained = true;
                Commit();
                return;
            }
            foreach (var port in ports)
            {
                if (port.Signed) Add(port.Id, -1);
                Add(port.Id, port.Signed ? 1 : 0);
            }
            var primary=learned ? KLEPFragmentSearch.ExactTrace : construction?.Strategy ?? KLEPFragmentSearch.ExactTrace;
            Register(Assemble, draft, ctx=>Build(ctx,primary));
            if (learned) Register(Evolve, draft, ctx=>Build(ctx,KLEPFragmentSearch.Genetic));
            Register(Check, checkedKey, Verify);
            if (imagination)
            {
                Register(Imagine, null, Propose);
                Register(TestIdea, measured, TestProjection);
            }
            RefreshReadiness();

            void Register(string id, KLEPKeyDefinition output, Func<KLEPExecutionContext, bool> run)
            {
                character.Neuron.RegisterExecutable(new Operation(id, origin, output,
                    ctx => Ready(id) && run(ctx), requiresEvidence: true));
            }

            void Add(string name, int argument)
            {
                string id = scope + ".probe." + name + "." + argument;
                probes.Add(id, new KLEPFragmentCall(name, argument));
                attempts.Add(id, 0);
                Register(id, measured, ctx => Probe(id, ctx));
            }
        }

        private void AfterDecision(KLEPAgentTickTrace _) => Commit();

        internal void Detach()
        {
            detached=true;
            character.DecisionCompleted-=AfterDecision;
            character.Exploration.UnregisterEstimator(scope);
            if (!Restored)
                foreach (var id in Operations()) character.Neuron.RemoveExecutable(id);
            if (installed) character.Neuron.RemoveExecutable(Crossing.StableId);
            foreach (var fact in permissions.Values) character.Neuron.RemoveKey(fact);
            permissions.Clear();
        }

        private IEnumerable<string> Operations()
        {
            var ids=probes.Keys.Append(Assemble).Append(Check);
            if (Evolve!=null) ids=ids.Append(Evolve);
            if (imagination) ids=ids.Append(Imagine).Append(TestIdea);
            return ids;
        }

        private bool Ready(string id)
        {
            if (detached || Restored || !HasGap || Failure != null) return false;
            if (id == Imagine) return NeedEvidence && WitnessCount > 0 && askedAt != WitnessCount &&
                frontier.Count == 0 && Probes < ProbeLimit;
            if (id == TestIdea) return NeedEvidence && projectedPrefix != null && Probes < ProbeLimit;
            if (id == Assemble || id == Evolve)
                return !NeedEvidence && proposal == null && (Evolve==null || Work==null ||
                    (id==Evolve)==(Work.Limits.Strategy==KLEPFragmentSearch.Genetic));
            if (id == Check) return Program != null && Tests < Proof;
            return NeedEvidence && Probes < ProbeLimit && !triedHere.Contains(id);
        }

        // These Keys gate prerequisites only. An unrelated winner leaves them
        // intact. Retire each occurrence when its operation ceases to be valid.
        private void RefreshReadiness()
        {
            if (Restored) return;
            if (construction!=null && SearchChoice==null && Ready(Assemble))
            {
                bool fixedGenetic=construction.Strategy==KLEPFragmentSearch.Genetic;
                SearchChoice=character.SearchHistory.Quote(character.Memory,witnesses,construction,
                    fixedGenetic ? null : Assemble,fixedGenetic ? Assemble : Evolve,DeviceCalls,
                    sighting?.landing==Landing ? sighting?.key : null,sighting?.method,sighting?.source);
                sighting=null;
            }
            foreach (var id in Operations())
            {
                bool granted = permissions.TryGetValue(id, out var fact);
                if (granted == Ready(id)) continue;
                if (granted)
                {
                    character.Neuron.RemoveKey(fact);
                    permissions.Remove(id);
                }
                else
                    permissions.Add(id, character.Neuron.AddKey(Key(id + ".ready"), lifetime: KLEPKeyLifetime.Persistent));
            }
        }

        // Zero base attraction everywhere. An operation can reduce uncertainty
        // only if it addresses an observed break and has new evidence to gain.
        // Normal travel options continue to use the default sampling prior.
        private KLEPExploration.Estimate? Estimate(string id)
        {
            bool probe = probes.ContainsKey(id);
            if (imagination && (id == Imagine || id == TestIdea))
                return new KLEPExploration.Estimate(1f, .5f, id == Imagine
                    ? "Unexamined starting state after a measured crossing."
                    : "The projected transition has no measurement here yet.");
            if (!probe && id != Assemble && id != Evolve && id != Check && id != Crossing?.StableId) return null;
            if ((!Restored && !HasGap) || Failure != null)
                return new KLEPExploration.Estimate(0, 0, Failure ?? "No paired break in the observed topology.");
            int samples;
            string reason;
            if (probe)
            {
                samples = attempts[id];
                reason = "Evidence about this operation at the unexplained frontier.";
            }
            else if (id == Assemble || id == Evolve)
            {
                samples = Searches;
                reason = "Find a common explanation for independently observed transitions.";
                if (Evolve!=null && SearchChoice!=null)
                {
                    var quote=id==Evolve ? SearchChoice.Genetic : SearchChoice.Trace;
                    float gap=1f/(1f+samples);
                    return new KLEPExploration.Estimate(gap,gap/(2f+samples),
                        FormattableString.Invariant($"Search {SearchChoice.Context}, {quote.Successes}/{quote.Attempts} live successes, mean work {quote.MeanCost:F3}, change rate {quote.ChangeRate:F3}, heat {quote.Heat:F2}, multiplier {quote.HeatMultiplier:F3}, sighting discount {quote.Inference:F3}")+
                        (quote.ReviewedRelevance.HasValue ? FormattableString.Invariant($", identity review {quote.Relevance:F4} to {quote.DecisionRelevance:F4}") : ""),quote.DecisionRelevance);
                }
            }
            else if (id == Check)
            {
                samples = Tests;
                reason = "Test whether the draft generalizes to another initial state.";
            }
            else
            {
                samples = (Restored ? Proof + recalled.LiveUses - 1 : Tests) + Reuses;
                reason = "Test the verified program in the current environment.";
            }
            float uncertainty = 1f / (1f + samples);
            return new KLEPExploration.Estimate(uncertainty, uncertainty / (2f + samples), reason);
        }

        private bool Fail(string reason)
        {
            if (Program != null) character.WithdrawCrossing(origin, Program);
            RoutineId = null;
            Retained = false;
            LastEvent = Failure = reason;
            return false;
        }

        private bool Probe(string id, KLEPExecutionContext context, bool projected = false)
        {
            FoundWitness = false;
            var device = open(TrialIndex);
            if (device.Location != origin) return Fail("Trial began outside the measured origin.");
            var run = new KLEPProgramRun(device.Observe());
            if (!projected && frontier.Count == 0)
            {
                // Each sibling must replay the same unmodified prefix.
                frontier.Enqueue(new KLEPProgramRun(run.Final));
                seen.Add(run.Final);
            }
            var prefix = projected ? projectedPrefix : frontier.Peek();
            if (!same.Equals(prefix.States[0], run.Final)) return Fail("Inconsistent initial readings.");
            for (int i = 0; i < prefix.Calls.Count; i++)
            {
                var prior = prefix.Calls[i];
                DeviceCalls++;
                if (!device.Invoke(prior.Port, prior.Argument) || device.Location != origin ||
                    !same.Equals(prefix.States[i + 1], device.Observe()))
                    return Fail("The measured prefix could not be reproduced.");
                run.Record(prior, prefix.States[i + 1]);
            }
            Probes++;
            attempts[id]++;
            if (!projected) triedHere.Add(id);
            var call = probes[id];
            DeviceCalls++;
            bool accepted = device.Invoke(call.Port, call.Argument);
            run.Record(call, device.Observe());
            ObserveCall(prefix.Final, call, accepted, run.Final, device.Location);
            context.Add(measured, Value("observed", device.Location));
            LastEvent = $"Probe {Probes}   {call.Port} ({call.Argument}) at depth {run.Calls.Count} measured {device.Location}.";
            bool landed = accepted && entrances.Contains(device.Location) &&
                (Landing == null || Landing == device.Location);
            if (projected)
            {
                bool exact = landed && run.Calls.Count == predictedCalls && same.Equals(run.Final, Projection.Projected);
                if (exact) Confirmed++;
                projectedPrefix = accepted && device.Location == origin && run.Calls.Count < predictedCalls
                    ? run : null;
                LastEvent += exact ? "   Projection confirmed." : projectedPrefix == null
                    ? "   Projection contradicted." : "   Testing projection.";
            }
            if (landed)
            {
                projectedPrefix = null;
                Landing = device.Location;
                witnesses.Add(run);
                FoundWitness = true;
                LastEvent += $"   Witness {WitnessCount}/{Examples + Corrections}.";
                frontier.Clear();
                seen.Clear();
                triedHere.Clear();
            }
            else if (!projected)
            {
                if (device.Location != origin) UnrelatedLandings++;
                else if (accepted && run.Calls.Count < DepthLimit && seen.Add(run.Final)) frontier.Enqueue(run);
                if (triedHere.Count == probes.Count)
                {
                    triedHere.Clear();
                    frontier.Dequeue();
                    if (frontier.Count == 0) Failure = "No matching landing in the bounded search.";
                }
            }
            if (Probes >= ProbeLimit && NeedEvidence) Failure = "Probe budget spent. Gap unresolved.";
            return true;
        }

        private bool Build(KLEPExecutionContext context,KLEPFragmentSearch strategy)
        {
            if (Searches==0 && construction!=null)
            {
                SearchChoice.Selected=strategy;
                Work ??= new KLEPSearchWork(new KLEPSearchLimits(strategy,construction.Seed,
                    construction.Instructions,construction.Calls,construction.Recall));
            }
            Searches++;
            if (Work == null || Work.Limits.Strategy == KLEPFragmentSearch.ExactTrace)
            {
                var search = new KLEPChunkSearch(witnesses, ports, Work);
                proposal = search.Program;
                InstructionsTried += search.Tried;
                if (Program == null) return Fail(search.Reason);
            }
            else
            {
                proposal = new KLEPFragmentEvolution(witnesses, ports, Work, Searches-1).Search();
                InstructionsTried = Work.Instructions;
                if (Program == null) return Fail("No complete endpoint match within the construction budget.");
            }
            context.Add(draft, Value("instructions", (long)Program.Instructions.Count));
            LastEvent = $"Assembled {Program.Instructions.Count} chunks from {WitnessCount} measured traces.";
            return true;
        }

        private bool ReachesLanding(int sample, bool actual = false)
        {
            var trial = actual && live != null ? live() : open(sample);
            if (trial.Location != origin) return false;
            LastRun = Program.Execute(trial);
            if (!actual) VerificationCalls += LastRun.Calls.Count;
            else liveCalls += LastRun.Calls.Count;
            return LastRun.Passed && trial.Location == Landing;
        }

        private bool Verify(KLEPExecutionContext context)
        {
            int sample = nextUnseen++;
            if (!ReachesLanding(sample))
            {
                // Re-open exactly the failed starting conditions. No successful
                // calls are provided. All later tests use untouched samples.
                if (Corrections >= 2 || Probes >= ProbeLimit)
                    return Fail("The draft failed a fresh trial. Correction budget spent.");
                Corrections++;
                counterexample = sample;
                Tests = 0;
                proposal = null;
                LastEvent = $"Draft contradicted on trial {sample + 1}. Reopening that case for investigation.";
                return false;
            }
            Tests++;
            context.Add(checkedKey, Value("tests", (long)Tests));
            LastEvent = $"Fresh check {Tests}/{Proof} reached {Landing} in {LastRun.Calls.Count} device calls.";
            return true;
        }

        // Apply registration changes between decisions. The crossing's only
        // location output comes from running the frozen program on a fresh device.
        public void Commit()
        {
            if (detached) return;
            if (SearchChoice?.Selected!=null && !SearchChoice.Success.HasValue && (Retained || Failure!=null))
            {
                SearchChoice.Finish(Retained,Work,DeviceCalls+VerificationCalls+liveCalls,ProbeLimit);
                if (Evolve!=null && construction.Recall!=KLEPSearchRecall.None)
                    character.SearchHistory.Record(SearchChoice);
            }
            RefreshReadiness();
            if (Failure != null)
            {
                if (installed)
                {
                    character.Neuron.RemoveExecutable(Crossing.StableId);
                    installed = false;
                }
                return;
            }
            if ((!Restored && Tests < Proof) || installed) return;
            var output = new KLEPKeyDefinition(new KLEPKeyId(Landing), Landing,
                defaultLifetime: KLEPKeyLifetime.Persistent);
            Crossing = new Operation("gap.learned." + origin, origin, output, context =>
            {
                var initial = context.Keys.FindAll(new KLEPKeyId(origin));
                if (initial.Count != 1)
                {
                    LastEvent = "Ambiguous current Key. No live operation attempted.";
                    return false;
                }
                if (!ReachesLanding(nextUnseen++, actual: true))
                    return Fail("Live device contradicted the program. No landing Key was emitted.");
                context.Remove(initial[0]);
                context.Add(output);
                if (Retained) Reuses++;
                Retained = true;
                character.RememberCrossing(new KLEPLearnedCrossing(origin, Landing, Program,
                    ++liveUses, recalled?.ConfirmedProjections ?? Confirmed, nextUnseen));
                if (catalogue) RoutineId = character.Routines.TryRemember(Program, out string id) ? id : null;
                LastEvent = $"Crossed to {Landing} with {LastRun.Calls.Count} live device calls.";
                return true;
            });
            character.Neuron.RegisterExecutable(Crossing);
            installed = true;
        }
    }
}
