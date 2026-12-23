using System;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>
    /// Count paired public forecasts and later outcomes, including incorrect forecasts.
    /// Maintain one table per comparable context and record each settled pair once.
    /// Rebuild from retained evidence when the window changes or the character is restored.
    /// </summary>
    public sealed class KLEPChoiceCalibration
    {
        private readonly int[][] pairs;
        private readonly int[] totals;
        private readonly int minimum;
        private int count;

        public KLEPChoiceCalibration(int signals, int outcomes, int minimumSupport)
        {
            if (signals < 2 || signals > 7) throw new ArgumentOutOfRangeException(nameof(signals));
            if (outcomes < 2 || outcomes > 7) throw new ArgumentOutOfRangeException(nameof(outcomes));
            if (minimumSupport < 1) throw new ArgumentOutOfRangeException(nameof(minimumSupport));
            pairs = new int[signals][];
            for (int i = 0; i < signals; i++) pairs[i] = new int[outcomes];
            totals = new int[outcomes];
            minimum = minimumSupport;
        }

        public int Count => count;

        public void Record(int prediction, int actual)
        {
            if (prediction < 0 || prediction >= pairs.Length) throw new ArgumentOutOfRangeException(nameof(prediction));
            if (actual < 0 || actual >= totals.Length) throw new ArgumentOutOfRangeException(nameof(actual));
            checked { count++; } // Each individual cell is bounded by this total.
            pairs[prediction][actual]++;
            totals[actual]++;
        }

        private static int Sum(int[] row)
        {
            int n = 0;
            foreach (int x in row) n += x;
            return n;
        }

        public bool Supported => Array.TrueForAll(pairs, row => Sum(row) >= minimum);

        public int[] Counts(int prediction)
        {
            if (prediction < 0 || prediction >= pairs.Length) throw new ArgumentOutOfRangeException(nameof(prediction));
            return (int[])pairs[prediction].Clone();
        }

        /// <summary>Expected work pay per job after the observed signal. Null means insufficient evidence.</summary>
        public double[] Forecast(int prediction, double[][] pay)
        {
            if (prediction < 0 || prediction >= pairs.Length) throw new ArgumentOutOfRangeException(nameof(prediction));
            KLEPChoiceModel.ValidatePay(pay, totals.Length);
            if (!Supported) return null;
            var row = pairs[prediction];
            int n = Sum(row);
            return Array.ConvertAll(pay, job => KLEPChoiceModel.Mean(job, row, n));
        }

        /// <summary>Best adaptive pay minus best fixed pay, before price. Null means insufficient evidence.</summary>
        public double? Gain(double[][] pay)
        {
            KLEPChoiceModel.ValidatePay(pay, totals.Length);
            if (!Supported) return null;
            int fixedJob = KLEPChoiceModel.Best(pay, totals, count, out double fixedValue);
            var values = new double[pairs.Length];
            var samples = new int[pairs.Length];
            bool improves = false;
            for (int i = 0; i < pairs.Length; ++i)
            {
                samples[i] = Sum(pairs[i]);
                KLEPChoiceModel.Best(pay, pairs[i], samples[i], out values[i]);
                if (values[i] > KLEPChoiceModel.Mean(pay[fixedJob], pairs[i], samples[i])) improves = true;
            }
            if (!improves) return 0;
            double gain = KLEPChoiceModel.Mean(values, samples, count) - fixedValue;
            if (double.IsInfinity(gain) || double.IsNaN(gain)) throw new OverflowException("Gain exceeds range.");
            return Math.Max(0, gain);
        }
    }
}
