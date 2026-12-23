using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>One permitted local vocabulary at a decision boundary. Each control
    /// maps to its versioned dependency ID. Supply new grants and cases on reload.</summary>
    public sealed class KLEPProcedureDomain
    {
        public string Owner { get; }
        public string Contract { get; }
        public string DesignRevision { get; }
        public IReadOnlyDictionary<string, string> Grants { get; }
        public IReadOnlyList<KLEPProcedureTest> Tests { get; }
        internal string[] Guards { get; }

        public KLEPProcedureDomain(string owner, string contract, string designRevision,
            IReadOnlyDictionary<string, string> grants, IReadOnlyList<KLEPProcedureTest> tests)
        {
            if (!BookFormat.Valid(owner) || !BookFormat.Valid(contract) || !BookFormat.Valid(designRevision))
                throw new ArgumentException("Specify the owner, contract and design revision.");
            if (grants == null || grants.Count > KLEPProcedure.MaxOperations)
                throw new ArgumentOutOfRangeException(nameof(grants));
            var copy = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in grants)
            {
                if (!BookFormat.Valid(entry.Key) || !BookFormat.Valid(entry.Value))
                    throw new ArgumentException("Each grant needs a versioned dependency.", nameof(grants));
                copy.Add(entry.Key, entry.Value);
            }
            if (!KLEPProcedure.Cases(tests)) throw new ArgumentException("Supply isolated cases.", nameof(tests));
            Owner = owner;
            Contract = contract;
            DesignRevision = designRevision;
            Grants = new ReadOnlyDictionary<string, string>(copy);
            Tests = Array.AsReadOnly(tests.ToArray());
            Guards = Tests.SelectMany(t => t.ProtectedFields).Distinct(StringComparer.Ordinal)
                .OrderBy(id => id, StringComparer.Ordinal).ToArray();
            if (Guards.Length > KLEPAssembledProgram.ProtectedFieldLimit ||
                Tests.Any(t => !t.ProtectedFields.OrderBy(id => id, StringComparer.Ordinal).SequenceEqual(Guards)))
                throw new ArgumentException("Use the same protected fields in each search case.", nameof(tests));
        }
    }

    /// <summary>One local author's independently verified sequence. Keep this
    /// companion private. The host decides whether to retain each record.</summary>
    public sealed class KLEPProcedureRecord
    {
        public string Owner { get; }
        public string Contract { get; }
        public string DesignRevision { get; }
        public IReadOnlyDictionary<string, string> Dependencies { get; }
        public IReadOnlyList<string> Calls { get; }
        private readonly KLEPAssembledProgram program;

        internal KLEPProcedureRecord(KLEPProcedureDomain domain, string[] calls, KLEPAssembledProgram program)
        {
            Owner = domain.Owner;
            Contract = domain.Contract;
            DesignRevision = domain.DesignRevision;
            Calls = Array.AsReadOnly(calls);
            Dependencies = new ReadOnlyDictionary<string, string>(calls.Distinct(StringComparer.Ordinal)
                .ToDictionary(id => id, id => domain.Grants[id], StringComparer.Ordinal));
            this.program = program;
        }

        /// <summary>Validate dependencies and replay the original sequence against
        /// current rules, before offering the routine locally.</summary>
        public bool TryOpen(KLEPProcedureDomain current, out KLEPAssembledProgram code)
        {
            code = null;
            if (current == null || current.Owner != Owner || current.Contract != Contract ||
                current.DesignRevision != DesignRevision || !program.CopyProtectedFields().SequenceEqual(current.Guards) ||
                Dependencies.Any(d => !current.Grants.TryGetValue(d.Key, out var id) || id != d.Value) ||
                !KLEPProcedure.Validate(program, current.Grants.Keys.ToArray(), current.Tests)) return false;
            code = program;
            return true;
        }

        // Store exact calls with their bindings. No untrusted jumps, alternative
        // instruction streams or undeclared dependencies can enter this format.
        public byte[] Save() => BookFormat.Save(15, w =>
        {
            w.Write(Owner);
            w.Write(Contract);
            w.Write(DesignRevision);
            var fields = program.CopyProtectedFields();
            w.Write(fields.Length);
            foreach (string id in fields) w.Write(id);
            w.Write(Calls.Count);
            foreach (string id in Calls)
            {
                w.Write(id);
                w.Write(Dependencies[id]);
            }
        });

        public static KLEPProcedureRecord Load(byte[] data, KLEPProcedureDomain current)
        {
            if (current == null) throw new ArgumentNullException(nameof(current));
            return BookFormat.Load(data, 15, r =>
            {
                if (BookFormat.Name(r) != current.Owner || BookFormat.Name(r) != current.Contract ||
                    BookFormat.Name(r) != current.DesignRevision || r.ReadInt32() != current.Guards.Length)
                    throw new InvalidDataException("Incompatible procedure scope.");
                foreach (string field in current.Guards)
                    if (BookFormat.Name(r) != field) throw new InvalidDataException("Changed procedure guards.");
                int count = r.ReadInt32();
                if (count < 1 || count > KLEPProcedure.MaxCallsInSequence)
                    throw new InvalidDataException("Invalid sequence length.");
                var calls = new string[count];
                for (int i = 0; i < count; ++i)
                {
                    calls[i] = BookFormat.Name(r);
                    if (!current.Grants.TryGetValue(calls[i], out var id) || id != BookFormat.Name(r))
                        throw new InvalidDataException("Missing or changed dependency.");
                }
                var code = KLEPProcedure.Sequence(calls, current.Guards);
                if (!KLEPProcedure.Validate(code, current.Grants.Keys.ToArray(), current.Tests))
                    throw new InvalidDataException("Saved sequence failed fresh replay.");
                return new KLEPProcedureRecord(current, calls, code);
            });
        }
    }

    public enum KLEPProcedureStop
    {
        Found, AlreadySatisfied, NoControls, Exhausted, DepthLimit, StateLimit,
        TransitionLimit, CallLimit, InvalidTrial
    }

    /// <summary>Breadth-first search for a single sequence satisfying all cases.
    /// Reconstruct each branch from fresh devices and compare each prefix reading.
    /// State merging is sound only if equal observations imply identical futures.</summary>
    public sealed class KLEPProcedureSearch
    {
        public KLEPProcedureRecord Result { get; }
        public KLEPProcedureStop Stop { get; }
        public int States { get; private set; }
        public int Transitions { get; private set; }
        public int DeviceCalls { get; private set; }
        public int ValidationCalls { get; private set; }

        private sealed class Node
        {
            internal readonly Node Previous;
            internal readonly string Port;
            internal readonly KLEPKeyPayload[] Observations;

            internal Node(Node previous, string port, int count)
            {
                Previous = previous;
                Port = port;
                Observations = new KLEPKeyPayload[count];
            }
        }

        private sealed class CaseComparer : IEqualityComparer<KLEPKeyPayload[]>
        {
            public bool Equals(KLEPKeyPayload[] a, KLEPKeyPayload[] b) => a.SequenceEqual(b, KLEPProcedure.Same);
            public int GetHashCode(KLEPKeyPayload[] states)
            {
                int hash = 0;
                foreach (var state in states) hash = unchecked(hash * 31 + KLEPProcedure.Same.GetHashCode(state));
                return hash;
            }
        }

        public KLEPProcedureSearch(KLEPProcedureDomain domain, int maxSteps, int maxStates, int maxTransitions,
            int maxCalls, bool mergeEquivalentStates = false)
        {
            if (domain == null) throw new ArgumentNullException(nameof(domain));
            if (maxSteps < 1 || maxSteps > KLEPProcedure.MaxCallsInSequence)
                throw new ArgumentOutOfRangeException(nameof(maxSteps));
            if (maxStates < 1 || maxStates > 65536 / domain.Tests.Count)
                throw new ArgumentOutOfRangeException(nameof(maxStates));
            if (maxTransitions < 1 || maxTransitions > 1000000)
                throw new ArgumentOutOfRangeException(nameof(maxTransitions));
            if (maxCalls < 1 || maxCalls > 1000000)
                throw new ArgumentOutOfRangeException(nameof(maxCalls));

            var tests = domain.Tests;
            bool Satisfied(Node n)
            {
                for (int i = 0; i < tests.Count; ++i)
                    if (!KLEPProcedure.Same.Equals(n.Observations[i], tests[i].Target)) return false;
                return true;
            }

            var root = new Node(null, null, tests.Count);
            for (int i = 0; i < tests.Count; i++)
            {
                root.Observations[i] = tests[i].Fresh()?.Observe();
                if (!tests[i].Preserved(root.Observations[i])) { Stop = KLEPProcedureStop.InvalidTrial; return; }
            }
            States = 1;
            if (Satisfied(root)) { Stop = KLEPProcedureStop.AlreadySatisfied; return; }
            if (domain.Grants.Count == 0) { Stop = KLEPProcedureStop.NoControls; return; }

            var visited = mergeEquivalentStates
                ? new HashSet<KLEPKeyPayload[]>(new CaseComparer()) { root.Observations } : null;
            var open = new Queue<Node>();
            open.Enqueue(root);
            var path = new Node[maxSteps + 1];
            bool atDepth = false;
            while (open.Count > 0)
            {
                Node current = open.Dequeue();
                int depth = 0;
                for (Node n = current; n.Previous != null; n = n.Previous) ++depth;
                if (depth >= maxSteps) { atDepth = true; continue; }
                int index = depth;
                for (Node n = current; n != null; n = n.Previous) path[index--] = n;
                foreach (var port in domain.Grants.Keys)
                {
                    if (Transitions == maxTransitions) { Stop = KLEPProcedureStop.TransitionLimit; return; }
                    Transitions++;
                    var next = new Node(current, port, tests.Count);
                    path[depth + 1] = next;
                    var error = Probe(tests, path, depth + 1, maxCalls, out bool accepted);
                    if (error.HasValue) { Stop = error.Value; return; }
                    if (!accepted || visited?.Add(next.Observations) == false) continue;
                    if (States == maxStates) { Stop = KLEPProcedureStop.StateLimit; return; }
                    States++;
                    if (!Satisfied(next)) { open.Enqueue(next); continue; }

                    var calls = new string[depth + 1];
                    for (int j = 0; j < calls.Length; j++) calls[j] = path[j + 1].Port;
                    var code = KLEPProcedure.Sequence(calls, domain.Guards);
                    // Verify the assembled interpreter's entire trace on new devices.
                    for (int i = 0; i < tests.Count; i++)
                    {
                        if (maxCalls - DeviceCalls < calls.Length) { Stop = KLEPProcedureStop.CallLimit; return; }
                        bool valid = KLEPProcedure.Replay(code, tests[i], out var run);
                        DeviceCalls += run.Calls.Count;
                        ValidationCalls += run.Calls.Count;
                        if (!valid || run.Calls.Count != calls.Length)
                        {
                            Stop = KLEPProcedureStop.InvalidTrial;
                            return;
                        }
                        for (int j = 0; j < run.States.Count; j++)
                            if (run.States[j] == null || !KLEPProcedure.Same.Equals(run.States[j], path[j].Observations[i]))
                            {
                                Stop = KLEPProcedureStop.InvalidTrial;
                                return;
                            }
                    }
                    Result = new KLEPProcedureRecord(domain, calls, code);
                    Stop = KLEPProcedureStop.Found;
                    return;
                }
            }
            Stop = atDepth ? KLEPProcedureStop.DepthLimit : KLEPProcedureStop.Exhausted;
        }

        // Failed controls and protected-field violations reject the edge. An
        // inconsistent earlier prefix invalidates any claim of search closure.
        private KLEPProcedureStop? Probe(IReadOnlyList<KLEPProcedureTest> tests, Node[] path, int length,
            int maxCalls, out bool accepted)
        {
            accepted = false;
            for (int i = 0; i < tests.Count; i++)
            {
                var test = tests[i];
                var device = test.Fresh();
                var state = device?.Observe();
                if (state == null || !KLEPProcedure.Same.Equals(state, path[0].Observations[i]))
                    return KLEPProcedureStop.InvalidTrial;
                for (int j = 1; j <= length; j++)
                {
                    if (DeviceCalls == maxCalls) return KLEPProcedureStop.CallLimit;
                    DeviceCalls++;
                    bool ok = device.Invoke(path[j].Port, 0);
                    state = device.Observe();
                    if (state == null) return KLEPProcedureStop.InvalidTrial;
                    if (j == length)
                    {
                        if (!ok || !test.Preserved(state)) return null;
                        path[j].Observations[i] = state;
                    }
                    else if (!ok || !KLEPProcedure.Same.Equals(state, path[j].Observations[i]))
                        return KLEPProcedureStop.InvalidTrial;
                }
            }
            accepted = true;
            return null;
        }
    }
}
