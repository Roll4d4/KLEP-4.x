using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Memory;
using Roll4d4.Klep.Planning;

namespace Roll4d4.Klep.Discovery
{
    // One experimental character, one decision clock. The world supplies
    // only the next observation, and only the device's Sensor can request it.
    public sealed class KLEPLearningLoop
    {
        private static KLEPKeyDefinition Key(string name, bool persistent = false) =>
            new KLEPKeyDefinition(new KLEPKeyId("learning." + name), name,
                defaultLifetime: persistent ? KLEPKeyLifetime.Persistent : KLEPKeyLifetime.OneCycle);
        private static readonly KLEPKeyDefinition Signal = Key("reading", true);
        private static readonly KLEPKeyDefinition Question = Key("question", true);
        private static readonly KLEPKeyDefinition Draft = Key("draft", true);
        private static readonly KLEPKeyDefinition Forecast = Key("forecast", true);
        private static readonly KLEPKeyDefinition Verdict = Key("checked");
        private const string Watch = "Watch", Study = "Study", Compare = "Compare", Predict = "Predict";
        private const int Proof = KLEPBinaryForecast.Window;
        private readonly int maxLag;
        private readonly bool investigate;
        private readonly List<bool> observations = new List<bool>();
        private readonly List<string> history = new List<string>();
        private readonly KLEPBinaryForecast baseline = new KLEPBinaryForecast(1);
        private readonly List<int> errors = new List<int>();
        private readonly KLEPPlanner planner;
        private KLEPTemporalProposal proposal;
        private string predictorId = Predict;
        private bool questionOpen, wasIdle;

        public KLEPCharacter Character { get; }
        public int Decisions { get; private set; }
        public int Observations { get; private set; }
        public int Searches { get; private set; }
        public string Tape => string.Concat(observations.Select(Bit));
        public string LastChoice { get; private set; }
        public string LastEvent { get; private set; } = "The device is available for the next decision.";
        public string Status { get; private set; } = "No observations yet.";
        public float? RecentError => baseline.RecentError;
        public float? Gain => baseline.Gain;
        public string ProposalSummary => proposal?.Summary;
        public int Lag => proposal?.Lag ?? 0;
        public int Trials { get; private set; }
        public int Correct { get; private set; }
        public int Reuses { get; private set; }
        public bool Retained { get; private set; }
        public bool Rejected { get; private set; }
        public bool? Prediction { get; private set; }
        public bool? LastForecast { get; private set; }
        public bool? LastActual { get; private set; }
        public string Route { get; private set; }
        public IReadOnlyList<string> History => history;
        public KLEPTemporalProposal Proposal => proposal;
        public KLEPPlanner Planner => planner;

        private static string Bit(bool b) => b ? "1" : "0";
        private static KLEPKeyPresent Has(KLEPKeyDefinition key) => new KLEPKeyPresent(key.Id.Value);
        private static KLEPKeyPayload Payload(params (string name, KLEPKeyValue value)[] fields) =>
            new KLEPKeyPayload(fields.ToDictionary(f => f.name, f => f.value));

        // Callbacks produce Keys. Registration and removal happen only between
        // decisions so hypothetical and real observations cannot share a slot.
        private sealed class Operation : KLEPExecutableBase
        {
            private readonly Func<KLEPExecutionContext, bool> run;
            internal Operation(string id, KLEPExecutableKind kind, KLEPLockExpression required,
                KLEPKeyDefinition output, Func<KLEPExecutionContext, bool> run)
                : base(new KLEPExecutableDefinition(id, id, kind, executionLocks: new[] {
                    new KLEPLock(id + ".ready", "Available", required) },
                    declaredOutputs: new[] { output })) => this.run = run;
            protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) =>
                run(context) ? KLEPExecutableTickStatus.Succeeded : KLEPExecutableTickStatus.Failed;
        }

