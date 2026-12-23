using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;

namespace Roll4d4.Klep.Discovery
{
    // One individual, one ordinary Agent decision per Tick. The device is
    // reachable only from a winning device Executable. It exposes no schedule.
    public sealed class KLEPAttentionLearner
    {
        private static KLEPKeyDefinition Key(string id) =>
            new KLEPKeyDefinition(new KLEPKeyId(id), id, defaultLifetime: KLEPKeyLifetime.OneCycle);
        private static KLEPKeyPresent Has(KLEPKeyDefinition key) => new KLEPKeyPresent(key.Id.Value);
        private static readonly KLEPKeyDefinition Sample = Key("inquiry.measurement");
        private static readonly KLEPKeyDefinition Evidence = Key("inquiry.evidence");
        private static readonly KLEPKeyDefinition Draft = Key("inquiry.draft");
        private readonly Dictionary<string, KLEPKeyDefinition> ports = new Dictionary<string, KLEPKeyDefinition>();
        private readonly Dictionary<string, KLEPKeyDefinition> inputs = new Dictionary<string, KLEPKeyDefinition>();
        private readonly List<QuestionFrame> frames = new List<QuestionFrame>();
        private readonly List<AttentionField> fields = new List<AttentionField>();
        private readonly List<string> history = new List<string>();
        private bool useOverlay = true;
        private bool staged;
        private readonly Dictionary<string, KLEPKeyDefinition> studySlots = new Dictionary<string, KLEPKeyDefinition>();
        private QuestionFrame Previous => frames.Count == 0 ? null : frames[frames.Count - 1];

        public KLEPCharacter Character { get; }
        public int Decisions { get; private set; }
        public int Observations { get; private set; }
        public string LastChoice { get; private set; }
        public string LastEvent { get; private set; } = "No device measurements yet.";
        public KLEPAgentTickTrace LastInvestigation { get; private set; }
        public IReadOnlyList<AttentionField> Fields => fields;
        public IReadOnlyList<string> History => history;
        public bool UseOverlay
        {
            get => useOverlay;
            set
            {
                useOverlay = value;
                RefreshEstimates();
            }
        }

        // Locks only gate access. No Lock or Executable adds attraction.
        private sealed class Operation : KLEPExecutableBase
        {
            private readonly Action<KLEPExecutionContext> perform;
            internal Operation(string id, KLEPExecutableKind kind, KLEPLockExpression required,
                KLEPKeyDefinition output, Action<KLEPExecutionContext> perform)
                : base(new KLEPExecutableDefinition(id, id, kind, executionLocks: new[] {
                    new KLEPLock(id + ".available", "Available", required) },
                    declaredOutputs: new[] { output })) => this.perform = perform;

            protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
            {
                perform(context);
                return KLEPExecutableTickStatus.Succeeded;
            }
        }

        public KLEPAttentionLearner(IEnumerable<string> actions, Func<string, KLEPKeyPayload> execute,
            KLEPCharacter character = null)
        {
            Character = character ?? new KLEPCharacter("attention", enableExploration: true);
            if (Character.Exploration == null) throw new ArgumentException("Enable exploration on the character.");
            if (actions == null) throw new ArgumentNullException(nameof(actions));
            if (execute == null) throw new ArgumentNullException(nameof(execute));
            Character.Exploration.RegisterEstimator("attention", Estimate);
            Character.DecisionCompleted += Observe;
            foreach (string id in actions)
            {
                var port = Key("inquiry.port." + id);
                ports.Add(id, port);
                Character.Neuron.RegisterExecutable(new Operation(id, KLEPExecutableKind.Action, Has(port), Sample,
                    ctx => ctx.Add(Sample, execute(id))));
            }
        }

        // Evidence for another measurement or forecast check is finite. Use
        // the same diminishing prior for both. Only real samples count.
        private static KLEPExploration.Estimate SampleEstimate(int samples, string reason)
        {
            float u = 1f / (1f + samples);
            return new KLEPExploration.Estimate(u, u / (2f + samples), reason);
        }

        private KLEPExploration.Estimate? Estimate(string id)
        {
            if (ports.ContainsKey(id)) return SampleEstimate(Observations, "Sample every observable outcome.");
            foreach (var field in fields)
            {
                if (id == field.StudyId) return field.StudyEstimate();
                if (id == field.QuestionId) return SampleEstimate(field.Checks, "Check the next prediction for " + field.Id);
            }
            return null;
        }

        private void Discover(string id)
        {
            var field = new AttentionField(id);
            fields.Add(field);
            var slot = Key(field.StudyId + ".available");
            studySlots.Add(id, slot);
            // The same operation is available on every encountered field.
            // Never fit a model just to decide which subject to offer.
            Character.Neuron.RegisterExecutable(new Operation(field.StudyId, KLEPExecutableKind.Router,
                Has(slot), Draft, ctx =>
                {
                    field.Study(frames);
                    ctx.Add(Draft, new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> {
                        ["field"] = id, ["found"] = field.Program != null }));
                }));
        }

