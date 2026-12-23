using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

namespace Roll4d4.Klep.Memory
{
    // The same factual projection is used for live and remembered results.
    // No score, prior reward, emotional state or appraisal is baked into it.
    public sealed class KLEPOutcome
    {
        internal KLEPOutcome(string action, KLEPExecutableState state, KLEPKeySnapshot inputs,
            IReadOnlyList<KLEPExecutableOutput> outputs, MemoryEpisode recalledEpisode = null)
        {
            RecalledEpisode = recalledEpisode;
            Action = action;
            State = state;
            Inputs = inputs;
            Outputs = outputs;
        }

        internal MemoryEpisode RecalledEpisode { get; }
        public string Action { get; }
        public KLEPExecutableState State { get; }
        public KLEPKeySnapshot Inputs { get; }
        public IReadOnlyList<KLEPExecutableOutput> Outputs { get; }

        public IEnumerable<(KLEPKeyScope scope, KLEPKeyId key, KLEPKeyField field)> Fields()
        {
            foreach (var op in Outputs)
            {
                if (op.Kind == KLEPExecutableOutputKind.Remove) continue;
                var payload = (op.Target?.Payload ?? op.Definition.DefaultPayload).Merge(op.Payload);
                foreach (var field in payload.Fields) yield return (op.Scope, op.KeyId, field);
            }
        }
    }

    public sealed class KLEPPropertyEstimate
    {
        internal KLEPPropertyEstimate(KLEPKeyScope scope, KLEPKeyId key, string field,
            KLEPKeyValue value, int hits, int observed, int total)
        {
            Scope = scope;
            Key = key;
            Field = field;
            Value = value;
            Hits = hits;
            Observed = observed;
            Unknown = total - observed;
        }
        public KLEPKeyScope Scope { get; }
        public KLEPKeyId Key { get; }
        public string Field { get; }
        public KLEPKeyValue Value { get; }
        public int Hits { get; }
        public int Observed { get; }
        public int Unknown { get; }
        public float Frequency => (float)Hits / Observed;
    }

    public enum KLEPRecallSource { None, Exact, Provisional, Predictive, Ambiguous, Question }

    // Evidence for a Boolean consequence, independent of execution reward.
    // A value is supported when all consistent explanations agree here.
    public sealed class KLEPPredictionEvidence
    {
        public string Target { get; }
        public int Observations { get; }
        public bool CanBeTrue { get; }
        public bool CanBeFalse { get; }
        public bool OverBudget { get; }
        public float Confidence { get; }
        public float ExpectedReduction { get; }

        internal KLEPPredictionEvidence(int attempts, string target = null, int observations = 0,
            bool yes = false, bool no = false, bool overBudget = false)
        {
            Target = target;
            Observations = observations;
            CanBeTrue = yes;
            CanBeFalse = no;
            OverBudget = overBudget;
            Confidence = yes != no ? observations / (observations + 1f) : 0f;
            // No consistent explanation or exhausted search budget. Repeating
            // this experiment cannot repair the model with one more example.
            if (observations > 0 && !yes && !no) return;
            // Estimate how often a run supplies a measurement. A missing
            // result lowers this opportunity without teaching a false value.
            float availability = (observations + 1f) / (attempts + 2f);
            float afterObservation = (observations + 1f) / (observations + 2f);
            ExpectedReduction = availability * (afterObservation - Confidence);
        }
    }

    public sealed class KLEPRecallQuestion
    {
        public string Target { get; }
        public int Observations { get; }
        public int Tried { get; }
        public bool OverBudget { get; }
        public IReadOnlyList<KLEPQuestionProgram> Fits { get; }
        public bool? Prediction { get; }

        internal KLEPRecallQuestion(string target, QuestionFrame[] frames, bool[] results, QuestionFrame current)
        {
            Target = target;
            Observations = frames.Length;
            Fits = Array.AsReadOnly(KLEPQuestionProgram.FitRecall(frames, results, out int tried, out bool overBudget));
            Tried = tried;
            OverBudget = overBudget;
            bool? consensus = null;
            foreach (var program in Fits)
            {
                bool? prediction = program.Ask(current) ^ program.Invert;
                if (!prediction.HasValue || (consensus.HasValue && prediction != consensus)) return;
                consensus = prediction;
            }
            Prediction = consensus;
        }
    }

    public sealed class KLEPRecall
    {
        internal KLEPRecall(IEnumerable<MemoryEpisode> samples, KLEPRecallSource source = KLEPRecallSource.Exact,
            float weight = 1f, IEnumerable<string> predictors = null,
            IReadOnlyList<KLEPRecallQuestion> questions = null)
        {
            var outcomes = new List<KLEPOutcome>();
            foreach (var e in samples)
                outcomes.Add(new KLEPOutcome(e.Action, e.State.Value, e.Inputs, e.Outputs, e));
            Outcomes = outcomes.AsReadOnly();
            Source = outcomes.Count == 0 && source != KLEPRecallSource.Ambiguous ? KLEPRecallSource.None : source;
            Weight = outcomes.Count == 0 ? 0f : weight;
            Questions = questions ?? Array.Empty<KLEPRecallQuestion>();
            Predictors = predictors == null ? Array.Empty<string>() :
                Array.AsReadOnly(predictors.OrderBy(p => p, StringComparer.Ordinal).ToArray());
            Properties = Overlay(outcomes, o => o.Fields());
            InputProperties = Overlay(outcomes, o => o.Inputs.Facts.SelectMany(
                f => f.Payload.Fields.Select(field => (f.Scope, f.KeyId, field))));
        }

        private static IReadOnlyList<KLEPPropertyEstimate> Overlay(List<KLEPOutcome> outcomes,
            Func<KLEPOutcome, IEnumerable<(KLEPKeyScope scope, KLEPKeyId key, KLEPKeyField field)>> select)
        {
            var properties = new List<KLEPPropertyEstimate>();
            var seen = new Dictionary<(KLEPKeyScope, KLEPKeyId, string), int>();
            var hits = new Dictionary<(KLEPKeyScope, KLEPKeyId, string, KLEPKeyValue), int>();
            foreach (var outcome in outcomes)
            {
                var fields = select(outcome).ToArray();
                foreach (var f in fields.Select(x => (x.scope, x.key, x.field.Name)).Distinct())
                    seen[f] = seen.TryGetValue(f, out int n) ? n + 1 : 1;
                foreach (var v in fields.Select(x => (x.scope, x.key, x.field.Name, x.field.Value)).Distinct())
                    hits[v] = hits.TryGetValue(v, out int n) ? n + 1 : 1;
            }
            foreach (var entry in hits)
            {
                var (scope, key, field, value) = entry.Key;
                properties.Add(new KLEPPropertyEstimate(scope, key, field, value,
                    entry.Value, seen[(scope, key, field)], outcomes.Count));
            }
            return properties.AsReadOnly();
        }
        public KLEPRecallSource Source { get; }
        // Discounts the forecast only. Counts still describe whole, observed episodes.
        public float Weight { get; }
        public IReadOnlyList<string> Predictors { get; }
        public IReadOnlyList<KLEPRecallQuestion> Questions { get; }
        public IReadOnlyList<KLEPOutcome> Outcomes { get; }
        public IReadOnlyList<KLEPPropertyEstimate> InputProperties { get; }
        public IReadOnlyList<KLEPPropertyEstimate> Properties { get; }
        public int Count => Outcomes.Count;
        public int Failures => Outcomes.Count(o => o.State == KLEPExecutableState.Failed);
    }
}
