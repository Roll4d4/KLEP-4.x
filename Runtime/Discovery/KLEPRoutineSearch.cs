using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>
    /// Search an unsigned control set with optional local routines. Each routine
    /// is one choice for the search, but every primitive attempt inside it counts.
    /// Only a complete, independently replayed trace passes the expansion limit.
    /// </summary>
    public sealed class KLEPRoutineSearch
    {
        public int Probes { get; }
        public int Checks { get; private set; }
        public string Reason { get; }
        public bool Solved => Calls.Count != 0;
        public IReadOnlyList<string> Calls { get; } = Array.Empty<string>();
        public IReadOnlyList<KLEPKeyPayload> Steps { get; } = Array.Empty<KLEPKeyPayload>();

        internal KLEPKeyPayload Initial { get; }
        internal IReadOnlyList<KLEPFragmentCall> PrimitiveCalls { get; }

        // The nested interpreter sees only the primitive device, so it cannot
        // re-enter a named routine. A probe always owns its own device.
        private sealed class Measured : IKLEPFragmentWorld
        {
            private readonly IKLEPFragmentWorld device;
            private readonly Action checkedCall;
            private readonly KLEPProgramRun trace;

            internal Measured(IKLEPFragmentWorld device, Action checkedCall, KLEPProgramRun trace)
            {
                this.device = device;
                this.checkedCall = checkedCall;
                this.trace = trace;
            }

            public KLEPKeyPayload Observe() => device.Observe();
            public bool Invoke(string port, int argument)
            {
                checkedCall?.Invoke();
                bool ok = device.Invoke(port, argument);
                trace?.Record(new KLEPFragmentCall(port, argument), device.Observe());
                return ok;
            }
        }

        private sealed class WithRoutines : IKLEPFragmentWorld
        {
            private readonly Measured device;
            private readonly IReadOnlyDictionary<string, KLEPAssembledProgram> routines;

            internal WithRoutines(Measured device, IReadOnlyDictionary<string, KLEPAssembledProgram> routines)
            {
                this.device = device;
                this.routines = routines;
            }

            public KLEPKeyPayload Observe() => device.Observe();
            public bool Invoke(string port, int argument) => routines.TryGetValue(port, out var routine)
                ? argument == 0 && routine.Execute(device).Passed
                : device.Invoke(port, argument);
        }

        /// <summary>
        /// Controls list the primitive options to search. The host must validate
        /// the routine's vocabulary separately and enforce each attempted call
        /// on its device, including nested calls that are legal only later.
        /// </summary>
        public KLEPRoutineSearch(Func<IKLEPFragmentWorld> fresh, KLEPKeyPayload goal,
            IEnumerable<string> controls, int maxSteps, KLEPAssembledProgram routine = null,
            string routinePort = null, int probeBudget = 512, int instructionBudget = 4096)
            : this(Single(routine, routinePort), fresh, goal, controls, maxSteps, probeBudget, instructionBudget) { }

        private static Dictionary<string, KLEPAssembledProgram> Single(KLEPAssembledProgram routine, string routinePort)
        {
            if (routine != null && string.IsNullOrWhiteSpace(routinePort))
                throw new ArgumentException("A routine needs a distinct port.", nameof(routinePort));
            var routines = new Dictionary<string, KLEPAssembledProgram>(StringComparer.Ordinal);
            if (routine != null) routines.Add(routinePort, routine);
            return routines;
        }

        internal KLEPRoutineSearch(IReadOnlyDictionary<string, KLEPAssembledProgram> routines,
            Func<IKLEPFragmentWorld> fresh, KLEPKeyPayload goal, IEnumerable<string> controls,
            int maxSteps, int probeBudget, int instructionBudget)
        {
            if (fresh == null) throw new ArgumentNullException(nameof(fresh));
            if (goal == null) throw new ArgumentNullException(nameof(goal));
            if (controls == null) throw new ArgumentNullException(nameof(controls));
            if (maxSteps < 1) throw new ArgumentOutOfRangeException(nameof(maxSteps));
            var ports = controls.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)
                .Select(x => new KLEPFragmentPort(x, false)).ToList();
            if (ports.Any(p => string.IsNullOrWhiteSpace(p.Id)))
                throw new ArgumentException("Use nonempty control IDs.", nameof(controls));
            if (ports.Any(p => routines.ContainsKey(p.Id)))
                throw new ArgumentException("A routine needs a distinct port.", nameof(controls));
            foreach (var id in routines.Keys.OrderBy(id => id, StringComparer.Ordinal))
                ports.Add(new KLEPFragmentPort(id, false));

            IKLEPFragmentWorld Open(KLEPProgramRun trace = null)
            {
                var measured = new Measured(fresh(), trace == null ? () => Checks++ : null, trace);
                return routines.Count == 0 ? measured : new WithRoutines(measured, routines);
            }

            Initial = fresh().Observe();
            var search = new KLEPChunkSearch(new[] { Initial }, _ => goal, ports,
                _ => Open(), Array.Empty<string>(), instructionBudget, probeBudget);
            Probes = search.Probes;
            if (search.Program == null)
            {
                Reason = search.Reason;
                return;
            }

            // Replay checks are validation, outside the exploration budget.
            var trace = new KLEPProgramRun(Initial);
            var run = search.Program.Execute(Open(trace));
            var same = new KLEPDiscoveryPlan.StateComparer();
            if (!run.Passed || !same.Equals(run.Final, goal) ||
                !run.States.SequenceEqual(search.Examples[0].States, same))
            {
                Reason = "The assembled calls failed independent replay.";
                return;
            }
            if (trace.Calls.Count > maxSteps)
            {
                Reason = $"Expansion requires {trace.Calls.Count} moves. Limit is {maxSteps}. " +
                    "A shorter route remains unresolved.";
                return;
            }
            PrimitiveCalls = trace.Calls;
            Steps = Array.AsReadOnly(trace.States.Skip(1).ToArray());
            Calls = Array.AsReadOnly(run.Calls.Select(c => c.Port).ToArray());
        }
    }
}
