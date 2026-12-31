using System;
using System.Collections.Generic;

namespace Roll4d4.Klep.Discovery
{
    public sealed class KLEPActionEstimate
    {
        public string Action { get; }
        public int Samples { get; }
        public int TotalSamples { get; }
        public double? ExpectedReward { get; }
        public double? Probability { get; }
        public string Comparison { get; }

        internal KLEPActionEstimate(string action, int total, int samples, double mean, bool binary, string comparison)
        {
            Action = action;
            TotalSamples = total;
            Samples = samples;
            if (samples > 0)
            {
                ExpectedReward = mean;
                if (binary) Probability = mean;
            }
            Comparison = comparison;
        }
    }

    public sealed class KLEPChoicePrediction
    {
        private readonly Dictionary<string, KLEPActionEstimate> estimates =
            new Dictionary<string, KLEPActionEstimate>(StringComparer.Ordinal);
        public string Action { get; private set; }

        internal KLEPChoicePrediction() { }

        internal void Add(KLEPActionEstimate estimate)
        {
            estimates.Add(estimate.Action, estimate);
            if (estimate.ExpectedReward.HasValue &&
                (Action == null || estimate.ExpectedReward.Value > estimates[Action].ExpectedReward.Value))
                Action = estimate.Action;
        }

        public KLEPActionEstimate For(string action) =>
            estimates.TryGetValue(action, out var estimate) ? estimate : null;
    }

    public sealed class KLEPCheckEstimate
    {
        public int Samples { get; }
        public int Skipped { get; }
        public int Changed { get; }
        public double CheckedReward { get; }
        public double SkippedReward { get; }
        public double Cost { get; }
        public string Comparison { get; }
        public bool Supported => Samples > 0 && Skipped > 0;
        public double NetGain => Supported ? CheckedReward - SkippedReward - Cost : 0;
        public bool PreferCheck => Supported && NetGain > 0;

        internal KLEPCheckEstimate(int samples, int skipped, int changed, double checkedReward,
            double skippedReward, double cost, string comparison)
        {
            Samples = samples;
            Skipped = skipped;
            Changed = changed;
            CheckedReward = checkedReward;
            SkippedReward = skippedReward;
            Cost = cost;
            Comparison = comparison;
        }
    }

    /// <summary>Optional personal history for a recurring decision. Prediction never records a choice.</summary>
    public sealed partial class KLEPChoiceMemory
    {
        private readonly int capacity;
        private readonly int maxReadings;
        private readonly int maxOptions;
        private readonly int maxSplits;
        private readonly List<KLEPChoiceRecord> history = new List<KLEPChoiceRecord>();
        public IReadOnlyList<KLEPChoiceRecord> History { get; }
        public int Count => history.Count;

        public KLEPChoiceMemory(int capacity = 128, int maxReadings = 16, int maxOptions = 16, int maxSplits = 4)
        {
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            if (maxReadings < 0) throw new ArgumentOutOfRangeException(nameof(maxReadings));
            if (maxOptions < 1) throw new ArgumentOutOfRangeException(nameof(maxOptions));
            if (maxSplits < 0) throw new ArgumentOutOfRangeException(nameof(maxSplits));
            this.capacity = capacity;
            this.maxReadings = maxReadings;
            this.maxOptions = maxOptions;
            this.maxSplits = maxSplits;
            History = history.AsReadOnly();
        }

        public KLEPChoiceRecord Recall(int ago)
        {
            if (ago < 0 || ago >= Count) throw new ArgumentOutOfRangeException(nameof(ago));
            return history[Count - 1 - ago];
        }

        public void Learn(KLEPChoiceRecord record)
        {
            if (record == null) throw new ArgumentNullException(nameof(record));
            if (record.Readings.Count + record.Evidence.Count > maxReadings ||
                record.Options.Count > maxOptions || record.Horizon > capacity)
                throw new ArgumentException("Record exceeds memory limits.", nameof(record));
            if (Count == capacity) history.RemoveAt(0);
            history.Add(record);
        }

        private void Validate(KLEPReading[] readings, KLEPChoiceOption[] options, string firstAction)
        {
            KLEPChoiceRecord.ValidateReadings(readings);
            if (readings.Length > maxReadings) throw new ArgumentOutOfRangeException(nameof(readings));
            if (options == null) return;
            KLEPChoiceRecord.ValidateMenu(options, firstAction);
            if (options.Length > maxOptions) throw new ArgumentOutOfRangeException(nameof(options));
        }

        public KLEPChoicePrediction Predict(KLEPReading[] readings, KLEPChoiceOption[] options)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            Validate(readings, options, null);
            var prediction = new KLEPChoicePrediction();
            foreach (var option in options)
            {
                if (!option.Available) continue;
                var rows = new List<Sample>();
                bool binary = true;
                foreach (var record in history)
                {
                    if (record.Action != option.Id) continue;
                    rows.Add(new Sample(record, record.Reward, false, includeEvidence: true));
                    if (record.Reward != 0 && record.Reward != 1) binary = false;
                }
                string comparison = Select(rows, readings, options, false);
                var earned = new Average();
                foreach (var sample in rows)
                    if (sample.Match) earned.Add(sample.Reward);
                prediction.Add(new KLEPActionEstimate(option.Id, rows.Count, earned.Count, earned.Mean,
                    binary, comparison));
            }
            return prediction;
        }

        public KLEPCheckEstimate EstimateCheck(KLEPReading[] readings, string firstAction, string check,
            double cost, int horizon = 1) => Evaluate(readings, null, firstAction, check, cost, horizon);

        public KLEPCheckEstimate Review(KLEPReading[] readings, KLEPChoiceOption[] options,
            string firstAction, string check, double cost, int horizon = 1)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            return Evaluate(readings, options, firstAction, check, cost, horizon);
        }

        private KLEPCheckEstimate Evaluate(KLEPReading[] readings, KLEPChoiceOption[] options,
            string firstAction, string check, double cost, int horizon)
        {
            KLEPReading.Key(firstAction, nameof(firstAction));
            KLEPReading.Key(check, nameof(check));
            KLEPChoiceRecord.ValidateCost(cost);
            if (horizon < 1 || horizon > capacity) throw new ArgumentOutOfRangeException(nameof(horizon));
            Validate(readings, options, firstAction);
            var rows = new List<Sample>();
            foreach (var record in history)
            {
                if (record.FirstAction != firstAction || record.Horizon != horizon ||
                    (record.Check != null && record.Check != check)) continue;
                double total = record.Reward;
                foreach (var outcome in record.Later) total += outcome.Reward;
                rows.Add(new Sample(record, KLEPReading.Finite(total, nameof(record)), record.Check != null));
            }

            // A check can be valuable even when it confirms the first action.
            // Both histories must support the same branch before quoting a premium.
            string comparison = Select(rows, readings, options, true);
            var bought = new Average();
            var skipped = new Average();
            int changed = 0;
            foreach (var sample in rows)
            {
                if (!sample.Match) continue;
                if (sample.Bought)
                {
                    bought.Add(sample.Reward);
                    if (sample.Record.FirstAction != sample.Record.Action) changed++;
                    foreach (var outcome in sample.Record.Later)
                        if (outcome.FirstAction != outcome.Action) changed++;
                }
                else skipped.Add(sample.Reward);
            }
            return new KLEPCheckEstimate(bought.Count, skipped.Count, changed,
                bought.Mean, skipped.Mean, cost, comparison);
        }
    }
}
