using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    // The fixture owns every state change. There is no field setter or
    // reference to the desired payload on this interface.
    public interface IKLEPFragmentWorld
    {
        KLEPKeyPayload Observe();
        bool Invoke(string port, int argument);
    }

    public readonly struct KLEPFragmentPort
    {
        public string Id { get; }
        public bool Signed { get; }
        public KLEPFragmentPort(string id, bool signed)
        {
            Id = id;
            Signed = signed;
        }
    }

    public readonly struct KLEPFragmentCall
    {
        public string Port { get; }
        public int Argument { get; }
        internal KLEPFragmentCall(string port, int argument)
        {
            Port = port;
            Argument = argument;
        }
    }

    public enum KLEPChunk { Read, Compare, Transform, Bind, Invoke, Observe, Repeat }

    // Immutable chunk encoding shared by the two lab interpreters. Each
    // interpreter defines its own operands and bounds on control flow.
    public readonly struct KLEPInstruction
    {
        public KLEPChunk Op { get; }
        public string Id { get; }
        public int Operand { get; }
        internal KLEPInstruction(KLEPChunk op, string id = null, int operand = 0)
        {
            Op = op;
            Id = id;
            Operand = operand;
        }
    }

    public sealed class KLEPProgramRun
    {
        private readonly List<KLEPFragmentCall> calls = new List<KLEPFragmentCall>();
        private readonly List<KLEPKeyPayload> states = new List<KLEPKeyPayload>();
        public IReadOnlyList<KLEPFragmentCall> Calls { get; }
        public IReadOnlyList<KLEPKeyPayload> States { get; }
        public KLEPKeyPayload Final => states[states.Count - 1];
        public string Failure { get; private set; }
        public bool Passed => Failure == null;

        internal KLEPProgramRun(KLEPKeyPayload start)
        {
            states.Add(start);
            States = states.AsReadOnly();
            Calls = calls.AsReadOnly();
        }

        internal void Record(KLEPFragmentCall call, KLEPKeyPayload measured)
        {
            calls.Add(call);
            states.Add(measured);
        }

        internal KLEPProgramRun Fail(string reason)
        {
            Failure = reason;
            return this;
        }
    }

    // The executable retains only field/port identities and instructions.
    // No demonstration coordinates, goal oracle, planner or search are needed.
    public sealed class KLEPFragmentProgram
    {
        public const int CallLimit = 32;
        public string Changed { get; }
        public string Reference { get; }
        public IReadOnlyList<string> FixedFields { get; }
        public IReadOnlyList<KLEPInstruction> Instructions { get; }

        internal KLEPFragmentProgram(string changed, string reference, string[] held,
            List<KLEPInstruction> code)
        {
            Changed = changed;
            Reference = reference;
            FixedFields = Array.AsReadOnly(held);
            Instructions = code.AsReadOnly();
        }

        // Call only on an isolated instance. Every invocation is followed by
        // an observation, including rejected or unexpectedly disruptive ones.
        public KLEPProgramRun Execute(IKLEPFragmentWorld world) => Execute(world, world.Observe());

        internal KLEPProgramRun Execute(IKLEPFragmentWorld world, KLEPKeyPayload start)
        {
            var run = new KLEPProgramRun(start);
            if (!start.TryGetInteger(Changed, out _) || !start.TryGetInteger(Reference, out long target) ||
                !Preserves(start, start, FixedFields))
                return run.Fail("Missing or incompatible input.");
            string port = null;
            long first = 0, second = 0;
            int direction = 0, argument = 0;
            bool accepted = false;
            for (int pc = 0; pc < Instructions.Count;)
            {
                var chunk = Instructions[pc++];
                switch (chunk.Op)
                {
                    case KLEPChunk.Read:
                        if (!run.Final.TryGetInteger(chunk.Id, out long value))
                            return run.Fail("Missing reading.");
                        if (chunk.Operand == 0) first = value;
                        else second = value;
                        break;
                    case KLEPChunk.Compare:
                        direction = first.CompareTo(second);
                        if (direction == 0) pc = chunk.Operand;
                        break;
                    case KLEPChunk.Transform:
                        argument = direction * chunk.Operand;
                        break;
                    case KLEPChunk.Bind:
                        port = chunk.Id;
                        break;
                    case KLEPChunk.Invoke:
                        if (run.Calls.Count >= CallLimit) return run.Fail("Call budget reached.");
                        accepted = world.Invoke(port, argument);
                        break;
                    case KLEPChunk.Observe:
                        var next = world.Observe();
                        run.Record(new KLEPFragmentCall(port, argument), next);
                        if (!accepted) return run.Fail("Port rejected the call.");
                        if (!Preserves(start, next, FixedFields))
                            return run.Fail("A protected property changed.");
                        argument = 0;
                        break;
                    case KLEPChunk.Repeat:
                        pc = chunk.Operand;
                        break;
                }
            }

            if (!run.Final.TryGetInteger(Changed, out long result) || result != target)
                return run.Fail("Requested reading was not reached.");
            if (run.Final.Count != start.Count || !Preserves(start, run.Final,
                start.Fields.Select(f => f.Name).Where(id => id != Changed)))
                return run.Fail("Controls were not restored.");
            return run;
        }

        internal static bool Preserves(KLEPKeyPayload start, KLEPKeyPayload next, IEnumerable<string> ids)
        {
            foreach (var id in ids)
                if (!start.TryGetValue(id, out var a) || !next.TryGetValue(id, out var b) || !a.Equals(b))
                    return false;
            return true;
        }
    }
}
