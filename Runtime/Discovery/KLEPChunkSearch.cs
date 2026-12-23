using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Frame = Roll4d4.Klep.Discovery.KLEPAssembledProgram.Frame;

namespace Roll4d4.Klep.Discovery
{
    // Learn call traces from isolated trials. Then search from the empty
    // program for one instruction stream that reproduces every trace.
    public sealed class KLEPChunkSearch
    {
        public const int MaxLength = 36;
        public KLEPAssembledProgram Program { get; }
        public IReadOnlyList<KLEPProgramRun> Examples { get; }
        public int Probes { get; }
        public int DeviceCalls { get; }
        public int PracticeRuns { get; }
        public int PracticeCalls { get; }
        public bool SelfDirected { get; }
        public IReadOnlyList<KLEPQuestion> Questions { get; }
        public string InquiryStop { get; }
        public int InstructionBudget => budget;
        public int ProbeBudget { get; }
        public IReadOnlyList<Counterexample> Corrections { get; }
        public int Disturbed { get; }
        public int Tried { get; private set; }
        public int Merged { get; private set; }
        public bool Truncated { get; private set; }
        public string Reason { get; }
        public IReadOnlyDictionary<string, int> Rejections => rejected;
        public IReadOnlyList<KLEPInstruction> RejectedCode { get; private set; }
        public string RejectedReason { get; private set; }

        private readonly Dictionary<string, int> rejected = new Dictionary<string, int>();
        private readonly int budget;
        private readonly KLEPSearchWork work;
        private readonly KLEPFragmentPort[] ports;
        private readonly string[] fields;
        private readonly string[] held;

        public sealed class Counterexample
        {
            public KLEPAssembledProgram Candidate { get; }
            public KLEPProgramRun Actual { get; }
            public KLEPKeyPayload Target { get; }
            internal Counterexample(KLEPAssembledProgram program, KLEPProgramRun actual, KLEPKeyPayload target)
            {
                Candidate = program;
                Actual = actual;
                Target = target;
            }
        }

        // Assemble from runs already obtained by the Agent. Unlike the
        // fixture-based constructor, there is no desired state or device here.
        internal KLEPChunkSearch(IReadOnlyList<KLEPProgramRun> witnesses, IReadOnlyList<KLEPFragmentPort> controls,
            KLEPSearchWork work = null)
        {
            if (witnesses.Count == 0 || witnesses.Any(w => !w.Passed || w.Calls.Count == 0))
                throw new ArgumentException("Expected measured, non-empty traces.", nameof(witnesses));
            this.work = work;
            budget = work?.Limits.Instructions ?? 30000;
            ports = controls.ToArray();
            held = Array.Empty<string>();
            fields = witnesses[0].States[0].Fields.Select(f => f.Name).ToArray();
            Examples = Array.AsReadOnly(witnesses.ToArray());
            Corrections = Array.Empty<Counterexample>();
            Questions = Array.Empty<KLEPQuestion>();
            var code = Extend(Array.Empty<KLEPInstruction>(), new Frame[Examples.Count]);
            if (code != null) Program = new KLEPAssembledProgram(code, held);
            else
            {
                Truncated |= Tried >= budget || work?.Spent == true;
                Reason = Truncated ? "Construction budget reached." : "No common program found.";
            }
        }