        public KLEPLearningLoop(Func<bool> observe, int maxLag = 4, bool investigate = true)
        {
            if (observe == null) throw new ArgumentNullException(nameof(observe));
            if (maxLag < 1 || maxLag > 4) throw new ArgumentOutOfRangeException(nameof(maxLag));
            this.maxLag = maxLag;
            this.investigate = investigate;
            // The only planning question is how to check an outstanding
            // conjecture. It asks for a comparison, never a particular answer.
            planner = new KLEPPlanner(context =>
            {
                var keys = context.Trace.Decision.KeySnapshot;
                return keys.Contains(Draft.Id.Value) || keys.Contains(Forecast.Id.Value)
                    ? PlanGraph.FromNeuron(context, Verdict.Id) : null;
            }, polish: .1f);
            Character = new KLEPCharacter("learner", observer: planner, enableExploration: true,
                guidanceConfidenceThreshold: .15f);
            Character.Exploration.MeasureProgress = Progress;
            var neuron = Character.Neuron;
            KLEPTemporalProposal.Register(neuron.KeyManager);
            neuron.RegisterExecutable(new Operation(Watch, KLEPExecutableKind.Sensor,
                new KLEPNot(new KLEPAll(Has(Forecast), Has(Signal))), Signal, ctx =>
                {
                    ctx.Add(Signal, Payload(("bit", observe()), ("index", (long)Observations + 1)));
                    return true;
                }));
            neuron.RegisterExecutable(new Operation(Study, KLEPExecutableKind.Router, Has(Question), Draft, ctx =>
            {
                Searches++;
                var candidate = new KLEPTemporalProposal(neuron.KeyManager, this.maxLag);
                // Keep the falsified proposal visible when a new search finds nothing.
                if (!Rejected || candidate.Program != null) proposal = candidate;
                if (candidate.Program == null) return false;
                ctx.Add(Draft, Payload(("lag", (long)proposal.Lag)));
                return true;
            }));
            neuron.RegisterExecutable(new Operation(Compare, KLEPExecutableKind.Router,
                new KLEPAll(Has(Forecast), Has(Signal)), Verdict, CompareReadings));
        }

        private float? Progress(IReadOnlyList<MemoryEpisode> prior)
        {
            if (prior.Count == 0) return null;
            string id = prior[prior.Count - 1].Action;
            if (Retained && (id == predictorId || id == Watch) && errors.Count == 2 * Proof)
                return (float)(errors.Take(Proof).Average() - errors.Skip(Proof).Average());
            return id == Watch ? baseline.Measure(prior) : null;
        }

        private static bool CompareReadings(KLEPExecutionContext ctx)
        {
            var predicted = ctx.Keys.FindAll(Forecast.Id).Single().Payload;
            var actual = ctx.Keys.FindAll(Signal.Id).Single().Payload;
            if (!predicted.TryGetInteger("index", out long expected) ||
                !actual.TryGetInteger("index", out long seen) || expected != seen ||
                !predicted.TryGetBoolean("bit", out bool guess) ||
                !actual.TryGetBoolean("bit", out bool bit))
                throw new InvalidOperationException("Forecast and observation must refer to the same sample.");
            ctx.Add(Verdict, Payload(("predicted", guess), ("actual", bit), ("index", seen)));
            return true;
        }

        private void OfferPredictor()
        {
            var fitted = proposal;
            // A replacement needs its own confidence and verification history.
            predictorId = Searches == 1 ? Predict : Predict + "." + Searches;
            Rejected = Retained = false;
            LastForecast = LastActual = null;
            Trials = Correct = Reuses = 0;
            errors.Clear();
            Character.Neuron.RegisterExecutable(new Operation(predictorId, KLEPExecutableKind.Action,
                new KLEPNot(Has(Forecast)), Forecast, ctx =>
                {
                    bool guess = fitted.Predict(observations);
                    ctx.Add(Forecast, Payload(("bit", guess), ("index", (long)Observations + 1)));
                    return true;
                }));
            Status = "Draft available next decision. No fresh evidence yet.";
            LastEvent = $"Assembled {fitted.Program.Instructions.Count} chunks from {fitted.EvidenceCount} earlier pairs.";
        }

        private void Observe(KLEPKeyPayload payload)
        {
            if (!payload.TryGetBoolean("bit", out bool bit)) throw new InvalidOperationException("Missing bit.");
            Observations++;
            if (observations.Count == 24) observations.RemoveAt(0);
            observations.Add(bit);
            KLEPTemporalProposal.Observe(Character.Neuron.KeyManager, bit);
            baseline.Measure(Character.Memory.CompletedEpisodes(Watch).ToArray());
            LastEvent = $"Observed {Bit(bit)} at sample {Observations}.";
            if (questionOpen || (proposal?.Program != null && !Rejected)) return;
            if (!Gain.HasValue || Gain > 0) Status = "Collecting evidence with one bit of context.";
            else if (RecentError == 0) Status = "Forecasts are accurate. No unresolved error.";
            else if (!investigate) Status = "Unresolved errors. Investigation is disabled.";
            else
            {
                questionOpen = true;
                Character.Neuron.AddKey(Question, Payload(("error", (double)RecentError.Value)));
                Status = "Errors remain and learning stalled. Study can now compete.";
            }
        }

