using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

namespace Roll4d4.Klep.Community
{
    /// <summary>
    /// A local, optional action backed by personal catalogue entries. Staging supplies
    /// a one-cycle Lock input. Only selection by this character's Agent can
    /// apply the program to a live device or send it to another character.
    /// </summary>
    public abstract class KLEPRoutineOption : KLEPExecutableBase
    {
        private readonly KLEPCharacter person;
        private readonly string routineId;
        private readonly KLEPKeyDefinition ready;
        private long prepared = -1;
        public KLEPProgramRun Preview { get; private set; }
        public KLEPProgramRun LastRun { get; private set; }
        public KLEPRoutineComposition Composition { get; private set; }
        public string CreatedId { get; private set; }
        public bool Succeeded { get; private set; }

        private KLEPRoutineOption(KLEPCharacter person, string actionId, string routineId,
            float attraction, KLEPKeyDefinition output = null)
            : base(new KLEPExecutableDefinition(actionId, actionId, KLEPExecutableKind.Action,
                executionLocks: new[] { new KLEPLock(actionId + ".available", "Local availability",
                    new KLEPKeyPresent(actionId + ".ready")) },
                baseAttractiveness: attraction, declaredOutputs: output == null ? null : new[] { output }))
        {
            this.person = person ?? throw new ArgumentNullException(nameof(person));
            if (person.Routines == null) throw new InvalidOperationException("Configure routine memory first.");
            this.routineId = routineId ?? throw new ArgumentNullException(nameof(routineId));
            ready = new KLEPKeyDefinition(new KLEPKeyId(actionId + ".ready"), actionId);
        }

        /// <summary>
        /// Preview must open a fresh isolated device. A pure acceptance predicate
        /// checks both preview and live results. Optional appraisal adds to local
        /// attraction and an optional output receives the successful final state.
        /// The host owns any required transaction or rollback on live failure.
        /// </summary>
        public static KLEPRoutineOption InstallUse(KLEPCharacter person, string actionId, string routineId,
            float attraction, Func<IKLEPFragmentWorld> preview, Func<IKLEPFragmentWorld> live,
            Func<KLEPProgramRun, bool> accepts, Func<KLEPProgramRun, float> appraise = null,
            KLEPKeyDefinition output = null)
        {
            var action = new Use(person, actionId, routineId, attraction, preview, live, accepts, appraise, output);
            person.Neuron.RegisterExecutable(action);
            return action;
        }

        /// <summary>
        /// The host's contact check must be pure. It runs at staging and again at
        /// handoff. The sender cannot inspect acceptance or capacity in advance.
        /// </summary>
        public static KLEPRoutineOption InstallShare(KLEPCharacter person, string actionId, string routineId,
            float attraction, KLEPCharacter recipient, Func<string, string, bool> inContact)
        {
            var action = new Share(person, actionId, routineId, attraction, recipient, inContact);
            person.Neuron.RegisterExecutable(action);
            return action;
        }

        /// <summary>Offer bounded search over one local program and additional unsigned controls.
        /// Staging opens no trial. Selection runs the search and admits a replayed result if
        /// permitted by the character’s catalogue. Inspect Composition.UsedRoutine for provenance.</summary>
        public static KLEPRoutineOption InstallComposition(KLEPCharacter person, string actionId, string routineId,
            float attraction, Func<IKLEPFragmentWorld> fresh, KLEPKeyPayload target, IEnumerable<string> controls,
            int maxSteps, int probeBudget = 512, int instructionBudget = 4096)
            => InstallMultiComposition(person, actionId, new[] { routineId }, attraction,
                fresh, target, controls, maxSteps, probeBudget, instructionBudget);

