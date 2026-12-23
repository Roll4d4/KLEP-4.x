using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Discovery
{
    public enum QuestionRestriction { None, NoHistory, NoProperties, NoActions, NoPairs }

    // Only observations available before a response. The Executable that ran
    // is readable on a completed predecessor, never on the event being predicted.
    internal sealed class QuestionFrame
    {
        internal readonly Dictionary<string, KLEPKeyPayload> Keys;
        internal QuestionFrame Previous { get; private set; }
        internal readonly string Action;

        // Memory projects scoped, deduplicated observations. No predecessor
        // or chosen action is visible to a question asked about this event.
        internal QuestionFrame(Dictionary<string, KLEPKeyPayload> keys) => Keys = keys;

        internal QuestionFrame(KLEPKeySnapshot inputs, QuestionFrame previous, string action = null,
            IReadOnlyDictionary<string, KLEPKeyDefinition> schema = null)
        {
            Keys = inputs.Facts.Where(f => schema != null ? schema.ContainsKey(f.KeyId.Value) :
                    !f.KeyId.Value.StartsWith("inquiry.", StringComparison.Ordinal))
                .ToDictionary(f => f.KeyId.Value, f => f.Payload, StringComparer.Ordinal);
            Previous = previous;
            Action = action;
        }

        internal void ForgetPrevious() => Previous = null;
    }

    // Typed, read-only chunks. Their only input at execution time is a frame.
    // The same expression is interpreted during fitting and on a live Neuron.
    internal sealed class QuestionTerm<T>
    {
        internal readonly Func<QuestionFrame, T> Read;
        internal readonly string Code;
        internal readonly string Text;
        internal readonly int Size;

        internal QuestionTerm(Func<QuestionFrame, T> read, string code, string text = null, int size = 1)
        {
            Read = read;
            Code = code;
            Text = text;
            Size = size;
        }

        internal QuestionTerm<U> Then<U>(string chunk, Func<T, U> apply, string text = null) =>
            new QuestionTerm<U>(frame => apply(Read(frame)), Code + " → " + chunk, text, Size + 1);
    }

    public sealed class KLEPQuestionProgram
    {
        private readonly QuestionTerm<bool?> term;
        public string Id { get; }
        public string Chunks => term.Code;
        public bool Invert { get; }
        public int Correct { get; }
        public float Separation { get; }
        public string Description => $"{term.Text}   Yes predicts {(Invert ? 0 : 1)}, no predicts {(Invert ? 1 : 0)}.";
        public string Evidence { get; }

        private KLEPQuestionProgram(QuestionTerm<bool?> expression, int number, bool invert, int correct, float gain,
            int yes, int both, int positives, int cases)
        {
            term = expression;
            Id = "inquiry.q." + number;
            Invert = invert;
            Correct = correct;
            Separation = gain;
            Evidence = $"Earlier results of 1     ·     Yes group {both}/{yes}     ·     No group {positives - both}/{cases - yes}";
        }

        internal bool? Ask(QuestionFrame frame) => term.Read(frame);

        internal const int Depth = 3;
        internal const int Cases = 24;
        internal const int Training = Depth + Cases;
        internal const int MinGroup = 3;
        private const int Shortlist = 3;

        internal static IEnumerable<QuestionTerm<bool?>> Readings(
            IReadOnlyList<QuestionFrame> observations, QuestionRestriction restriction, bool compareValues = false)
        {
            // Discover literals from the record. There is no list of interesting
            // names, hand-written lag feature, or access to device definitions.
            var keys = observations.SelectMany(o => o.Keys).GroupBy(k => k.Key)
                .OrderBy(g => g.Key, StringComparer.Ordinal).ToArray();
            var actions = observations.Select(o => o.Action).Distinct().OrderBy(a => a, StringComparer.Ordinal).ToArray();
            var cursor = new QuestionTerm<QuestionFrame>(frame => frame, "Now");
            for (int depth = 0; depth <= Depth; depth++)
            {
                string when = depth == 0 ? "now" : depth == 1 ? "one event ago" : $"{depth} events ago";
                string verb = depth == 0 ? "Is" : "Was";
                foreach (var group in keys)
                {
                    string id = group.Key;
                    var key = cursor.Then($"Find({id})", f =>
                        f.Keys.TryGetValue(id, out var payload) ? payload : null);
                    yield return key.Then<bool?>("Present", payload => payload != null, $"{verb} {id} present {when}?");
                    if (restriction == QuestionRestriction.NoProperties) continue;
                    foreach (string name in group.SelectMany(k => k.Value.Fields)
                        .Where(field => field.Value.TryGetBoolean(out _)).Select(field => field.Name)
                        .Distinct().OrderBy(n => n, StringComparer.Ordinal))
                    {
                        yield return key.Then<bool?>($"Read({name})", payload =>
                            payload != null && payload.TryGetBoolean(name, out bool value) ? value : (bool?)null,
                            $"{verb} {id}.{name} true {when}?");
                    }
                    // A Boolean answer can depend on a non-Boolean input.
                    // Test equality to observed literals without coercing
                    // identifiers to floats or assigning them any ordering.
                    if (!compareValues) continue;
                    foreach (var literal in group.SelectMany(k => k.Value.Fields)
                        .Where(f => f.Value.Kind != KLEPKeyValueKind.Boolean && f.Value.Kind != KLEPKeyValueKind.None)
                        .Select(f => (f.Name, f.Value)).Distinct())
                    {
                        string test = $"{literal.Name} = {literal.Value.Kind} {literal.Value}";
                        yield return key.Then<bool?>($"Equals({test})", payload =>
                            payload != null && payload.TryGetValue(literal.Name, out var value)
                                ? value.Equals(literal.Value) : (bool?)null, $"{verb} {id}.{test} {when}?");
                    }
                }
                if (depth > 0 && restriction != QuestionRestriction.NoActions)
                {
                    var action = cursor.Then("Action", f => f.Action);
                    foreach (string id in actions)
                        yield return action.Then<bool?>($"Equals({id})", a => a == id, $"Did the device run {id} {when}?");
                }
                if (restriction == QuestionRestriction.NoHistory) yield break;
                cursor = cursor.Then("Previous", f => f.Previous);
            }
        }

        private static QuestionTerm<bool?> Join(QuestionTerm<bool?> left, QuestionTerm<bool?> right,
            string name, Func<bool, bool, bool> operation)
        {
            bool? Read(QuestionFrame frame)
            {
                bool? a = left.Read(frame), b = right.Read(frame);
                if (!a.HasValue || !b.HasValue) return null;
                return operation(a.Value, b.Value);
            }
            string test = name == "Equal" ? "Do these answers agree?" :
                name == "And" ? "Are both answers yes?" : "Is at least one answer yes?";
            return new QuestionTerm<bool?>(Read, $"({left.Code})   ({right.Code}) → {name}",
                $"{test}   [{left.Text}]   [{right.Text}]", left.Size + right.Size + 1);
        }

        private static IEnumerable<QuestionTerm<bool?>> Enumerate(
            IReadOnlyList<QuestionFrame> observations, QuestionRestriction restriction)
        {
            var readings = Readings(observations, restriction).ToArray();
            foreach (var a in readings) yield return a;
            if (restriction == QuestionRestriction.NoPairs) yield break;
            foreach (var pair in Pairs(readings, false)) yield return pair;
        }

        private static IEnumerable<QuestionTerm<bool?>> Pairs(QuestionTerm<bool?>[] readings, bool includeNegations)
        {
            for (int i = 0; i < readings.Length; i++)
                for (int j = i + 1; j < readings.Length; j++)
                {
                    var a = readings[i];
                    var b = readings[j];
                    yield return Join(a, b, "Equal", (x, y) => x == y);
                    yield return Join(a, b, "And", (x, y) => x && y);
                    yield return Join(a, b, "Or", (x, y) => x || y);
                    if (!includeNegations) continue;
                    // Include both asymmetric alternatives. With learned output
                    // polarity this covers every two-input Boolean partition.
                    yield return Join(a.Then("Not", x => !x, "Negate " + a.Text), b, "And", (x, y) => x && y);
                    yield return Join(a, b.Then("Not", x => !x, "Negate " + b.Text), "And", (x, y) => x && y);
                }
        }

        private static KLEPQuestionProgram Score(QuestionTerm<bool?> expression, int tried,
            int cases, int positives, int yes, int both)
        {
            int correct = cases - positives - yes + 2 * both;
            int best = Math.Max(correct, cases - correct);
            if (best <= Math.Max(positives, cases - positives)) return null;
            // Fraction of binary Gini impurity removed by this split.
            double delta = (double)cases * both - (double)yes * positives;
            float gain = (float)(delta * delta / ((double)yes * (cases - yes) * positives * (cases - positives)));
            return new KLEPQuestionProgram(expression, tried, correct < best, best, gain, yes, both, positives, cases);
        }

        internal static QuestionTerm<bool?>[] VariableReadings(QuestionFrame[] frames, out bool overBudget)
        {
            const int limit = 32;
            bool Varies(QuestionTerm<bool?> term)
            {
                bool yes = false, no = false;
                foreach (var frame in frames)
                {
                    var answer = term.Read(frame);
                    if (!answer.HasValue) return false;
                    if (answer.Value) yes = true;
                    else no = true;
                }
                return yes && no;
            }
            // A reading may have zero predictive gain in isolation.
            var readings = Readings(frames, QuestionRestriction.NoHistory, compareValues: true)
                .Where(Varies).Take(limit + 1).ToArray();
            overBudget = readings.Length > limit;
            return readings;
        }

        // A rival explanation needs only to be possible. Unlike a recalled
        // rule it need not have enough support to guide a choice. The current
        // input can introduce a new distinction, never a training answer.
        internal static (bool yes, bool no) PossibleAnswers(QuestionFrame[] frames, bool[] results,
            QuestionFrame current, bool includePairs, out bool overBudget)
        {
            var readings = VariableReadings(frames.Append(current).ToArray(), out overBudget);
            if (overBudget) return (false, false);
            // Include the constant explanation, both polarities of every
            // reading and all available two-input Boolean functions.
            bool yes = results.All(v => v), no = results.All(v => !v);
            var hypotheses = includePairs ? readings.Concat(Pairs(readings, true)) : readings;
            foreach (var term in hypotheses)
            {
                bool invert = term.Read(frames[0]).Value != results[0];
                int i = 1;
                for (; i < frames.Length; i++)
                    if ((term.Read(frames[i]).Value ^ invert) != results[i]) break;
                if (i < frames.Length) continue;
                if (term.Read(current).Value ^ invert) yes = true;
                else no = true;
                if (yes && no) break;
            }
            return (yes, no);
        }

        // Recall has a variable number of observations. Preserve every perfect
        // explanation, even if two agree on all remembered cases. They may
        // disagree when applied to a new combination. Never rank by name.
        internal static KLEPQuestionProgram[] FitRecall(QuestionFrame[] frames, bool[] results,
            out int tried, out bool overBudget)
        {
            tried = 0;
            overBudget = false;
            int positives = results.Count(v => v);
            if (positives < 2 || frames.Length - positives < 2) return Array.Empty<KLEPQuestionProgram>();
            var readings = VariableReadings(frames, out overBudget);
            if (overBudget) return Array.Empty<KLEPQuestionProgram>();
            var fits = new List<KLEPQuestionProgram>();
            foreach (var expression in Pairs(readings, true))
            {
                tried++;
                int yes = 0, both = 0;
                for (int i = 0; i < frames.Length; i++)
                {
                    if (expression.Read(frames[i]) != true) continue;
                    yes++;
                    if (results[i]) both++;
                }
                if (yes < 2 || frames.Length - yes < 2) continue;
                var program = Score(expression, tried, frames.Length, positives, yes, both);
                if (program?.Correct == frames.Length) fits.Add(program);
            }
            return fits.ToArray();
        }

        internal static KLEPQuestionProgram[] Fit(IReadOnlyList<QuestionFrame> frames,
            IReadOnlyList<bool> results, QuestionRestriction restriction, out int tried)
        {
            // Score the same rows for every program. The first few frames
            // supply predecessors only. A missing field is not a false reading.
            if (frames.Count < Training || results.Count != frames.Count)
                throw new InvalidOperationException("Expected a complete set of training events.");
            int start = frames.Count - Cases;
            int positives = results.Skip(start).Count(bit => bit);
            var distinct = new Dictionary<uint, KLEPQuestionProgram>();
            tried = 0;
            foreach (var expression in Enumerate(frames, restriction))
            {
                tried++;
                uint split = 0;
                int yes = 0, both = 0;
                bool complete = true;
                for (int i = start; i < frames.Count; i++)
                {
                    bool? answer = expression.Read(frames[i]);
                    if (!answer.HasValue) { complete = false; break; }
                    if (!answer.Value) continue;
                    split |= 1u << (i - start);
                    yes++;
                    if (results[i]) both++;
                }
                if (!complete || yes < MinGroup || Cases - yes < MinGroup) continue;
                // A question and its complement make the same partition.
                if ((split & 1u) != 0) split ^= (1u << Cases) - 1;
                if (distinct.TryGetValue(split, out var earlier) && earlier.term.Size <= expression.Size) continue;
                var program = Score(expression, tried, Cases, positives, yes, both);
                if (program != null) distinct[split] = program;
            }
            return distinct.Values.OrderByDescending(p => p.Separation).ThenBy(p => p.term.Size)
                .ThenBy(p => p.Chunks, StringComparer.Ordinal).Take(Shortlist).ToArray();
        }
    }
}
