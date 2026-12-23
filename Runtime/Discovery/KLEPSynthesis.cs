using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    // First find a measured witness in a resettable, deterministic device.
    // Then lift a repeated signed operation into a feedback loop. A witness
    // without a supported generalization is deliberately not an Executable.
    public sealed class KLEPSynthesis
    {
        public KLEPFragmentProgram Program { get; }
        public IReadOnlyList<KLEPFragmentCall> Witness { get; } = Array.Empty<KLEPFragmentCall>();
        public int Probes { get; private set; }
        public int DeviceCalls { get; private set; }
        public int UnsafeChanges { get; private set; }
        public int Duplicates { get; private set; }
        public int States { get; private set; }
        public bool Truncated { get; private set; }
        public string Reason { get; }

        private sealed class Path
        {
            internal readonly KLEPKeyPayload State;
            internal readonly KLEPFragmentCall[] Calls;
            internal Path(KLEPKeyPayload state, KLEPFragmentCall[] calls)
            {
                State = state;
                Calls = calls;
            }
        }

        public KLEPSynthesis(KLEPKeyManager manager, KLEPKeyPayload start, KLEPKeyPayload desired,
            IReadOnlyList<KLEPFragmentPort> ports, Func<IKLEPFragmentWorld> fresh, int budget = 160, int depth = 8)
        {
            if (budget < 1 || budget > 2048 || depth < 1 || depth > KLEPFragmentProgram.CallLimit)
                throw new ArgumentOutOfRangeException();
            var differences = desired.Fields.Where(f => !start.TryGetValue(f.Name, out var v) ||
                !v.Equals(f.Value)).ToArray();
            if (differences.Length != 1 || start.Count != desired.Count ||
                !manager.TryGetProperty(differences[0].Name, out var property) ||
                !start.TryGetInteger(property.Field, out _) || !differences[0].Value.TryGetInteger(out _))
            {
                Reason = "This grammar requires one changed integer reading.";
                return;
            }
            // Infer a source for the wanted value. Refuse ambiguous bindings.
            var sources = start.Fields.Where(f => f.Value.Equals(differences[0].Value) &&
                manager.TryGetProperty(f.Name, out var p) && manager.Compatible(property, p)).ToArray();
            if (sources.Length != 1)
            {
                Reason = "No unique compatible reference for the proposed value.";
                return;
            }

            var held = start.Fields.Select(f => f.Name).Where(id => id != property.Field).ToArray();
            var initial = fresh().Observe();
            if (!KLEPFragmentProgram.Preserves(start, initial, start.Fields.Select(f => f.Name)))
            {
                Reason = "Device observations differ from the request.";
                return;
            }
            var goal = initial.Merge(desired); // temporary controls must also be restored
            var comparer = new KLEPDiscoveryPlan.StateComparer();
            var seen = new HashSet<KLEPKeyPayload>(comparer) { initial };
            var frontier = new Queue<Path>();
            frontier.Enqueue(new Path(initial, Array.Empty<KLEPFragmentCall>()));
            States = 1;
            var options = ports.SelectMany(p => (p.Signed ? new[] { -1, 1 } : new[] { 0 })
                .Select(a => new KLEPFragmentCall(p.Id, a))).ToArray();
            while (frontier.Count > 0)
            {
                var path = frontier.Dequeue();
                if (path.Calls.Length == depth) { Truncated = true; continue; }
                foreach (var call in options)
                {
                    if (Probes >= budget)
                    {
                        Truncated = true;
                        Reason = "Probe budget reached. Feasibility is unresolved.";
                        return;
                    }
                    Probes++;
                    // Replay the prefix through the same public ports. The learner
                    // cannot restore a state by assigning observations to the world.
                    var device = fresh();
                    if (!comparer.Equals(device.Observe(), initial) ||
                        path.Calls.Any(c => !Invoke(device, c)) ||
                        !comparer.Equals(device.Observe(), path.State))
                    {
                        Reason = "A prefix could not be reproduced.";
                        return;
                    }
                    if (!Invoke(device, call)) continue;
                    var after = device.Observe();
                    if (!KLEPFragmentProgram.Preserves(start, after, held))
                    {
                        UnsafeChanges++;
                        continue;
                    }
                    if (!seen.Add(after)) { Duplicates++; continue; }
                    States++;
                    var calls = path.Calls.Append(call).ToArray();
                    if (!comparer.Equals(after, goal))
                    {
                        frontier.Enqueue(new Path(after, calls));
                        continue;
                    }

                    Witness = Array.AsReadOnly(calls);
                    Program = Lift(fresh(), calls, property.Field, sources[0].Name, held);
                    if (Program == null) Reason = "First successful trace did not fit the loop grammar. Synthesis unresolved.";
                    return;
                }
            }
            Reason = Truncated ? "Depth limit reached. Feasibility is unresolved." :
                "No qualifying trace among the reachable device states.";
        }

        private bool Invoke(IKLEPFragmentWorld device, KLEPFragmentCall call)
        {
            DeviceCalls++;
            return device.Invoke(call.Port, call.Argument);
        }

        // Finite grammar: zero or more discrete calls, one repeated signed
        // call, and zero or more discrete calls. Bindings and signs come from
        // observations. No count or absolute coordinate is copied into the code.
        private KLEPFragmentProgram Lift(IKLEPFragmentWorld device, KLEPFragmentCall[] calls,
            string changed, string reference, string[] held)
        {
            var code = new List<KLEPInstruction>();
            void EmitCall(string port)
            {
                code.Add(new KLEPInstruction(KLEPChunk.Bind, port));
                code.Add(new KLEPInstruction(KLEPChunk.Invoke));
                code.Add(new KLEPInstruction(KLEPChunk.Observe));
            }

            bool loop = false;
            for (int i = 0; i < calls.Length;)
            {
                var call = calls[i];
                if (call.Argument == 0)
                {
                    var prior = device.Observe();
                    if (!Invoke(device, call) ||
                        !KLEPFragmentProgram.Preserves(prior, device.Observe(), held.Append(changed))) return null;
                    EmitCall(call.Port);
                    i++;
                    continue;
                }
                if (loop) return null;
                int first = i, polarity = 0;
                while (i < calls.Length && calls[i].Port == call.Port && calls[i].Argument == call.Argument)
                {
                    var prior = device.Observe();
                    if (!prior.TryGetInteger(changed, out long a) || !prior.TryGetInteger(reference, out long t) ||
                        !Invoke(device, call)) return null;
                    var measured = device.Observe();
                    if (!KLEPFragmentProgram.Preserves(prior, measured, held) ||
                        !measured.TryGetInteger(changed, out long b) || a == t || b != a + t.CompareTo(a)) return null;
                    int sign = call.Argument * t.CompareTo(a);
                    if (polarity != 0 && polarity != sign) return null;
                    polarity = sign;
                    i++;
                }
                if (i - first < 2) return null;
                loop = true;
                int begin = code.Count;
                code.Add(new KLEPInstruction(KLEPChunk.Read, reference, 0));
                code.Add(new KLEPInstruction(KLEPChunk.Read, changed, 1));
                int compare = code.Count;
                code.Add(default); // resolve the exit address after emitting the body
                code.Add(new KLEPInstruction(KLEPChunk.Transform, operand: polarity));
                EmitCall(call.Port);
                code.Add(new KLEPInstruction(KLEPChunk.Repeat, operand: begin));
                code[compare] = new KLEPInstruction(KLEPChunk.Compare, operand: code.Count);
            }
            return loop ? new KLEPFragmentProgram(changed, reference, held, code) : null;
        }
    }
}
