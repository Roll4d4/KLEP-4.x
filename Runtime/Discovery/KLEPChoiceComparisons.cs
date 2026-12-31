using System;
using System.Collections.Generic;
using System.Globalization;

namespace Roll4d4.Klep.Discovery
{
    public sealed partial class KLEPChoiceMemory
    {
        private sealed class Sample
        {
            public readonly KLEPChoiceRecord Record;
            public readonly double Reward;
            public readonly bool Bought;
            public bool Match = true;

            private readonly bool includeEvidence;

            public Sample(KLEPChoiceRecord record, double reward, bool bought, bool includeEvidence = false)
            {
                Record = record;
                Reward = reward;
                Bought = bought;
                this.includeEvidence = includeEvidence;
            }

            public KLEPReading Find(KLEPReading key)
            {
                foreach (var field in Record.Readings)
                    if (key.Name == field.Name && key.Compatible(field)) return field;
                if (!includeEvidence) return null;
                foreach (var field in Record.Evidence)
                    if (key.Name == field.Name && key.Compatible(field)) return field;
                return null;
            }
        }

        private struct Average
        {
            public int Count;
            public double Mean;
            public void Add(double reward)
            {
                Count++;
                Mean = Mean * ((Count - 1d) / Count) + reward / Count;
            }
        }

        private sealed class Split
        {
            public readonly string Text;
            public readonly bool?[] Matches;
            public readonly double Gain;

            public Split(string text, bool?[] matches, double gain)
            {
                Text = text;
                Matches = matches;
                Gain = gain;
            }
        }

        // Group zero is ordinary work. When valuing a check, group one holds
        // the separate history of actually buying it. Never pool the two arms.
        private sealed class Search
        {
            private readonly List<Sample> rows;
            private readonly int limit;
            private readonly int groups;
            private readonly List<Split> best = new List<Split>();
            private readonly double scale;

            internal Search(List<Sample> rows, int limit, bool checking)
            {
                this.rows = rows;
                this.limit = limit;
                groups = checking ? 2 : 1;
                foreach (var row in rows) scale = Math.Max(scale, Math.Abs(row.Reward));
            }

            internal void Consider(string text, Func<Sample, bool?> test, bool current)
            {
                if (scale == 0) return;
                var branches = new Average[groups * 2];
                var matches = new bool?[rows.Count];
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i];
                    bool? answer = test(row);
                    if (!answer.HasValue) continue;
                    matches[i] = answer.Value == current;
                    int slot = (row.Bought ? 2 : 0) + (matches[i].Value ? 1 : 0);
                    branches[slot].Add(row.Reward / scale);
                }

                // Reduction in squared error. For bits this scores changes in
                // probability, even when the most frequent answer stays put.
                double gain = 0;
                double effect = 0;
                for (int group = 0; group < groups; group++)
                {
                    var other = branches[2 * group];
                    var same = branches[2 * group + 1];
                    if (same.Count == 0 || other.Count == 0) return;
                    double difference = same.Mean - other.Mean;
                    double weight = (double)same.Count * other.Count / (same.Count + other.Count);
                    gain += weight * difference * difference;
                    effect = difference - effect;
                }
                if (effect == 0) return;
                if (groups == 2) gain = effect * effect / (1d / branches[0].Count +
                    1d / branches[1].Count + 1d / branches[2].Count + 1d / branches[3].Count);
                int rank = 0;
                while (rank < best.Count && best[rank].Gain >= gain)
                {
                    if (best[rank].Gain == gain && Same(matches, best[rank].Matches)) return;
                    rank++;
                }
                if (rank >= limit) return;
                best.Insert(rank, new Split(text, matches, gain));
                if (best.Count > limit) best.RemoveAt(limit);
            }

            private static bool Same(bool?[] left, bool?[] right)
            {
                for (int i = 0; i < left.Length; i++)
                    if (left[i] != right[i]) return false;
                return true;
            }

