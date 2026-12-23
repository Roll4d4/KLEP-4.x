using System;
using System.Collections.Generic;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Desire
{
    // The forecaster has no reference to a source, seed, clock or plan.
    // Eight prior readings plus two blocks of four fit the default memory ring.
    public sealed class KLEPBinaryForecast
    {
        public const int Window = 4;
        private const int Training = 8;
        private readonly int context;
        public float Prediction { get; private set; }
        public float? OlderError { get; private set; }
        public float? RecentError { get; private set; }
        public float? Gain => OlderError - RecentError;

        public KLEPBinaryForecast(int context)
        {
            if (context < 1 || context > 2) throw new ArgumentOutOfRangeException(nameof(context));
            this.context = context;
        }

        // Predict bit t using only transitions wholly inside the preceding
        // training window. Unseen antecedents start at even odds.
        private float Predict(bool[] bits, int t)
        {
            int seen = 0, ones = 0;
            for (int i = Math.Max(0, t - Training) + context; i < t; i++)
            {
                bool match = true;
                for (int k = 1; k <= context; k++)
                    if (bits[i - k] != bits[t - k]) { match = false; break; }
                if (!match) continue;
                seen++;
                if (bits[i]) ones++;
            }
            return seen == 0 ? .5f : (float)ones / seen;
        }

        private float Error(bool[] bits, int end)
        {
            double total = 0;
            for (int i = end - Window; i < end; i++)
            {
                double difference = Predict(bits, i) - (bits[i] ? 1d : 0d);
                total += difference * difference;
            }
            return (float)(total / Window);
        }

        public float? Measure(IReadOnlyList<MemoryEpisode> prior)
        {
            // Reconstruct the predictions we could make at each observation,
            // without letting the reading being graded leak into its forecast.
            var bits = new bool[Math.Min(Training + 2 * Window, prior.Count)];
            for (int i = 0; i < bits.Length; i++)
            {
                var episode = prior[prior.Count - bits.Length + i];
                if (episode.Outputs.Count != 1 || !episode.Outputs[0].Payload.TryGetBoolean("bit", out bits[i]))
                    throw new InvalidOperationException("Expected one measured bit per completed observation.");
            }
            Prediction = Predict(bits, bits.Length);
            OlderError = RecentError = null;
            if (bits.Length >= 2 * Window)
            {
                OlderError = Error(bits, bits.Length - Window);
                RecentError = Error(bits, bits.Length);
            }
            return Gain;
        }
    }
}
