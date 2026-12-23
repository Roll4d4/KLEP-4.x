using System;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>
    /// Runs one retained program per request. The host opens a fresh, isolated
    /// world for each attempt and supplies observations, never a condition oracle.
    /// Only a verified run publishes a measured Key.
    /// </summary>
    public sealed class KLEPProgramAction : KLEPExecutableBase
    {
        private readonly KLEPKeyDefinition input;
        private readonly KLEPKeyDefinition output;
        private readonly Func<KLEPKeyPayload, IKLEPFragmentWorld> open;

        public KLEPFragmentProgram Program { get; }
        public KLEPProgramRun LastRun { get; private set; }

        public KLEPProgramAction(string id, KLEPFragmentProgram program, KLEPKeyDefinition input,
            KLEPKeyDefinition output, Func<KLEPKeyPayload, IKLEPFragmentWorld> open)
            : base(Define(id, input, output))
        {
            Program = program ?? throw new ArgumentNullException(nameof(program));
            this.input = input;
            this.output = output;
            this.open = open ?? throw new ArgumentNullException(nameof(open));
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
            if (!payload.TryGetInteger(Program.Changed, out _) ||
                !payload.TryGetInteger(Program.Reference, out _)) return KLEPExecutableTickStatus.Failed;
            foreach (var id in Program.FixedFields)
                if (!payload.TryGetValue(id, out _)) return KLEPExecutableTickStatus.Failed;
            var world = open(payload);
            var initial = world?.Observe();
            if (initial == null) return KLEPExecutableTickStatus.Failed;
            foreach (var field in payload.Fields)
                if (!initial.TryGetValue(field.Name, out var measured) || !measured.Equals(field.Value))
                    return KLEPExecutableTickStatus.Failed;

            LastRun = Program.Execute(world, initial);
            if (LastRun == null || !LastRun.Passed || LastRun.Final == null || LastRun.Final.Count == 0)
                return KLEPExecutableTickStatus.Failed;

            context.Add(output, LastRun.Final);
            return KLEPExecutableTickStatus.Succeeded;
        }
    }
}
