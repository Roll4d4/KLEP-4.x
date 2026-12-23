using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>One trusted, isolated input and exact expected output. The device must
    /// expose only permissible readings and enforce preconditions on every invocation.</summary>
    public sealed class KLEPProcedureTest
    {
        internal Func<IKLEPFragmentWorld> Fresh { get; }
        public KLEPKeyPayload Target { get; }
        public IReadOnlyList<string> ProtectedFields { get; }

        public KLEPProcedureTest(Func<IKLEPFragmentWorld> fresh, KLEPKeyPayload target,
            params string[] protectedFields)
        {
            Fresh = fresh ?? throw new ArgumentNullException(nameof(fresh));
            Target = target ?? throw new ArgumentNullException(nameof(target));
            if (protectedFields == null || protectedFields.Length > KLEPAssembledProgram.ProtectedFieldLimit ||
                protectedFields.Any(id => !BookFormat.Valid(id) || !target.TryGetValue(id, out _)))
                throw new ArgumentException("Expected protected fields in the target.", nameof(protectedFields));
            ProtectedFields = Array.AsReadOnly(protectedFields.Distinct(StringComparer.Ordinal).ToArray());
        }

        internal bool Preserved(KLEPKeyPayload state) =>
            state != null && KLEPFragmentProgram.Preserves(Target, state, ProtectedFields);
    }

    /// <summary>Portable proposals in the existing bounded instruction format. A
    /// well-formed proposal still needs executable validation under current grants.</summary>
    public static class KLEPProcedure
    {
        public const int MaxCallsInSequence = KLEPChunkSearch.MaxLength / 2;
        public const int MaxCases = 256, MaxOperations = 256;
        internal static readonly KLEPDiscoveryPlan.StateComparer Same = new KLEPDiscoveryPlan.StateComparer();

        /// <summary>Construct an unsigned sequence. Does not invoke any operation.</summary>
        public static KLEPAssembledProgram FromCalls(params string[] ports)
            => Sequence(ports, Array.Empty<string>());

        internal static KLEPAssembledProgram Sequence(string[] ports, string[] guards)
        {
            if (ports == null || ports.Length < 1 || ports.Length > MaxCallsInSequence)
                throw new ArgumentOutOfRangeException(nameof(ports));
            var code = new KLEPInstruction[ports.Length * 2];
            for (int i = 0; i < ports.Length; i++)
            {
                if (!BookFormat.Valid(ports[i]) || !KLEPAssembledProgram.IsPortableControl(ports[i]))
                    throw new ArgumentException("Invalid control ID.", nameof(ports));
                code[2 * i] = new KLEPInstruction(KLEPChunk.Bind, ports[i]);
                code[2 * i + 1] = new KLEPInstruction(KLEPChunk.Invoke);
            }
            return new KLEPAssembledProgram(code, guards);
        }

        /// <summary>Construct a portable algorithm with reads and bounded loops.
        /// The same grammar as the persistence reader is enforced before return.</summary>
        public static KLEPAssembledProgram FromInstructions(
            params (KLEPChunk Op, string Id, int Operand)[] instructions)
        {
            if (instructions == null || instructions.Length < 1 || instructions.Length > KLEPChunkSearch.MaxLength)
                throw new ArgumentOutOfRangeException(nameof(instructions));
            var code = new KLEPInstruction[instructions.Length];
            for (int i = 0; i < code.Length; ++i)
            {
                var op = instructions[i];
                if (op.Id != null && !BookFormat.Valid(op.Id))
                    throw new InvalidDataException("Invalid instruction identifier.");
                code[i] = new KLEPInstruction(op.Op, op.Id, op.Operand);
            }
            var program = new KLEPAssembledProgram(code, Array.Empty<string>());
            using var writer = new BinaryWriter(Stream.Null);
            program.WriteTo(writer);
            return program;
        }

        internal static bool Cases(IReadOnlyList<KLEPProcedureTest> tests) =>
            tests != null && tests.Count > 0 && tests.Count <= MaxCases && tests.All(t => t != null);

        /// <summary>Replay on every supplied isolated input. All controls must be
        /// granted unsigned ports. The host owns input coverage and trial isolation.</summary>
        public static bool Validate(KLEPAssembledProgram program, IReadOnlyList<string> allowed,
            IReadOnlyList<KLEPProcedureTest> tests)
        {
            if (program == null || allowed == null || allowed.Count < 1 ||
                allowed.Count > MaxOperations || !Cases(tests)) return false;
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (string name in allowed)
                if (!BookFormat.Valid(name) || !names.Add(name)) return false;

            foreach (var op in program.Instructions)
                if (op.Op == KLEPChunk.Bind && (op.Operand != 0 || !names.Contains(op.Id))) return false;

            foreach (var test in tests)
                if (!Replay(program, test, out _)) return false;
            return true;
        }

        internal static bool Replay(KLEPAssembledProgram program, KLEPProcedureTest test, out KLEPProgramRun run)
        {
            var device = test.Fresh();
            run = new KLEPProgramRun(device?.Observe());
            if (!test.Preserved(run.Final)) return false;
            var frame = new KLEPAssembledProgram.Frame();
            var guards = program.CopyProtectedFields().Concat(test.ProtectedFields).ToArray();
            return KLEPAssembledProgram.Advance(program.Instructions, 0, ref frame, run, device, guards) == null &&
                run.Calls.Count != 0 && Same.Equals(run.Final, test.Target);
        }
    }
}