        private void Offer(AttentionField field)
        {
            LastInvestigation = Character.Agent.LastTrace;
            var program = field.Program;
            LastEvent = $"Studied {field.Id}. " + field.Reason;
            Log(LastEvent);
            field.Appraise(useOverlay);
            if (program == null)
            {
                Log($"{field.Id} had no supported draft.");
                return;
            }
            Log($"{field.Id}   {program.Description}");
            Character.Neuron.RegisterExecutable(new Operation(field.QuestionId, KLEPExecutableKind.Router,
                new KLEPAll(Has(Evidence), new KLEPNot(Has(field.Answer))), field.Answer, ctx =>
                {
                    bool? answer = program.Ask(new QuestionFrame(ctx.Keys, Previous, schema: inputs));
                    if (!answer.HasValue) throw new InvalidOperationException("Device reading missing from the fixed schema.");
                    ctx.Add(field.Answer, new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> {
                        ["answer"] = answer.Value, ["prediction"] = answer.Value ^ program.Invert,
                        ["event"] = (long)Observations + 1 }));
                }));
        }

        private void Log(string message)
        {
            if (history.Count == 64) history.RemoveAt(0);
            history.Add($"Event {Observations}   ·   {message}");
        }

        private void RefreshEstimates()
        {
            ReadingOverlay overlay = null;
            ReadingOverlay Shared() => overlay ??= new ReadingOverlay(frames);
            foreach (var field in fields)
            {
                if (useOverlay) field.CompareOverlay(Shared);
                field.Appraise(useOverlay);
            }
        }

        private void Measure()
        {
            var episode = Character.Memory.Recent(0);
            var measured = episode.Outputs.Single().Payload;
            if (Observations == 0)
            {
                foreach (var item in measured.Fields.Where(f => f.Value.TryGetBoolean(out _))
                    .OrderBy(f => f.Name, StringComparer.Ordinal)) Discover(item.Name);
            }
            Observations++;
            frames.Add(new QuestionFrame(episode.Inputs, Previous, episode.Action, inputs));
            if (frames.Count > KLEPQuestionProgram.Training)
            {
                frames.RemoveAt(0);
                frames[0].ForgetPrevious();
            }

            int tested = 0;
            foreach (var field in fields)
            {
                if (!measured.TryGetBoolean(field.Id, out bool actual))
                    throw new InvalidOperationException("Device output schema changed.");
                field.Record(actual);
                var pending = episode.Inputs.FindAll(field.Answer.Id).SingleOrDefault();
                if (pending != null)
                {
                    if (!pending.Payload.TryGetInteger("event", out long expected) || expected != Observations ||
                        !pending.Payload.TryGetBoolean("prediction", out bool guess) || guess != field.Prediction)
                        throw new InvalidOperationException("Forecast does not match this measurement.");
                    Character.Neuron.RemoveKey(pending);
                    tested++;
                    string transition = field.Verify(guess, actual);
                    if (transition != null) Log(field.Id + "   " + transition);
                    if (field.Program == null) Character.Neuron.RemoveExecutable(field.QuestionId);
                }
            }
            RefreshEstimates();
            LastEvent = $"Measured {fields.Count} properties together. Checked {tested} forecasts.";
        }

        public void Tick(string port, IReadOnlyDictionary<string, KLEPKeyPayload> facts)
        {
            Stage(port, facts);
            Character.Tick();
        }

        // Present a measurement opportunity alongside other actions without
        // advancing the character. Only the winning device may reveal a result.
        public void Stage(string port, IReadOnlyDictionary<string, KLEPKeyPayload> facts)
        {
            if (staged) throw new InvalidOperationException("A reading was already staged for this decision.");
            if (!ports.ContainsKey(port)) throw new ArgumentException("Unknown device port.", nameof(port));
            var neuron = Character.Neuron;
            foreach (var pair in facts)
            {
                if (!inputs.TryGetValue(pair.Key, out var input))
                    inputs.Add(pair.Key, input = Key(pair.Key));
                neuron.AddKey(input, pair.Value);
            }
            neuron.AddKey(ports[port]);
            if (frames.Count >= KLEPQuestionProgram.Training)
            {
                neuron.AddKey(Evidence);
                foreach (var field in fields)
                    if (field.Program == null) neuron.AddKey(studySlots[field.Id]);
            }
            staged = true;
        }

        private void Observe(KLEPAgentTickTrace trace)
        {
            if (!staged) return;
            staged = false;
            var decision = trace.Decision;
            Decisions++;
            LastChoice = decision.SelectedExecutableId;
            if (LastChoice == null) { LastEvent = "Idle. No measurement."; return; }
            if (ports.ContainsKey(LastChoice)) { Measure(); return; }
            var study = fields.FirstOrDefault(f => f.StudyId == LastChoice);
            if (study != null) { Offer(study); return; }
            var question = fields.FirstOrDefault(f => f.QuestionId == LastChoice);
            if (question == null) { LastEvent = "Another Executable won. No measurement."; return; }

            var step = decision.Executions.Single(s => s.Kind == KLEPExecutableStepKind.Solo);
            if (!step.Outputs.Single().Payload.TryGetBoolean("prediction", out bool bit))
                throw new InvalidOperationException("Missing prediction.");
            question.Prediction = bit;
            LastEvent = $"Forecast {question.Id} = {(bit ? 1 : 0)} for event {Observations + 1}.";
        }
    }
}
