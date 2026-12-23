using System;
using System.Collections.Generic;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    // The device must expose all state relevant to future calls. A fresh instance
    // starts each probe. Only its public commands can reproduce a prefix.
    internal sealed class KLEPTraceSearch
    {
        internal KLEPProgramRun Witness { get; }
        internal int Probes { get; private set; }
        internal int DeviceCalls { get; private set; }
        internal int Disturbed { get; private set; }
        internal bool Truncated { get; private set; }
        internal string Reason { get; }

        internal KLEPTraceSearch(KLEPKeyPayload start, KLEPKeyPayload desired,
            IReadOnlyList<KLEPFragmentPort> ports, Func<IKLEPFragmentWorld> fresh,
            IReadOnlyList<string> held, int budget, int depth)
        {
            if (start == null) throw new ArgumentNullException(nameof(start));
            if (desired == null) throw new ArgumentNullException(nameof(desired));
            if (ports == null) throw new ArgumentNullException(nameof(ports));
            if (fresh == null) throw new ArgumentNullException(nameof(fresh));
            if (held == null) throw new ArgumentNullException(nameof(held));
            if (budget < 0) throw new ArgumentOutOfRangeException(nameof(budget));
            if (depth < 0 || depth > KLEPFragmentProgram.CallLimit)
                throw new ArgumentOutOfRangeException(nameof(depth));

            var same = new KLEPDiscoveryPlan.StateComparer();
            var initial = fresh()?.Observe();
            if (initial == null || !same.Equals(initial, start))
            {
                Reason = "Initial device readings differ from the requested start.";
                return;
            }
            if (!KLEPFragmentProgram.Preserves(start, desired, held))
            {
                Reason = "A protected field is absent or its requested value conflicts with the start.";
                return;
            }
            var root = new KLEPProgramRun(initial);
            if (same.Equals(initial, desired))
            {
                Witness = root;
                return;
            }

            var options = new List<KLEPFragmentCall>();
            foreach (var port in ports)
            {
                if (port.Signed) options.Add(new KLEPFragmentCall(port.Id, -1));
                options.Add(new KLEPFragmentCall(port.Id, port.Signed ? 1 : 0));
            }
            var seen = new HashSet<KLEPKeyPayload>(same) { initial };
            var frontier = new Queue<KLEPProgramRun>();
            frontier.Enqueue(root);
            while (frontier.Count > 0)
            {
                var path = frontier.Dequeue();
                if (path.Calls.Count == depth)
                {
                    Truncated = options.Count > 0;
                    break; // breadth-first order puts all shorter prefixes first
                }
                foreach (var call in options)
                {
                    if (Probes >= budget)
                    {
                        Truncated = true;
                        Reason = "Probe budget reached. Feasibility is unresolved.";
                        return;
                    }
                    var device = fresh();
                    var first = device?.Observe();
                    if (first == null || !same.Equals(first, initial))
                    {
                        Reason = "A fresh device did not reproduce the starting readings.";
                        return;
                    }
                    var run = new KLEPProgramRun(first);
                    for (int i = 0; i < path.Calls.Count; i++)
                    {
                        if (Measure(device, run, path.Calls[i], start, held) != true ||
                            !same.Equals(run.Final, path.States[i + 1]))
                        {
                            Reason = "A measured prefix changed during replay.";
                            return;
                        }
                    }

                    Probes++;
                    var accepted = Measure(device, run, call, start, held);
                    if (!accepted.HasValue)
                    {
                        Reason = "No observation followed a device call.";
                        return;
                    }
                    if (!accepted.Value || !seen.Add(run.Final)) continue;
                    if (same.Equals(run.Final, desired))
                    {
                        Witness = run;
                        return;
                    }
                    frontier.Enqueue(run);
                }
            }
            Reason = Truncated ? "Depth limit reached. Feasibility is unresolved." :
                "No qualifying trace among the reachable device states.";
        }

        // A rejected invocation can still have side effects. Observe it too.
        private bool? Measure(IKLEPFragmentWorld device, KLEPProgramRun run, KLEPFragmentCall call,
            KLEPKeyPayload start, IReadOnlyList<string> held)
        {
            DeviceCalls++;
            bool accepted = device.Invoke(call.Port, call.Argument);
            var after = device.Observe();
            if (after == null) return null;
            if (!KLEPFragmentProgram.Preserves(start, after, held))
            {
                Disturbed++;
                return false;
            }
            if (!accepted) return false;
            run.Record(call, after);
            return true;
        }
    }
}
