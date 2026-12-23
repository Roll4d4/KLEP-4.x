using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

namespace Roll4d4.Klep.Memory
{
    // Fallback only. A column is either a scoped Key's presence or one typed
    // property. Names identify columns but have no semantic role or priority.
    internal static class KLEPPartialRecall
    {
        private readonly struct Column : IEquatable<Column>
        {
            private readonly KLEPKeyScope scope;
            private readonly KLEPKeyId key;
            private readonly string field;
            internal bool Presence => field == null;
            internal string ScopedKey => scope + "/" + key.Value;
            internal string Field => field;
            internal Column(KLEPKeyScope scope, KLEPKeyId key, string field = null)
            {
                this.scope = scope;
                this.key = key;
                this.field = field;
            }
            public bool Equals(Column other) => scope == other.scope && key == other.key && field == other.field;
            public override bool Equals(object obj) => obj is Column other && Equals(other);
            public override int GetHashCode() => (scope, key, field).GetHashCode();
            public override string ToString() => scope + "/" + key.Value + (Presence ? " [present]" : "/" + field);
        }

        // Retain a row for each episode behind the aggregate property counts.
        // An absent Key has a presence value of false. An unobserved field or
        // multiple conflicting values in a row supply no single field value.
        private sealed class Row
        {
            private readonly Dictionary<Column, KLEPKeyValue> cells = new Dictionary<Column, KLEPKeyValue>();
            internal IEnumerable<Column> Columns => cells.Keys;
            internal void Put(Column column, KLEPKeyValue value)
            {
                if (cells.TryGetValue(column, out var previous) && !previous.Equals(value))
                    value = default;
                cells[column] = value;
            }

            internal KLEPKeyValue Get(Column column) => cells.TryGetValue(column, out var value) ? value :
                column.Presence ? KLEPKeyValue.FromBoolean(false) : default;

            internal QuestionFrame Frame()
            {
                var keys = new Dictionary<string, KLEPKeyPayload>(StringComparer.Ordinal);
                foreach (var group in cells.GroupBy(c => c.Key.ScopedKey))
                {
                    var fields = group.Where(c => !c.Key.Presence && c.Value.Kind != KLEPKeyValueKind.None)
                        .ToDictionary(c => c.Key.Field, c => c.Value, StringComparer.Ordinal);
                    keys.Add(group.Key, fields.Count == 0 ? KLEPKeyPayload.Empty : new KLEPKeyPayload(fields));
                }
                return new QuestionFrame(keys);
            }

            internal float Overlap(Row other)
            {
                int shared = 0;
                foreach (var cell in cells)
                    if (cell.Value.Kind != KLEPKeyValueKind.None && cell.Value.Equals(other.Get(cell.Key))) shared++;
                return shared == 0 ? 0f : (float)shared / (cells.Count + other.cells.Count - shared);
            }

            internal static Row Read(KLEPKeySnapshot inputs)
            {
                var row = new Row();
                foreach (var fact in inputs.Facts)
                {
                    row.Put(new Column(fact.Scope, fact.KeyId), true);
                    foreach (var field in fact.Payload.Fields)
                        row.Put(new Column(fact.Scope, fact.KeyId, field.Name), field.Value);
                }
                return row;
            }

            internal static Row Read(KLEPOutcome outcome)
            {
                var row = new Row();
                foreach (var op in outcome.Outputs)
                    if (op.Kind != KLEPExecutableOutputKind.Remove)
                        row.Put(new Column(op.Scope, op.KeyId), true);
                foreach (var f in outcome.Fields())
                    row.Put(new Column(f.scope, f.key, f.field.Name), f.field.Value);
                return row;
            }
        }

        // A predictive input must separate at least two observed outcomes.
        // Every observed value of that input needs repeated, consistent support.
        private static bool Separates(Column cue, Row[] inputs, int[] observed, KLEPKeyValue[] results)
        {
            var groups = new Dictionary<KLEPKeyValue, (KLEPKeyValue result, int count)>();
            foreach (int i in observed)
            {
                var value = inputs[i].Get(cue);
                if (value.Kind == KLEPKeyValueKind.None) return false;
                if (groups.TryGetValue(value, out var group) && !group.result.Equals(results[i])) return false;
                groups[value] = (results[i], group.count + 1);
            }
            return groups.Count > 1 && groups.Values.All(g => g.count >= 2);
        }

        internal static KLEPPredictionEvidence AssessPrediction(MemoryEpisode[] history,
            KLEPKeySnapshot prompt, bool synthesize)
        {
            // Use only payload fields actually observed on this Executable.
            // An emitted Key without a field is not evidence for its value.
            var outputs = history.Select(e => Row.Read(new KLEPOutcome(e.Action, e.State.Value, e.Inputs, e.Outputs)))
                .ToArray();
            var targets = outputs.SelectMany(r => r.Columns).Where(c => !c.Presence).Distinct();
            var now = Row.Read(prompt).Frame();
            KLEPPredictionEvidence weakest = null;
            foreach (var target in targets)
            {
                var frames = new List<QuestionFrame>();
                var labels = new List<bool>();
                for (int i = 0; i < outputs.Length; i++)
                {
                    if (!outputs[i].Get(target).TryGetBoolean(out bool value)) continue;
                    frames.Add(Row.Read(history[i].Inputs).Frame());
                    labels.Add(value);
                }
                if (labels.Count == 0) continue;
                var possible = KLEPQuestionProgram.PossibleAnswers(frames.ToArray(), labels.ToArray(),
                    now, synthesize, out bool overBudget);
                var candidate = new KLEPPredictionEvidence(history.Length, target.ToString(), labels.Count,
                    possible.yes, possible.no, overBudget);
                if (weakest == null || candidate.Confidence < weakest.Confidence ||
                    (candidate.Confidence == weakest.Confidence && candidate.ExpectedReduction > weakest.ExpectedReduction))
                    weakest = candidate;
            }
            return weakest ?? new KLEPPredictionEvidence(history.Length);
        }