        /// <summary>
        /// Offer a single choice to search with multiple local routines. All
        /// named routines must be held at staging and execution. The selected
        /// search may use a subset. Only a replayed, admissible program is kept.
        /// </summary>
        public static KLEPRoutineOption InstallMultiComposition(KLEPCharacter person, string actionId,
            IEnumerable<string> routineIds, float attraction, Func<IKLEPFragmentWorld> fresh,
            KLEPKeyPayload target, IEnumerable<string> controls, int maxSteps,
            int probeBudget = 512, int instructionBudget = 4096)
        {
            if (fresh == null) throw new ArgumentNullException(nameof(fresh));
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (controls == null) throw new ArgumentNullException(nameof(controls));
            if (routineIds == null) throw new ArgumentNullException(nameof(routineIds));
            if (maxSteps < 1) throw new ArgumentOutOfRangeException(nameof(maxSteps));
            if (probeBudget < 1 || probeBudget > 8192) throw new ArgumentOutOfRangeException(nameof(probeBudget));
            if (instructionBudget < 1 || instructionBudget > 100000) throw new ArgumentOutOfRangeException(nameof(instructionBudget));
            var parents = routineIds.Distinct(StringComparer.Ordinal).ToArray();
            if (parents.Length == 0 || parents.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException("Specify at least one local routine.", nameof(routineIds));
            var ids = controls.ToArray();
            if (ids.Any(id => string.IsNullOrWhiteSpace(id) || parents.Contains(id)))
                throw new ArgumentException("Use primitive control IDs distinct from the routines.", nameof(controls));
            var action = new Compose(person, actionId, parents, attraction, () =>
                KLEPRoutineComposition.Compose(person, parents, fresh, target, ids, maxSteps, probeBudget, instructionBudget));
            person.Neuron.RegisterExecutable(action);
            return action;
        }

        /// <summary>Offer this action before Tick. Skip staging when the opportunity is absent.</summary>
        public bool Stage()
        {
            var neuron = person.Neuron;
            if (prepared == neuron.NextCycleIndex)
                throw new InvalidOperationException("This option is already staged for the next decision.");
            Succeeded = false;
            Preview = LastRun = null;
            Composition = null;
            CreatedId = null;
            if (!person.Routines.TryGet(routineId, out var program) || !Prepare(program)) return false;
            neuron.AddKey(ready, lifetime: KLEPKeyLifetime.OneCycle, sourceId: StableId);
            prepared = neuron.NextCycleIndex;
            return true;
        }

        private protected abstract bool Prepare(KLEPAssembledProgram program);
        private protected abstract bool Apply(KLEPAssembledProgram program, KLEPExecutionContext context);

        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
        {
            Succeeded = prepared == context.CycleIndex && person.Routines.TryGet(routineId, out var program)
                && Apply(program, context);
            return Succeeded ? KLEPExecutableTickStatus.Succeeded : KLEPExecutableTickStatus.Failed;
        }

        private sealed class Compose : KLEPRoutineOption
        {
            private readonly Func<KLEPRoutineComposition> search;
            private readonly string[] parents;

            internal Compose(KLEPCharacter person, string actionId, string[] parents, float attraction,
                Func<KLEPRoutineComposition> search) : base(person, actionId, parents[0], attraction)
            {
                this.search = search;
                this.parents = parents;
            }

            private protected override bool Prepare(KLEPAssembledProgram program)
            {
                // Stage checked the first entry. Compose rechecks the entire
                // set at execution before opening any device.
                for (int i = 1; i < parents.Length; ++i)
                    if (!person.Routines.TryGet(parents[i], out _)) return false;
                return true;
            }

            private protected override bool Apply(KLEPAssembledProgram program, KLEPExecutionContext context)
            {
                Composition = search();
                if (!person.Routines.TryRemember(Composition.Program, out string id)) return false;
                CreatedId = id;
                return true;
            }
        }

        private sealed class Share : KLEPRoutineOption
        {
            private readonly KLEPCharacter recipient;
            private readonly Func<string, string, bool> inContact;

            internal Share(KLEPCharacter person, string actionId, string id, float attraction,
                KLEPCharacter recipient, Func<string, string, bool> inContact)
                : base(person, actionId, id, attraction)
            {
                this.recipient = recipient ?? throw new ArgumentNullException(nameof(recipient));
                this.inContact = inContact ?? throw new ArgumentNullException(nameof(inContact));
            }

            private protected override bool Prepare(KLEPAssembledProgram program) =>
                person.Neuron.StableId != recipient.Neuron.StableId &&
                inContact(person.Neuron.StableId, recipient.Neuron.StableId);

            private protected override bool Apply(KLEPAssembledProgram program, KLEPExecutionContext context) =>
                person.Routines.TryShare(routineId, recipient, inContact);
        }

        private sealed class Use : KLEPRoutineOption
        {
            private readonly Func<IKLEPFragmentWorld> preview, live;
            private readonly Func<KLEPProgramRun, bool> accepts;
            private readonly Func<KLEPProgramRun, float> appraise;
            private readonly KLEPKeyDefinition output;
            private float value;

            internal Use(KLEPCharacter person, string actionId, string id, float attraction,
                Func<IKLEPFragmentWorld> preview, Func<IKLEPFragmentWorld> live,
                Func<KLEPProgramRun, bool> accepts, Func<KLEPProgramRun, float> appraise, KLEPKeyDefinition output)
                : base(person, actionId, id, attraction, output)
            {
                this.preview = preview ?? throw new ArgumentNullException(nameof(preview));
                this.live = live ?? throw new ArgumentNullException(nameof(live));
                this.accepts = accepts ?? throw new ArgumentNullException(nameof(accepts));
                this.appraise = appraise;
                this.output = output;
            }

            private protected override bool Prepare(KLEPAssembledProgram program)
            {
                Preview = program.Execute(preview());
                if (!Preview.Passed || !accepts(Preview)) return false;
                value = appraise?.Invoke(Preview) ?? 0f;
                return true;
            }

            private protected override KLEPExecutableScoreEvaluation ComposeScore(KLEPKeySnapshot snapshot,
                KLEPExecutableScoreEvaluation authoredScore) =>
                appraise == null ? authoredScore : authoredScore.WithContribution(
                    KLEPExecutableScoreComponentKind.ExpectedBenefit, "routine.preview", value, "Local trial");

            private protected override bool Apply(KLEPAssembledProgram program, KLEPExecutionContext context)
            {
                LastRun = program.Execute(live());
                if (!LastRun.Passed || !accepts(LastRun)) return false;
                if (output != null) context.Add(output, LastRun.Final);
                return true;
            }
        }
    }
}
