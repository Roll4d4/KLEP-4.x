using System;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    // A clean program exit and a successful action are separate observations.
    // Only the host checks the result, after execution on a fresh isolated world.
    public sealed class KLEPAssembledAction : KLEPExecutableBase
    {
        private static readonly KLEPDiscoveryPlan.StateComparer Same = new KLEPDiscoveryPlan.StateComparer();
        private readonly KLEPKeyDefinition input, output;
        private readonly Func<KLEPKeyPayload, IKLEPFragmentWorld> open;
        private readonly Func<KLEPKeyPayload, KLEPKeyPayload> expected;

        public KLEPAssembledProgram Program { get; }
        public KLEPProgramRun LastRun { get; private set; }

        public KLEPAssembledAction(string id, KLEPAssembledProgram program, KLEPKeyDefinition input,
            KLEPKeyDefinition output, Func<KLEPKeyPayload, IKLEPFragmentWorld> open,
            Func<KLEPKeyPayload, KLEPKeyPayload> expected) : base(Define(id, input, output))
        {
            Program = program ?? throw new ArgumentNullException(nameof(program));
            this.input = input;
            this.output = output;
            this.open = open ?? throw new ArgumentNullException(nameof(open));
            this.expected = expected ?? throw new ArgumentNullException(nameof(expected));
        }

        private static KLEPExecutableDefinition Define(string id, KLEPKeyDefinition input, KLEPKeyDefinition output)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            if (output == null) throw new ArgumentNullException(nameof(output));
            if (input.Id == output.Id) throw new ArgumentException("Use a distinct result Key.", nameof(output));
            var request = new KLEPLock(id + ".request", input.DisplayName, new KLEPKeyPresent(input.Id.Value));
            return new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action,
                executionLocks: new[] { request }, baseAttractiveness: 1f, declaredOutputs: new[] { output });
        }

        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
        {
            LastRun = null;
            var requests = context.Keys.FindAll(input.Id);
            if (requests.Count != 1 || requests[0].Scope != input.Scope || requests[0].Payload.Count == 0)
                return KLEPExecutableTickStatus.Failed;

            var payload = requests[0].Payload;
            var world = open(payload);
            var initial = world?.Observe();
            if (initial == null || !Same.Equals(payload, initial)) return KLEPExecutableTickStatus.Failed;

            LastRun = Program.Execute(world);
            if (LastRun == null || !LastRun.Passed || LastRun.States[0] == null ||
                !Same.Equals(payload, LastRun.States[0]) || LastRun.Final == null || LastRun.Final.Count == 0)
                return KLEPExecutableTickStatus.Failed;

            var target = expected(payload);
            if (target == null || !Same.Equals(LastRun.Final, target)) return KLEPExecutableTickStatus.Failed;
            context.Add(output, LastRun.Final);
            return KLEPExecutableTickStatus.Succeeded;
        }
    }
}