        internal static KLEPRecall Select(MemoryEpisode[] history, KLEPKeySnapshot prompt, bool synthesize)
        {
            if (history.Length == 0 || prompt.Facts.Count == 0) return new KLEPRecall(Array.Empty<MemoryEpisode>());
            var overlay = new KLEPRecall(history);
            var inputs = overlay.Outcomes.Select(o => Row.Read(o.Inputs)).ToArray();
            var outputs = overlay.Outcomes.Select(Row.Read).ToArray();
            var now = Row.Read(prompt);
            var cues = inputs.SelectMany(r => r.Columns).Where(c => c.Presence)
                .Concat(overlay.InputProperties.Select(p => new Column(p.Scope, p.Key, p.Field))).Distinct().ToArray();
            var targets = outputs.SelectMany(r => r.Columns).Where(c => c.Presence)
                .Concat(overlay.Properties.Select(p => new Column(p.Scope, p.Key, p.Field))).Distinct();
            var indices = Enumerable.Range(0, history.Length).ToArray();
            var predictors = new HashSet<Column>();
            var candidates = new HashSet<int>(indices);
            var questions = new List<KLEPRecallQuestion>();
            KLEPRecall Abstain() => new KLEPRecall(Array.Empty<MemoryEpisode>(), KLEPRecallSource.Ambiguous,
                predictors: predictors.Select(c => c.ToString()), questions: questions.AsReadOnly());

            bool Explain(string target, KLEPKeyValue[] values)
            {
                var observed = indices.Where(i => values[i].Kind != KLEPKeyValueKind.None).ToArray();
                if (!observed.Select(i => values[i]).Distinct().Skip(1).Any()) return true;
                var separating = cues.Where(c => Separates(c, inputs, observed, values)).ToArray();
                if (separating.Length == 0)
                {
                    if (!synthesize || observed.Any(i => values[i].Kind != KLEPKeyValueKind.Boolean)) return false;
                    // Never offer outputs as possible operands. Each label comes
                    // from the same completed episode as its input observation.
                    var frames = observed.Select(i => inputs[i].Frame()).ToArray();
                    var results = observed.Select(i => values[i].Equals(KLEPKeyValue.FromBoolean(true))).ToArray();
                    var question = new KLEPRecallQuestion(target, frames, results, now.Frame());
                    questions.Add(question);
                    if (!question.Prediction.HasValue) return false;
                    var predicted = KLEPKeyValue.FromBoolean(question.Prediction.Value);
                    candidates.IntersectWith(observed.Where(i => values[i].Equals(predicted)));
                    return candidates.Count >= 2;
                }
                // Never resolve equally good explanations by Key name. Require
                // evidence for their intersection under the current prompt.
                predictors.UnionWith(separating);
                candidates.IntersectWith(observed);
                foreach (var cue in separating)
                {
                    var value = now.Get(cue);
                    if (value.Kind == KLEPKeyValueKind.None) return false;
                    candidates.RemoveWhere(i => !inputs[i].Get(cue).Equals(value));
                }
                return candidates.Count >= 2;
            }

            if (!Explain("Execution success", history.Select(e => KLEPKeyValue.FromBoolean(
                    e.State == KLEPExecutableState.Succeeded)).ToArray())) return Abstain();
            foreach (var target in targets)
                if (!Explain(target.ToString(), outputs.Select(r => r.Get(target)).ToArray())) return Abstain();

            var similarity = inputs.Select(r => r.Overlap(now)).ToArray();
            candidates.RemoveWhere(i => similarity[i] == 0);
            if (candidates.Count == 0) return new KLEPRecall(Array.Empty<MemoryEpisode>());
            bool learned = predictors.Count != 0 || questions.Count != 0;
            if (!learned)
            {
                // No contrasting outcomes. Borrow the closest context as a
                // provisional forecast, without declaring any cue irrelevant.
                float nearest = candidates.Max(i => similarity[i]);
                candidates.RemoveWhere(i => similarity[i] < nearest);
            }
            else if (candidates.Count < 2) return Abstain();

            var selected = indices.Where(candidates.Contains).ToArray();
            var source = questions.Count != 0 ? KLEPRecallSource.Question :
                learned ? KLEPRecallSource.Predictive : KLEPRecallSource.Provisional;
            return new KLEPRecall(selected.Select(i => history[i]), source, selected.Average(i => similarity[i]),
                predictors.Select(c => c.ToString()), questions.AsReadOnly());
        }
    }
}