        public KLEPChunkSearch(IReadOnlyList<KLEPKeyPayload> starts,
            Func<KLEPKeyPayload, KLEPKeyPayload> desired, IReadOnlyList<KLEPFragmentPort> ports,
            Func<KLEPKeyPayload, IKLEPFragmentWorld> open, IReadOnlyList<string> protectedFields,
            int instructionBudget = 30000, int probeBudget = 1024,
            IReadOnlyList<KLEPKeyPayload> practice = null, bool selfDirected = false, int questionLimit = 6)
        {
            if (selfDirected && practice != null)
                throw new ArgumentException("Self-directed inquiry cannot accept practice inputs.", nameof(practice));
            if (questionLimit < 0 || questionLimit > 16) throw new ArgumentOutOfRangeException(nameof(questionLimit));
            SelfDirected = selfDirected;
            ProbeBudget = probeBudget;
            var questions = new List<KLEPQuestion>();
            Questions = questions.AsReadOnly();
            if (starts.Count == 0 || starts.Count > 16) throw new ArgumentOutOfRangeException(nameof(starts));
            if (instructionBudget < 0 || instructionBudget > 100000 || probeBudget < 0 || probeBudget > 8192)
                throw new ArgumentOutOfRangeException();
            budget = instructionBudget;
            this.ports = ports.ToArray();
            held = protectedFields.ToArray();
            fields = starts[0].Fields.Select(f => f.Name).ToArray();
            var examples = new List<KLEPProgramRun>();
            Examples = examples.AsReadOnly();
            var errors = new List<Counterexample>();
            Corrections = errors.AsReadOnly();
            var pending = new Queue<KLEPKeyPayload>(starts);
            KLEPQuestion pendingQuestion = null;
            var same = new KLEPDiscoveryPlan.StateComparer();
            if (practice != null && practice.Count > 64) throw new ArgumentOutOfRangeException(nameof(practice));
            while (pending.Count > 0)
            {
                var start = pending.Dequeue();
                var search = new KLEPTraceSearch(start, pendingQuestion?.Target ?? desired(start), ports, () => open(start),
                    held, probeBudget - Probes, 12);
                Probes += search.Probes;
                DeviceCalls += search.DeviceCalls;
                Disturbed += search.Disturbed;
                if (search.Witness == null)
                {
                    Reason = search.Reason;
                    Truncated = search.Truncated;
                    return;
                }
                if (pendingQuestion != null) pendingQuestion.Solved = search.Witness;
                pendingQuestion = null;
                examples.Add(search.Witness);
                if (pending.Count != 0) continue;
                if (examples.All(e => e.Calls.Count == 0))
                {
                    Reason = "The goals already hold.";
                    return;
                }
                var result = Extend(Array.Empty<KLEPInstruction>(), new Frame[examples.Count]);
                if (result == null)
                {
                    Truncated |= Tried >= budget;
                    Reason = Truncated ? "Construction budget reached. No conclusion about feasibility." :
                        "No shared program found with these traces and search rules.";
                    return;
                }
                var candidate = new KLEPAssembledProgram(result, held);
                if (SelfDirected)
                {
                    while (true)
                    {
                        // Select before opening the device or asking for the target.
                        var question = KLEPInquiry.Choose(examples, out string stop);
                        if (question == null || questions.Count >= questionLimit || examples.Count >= 16)
                        {
                            InquiryStop = stop ?? "Question budget reached. Other explanations remain possible.";
                            Program = candidate;
                            return;
                        }
                        questions.Add(question);
                        question.Candidate = candidate;
                        var world = open(question.Input);
                        var observed = world?.Observe();
                        if (observed == null || !same.Equals(observed, question.Input))
                        {
                            Reason = "The proposed starting observation could not be reproduced.";
                            return;
                        }
                        var run = candidate.Execute(world);
                        PracticeRuns++;
                        PracticeCalls += run.Calls.Count;
                        question.Actual = run;
                        question.Target = desired(question.Input);
                        if (run.States[0] == null || !same.Equals(run.States[0], question.Input))
                        {
                            Reason = "The starting observation changed before execution.";
                            return;
                        }
                        question.Passed = run.Passed && same.Equals(run.Final, question.Target);
                        if (!question.Passed)
                        {
                            errors.Add(new Counterexample(candidate, run, question.Target));
                            pendingQuestion = question;
                            pending.Enqueue(question.Input);
                            break;
                        }
                        // A successful challenge still distinguishes predictions.
                        // Preserve its tape if a later failure requires rebuilding.
                        question.Solved = run;
                        examples.Add(run);
                    }
                    continue;
                }
                // Practice inputs are distinct from the locked validation set.
                // Add only the first reproducible counterexample and rebuild
                // from scratch, sharing the original work budgets.
                foreach (var input in practice ?? Array.Empty<KLEPKeyPayload>())
                {
                    var measured = candidate.Execute(open(input));
                    PracticeRuns++;
                    PracticeCalls += measured.Calls.Count;
                    var target = desired(input);
                    if (measured.Passed && same.Equals(measured.Final, target)) continue;
                    errors.Add(new Counterexample(candidate, measured, target));
                    if (examples.Any(e => same.Equals(e.States[0], input)) || examples.Count >= 16)
                    {
                        Reason = "Could not validate the candidate within the example limit.";
                        Truncated = true;
                        return;
                    }
                    pending.Enqueue(input);
                    break;
                }
                if (pending.Count == 0) Program = candidate;
            }
        }

