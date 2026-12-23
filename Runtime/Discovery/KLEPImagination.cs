using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    public enum KLEPVariation { ExtendSeries, TransferField, SeparateEffects }

    // TransferField asks about presence only, so its projected payload stays
    // unchanged. A move supplies evidence but may not realize the proposed result.
    public sealed class KLEPConjecture
    {
        public KLEPVariation Variation { get; }
        public IReadOnlyList<string> Fields { get; }
        public string Field => Fields.Count == 1 ? Fields[0] : null;
        public KLEPKeyPayload Projected { get; }
        public KLEPDiscoveryMove Source { get; }
        public IReadOnlyList<KLEPExperience> Evidence { get; }
        public bool? WouldSatisfy { get; }

        internal KLEPConjecture(KLEPVariation variation, string[] fields, KLEPKeyPayload projected,
            KLEPDiscoveryMove source, KLEPExperience[] evidence, bool? wouldSatisfy)
        {
            Variation = variation;
            Fields = Array.AsReadOnly(fields);
            Projected = projected;
            Source = source;
            Evidence = Array.AsReadOnly(evidence);
            WouldSatisfy = wouldSatisfy;
        }
    }

    // Local edits beyond a closed finite search. The same operators run for
    // every problem. The evaluator receives a state and an optional field whose
    // presence is being questioned. It must use evidence available to the learner.
    public sealed partial class KLEPImagination
    {
        public KLEPDiscoveryPlan Known { get; }
        public IReadOnlyList<KLEPConjecture> Considered { get; }
        public KLEPConjecture Proposal { get; }

        public KLEPImagination(KLEPKeyManager manager, KLEPDiscovery model, string subject,
            KLEPKeyPayload start, IReadOnlyList<KLEPDiscoveryMove> choices,
            Func<KLEPKeyPayload, string, bool?> evaluate, int depth = 6, int limit = 256)
        {
            if (evaluate == null) throw new ArgumentNullException(nameof(evaluate));
            var candidates = new List<KLEPConjecture>();
            Considered = candidates.AsReadOnly();
            Known = new KLEPDiscoveryPlan(model, start, KLEPKeyPayload.Empty, choices, depth, limit,
                state => evaluate(state, null));
            if (!Known.Exhausted) return;

            var history = manager.Experiences;
            void Try(KLEPVariation kind, string[] fields, KLEPKeyPayload state,
                KLEPDiscoveryMove source, KLEPExperience[] evidence)
            {
                var verdict = evaluate(state, kind == KLEPVariation.TransferField ? fields[0] : null);
                candidates.Add(new KLEPConjecture(kind, fields, state, source, evidence, verdict));
            }

            var effects = new List<(KLEPDiscoveryMove move, KLEPKeyField[] changes, KLEPExperience[] attempts)>();
            foreach (var group in choices.GroupBy(m => m.Action))
            {
                var attempts = history.Where(e => e.Subject == subject && e.Action == group.Key).ToArray();
                if (attempts.Length == 0) continue;
                foreach (var field in start.Fields)
                {
                    // A repeatable numeric stride permits one step beyond the
                    // observed arguments, provided the learned transition agrees.
                    if (!Next(attempts, field, out long next) ||
                        group.Any(m => m.Argument.Equals((KLEPKeyValue)next))) continue;
                    var predicted = model.Project(start, group.Key, next);
                    if (predicted != null && predicted.TryGetInteger(field.Name, out long result) && result == next)
                        Try(KLEPVariation.ExtendSeries, new[] { field.Name }, predicted,
                            new KLEPDiscoveryMove(group.Key, next), attempts);
                }

                foreach (var move in group)
                {
                    var full = model.Project(start, move.Action, move.Argument);
                    if (full == null) continue;
                    var changed = full.Fields.Where(f => start.TryGetValue(f.Name, out var v) &&
                        !v.Equals(f.Value)).ToArray();
                    if (changed.Length > 1) effects.Add((move, changed, attempts));
                }
            }

            // Two different comparable subjects must have shown the field.
            // Repeated observations of a single peer cannot supply both votes.
            var peers = history.Where(e => e.Subject != subject && e.Action == null && e.Succeeded &&
                Similar(e.Before, start)).ToArray();
            var prior = new HashSet<string>(history.Where(e => e.Subject == subject)
                .SelectMany(e => e.Before.Fields.Concat(e.After.Fields)).Select(f => f.Name));
            foreach (var field in peers.SelectMany(p => p.Before.Fields).Select(f => f.Name).Distinct())
            {
                if (prior.Contains(field) || start.TryGetValue(field, out _)) continue;
                var examples = peers.Where(e => e.Before.TryGetValue(field, out _))
                    .GroupBy(e => e.Subject).Select(g => g.Last()).ToArray();
                if (examples.Length >= 2)
                    Try(KLEPVariation.TransferField, new[] { field }, start, default, examples);
            }

            // Widen only when the smaller edits couldn't satisfy the goal.
            // Keep the experiment local, with at most two changed fields.
            for (int size = 1; size <= 2; size++)
            {
                if (size > 1 && candidates.Any(c => c.WouldSatisfy == true)) break;
                foreach (var effect in effects)
                {
                    if (effect.changes.Length <= size) continue;
                    foreach (var subset in Subsets(effect.changes, size))
                    {
                        var names = subset.Select(f => f.Name).ToArray();
                        var held = effect.changes.Select(f => f.Name).Except(names).ToArray();
                        var evidence = Coupled(effect.attempts, names, held);
                        if (evidence == null) continue;
                        var edit = new KLEPKeyPayload(subset.ToDictionary(f => f.Name, f => f.Value));
                        Try(KLEPVariation.SeparateEffects, names, start.Merge(edit), effect.move, evidence);
                    }
                }
            }
            Proposal = candidates.Where(c => c.WouldSatisfy == true)
                .OrderByDescending(c => c.Evidence.Count).FirstOrDefault();
        }

        private static IEnumerable<KLEPKeyField[]> Subsets(KLEPKeyField[] fields, int size)
        {
            for (int i = 0; i < fields.Length; i++)
                if (size == 1) yield return new[] { fields[i] };
                else
                    for (int j = i + 1; j < fields.Length; j++) yield return new[] { fields[i], fields[j] };
        }

        private static bool Similar(KLEPKeyPayload peer, KLEPKeyPayload target)
        {
            int matches = 0;
            foreach (var f in target.Fields)
            {
                if (!peer.TryGetValue(f.Name, out var value)) continue;
                if (!value.Equals(f.Value)) return false;
                matches++;
            }
            return matches >= 2;
        }

        private static bool Next(KLEPExperience[] attempts, KLEPKeyField field, out long next)
        {
            next = 0;
            if (attempts.Length < 3 || !field.Value.TryGetInteger(out long current)) return false;
            long? last = null, step = null;
            try
            {
                foreach (var row in attempts)
                {
                    if (!row.Succeeded || !row.Before.TryGetInteger(field.Name, out long before) ||
                        !row.After.TryGetInteger(field.Name, out long after) ||
                        !row.Argument.TryGetInteger(out long argument) || argument != after ||
                        (last.HasValue && last != before) || before == after) return false;
                    long delta = checked(after - before);
                    if (step.HasValue && step != delta) return false;
                    step = delta;
                    last = after;
                }
                if (last != current) return false;
                next = checked(current + step.Value);
                return true;
            }
            catch (OverflowException) { return false; }
        }

        // Require evidence of co-change across the proposed split. A missing
        // measurement cannot establish that two effects have always coincided.
        private static KLEPExperience[] Coupled(KLEPExperience[] attempts, string[] changed, string[] held)
        {
            foreach (var other in held)
            {
                var support = new List<KLEPExperience>();
                foreach (var e in attempts)
                {
                    if (!e.Succeeded) continue;
                    if (!e.Before.TryGetValue(other, out var c) || !e.After.TryGetValue(other, out var d) ||
                        changed.Any(field => !e.Before.TryGetValue(field, out var a) ||
                            !e.After.TryGetValue(field, out var b) || a.Equals(b) != c.Equals(d)))
                    {
                        support.Clear();
                        break;
                    }
                    if (!c.Equals(d)) support.Add(e);
                }
                if (support.Count >= 2) return support.ToArray();
            }
            return null;
        }
    }
}