            // Replay in observation order. Each comparison forecasts the next
            // earned return using only earlier results on that side of the split.
            internal string Apply()
            {
                Split winner = null;
                double bestSaving = 0;
                foreach (var split in best)
                {
                    var pooled = new Average[groups];
                    var branches = new Average[groups * 2];
                    double saving = 0;
                    for (int i = 0; i < rows.Count; i++)
                    {
                        if (!split.Matches[i].HasValue) continue;
                        var row = rows[i];
                        int group = row.Bought ? 1 : 0;
                        int slot = 2 * group + (split.Matches[i].Value ? 1 : 0);
                        double reward = row.Reward / scale;
                        if (branches[slot].Count > 0)
                        {
                            double original = pooled[group].Mean - reward;
                            double revised = branches[slot].Mean - reward;
                            saving += original * original - revised * revised;
                        }
                        branches[slot].Add(reward);
                        pooled[group].Add(reward);
                    }
                    if (saving > bestSaving || (winner == null && saving == 0))
                    {
                        bestSaving = saving;
                        winner = split;
                    }
                }
                if (winner == null) return null;
                for (int i = 0; i < rows.Count; i++) rows[i].Match = winner.Matches[i] == true;
                return winner.Text;
            }
        }

        private string Select(List<Sample> rows, KLEPReading[] readings, KLEPChoiceOption[] options, bool checking)
        {
            if (maxSplits == 0 || rows.Count < (checking ? 4 : 2)) return null;
            var search = new Search(rows, maxSplits, checking);
            var fields = (KLEPReading[])readings.Clone();
            Array.Sort(fields, (a, b) => string.CompareOrdinal(a.Name, b.Name));
            foreach (var left in fields)
            {
                foreach (var right in fields)
                {
                    if (string.CompareOrdinal(left.Name, right.Name) >= 0 || !left.Compatible(right)) continue;
                    string pair = left.Name + " = " + right.Name;
                    search.Consider(pair, row => row.Find(left)?.EqualTo(row.Find(right)), left.EqualTo(right).Value);
                    if (!left.Value.HasValue) continue;
                    search.Consider(left.Name + " < " + right.Name,
                        row => Less(row.Find(left)?.Order(row.Find(right)), 0), left.Order(right) < 0);
                    search.Consider(left.Name + " > " + right.Name,
                        row => Less(0, row.Find(left)?.Order(row.Find(right))), left.Order(right) > 0);
                    double? gap = left.Difference(right);
                    if (gap.HasValue)
                        Thresholds(search, rows, left.Name + " - " + right.Name, gap.Value,
                            row => row.Find(left)?.Difference(row.Find(right)));
                }
            }

            foreach (var field in fields)
            {
                if (field.Value.HasValue)
                    Thresholds(search, rows, field.Name, field.Value.Value, row => row.Find(field)?.Value);
                else
                    search.Consider(field.Name + " = " + field.Id, row => row.Find(field)?.EqualTo(field), true);
            }
            if (options != null)
            {
                foreach (var option in options)
                    search.Consider("Available " + option.Id, row =>
                    {
                        foreach (var known in row.Record.Options)
                            if (known.Id == option.Id) return known.Available;
                        return null;
                    }, option.Available);
            }
            return search.Apply();
        }

        private static bool? Less(double? left, double? right)
        {
            if (!left.HasValue || !right.HasValue) return null;
            return left.Value < right.Value;
        }

        private static void Thresholds(Search search, List<Sample> rows, string label, double current,
            Func<Sample, double?> value)
        {
            var cuts = new SortedSet<double>();
            foreach (var row in rows)
            {
                double? observed = value(row);
                if (observed.HasValue) cuts.Add(observed.Value);
            }
            foreach (double cut in cuts)
                search.Consider(label + " <= " + cut.ToString("R", CultureInfo.InvariantCulture),
                    row => !Less(cut, value(row)), current <= cut);
        }
    }
}
