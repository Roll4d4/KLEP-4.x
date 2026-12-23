using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    // One finite trial. Device outputs label completed events. The question
    // language cannot reach those labels, the device callback or the grader.
    public sealed class KLEPQuestionLearner
    {
        private const string Study = "inquiry.study";
        private const int Required = 16, ReuseLimit = 4;
        private static KLEPKeyDefinition Key(string id, bool persistent = false) =>
            new KLEPKeyDefinition(new KLEPKeyId(id), id,
                defaultLifetime: persistent ? KLEPKeyLifetime.Persistent : KLEPKeyLifetime.OneCycle);
        private static readonly KLEPKeyDefinition Sample = Key("inquiry.measured");
        private static readonly KLEPKeyDefinition Ready = Key("inquiry.evidence");
        private static readonly KLEPKeyDefinition Drafts = Key("inquiry.proposals");
        private static readonly KLEPKeyDefinition Answer = Key("inquiry.answer", true);
        private static KLEPKeyPresent Has(KLEPKeyDefinition key) => new KLEPKeyPresent(key.Id.Value);
        private static KLEPKeyPayload Payload(params (string field, KLEPKeyValue value)[] fields) =>
            new KLEPKeyPayload(fields.ToDictionary(p => p.field, p => p.value));
        private static string Bit(bool value) => value ? "1" : "0";

        private readonly Dictionary<string, KLEPKeyDefinition> ports = new Dictionary<string, KLEPKeyDefinition>();
        private readonly Dictionary<string, KLEPKeyDefinition> inputs = new Dictionary<string, KLEPKeyDefinition>();
        private readonly List<QuestionFrame> frames = new List<QuestionFrame>();
        private readonly List<bool> labels = new List<bool>();
        private readonly List<string> history = new List<string>();
        private readonly QuestionRestriction restriction;
        private readonly List<QuestionExecutable> available = new List<QuestionExecutable>();
        private QuestionExecutable active;
        private bool seenZero, seenOne, closing;
        private QuestionFrame Previous => frames.Count == 0 ? null : frames[frames.Count - 1];

        public KLEPCharacter Character { get; } = new KLEPCharacter("inquirer", enableExploration: true);
        public int Decisions { get; private set; }
        public int Observations => frames.Count;
        public int Searches { get; private set; }
        public int Tried { get; private set; }
        public int QuestionRuns { get; private set; }
        public int Verified { get; private set; }
        public int Tests { get; private set; }
        public int Reuses { get; private set; }
        public int Rejected { get; private set; }
        public bool Retained { get; private set; }
        public bool Closed { get; private set; }
        public string Status { get; private set; } = "Collecting experience.";
        public string LastChoice { get; private set; }
        public string LastEvent { get; private set; }
        public KLEPQuestionProgram Selected { get; private set; }
        public KLEPAgentTickTrace SelectionTrace { get; private set; }
        public string Question => Selected?.Description;
        public string Program => Selected?.Chunks;
        public bool? Prediction { get; private set; }
        public bool? LastGuess { get; private set; }
        public bool? LastActual { get; private set; }
        public IReadOnlyList<string> History => history;
        public IReadOnlyList<string> Rivals { get; private set; } = Array.Empty<string>();

        private sealed class Operation : KLEPExecutableBase
        {
            private readonly Action<KLEPExecutionContext> perform;
            internal Operation(string id, KLEPExecutableKind kind, KLEPKeyDefinition required,
                KLEPKeyDefinition output, Action<KLEPExecutionContext> perform)
                : base(new KLEPExecutableDefinition(id, id, kind, executionLocks: new[] {
                    new KLEPLock(id + ".ready", "Available", Has(required)) },
                    declaredOutputs: new[] { output })) => this.perform = perform;

            protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
            {
                perform(context);
                return KLEPExecutableTickStatus.Succeeded;
            }
        }

        // Each generated program is independently registered, scored and run.
        // The shared lab protocol supplies a slot and prevents double forecasts.
        private sealed class QuestionExecutable : KLEPExecutableBase
        {
            internal readonly KLEPKeyDefinition Slot;
            internal readonly KLEPQuestionProgram Program;
            private readonly Func<QuestionFrame> previous;

            internal QuestionExecutable(KLEPQuestionProgram program, KLEPKeyDefinition slot, Func<QuestionFrame> previous)
                : base(new KLEPExecutableDefinition(program.Id, program.Description, KLEPExecutableKind.Router,
                    executionLocks: new[] { new KLEPLock(program.Id + ".ask", "Unanswered event",
                        new KLEPAll(Has(slot), new KLEPNot(Has(Answer))), program.Separation) },
                    declaredOutputs: new[] { Answer }))
            {
                Slot = slot;
                Program = program;
                this.previous = previous;
            }

            protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
            {
                var frame = new QuestionFrame(context.Keys, previous());
                bool? answer = Program.Ask(frame);
                if (!answer.HasValue) return KLEPExecutableTickStatus.Failed;
                context.Add(Answer, Payload(("answer", answer.Value), ("prediction", answer.Value ^ Program.Invert)));
                return KLEPExecutableTickStatus.Succeeded;
            }
        }

        public KLEPQuestionLearner(IEnumerable<string> actions, Func<string, bool> execute,
            QuestionRestriction restriction = QuestionRestriction.None)
        {
            if (actions == null) throw new ArgumentNullException(nameof(actions));
            if (execute == null) throw new ArgumentNullException(nameof(execute));
            this.restriction = restriction;
            foreach (string id in actions)
            {
                var port = Key("inquiry.port." + id);
                ports.Add(id, port);
                Character.Neuron.RegisterExecutable(new Operation(id, KLEPExecutableKind.Action, port, Sample,
                    ctx => ctx.Add(Sample, Payload(("bit", execute(id))))));
            }
            Character.Neuron.RegisterExecutable(new Operation(Study, KLEPExecutableKind.Router, Ready, Drafts, Propose));
        }

        private void Propose(KLEPExecutionContext context)
        {
            Searches++;
            var programs = KLEPQuestionProgram.Fit(frames, labels, restriction, out int tried);
            Tried = tried;
            Rivals = programs.Select(p => FormattableString.Invariant(
                $"{p.Id}   ·   separation {p.Separation:0.000}   ·   {p.Correct}/{KLEPQuestionProgram.Cases}   ·   {p.Description}")).ToArray();
            foreach (var p in programs)
                available.Add(new QuestionExecutable(p, Key(p.Id + ".slot"), () => Previous));
            context.Add(Drafts, Payload(("count", (long)available.Count)));
        }

        private void Offer()
        {
            foreach (var candidate in available) Character.Neuron.RegisterExecutable(candidate);
            LastEvent = $"Tried {Tried} questions. Offered {available.Count} distinct splits.";
            Status = "The Agent can choose between live questions and the device.";
            if (available.Count == 0) Exhausted();
        }

        private void Forecast(QuestionExecutable chosen, KLEPExecutableStepTrace step)
        {
            if (active == null)
            {
                active = chosen;
                Selected = chosen.Program;
                SelectionTrace = Character.Agent.LastTrace;
                Tests = Verified = Reuses = 0;
                seenOne = seenZero = false;
                LastGuess = LastActual = null;
            }
            QuestionRuns++;
            if (step.State != KLEPExecutableState.Succeeded)
            {
                LastEvent = "The question required an unavailable reading.";
                Reject();
                return;
            }
            var output = step.Outputs.Single().Payload;
            if (!output.TryGetBoolean("prediction", out bool bit) || !output.TryGetBoolean("answer", out bool answer))
                throw new InvalidOperationException("Question produced an incomplete answer.");
            Prediction = bit;
            LastEvent = $"Answer {Bit(answer)}. Forecast {Bit(bit)} for event {Observations + 1}.";
            Status = Retained ? "Reusing the retained Executable." : "Question frozen. Waiting for the device.";
        }

        private void Measure()
        {
            var episode = Character.Memory.Recent(0);
            if (!episode.Outputs.Single().Payload.TryGetBoolean("bit", out bool bit))
                throw new InvalidOperationException("Missing device measurement.");
            frames.Add(new QuestionFrame(episode.Inputs, Previous, episode.Action));
            labels.Add(bit);
            LastEvent = $"Event {Observations} measured {Bit(bit)}.";
            var pending = episode.Inputs.FindAll(Answer.Id).SingleOrDefault();
            if (pending == null) return;
            if (!pending.Payload.TryGetBoolean("prediction", out bool guess) || guess != Prediction)
                throw new InvalidOperationException("Forecast changed before measurement.");
            Character.Neuron.RemoveKey(pending);
            LastActual = bit;
            LastGuess = guess;
            Prediction = null;
            Tests++;
            LastEvent = $"Event {Observations} predicted {Bit(guess)}, measured {Bit(bit)}.";
            if (guess != bit) { Reject(); return; }

            Verified++;
            seenOne |= bit;
            seenZero |= !bit;
            if (Retained)
            {
                Reuses++;
                closing = Reuses >= ReuseLimit;
                Status = closing ? "Trial complete. The verified Executable remains registered." : "Reused successfully.";
            }
            else if (Verified >= Required && seenZero && seenOne)
            {
                Retained = true;
                foreach (var other in available.Where(q => q != active)) Character.Neuron.RemoveExecutable(other.StableId);
                available.RemoveAll(q => q != active);
                Status = "Both answers verified on fresh events. Retained for reuse.";
            }
            else if (Tests >= 2 * Required)
            {
                LastEvent += " Insufficient variation.";
                Reject();
            }
            else Status = "Checking the same program on fresh observations.";
        }

        private void Reject()
        {
            Rejected++;
            Retained = false;
            Character.Neuron.RemoveExecutable(active.StableId);
            available.Remove(active);
            active = null;
            Status = "Draft withdrawn. Remaining candidates can compete again.";
            if (available.Count == 0) Exhausted();
        }

        private void Exhausted()
        {
            closing = true;
            Status = "Unresolved within this search and test budget. Other explanations may exist.";
        }

        // The host keeps the same device event open until a device action wins.
        // No step can read the next response in advance, including Study.
        public void Tick(string port, IReadOnlyDictionary<string, KLEPKeyPayload> facts)
        {
            if (Closed) return;
            var neuron = Character.Neuron;
            if (closing)
            {
                // Honor staged withdrawals and consume the last Answer on a
                // normal decision boundary with the device disconnected.
                LastChoice = Character.Tick().Decision.SelectedExecutableId;
                Decisions++;
                Closed = true;
                LastEvent = "The lab ended the trial and disconnected the device.";
                return;
            }
            foreach (var pair in facts)
            {
                if (!inputs.TryGetValue(pair.Key, out var input))
                    inputs.Add(pair.Key, input = Key(pair.Key));
                neuron.AddKey(input, pair.Value);
            }
            neuron.AddKey(ports[port]);
            if (Observations >= KLEPQuestionProgram.Training && Searches == 0) neuron.AddKey(Ready);
            foreach (var candidate in available)
                if (active == null || candidate == active) neuron.AddKey(candidate.Slot);

            var decision = Character.Tick().Decision;
            Decisions++;
            LastChoice = decision.SelectedExecutableId;
            var step = decision.Executions.SingleOrDefault(s => s.Kind == KLEPExecutableStepKind.Solo);
            if (step == null) LastEvent = "Idle. No measurement.";
            else if (LastChoice == Study) Offer();
            else if (ports.ContainsKey(LastChoice)) Measure();
            else
            {
                var question = available.SingleOrDefault(q => q.StableId == LastChoice);
                if (question != null) Forecast(question, step);
                else LastEvent = "Another Executable won. No measurement.";
            }
            if (history.Count == 48) history.RemoveAt(0);
            history.Add($"{Decisions}   {LastChoice ?? "Idle"}   {LastEvent}");
        }
    }
}
