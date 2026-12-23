using System;
using System.Collections.Generic;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    // A separate interpreter for the open structure experiment. Code has no
    // access to goals, demonstration traces or an instruction that writes a field.
    public sealed partial class KLEPAssembledProgram
    {
        public const int StepLimit = 512;
        public IReadOnlyList<KLEPInstruction> Instructions { get; }
        private readonly string[] held;

        internal KLEPAssembledProgram(KLEPInstruction[] code, string[] protectedFields)
        {
            Instructions = Array.AsReadOnly(code);
            held = protectedFields;
        }

        public KLEPProgramRun Execute(IKLEPFragmentWorld world)
        {
            var run = new KLEPProgramRun(world.Observe());
            var frame = new Frame();
            string failure = Advance(Instructions, 0, ref frame, run, world, held);
            return failure == null ? run : run.Fail(failure);
        }

        internal struct Frame : IEquatable<Frame>
        {
            internal int Cursor, Sample, Direction, Argument, Steps;
            internal KLEPKeyValue A, B;
            internal bool Compared, Signed;
            internal string Port;

            // Step count limits execution but is not visible to the program.
            public bool Equals(Frame other) => Cursor == other.Cursor && Sample == other.Sample &&
                Direction == other.Direction && Compared == other.Compared && Argument == other.Argument &&
                A.Equals(other.A) && B.Equals(other.B) && Port == other.Port && Signed == other.Signed;
            public override bool Equals(object other) => other is Frame f && Equals(f);
            public override int GetHashCode() => HashCode.Combine(Cursor, Sample, Direction, Argument,
                A.GetHashCode(), B.GetHashCode(), Port, Compared);
        }

        // During search, each instruction is checked against a measured tape.
        // During execution only the device supplies observations. Monitoring is
        // mandatory after each call. Observe separately refreshes readable data.
        internal static string Advance(IReadOnlyList<KLEPInstruction> code, int pc, ref Frame f,
            KLEPProgramRun tape, IKLEPFragmentWorld world, IReadOnlyList<string> protectedFields,
            KLEPSearchWork work = null)
        {
            while (pc < code.Count)
            {
                if (++f.Steps > StepLimit) return "Instruction limit reached";
                var op = code[pc++];
                if (work != null && !work.Charge(op.Op)) return "Construction work limit reached";
                switch (op.Op)
                {
                    case KLEPChunk.Bind:
                        f.Port = op.Id;
                        f.Signed = op.Operand != 0;
                        break;
                    case KLEPChunk.Invoke:
                        if (f.Port == null || (f.Signed && f.Argument == 0)) return "Missing binding or signed argument";
                        if (f.Cursor >= KLEPFragmentProgram.CallLimit) return "Device call limit reached";
                        int arg = f.Signed ? f.Argument : 0;
                        if (world == null)
                        {
                            if (f.Cursor >= tape.Calls.Count) return "Called past the end of an example";
                            var expected = tape.Calls[f.Cursor];
                            if (expected.Port != f.Port) return "Different port required";
                            if (expected.Argument != arg) return "Different argument required";
                        }
                        else
                        {
                            bool ok = world.Invoke(f.Port, arg);
                            var after = world.Observe();
                            tape.Record(new KLEPFragmentCall(f.Port, arg), after);
                            if (!ok || after == null) return "Device rejected a call";
                            if (!KLEPFragmentProgram.Preserves(tape.States[0], after, protectedFields))
                                return "Protected reading changed";
                        }
                        f.Cursor++;
                        break;
                    case KLEPChunk.Observe:
                        f.Sample = f.Cursor;
                        break;
                    case KLEPChunk.Read:
                        if (!tape.States[f.Sample].TryGetValue(op.Id, out var v)) return "Missing field";
                        if (op.Operand == 0) f.A = v;
                        else f.B = v;
                        break;
                    case KLEPChunk.Compare:
                        if (f.A.TryGetInteger(out long a) && f.B.TryGetInteger(out long b))
                            f.Direction = a.CompareTo(b);
                        else if (f.A.TryGetBoolean(out bool x) && f.B.TryGetBoolean(out bool y))
                            f.Direction = x.CompareTo(y);
                        else return "Incompatible comparison";
                        f.Compared = true;
                        break;
                    case KLEPChunk.Transform:
                        if (op.Id != null && !f.Compared) return "Missing comparison";
                        f.Argument = op.Operand * (op.Id == null ? 1 : f.Direction);
                        break;
                    case KLEPChunk.Repeat:
                        if (!f.Compared) return "Missing condition";
                        if (Test(op.Id, f.Direction)) pc = op.Operand;
                        break;
                    default: return "Unknown instruction";
                }
            }
            return null;
        }

        internal static bool Test(string predicate, int sign) => predicate switch
        {
            "ne" => sign != 0,
            "eq" => sign == 0,
            "lt" => sign < 0,
            "gt" => sign > 0,
            _ => throw new InvalidOperationException("Unknown predicate.")
        };
    }
}