        // Within a frontier, search breadth first through register states.
        // When a call or jump consumes more of the examples, try that prefix
        // first. Backtrack if it cannot cover the remaining observations.
        private KLEPInstruction[] Extend(KLEPInstruction[] prefix, Frame[] frames)
        {
            if (Complete(frames)) return prefix;
            var queue = new Queue<(KLEPInstruction[] code, Frame[] frames)>();
            var visited = new HashSet<Frame[]>(new FrameComparer()) { frames };
            queue.Enqueue((prefix, frames));
            while (queue.Count != 0 && Tried < budget)
            {
                var at = queue.Dequeue();
                if (at.code.Length >= MaxLength) { Truncated = true; continue; }
                foreach (var op in Options(at.code, at.frames))
                {
                    if (Tried >= budget || work?.Spent == true) return null;
                    Tried++;
                    var code = new KLEPInstruction[at.code.Length + 1];
                    at.code.CopyTo(code, 0);
                    code[at.code.Length] = op;
                    var next = (Frame[])at.frames.Clone();
                    bool progressed = false;
                    string error = null;
                    for (int i = 0; i < next.Length; i++)
                    {
                        error = KLEPAssembledProgram.Advance(code, at.code.Length, ref next[i], Examples[i], null, held, work);
                        if (error != null) break;
                        if (next[i].Cursor > at.frames[i].Cursor) progressed = true;
                    }
                    if (error != null)
                    {
                        rejected.TryGetValue(error, out int count);
                        rejected[error] = count + 1;
                        if (RejectedCode == null || code.Length > RejectedCode.Count)
                        {
                            RejectedCode = Array.AsReadOnly(code);
                            RejectedReason = error;
                        }
                        continue;
                    }
                    if (!visited.Add(next)) { Merged++; continue; }
                    if (progressed)
                    {
                        var solved = Extend(code, next);
                        if (solved != null) return solved;
                    }
                    else queue.Enqueue((code, next));
                }
            }
            return null;
        }

        private bool Complete(Frame[] frames)
        {
            for (int i = 0; i < frames.Length; i++)
                if (frames[i].Cursor != Examples[i].Calls.Count) return false;
            return true;
        }

        // Each successor appends ONE instruction. No loop count, jump site,
        // field name, port order or stop condition is supplied by a fixture.
        private IEnumerable<KLEPInstruction> Options(KLEPInstruction[] code, Frame[] states)
        {
            var f = states[0];
            bool shared = true;
            string upcoming = null;
            for (int i = 0; i < states.Length; i++)
            {
                var tape = Examples[i].Calls;
                int at = states[i].Cursor;
                if (at == tape.Count) { shared = false; break; }
                if (i == 0) upcoming = tape[at].Port;
                else if (upcoming != tape[at].Port) { shared = false; break; }
            }

            // Binding a port that cannot be the next common call is redundant
            // here. A jump can still return to any earlier binding.
            if (shared)
            {
                if (states.All(s => s.Port == upcoming))
                    yield return new KLEPInstruction(KLEPChunk.Invoke);
                else
                    foreach (var port in ports)
                        if (port.Id == upcoming)
                            yield return new KLEPInstruction(KLEPChunk.Bind, port.Id, port.Signed ? 1 : 0);
            }

            if (f.Compared)
            {
                foreach (var test in new[] { "ne", "eq", "lt", "gt" })
                {
                    bool branches = false, possible = true;
                    for (int i = 0; i < states.Length; i++)
                    {
                        if (!KLEPAssembledProgram.Test(test, states[i].Direction)) continue;
                        branches = true;
                        if (states[i].Cursor == Examples[i].Calls.Count) possible = false;
                    }
                    if (!branches || !possible) continue;
                    for (int pc = Array.FindLastIndex(code, c => c.Op == KLEPChunk.Invoke); pc >= 0; pc--)
                        yield return new KLEPInstruction(KLEPChunk.Repeat, test, pc);
                }
            }

            if (shared && ports.Any(p => p.Id == upcoming && p.Signed))
            {
                foreach (int sign in new[] { 1, -1 })
                {
                    if (f.Compared) yield return new KLEPInstruction(KLEPChunk.Transform, "sign", sign);
                    yield return new KLEPInstruction(KLEPChunk.Transform, operand: sign);
                }
            }
            if (states.Any(s => s.Sample != s.Cursor)) yield return new KLEPInstruction(KLEPChunk.Observe);
            if (f.A.Kind != KLEPKeyValueKind.None && f.A.Kind == f.B.Kind)
                yield return new KLEPInstruction(KLEPChunk.Compare);
            foreach (var id in fields)
            {
                yield return new KLEPInstruction(KLEPChunk.Read, id);
                if (f.A.Kind != KLEPKeyValueKind.None) yield return new KLEPInstruction(KLEPChunk.Read, id, 1);
            }
        }

        private sealed class FrameComparer : IEqualityComparer<Frame[]>
        {
            public bool Equals(Frame[] a, Frame[] b)
            {
                if (a.Length != b.Length) return false;
                for (int i = 0; i < a.Length; i++) if (!a[i].Equals(b[i])) return false;
                return true;
            }
            public int GetHashCode(Frame[] states)
            {
                int h = 0;
                foreach (var s in states) h = unchecked(h * 31 + s.GetHashCode());
                return h;
            }
        }
    }
}
