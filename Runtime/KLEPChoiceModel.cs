using System;
using System.Collections.Generic;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>One possible observation and the best subsequent job if it arrives.</summary>
    public sealed class KLEPChoiceBranch
    {
        public int Winner { get; }
        public int Count { get; }
        public IReadOnlyList<int> TargetCounts { get; }
        public int Job { get; }
        public double Value { get; }

        internal KLEPChoiceBranch(int winner, int count, int[] targets, int job, double value)
        {
            Winner = winner;
            Count = count;
            TargetCounts = Array.AsReadOnly(targets);
            Job = job;
            Value = value;
        }
    }

    /// <summary>
    /// Expected pay from committing now or adapting to a single timely observation.
    /// Both policies face the same distribution of rankings. Gain excludes fees.
    /// </summary>
    public sealed class KLEPChoiceQuote
    {
        public int FixedJob { get; }
        public double Fixed { get; }
        public double Contingent { get; }
        public double Gain { get; }
        public IReadOnlyList<int> TargetCounts { get; }
        public IReadOnlyList<KLEPChoiceBranch> Branches { get; }

        internal KLEPChoiceQuote(int job, double fixedValue, double contingent,
            int[] targets, List<KLEPChoiceBranch> branches)
        {
            FixedJob = job;
            Fixed = fixedValue;
            Contingent = contingent;
            Gain = contingent - fixedValue;
            if (double.IsInfinity(Gain)) throw new OverflowException("Gain exceeds the double range.");
            TargetCounts = Array.AsReadOnly(targets);
            Branches = branches.AsReadOnly();
        }
    }

    /// <summary>
    /// An immutable uniform distribution over strict rankings compatible with observed choices.
    /// Use one history per chooser, with stable zero-based option IDs and positive bitmask menus.
    /// Each observation assumes the posted options were genuinely eligible and the ranking stable.
    /// A hidden restriction can therefore produce a confident error.
    /// </summary>
    public sealed class KLEPChoiceModel
    {
        private readonly int[][] orders;
        public int Options { get; }
        public int Count => orders.Length;

        /// <summary>Begin with all rankings of two to seven options, at most 5,040.</summary>
        public KLEPChoiceModel(int options)
        {
            if (options < 2 || options > 7) throw new ArgumentOutOfRangeException(nameof(options));
            Options = options;
            var all = new List<int[]>();
            var order = new int[options];
            void Enumerate(int depth, int remaining)
            {
                if (remaining == 0)
                {
                    all.Add((int[])order.Clone());
                    return;
                }
                for (int i = 0; i < options; i++)
                {
                    int bit = 1 << i;
                    if ((remaining & bit) == 0) continue;
                    order[depth] = i;
                    Enumerate(depth + 1, remaining ^ bit);
                }
            }
            Enumerate(0, (1 << options) - 1);
            orders = all.ToArray();
        }

        private KLEPChoiceModel(int options, int[][] survivors)
        {
            Options = options;
            orders = survivors;
        }

        private void ValidateMenu(int menu, string name)
        {
            if (menu <= 0 || menu >= (1 << Options)) throw new ArgumentOutOfRangeException(name);
        }

        private static int FirstOffered(int[] order, int menu)
        {
            foreach (int option in order)
                if ((menu & (1 << option)) != 0) return option;
            throw new InvalidOperationException("No ranked option in menu.");
        }

        /// <summary>Retain exactly the rankings where the witnessed winner beats every offered rival.</summary>
        public KLEPChoiceModel Observe(int menu, int winner)
        {
            ValidateMenu(menu, nameof(menu));
            if (winner < 0 || winner >= Options || (menu & (1 << winner)) == 0)
                throw new ArgumentOutOfRangeException(nameof(winner));
            var kept = new List<int[]>();
            foreach (int[] order in orders)
                if (FirstOffered(order, menu) == winner) kept.Add(order);
            return new KLEPChoiceModel(Options, kept.ToArray());
        }

        /// <summary>Counts by option. All zeros indicate inconsistent observations.</summary>
        public int[] Forecast(int menu)
        {
            ValidateMenu(menu, nameof(menu));
            var counts = new int[Options];
            foreach (int[] order in orders) counts[FirstOffered(order, menu)]++;
            return counts;
        }

        /// <summary>
        /// Price seeing the winner of observationMenu before committing to work on targetMenu.
        /// Supply one row per available job, including any outside work, and one finite payoff
        /// per option in that row. Exact ties favor the first row. Branches include only possible
        /// observations. A contradictory history has no probability distribution to price.
        /// </summary>
        public KLEPChoiceQuote Quote(int observationMenu, int targetMenu, double[][] pay)
        {
            ValidateMenu(observationMenu, nameof(observationMenu));
            ValidateMenu(targetMenu, nameof(targetMenu));
            ValidatePay(pay, Options);
            if (Count == 0) throw new InvalidOperationException("No ranking fits the observations.");

            var targets = new int[Options];
            var observations = new int[Options];
            var joint = new int[Options][];
            for (int i = 0; i < Options; i++) joint[i] = new int[Options];
            foreach (int[] order in orders)
            {
                int seen = FirstOffered(order, observationMenu);
                int target = FirstOffered(order, targetMenu);
                targets[target]++;
                observations[seen]++;
                joint[seen][target]++;
            }

            int fixedJob = Best(pay, targets, Count, out double fixedValue);
            var branches = new List<KLEPChoiceBranch>();
            var values = new double[Options];
            bool improves = false;
            for (int i = 0; i < Options; i++)
            {
                int count = observations[i];
                if (count == 0) continue;
                int job = Best(pay, joint[i], count, out values[i]);
                if (values[i] > Mean(pay[fixedJob], joint[i], count)) improves = true;
                branches.Add(new KLEPChoiceBranch(i, count, joint[i], job, values[i]));
            }
            // If a single job is optimal in every branch, averaging twice could invent a tiny gain.
            double contingent = improves ? Math.Max(fixedValue, Mean(values, observations, Count)) : fixedValue;
            return new KLEPChoiceQuote(fixedJob, fixedValue, contingent, targets, branches);
        }

        internal static void ValidatePay(double[][] pay, int options)
        {
            if (pay == null) throw new ArgumentNullException(nameof(pay));
            if (pay.Length == 0) throw new ArgumentException("Supply at least one job.", nameof(pay));
            foreach (double[] row in pay)
            {
                if (row == null || row.Length != options)
                    throw new ArgumentException("Supply a payoff for each option.", nameof(pay));
                foreach (double value in row)
                    if (double.IsNaN(value) || double.IsInfinity(value))
                        throw new ArgumentException("Payoffs must be finite.", nameof(pay));
            }
        }

        internal static int Best(double[][] pay, int[] counts, int total, out double value)
        {
            int job = 0;
            value = Mean(pay[0], counts, total);
            for (int j = 1; j < pay.Length; j++)
            {
                double candidate = Mean(pay[j], counts, total);
                if (candidate <= value) continue;
                value = candidate;
                job = j;
            }
            return job;
        }

        internal static double Mean(double[] pay, int[] counts, int total)
        {
            double sum = 0;
            for (int i = 0; i < counts.Length; i++) sum += pay[i] * counts[i];
            if (!double.IsInfinity(sum) && !double.IsNaN(sum)) return sum / total;
            // A finite mean can have a weighted sum outside the floating-point range.
            double scale = 0;
            for (int i = 0; i < counts.Length; i++)
                if (counts[i] != 0) scale = Math.Max(scale, Math.Abs(pay[i]));
            sum = 0;
            for (int i = 0; i < counts.Length; i++)
                if (counts[i] != 0) sum += (pay[i] / scale) * counts[i];
            return (sum / total) * scale;
        }
    }
}
