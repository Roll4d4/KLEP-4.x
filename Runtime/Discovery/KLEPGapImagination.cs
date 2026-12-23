using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    public sealed partial class KLEPImagination
    {
        // A different question from "replay a known path". What previously
        // unobserved reading could have the same effect as a measured success?
        // Extend an observed stride in one slot. The only judge here is a
        // relationship fitted to passive instrument readings, never the device.
        internal static KLEPConjecture ExtendObservedEffect(KLEPKeyManager manager, string source,
            string subject, string result, KLEPKeyPayload start, int depth, out int repetitions)
        {
            repetitions = 0;
            var records = manager.Experiences.Where(e => e.Source == source && e.Subject == subject &&
                e.Action != null && e.After.TryGetBoolean(result, out _)).ToArray();
            // One entry per real trial. Derive the passive training pair on
            // demand, excluding the outcome from every input to Discovery.
            var measurements = records.Select(e =>
            {
                var readings = new KLEPKeyPayload(e.After.Fields.Where(f => f.Name != result)
                    .ToDictionary(f => f.Name, f => f.Value));
                e.After.TryGetValue(result, out var arrived);
                var label = new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { [result] = arrived });
                return new KLEPExperience(e.Sequence, e.Source, e.Subject, null, readings, label,
                    true, default, null, null);
            }).ToArray();
            if (start.Count > 6 || !measurements.Any(e => e.After.TryGetBoolean(result, out bool b) && b))
                return null;
            var law = new KLEPDiscovery(manager, measurements).Reading(result);
            if (law == null || law.Fits.Count == 0) return null;
            var observed = new HashSet<KLEPKeyPayload>(measurements.Select(m => m.Before),
                new KLEPDiscoveryPlan.StateComparer());
            var projections = new List<(KLEPConjecture idea, int repeats)>();
            foreach (var group in records.GroupBy(e => (e.Action, e.Argument)))
            {
                var history = group.ToArray();
                // At least two actual observations of this port. Opposite
                // arguments can have different effects and are fitted separately.
                if (records.Count(e => e.Action == group.Key.Action && e.Succeeded) < 2) continue;
                if (!Stride(history, out var name, out long step) || !start.TryGetInteger(name, out long n))
                    continue;
                for (int count = 1; count <= depth; count++)
                {
                    try { n = checked(n + step); }
                    catch (OverflowException) { break; }
                    var edit = new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { [name] = n });
                    var imagined = start.Merge(edit);
                    if (observed.Contains(imagined) ||
                        !law.Predict(imagined).TryGetBoolean(out bool yes) || !yes) continue;
                    var move = new KLEPDiscoveryMove(group.Key.Action, group.Key.Argument);
                    var idea = new KLEPConjecture(KLEPVariation.ExtendSeries, new[] { name },
                        imagined, move, history, true);
                    projections.Add((idea, count));
                    break;
                }
            }
            if (projections.Count == 0) return null;
            var best = projections.OrderBy(p => p.repeats).ThenByDescending(p => p.idea.Evidence.Count).First();
            repetitions = best.repeats;
            return best.idea;
        }

        private static bool Stride(IEnumerable<KLEPExperience> attempts, out string name, out long step)
        {
            name = null;
            step = 0;
            foreach (var row in attempts)
            {
                // After also holds the one observed arrival flag.
                if (!row.Succeeded || row.Before.Count + 1 != row.After.Count) return false;
                bool changed = false;
                foreach (var field in row.Before.Fields)
                {
                    if (!row.After.TryGetValue(field.Name, out var v)) return false;
                    if (field.Value.Equals(v)) continue;
                    if (changed || !field.Value.TryGetInteger(out long from) || !v.TryGetInteger(out long to))
                        return false;
                    long delta;
                    try { delta = checked(to - from); }
                    catch (OverflowException) { return false; }
                    if (name != null && (name != field.Name || step != delta)) return false;
                    changed = true;
                    name = field.Name;
                    step = delta;
                }
                if (!changed) return false;
            }
            return name != null;
        }
    }

    public sealed partial class KLEPGapLearner
    {
        private readonly string Imagine, TestIdea;
        private const string Arrived = "gap.arrived", Source = "gap.instruments";
        private readonly bool imagination;
        private int askedAt = -1, predictedCalls;
        private KLEPProgramRun projectedPrefix;
        public int Imagined { get; private set; }
        public int Confirmed { get; private set; }
        public int ProjectionAttempts { get; private set; }
        public KLEPConjecture Projection { get; private set; }
        public string LastProjection { get; private set; }

        private int TrialIndex => WitnessCount < Examples ? WitnessCount : counterexample;

        private void ObserveCall(KLEPKeyPayload before, KLEPFragmentCall call, bool accepted,
            KLEPKeyPayload after, string location)
        {
            var manager = character.Neuron.KeyManager;
            // The device exposes comparable readings, no labels for their
            // purpose, coupling, target values or preferred port.
            foreach (var field in before.Fields.Concat(after.Fields))
                if (!manager.TryGetProperty(field.Name, out _))
                    manager.RegisterModule(Source + "." + field.Name, new KLEPProperty(Source,
                        field.Name, Source + "." + field.Value.Kind, field.Value.Kind));
            if (!manager.TryGetProperty(Arrived, out _))
                manager.RegisterModule(Arrived, new KLEPProperty(Source, Arrived, Arrived, KLEPKeyValueKind.Boolean));
            manager.Record(Source, origin, call.Port, before,
                after.Merge(Value(Arrived, entrances.Contains(location))), accepted, call.Argument);
        }

        private bool Propose(KLEPExecutionContext context)
        {
            askedAt = WitnessCount;
            var trial = open(TrialIndex);
            if (trial.Location != origin) return Fail("Unrecognized trial origin.");
            var start = trial.Observe();
            ProjectionAttempts++;
            Projection = KLEPImagination.ExtendObservedEffect(character.Neuron.KeyManager, Source,
                origin, Arrived, start, DepthLimit, out predictedCalls);
            if (Projection == null)
            {
                LastEvent = "No supported projection. Other probes remain available.";
                return true;
            }
            Imagined++;
            projectedPrefix = new KLEPProgramRun(start);
            var idea = Projection;
            start.TryGetValue(idea.Field, out var before);
            idea.Projected.TryGetValue(idea.Field, out var after);
            LastEvent = LastProjection = $"Could {idea.Field} change from {before} to {after} " +
                $"with {predictedCalls} × {idea.Source.Action} ({idea.Source.Argument})?";
            // No projected field, success flag or destination becomes a Key.
            return true;
        }

        private bool TestProjection(KLEPExecutionContext context)
        {
            string id = probes.Single(p => p.Value.Port == Projection.Source.Action &&
                Projection.Source.Argument.Equals((KLEPKeyValue)p.Value.Argument)).Key;
            return Probe(id, context, projected: true);
        }
    }
}
