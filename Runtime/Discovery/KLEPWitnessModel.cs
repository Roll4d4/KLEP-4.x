using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    // A closed model of the measured traces. A candidate never receives a
    // reference to a trial, its success predicate or the host's target law.
    internal sealed class KLEPWitnessModel : IKLEPFragmentWorld
    {
        private sealed class Effect
        {
            private readonly Dictionary<KLEPKeyPayload,KLEPKeyPayload> measured =
                new Dictionary<KLEPKeyPayload,KLEPKeyPayload>(new KLEPDiscoveryPlan.StateComparer());
            private readonly Dictionary<KLEPKeyPayload,KLEPKeyPayload> projected =
                new Dictionary<KLEPKeyPayload,KLEPKeyPayload>(new KLEPDiscoveryPlan.StateComparer());
            private bool consistent = true;
            private string field;
            private long delta;

            internal void Record(KLEPKeyPayload before, KLEPKeyPayload after)
            {
                if (measured.TryGetValue(before, out var earlier))
                {
                    if (earlier != null && !new KLEPDiscoveryPlan.StateComparer().Equals(earlier, after))
                    {
                        measured[before] = null;
                        consistent = false;
                    }
                    return;
                }
                measured.Add(before,after);
                if (!consistent || before.Count != after.Count) { consistent = false; return; }
                bool changed = false;
                foreach (var item in before.Fields)
                {
                    if (!after.TryGetValue(item.Name,out var value)) { consistent = false; break; }
                    if (item.Value.Equals(value)) continue;
                    if (changed || !item.Value.TryGetInteger(out long x) || !value.TryGetInteger(out long y))
                    {
                        consistent = false;
                        break;
                    }
                    long step;
                    try { step = checked(y - x); }
                    catch (OverflowException) { consistent = false; break; }
                    if (field != null && (field != item.Name || delta != step)) consistent = false;
                    field = item.Name;
                    delta = step;
                    changed = true;
                }
                consistent &= changed;
            }

            internal KLEPKeyPayload Predict(KLEPKeyPayload state)
            {
                if (measured.TryGetValue(state, out var known)) return known;
                if (projected.TryGetValue(state,out var cached)) return cached;
                // Only transfer a single-field stride repeated from distinct states.
                if (!consistent || measured.Count < 2 || !state.TryGetInteger(field,out long x)) return null;
                long y;
                try { y = checked(x + delta); }
                catch (OverflowException) { return null; }
                var prediction=state.Merge(new KLEPKeyPayload(new Dictionary<string,KLEPKeyValue> { [field] = y }));
                if (projected.Count<256) projected.Add(state,prediction);
                return prediction;
            }
        }

        private readonly Dictionary<(string,int),Effect> effects = new Dictionary<(string,int),Effect>();
        private KLEPKeyPayload state;
        private readonly int horizon;
        private int calls;
        internal readonly List<(KLEPKeyPayload start,KLEPKeyPayload end)> Cases =
            new List<(KLEPKeyPayload,KLEPKeyPayload)>();
        internal readonly List<(KLEPKeyPayload start,KLEPKeyPayload end)> Challenges =
            new List<(KLEPKeyPayload,KLEPKeyPayload)>();

        internal KLEPWitnessModel(IReadOnlyList<KLEPProgramRun> examples)
        {
            // Include measured suffixes starting with an observed entry control.
            // A later, different phase need not support restarting the program.
            var entries = new HashSet<string>(examples.Select(r=>r.Calls[0].Port));
            horizon = Math.Min(KLEPFragmentProgram.CallLimit,2*examples.Max(r=>r.Calls.Count)+2);
            var same = new KLEPDiscoveryPlan.StateComparer();
            var seen = new Dictionary<KLEPKeyPayload,KLEPKeyPayload>(same);
            foreach (var run in examples)
            for (int i=0; i<run.Calls.Count; i++)
            {
                var call = run.Calls[i];
                var id = (call.Port,call.Argument);
                if (!effects.TryGetValue(id,out var effect)) effects.Add(id,effect = new Effect());
                effect.Record(run.States[i],run.States[i+1]);
                if (!entries.Contains(call.Port)) continue;
                if (!seen.TryGetValue(run.States[i],out var end))
                {
                    seen.Add(run.States[i],run.Final);
                    Cases.Add((run.States[i],run.Final));
                }
                else if (!same.Equals(end,run.Final))
                {
                    // No deterministic endpoint can satisfy both observations.
                    Cases.Clear();
                    return;
                }
            }
            // Extend each demonstration by one hypothetical predecessor if
            // opposing signed effects predict a round trip. These are checks
            // on promising drafts, never observations or new training receipts.
            foreach (var run in examples)
            {
                var first=run.Calls[0];
                if (first.Argument==0 || !effects.TryGetValue((first.Port,-first.Argument),out var inverse)) continue;
                var start=inverse.Predict(run.States[0]);
                if (start==null || same.Equals(start,run.Final) || seen.ContainsKey(start)) continue;
                var returned=effects[(first.Port,first.Argument)].Predict(start);
                if (returned==null || !same.Equals(returned,run.States[0])) continue;
                seen.Add(start,run.Final);
                Challenges.Add((start,run.Final));
            }
        }

        internal void Reset(KLEPKeyPayload start) { state = start; calls = 0; }
        public KLEPKeyPayload Observe() => state;
        public bool Invoke(string port,int argument)
        {
            if (++calls>horizon || !effects.TryGetValue((port,argument),out var effect)) return false;
            var next = effect.Predict(state);
            if (next == null) return false;
            state = next;
            return true;
        }
    }
}