        private void Grade(KLEPDecisionTrace decision, KLEPKeyPayload payload)
        {
            if (!payload.TryGetBoolean("predicted", out bool guess) ||
                !payload.TryGetBoolean("actual", out bool measured))
                throw new InvalidOperationException("Incomplete comparison.");
            LastForecast = guess;
            LastActual = measured;
            Prediction = null;
            Character.Neuron.RemoveKey(decision.KeySnapshot.FindAll(Forecast.Id).Single());
            bool correct = guess == measured;
            if (errors.Count == 2 * Proof) errors.RemoveAt(0);
            errors.Add(correct ? 0 : 1);
            bool reuse = Retained;
            if (reuse) Reuses++;
            else
            {
                Trials++;
                if (correct) Correct++;
                if (!correct || Trials == Proof)
                    Character.Neuron.RemoveKey(decision.KeySnapshot.FindAll(Draft.Id).Single());
            }
            LastEvent = $"Predicted {Bit(guess)}, observed {Bit(measured)} on sample {Observations}.";
            if (!correct)
            {
                Character.Neuron.RemoveExecutable(predictorId);
                Rejected = true;
                Retained = false;
                Status = "A new observation contradicted the rule. Predictor withdrawn.";
                // An actual counterexample is new evidence. A failed search alone
                // cannot ask its own question again.
                questionOpen = true;
                Character.Neuron.AddKey(Question, Payload(("error", 1d)));
            }
            else if (Trials >= Proof)
            {
                Retained = true;
                Status = reuse ? "Reusing the same verified program." : "Four fresh forecasts correct. Predictor retained.";
            }
            else Status = "Testing on previously unseen observations.";
        }

        public KLEPAgentTickTrace Tick()
        {
            var trace = Character.Tick();
            var decision = trace.Decision;
            Decisions++;
            LastChoice = decision.SelectedExecutableId;
            if (planner.LastRace?.Route.Count > 0 && planner.LastRace.Cycle == decision.CycleIndex)
            {
                string path = string.Join(" → ", planner.LastRace.Route.Select(e => e.Action));
                if (Route == null || planner.LastRace.Route.Count == 3) Route = path;
            }
            var step = decision.Executions.SingleOrDefault(s => s.Kind == KLEPExecutableStepKind.Solo);
            // Keep an unanswered comparison intact if a different Executable
            // wins. Ordinary observations expire after one decision.
            if (LastChoice == Compare || !decision.KeySnapshot.Contains(Forecast.Id.Value))
                foreach (var signal in decision.KeySnapshot.FindAll(Signal.Id)) Character.Neuron.RemoveKey(signal);
            if (step == null)
            {
                LastEvent = "Idle. No observation requested.";
                if (Retained && errors.Count == 2 * Proof) Status = "Retained. Recent comparisons show no further improvement.";
            }
            else
            {
                switch (step.ExecutableStableId)
                {
                    case Watch:
                        Observe(step.Outputs.Single().Payload);
                        break;
                    case Study:
                        questionOpen = false;
                        Character.Neuron.RemoveKey(decision.KeySnapshot.FindAll(Question.Id).Single());
                        if (step.State == KLEPExecutableState.Succeeded) OfferPredictor();
                        else
                        {
                            LastEvent = "No candidate survived the evidence.";
                            Status = Rejected ? "Rule contradicted. No supported replacement." :
                                "Search exhausted within the selected bounds.";
                        }
                        break;
                    case string id when id == predictorId:
                        if (!step.Outputs.Single().Payload.TryGetBoolean("bit", out bool bit))
                            throw new InvalidOperationException("Incomplete forecast.");
                        Prediction = bit;
                        LastEvent = $"Forecast {Bit(bit)} for unseen sample {Observations + 1}.";
                        break;
                    case Compare:
                        Grade(decision, step.Outputs.Single().Payload);
                        break;
                }
            }

            if (step != null || !wasIdle)
            {
                if (history.Count == 48) history.RemoveAt(0);
                history.Add($"{Decisions}   {LastChoice ?? "Idle"}   {LastEvent}");
            }
            wasIdle = step == null;
            return trace;
        }
    }
}
