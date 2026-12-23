using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

namespace Roll4d4.Klep.Community
{
    /// <summary>
    /// Search with zero or more programs from one individual's catalogue. Produce
    /// a self-contained proposal only after replaying every primitive transition.
    /// The host supplies isolated devices and local, unsigned controls. The caller
    /// decides whether to keep the proposal with person.Routines.Remember.
    /// </summary>
    public sealed class KLEPRoutineComposition
    {
        public KLEPRoutineSearch Search { get; }
        public KLEPAssembledProgram Program { get; }
        /// <summary>Distinct parents in first-use order in the verified expansion.
        /// Search.Calls includes repetitions and raw controls. This is a record
        /// of use, not proof that each parent was necessary or learned by teaching.</summary>
        public IReadOnlyList<string> UsedRoutineIds { get; } = Array.Empty<string>();
        public bool UsedRoutine => UsedRoutineIds.Count != 0;
        public string Reason { get; }

        public KLEPRoutineComposition(KLEPCharacter person, string routineId,
            Func<IKLEPFragmentWorld> fresh, KLEPKeyPayload target, IEnumerable<string> controls,
            int maxSteps, int probeBudget = 512, int instructionBudget = 4096)
            : this(person, routineId == null ? Array.Empty<string>() : new[] { routineId },
                fresh, target, controls, maxSteps, probeBudget, instructionBudget) { }

        /// <summary>
        /// Offer personally held routines alongside primitive unsigned controls.
        /// Each listed ID must be held locally. Search can use any subset and
        /// determines the order. The host enforces authority on every device call,
        /// even calls made inside a routine. No candidate is stored automatically.
        /// </summary>
        public static KLEPRoutineComposition Compose(KLEPCharacter person, IEnumerable<string> routineIds,
            Func<IKLEPFragmentWorld> fresh, KLEPKeyPayload target, IEnumerable<string> controls,
            int maxSteps, int probeBudget = 512, int instructionBudget = 4096) =>
            new KLEPRoutineComposition(person, routineIds, fresh, target, controls,
                maxSteps, probeBudget, instructionBudget);

        private KLEPRoutineComposition(KLEPCharacter person, IEnumerable<string> routineIds,
            Func<IKLEPFragmentWorld> fresh, KLEPKeyPayload target, IEnumerable<string> controls,
            int maxSteps, int probeBudget, int instructionBudget)
        {
            if (person == null) throw new ArgumentNullException(nameof(person));
            if (routineIds == null) throw new ArgumentNullException(nameof(routineIds));
            var parents = new Dictionary<string, KLEPAssembledProgram>(StringComparer.Ordinal);
            foreach (var id in routineIds)
            {
                if (person.Routines == null || !person.Routines.TryGet(id, out var parent))
                {
                    Reason = "The requested routine is absent from local memory.";
                    return;
                }
                parents[id] = parent;
            }

            Search = new KLEPRoutineSearch(parents, fresh, target, controls,
                Math.Min(maxSteps, KLEPFragmentProgram.CallLimit), probeBudget, instructionBudget);
            if (!Search.Solved)
            {
                Reason = Search.Reason;
                return;
            }

            var used = new List<string>();
            var held = new List<string>();
            var code = new List<KLEPInstruction>();
            foreach (string call in Search.Calls)
            {
                if (parents.TryGetValue(call, out var parent))
                {
                    if (!used.Contains(call))
                    {
                        // Preserve the original order for single-parent content IDs.
                        foreach (string field in parent.CopyProtectedFields())
                            if (used.Count == 0 || !held.Contains(field)) held.Add(field);
                        used.Add(call);
                    }
                    // Each nested invocation initially sees its own entry
                    // reading. Rebase backward jumps within the copied code,
                    // so a loop cannot jump back into the outer prefix.
                    if (code.Count > 0 && parent.Instructions.Any(op => op.Op == KLEPChunk.Read))
                        code.Add(new KLEPInstruction(KLEPChunk.Observe));
                    int entry = code.Count;
                    foreach (var op in parent.Instructions)
                        code.Add(op.Op == KLEPChunk.Repeat
                            ? new KLEPInstruction(op.Op, op.Id, entry + op.Operand)
                            : op);
                }
                else
                {
                    if (!KLEPAssembledProgram.IsPortableControl(call))
                    {
                        Reason = "An expanded control ID exceeds the portable identifier limit.";
                        return;
                    }
                    code.Add(new KLEPInstruction(KLEPChunk.Bind, call));
                    code.Add(new KLEPInstruction(KLEPChunk.Invoke));
                }
            }
            if (code.Count > KLEPChunkSearch.MaxLength)
            {
                Reason = "Expansion exceeds the portable instruction limit.";
                return;
            }

            // Apply inherited protection to the entire candidate. Reject a
            // changed prefix or intermediate state even if the end still matches.
            if (held.Count > KLEPAssembledProgram.ProtectedFieldLimit)
            {
                Reason = "Combined protection exceeds the portable field limit.";
                return;
            }
            var linked = new KLEPAssembledProgram(code.ToArray(), held.ToArray());
            var replay = linked.Execute(fresh());
            var same = new KLEPDiscoveryPlan.StateComparer();
            if (!replay.Passed || !same.Equals(replay.States[0], Search.Initial) ||
                !same.Equals(replay.Final, target) ||
                !Search.PrimitiveCalls.SequenceEqual(replay.Calls) ||
                !Search.Steps.SequenceEqual(replay.States.Skip(1), same))
            {
                Reason = "The expanded program failed independent replay.";
                return;
            }
            Program = linked;
            UsedRoutineIds = used.AsReadOnly();
        }
    }
}

namespace Roll4d4.Klep.Discovery
{
    public sealed partial class KLEPAssembledProgram
    {
        internal const int ProtectedFieldLimit = MaxProtected;
        internal static bool IsPortableControl(string id) => IdEncoding.GetByteCount(id) <= MaxIdBytes;
        internal string[] CopyProtectedFields() => (string[])held.Clone();
    }
}
