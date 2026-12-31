using System;
using System.Collections.Generic;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>One observable field. Units identify compatible scales or identifier spaces.</summary>
    public sealed class KLEPReading
    {
        public string Name { get; }
        public string Unit { get; }
        public double? Value { get; }
        public string Id { get; }

        private KLEPReading(string name, string unit, double? value, string id)
        {
            Name = Key(name, nameof(name));
            Unit = Key(unit, nameof(unit));
            Value = value;
            Id = id;
        }

        internal static string Key(string value, string parameter)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("A key is required.", parameter);
            return value;
        }

        internal static double Finite(double value, string parameter)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) throw new ArgumentOutOfRangeException(parameter);
            return value;
        }

        public static KLEPReading Number(string name, string unit, double value) =>
            new KLEPReading(name, unit, Finite(value, nameof(value)), null);

        public static KLEPReading Identifier(string name, string unit, string value) =>
            new KLEPReading(name, unit, null, Key(value, nameof(value)));

        public bool Compatible(KLEPReading other) =>
            other != null && Unit == other.Unit && Value.HasValue == other.Value.HasValue;

        public bool? EqualTo(KLEPReading other)
        {
            if (!Compatible(other)) return null;
            return Value.HasValue ? Value == other.Value : Id == other.Id;
        }

        public int? Order(KLEPReading other)
        {
            if (!Compatible(other) || !Value.HasValue) return null;
            return Value.Value.CompareTo(other.Value.Value);
        }

        public double? Difference(KLEPReading other)
        {
            if (!Compatible(other) || !Value.HasValue) return null;
            double gap = Value.Value - other.Value.Value;
            return double.IsInfinity(gap) ? (double?)null : gap;
        }
    }

    public sealed class KLEPChoiceOption
    {
        public string Id { get; }
        public bool Available { get; }

        public KLEPChoiceOption(string id, bool available = true)
        {
            Id = KLEPReading.Key(id, nameof(id));
            Available = available;
        }
    }

    /// <summary>One subsequent earned return within the same observation window.</summary>
    public sealed class KLEPChoiceOutcome
    {
        public string FirstAction { get; }
        public string Action { get; }
        public double Reward { get; }

        public KLEPChoiceOutcome(string firstAction, string action, double reward)
        {
            FirstAction = KLEPReading.Key(firstAction, nameof(firstAction));
            Action = KLEPReading.Key(action, nameof(action));
            Reward = KLEPReading.Finite(reward, nameof(reward));
        }
    }

    /// <summary>A completed decision. Reward excludes this check's cost.</summary>
    public sealed class KLEPChoiceRecord
    {
        public IReadOnlyList<KLEPReading> Readings { get; }
        public IReadOnlyList<KLEPChoiceOption> Options { get; }
        public string FirstAction { get; }
        public string Action { get; }
        public double Reward { get; }
        public string Check { get; }
        public double Cost { get; }
        public IReadOnlyList<KLEPReading> Evidence { get; }
        public int Horizon { get; }
        public IReadOnlyList<KLEPChoiceOutcome> Later { get; }

        public KLEPChoiceRecord(KLEPReading[] readings, KLEPChoiceOption[] options,
            string firstAction, string action, double reward, string check = null, double cost = 0,
            KLEPReading[] evidence = null, int horizon = 1, KLEPChoiceOutcome[] later = null)
        {
            ValidateMenu(options, KLEPReading.Key(firstAction, nameof(firstAction)));
            if (!Array.Exists(options, o => o.Available && o.Id == action))
                throw new ArgumentException("Choose an available action.", nameof(action));
            evidence = evidence ?? Array.Empty<KLEPReading>();
            later = later ?? Array.Empty<KLEPChoiceOutcome>();
            if (check == null && (cost != 0 || evidence.Length != 0))
                throw new ArgumentException("Only a performed check can supply evidence or a fee.");
            if (horizon < 1 || later.Length >= horizon || Array.Exists(later, x => x == null))
                throw new ArgumentException("Later outcomes must fit within the declared horizon.");
            ValidateReadings(readings, evidence);
            Readings = Array.AsReadOnly((KLEPReading[])readings.Clone());
            Options = Array.AsReadOnly((KLEPChoiceOption[])options.Clone());
            FirstAction = firstAction;
            Action = action;
            Reward = KLEPReading.Finite(reward, nameof(reward));
            Check = check == null ? null : KLEPReading.Key(check, nameof(check));
            Cost = ValidateCost(cost);
            Evidence = Array.AsReadOnly((KLEPReading[])evidence.Clone());
            Horizon = horizon;
            Later = Array.AsReadOnly((KLEPChoiceOutcome[])later.Clone());
        }

        internal static double ValidateCost(double cost)
        {
            if (cost < 0) throw new ArgumentOutOfRangeException(nameof(cost));
            return KLEPReading.Finite(cost, nameof(cost));
        }

        internal static void ValidateMenu(KLEPChoiceOption[] options, string firstAction)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            var seen = new HashSet<string>(StringComparer.Ordinal);
            bool eligible = false;
            foreach (var option in options)
            {
                if (option == null || !seen.Add(option.Id))
                    throw new ArgumentException("Supply distinct visible options.", nameof(options));
                if (option.Available && option.Id == firstAction) eligible = true;
            }
            if (firstAction != null && !eligible)
                throw new ArgumentException("The initial action must be available.", nameof(firstAction));
        }

        internal static void ValidateReadings(params KLEPReading[][] groups)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in groups)
            {
                if (group == null) throw new ArgumentNullException(nameof(groups));
                foreach (var reading in group)
                    if (reading == null || !seen.Add(reading.Name))
                        throw new ArgumentException("Each reading needs a distinct name.");
            }
        }
    }
}
