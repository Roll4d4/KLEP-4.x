using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>A frozen comparison of observations made after delivery.
    /// The target is the individual's measured emotional position on receipt.
    /// No live body state, appraisal rules or future observations are inputs.</summary>
    public sealed partial class KLEPReplyStudy
    {
        internal const int MinCases = 4, MaxCases = 32;
        private const int MaxReadings = 32, MaxSteps = 8;
        private const double Tie = 1e-10;

        private sealed class Reading
        {
            internal int Step;
            internal QuestionTerm<bool?> Term;
            internal bool[] Answers;
            internal string Name => $"Step {Step + 1} · {Term.Text}";
        }

        private readonly KLEPEmotionVector[] positions;
        private readonly Reading[] variable;
        private readonly List<Reading[]> best = new List<Reading[]>();
        public int Samples => positions.Length;
        public int Steps { get; }
        public int Candidates { get; private set; }
        public int Rivals => best.Count;
        public bool OverBudget { get; private set; }
        /// <summary>Largest distance to a held-out training reply among the winning fits.</summary>
        public double WorstError { get; private set; }
        internal bool AllGroupsSupported { get; private set; }
        public KLEPEmotionVector Prior { get; }
        public IReadOnlyList<string> Cues => best.Count == 1
            ? best[0].Select(r => r.Name).ToArray() : Array.Empty<string>();

        // Preserve field types and scopes. An ambiguous occurrence has no
        // single reading. Only public inputs from the event enter a frame.
        internal static QuestionFrame Frame(KLEPKeySnapshot snapshot)
        {
            var keys = snapshot.Facts.GroupBy(f => f.Scope + "/" + f.KeyId.Value)
                .Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First().Payload, StringComparer.Ordinal);
            return new QuestionFrame(keys);
        }

        internal static KLEPReplyStudy From(KLEPMemory memory, KLEPChoiceForecast forecast, bool retain = false)
        {
            if (forecast.Horizons.Count == 0) return null;
            var retained = new Dictionary<long, MemoryEpisode>();
            foreach (var cluster in memory.Archive)
                foreach (var episode in cluster.Samples) retained[episode.Tick] = episode;
            for (int i = 0; i < memory.RecentCount; i++)
            {
                var episode = memory.Recent(i);
                retained[episode.Tick] = episode;
            }

            var paths = new List<QuestionFrame[]>();
            var labels = new List<KLEPEmotionVector>();
            for (int i = forecast.Recall.Count - 1; i >= 0 && paths.Count < MaxCases; i--)
            {
                var delay = forecast.Horizons[i].ObservedDelay;
                if (!delay.HasValue) continue;
                // This experiment requires comparable ordered intervals.
                if (delay < 1 || delay > MaxSteps || (paths.Count > 0 && delay != paths[0].Length))
                    return null;
                var reply = forecast.Recall.Outcomes[i].RecalledEpisode;
                var path = new QuestionFrame[(int)delay.Value];
                int step = 0;
                while (step < path.Length && retained.TryGetValue(reply.Tick + step + 1, out var item)
                    && item.ObservedAt == item.Tick)
                    path[step++] = Frame(item.Inputs);
                if (step != path.Length) continue;
                paths.Add(path);
                labels.Add(reply.Emotion.Position);
            }
            return paths.Count < MinCases ? null : new KLEPReplyStudy(paths, labels.ToArray(), retain);
        }

        // Only the opt-in archive keeps training frames to reconstruct an immutable fit.
        // Ordinary studies and C11's parallel reviewers do not retain these frames.
        internal readonly QuestionFrame[][] Records;

        internal KLEPReplyStudy(List<QuestionFrame[]> paths, KLEPEmotionVector[] labels, bool retain = false)
        {
            if (retain) Records = paths.ToArray();
            Steps = paths[0].Length;
            positions = labels;
            Prior = new KLEPEmotionVector(labels.Average(p => p.X), labels.Average(p => p.Y));
            var readings = new List<Reading>();
            for (int step = 0; step < Steps; step++)
            {
                var frames = paths.Select(p => p[step]).ToArray();
                var terms = KLEPQuestionProgram.VariableReadings(frames, out bool over);
                if (over || readings.Count + terms.Length > MaxReadings)
                {
                    OverBudget = true;
                    return;
                }
                foreach (var term in terms)
                    readings.Add(new Reading { Step = step, Term = term,
                        Answers = frames.Select(f => term.Read(f).Value).ToArray() });
            }

            variable = readings.ToArray();
            // Compare a constant, every single reading and every unordered
            // pair by predicting each earlier reply from its peers alone.
            double lowest = double.PositiveInfinity;
            void Consider(params Reading[] model)
            {
                Candidates++;
                double loss = Loss(model, out double worst, out bool complete);
                if (double.IsInfinity(loss)) return;
                if (loss < lowest - Tie)
                {
                    lowest = loss;
                    best.Clear();
                    WorstError = 0;
                    AllGroupsSupported = true;
                }
                if (Math.Abs(loss - lowest) <= Tie && (best.Count == 0 || best[0].Length == model.Length))
                {
                    best.Add(model);
                    WorstError = Math.Max(WorstError, Math.Sqrt(worst));
                    AllGroupsSupported &= complete;
                }
            }
            Consider();
            foreach (var a in readings) Consider(a);
            for (int i = 0; i < readings.Count; i++)
                for (int j = i + 1; j < readings.Count; j++) Consider(readings[i], readings[j]);
        }

        private double Loss(Reading[] model, out double worst, out bool complete)
        {
            worst = 0;
            int groups = 1 << model.Length;
            var n = new int[groups];
            var x = new double[groups];
            var y = new double[groups];
            var cells = new int[Samples];
            for (int i = 0; i < Samples; i++)
            {
                int g = 0;
                foreach (var r in model) g = 2*g + (r.Answers[i] ? 1 : 0);
                cells[i] = g;
                n[g]++;
                x[g] += positions[i].X;
                y[g] += positions[i].Y;
            }
            complete = n.All(count => count >= 2);
            double error = 0;
            for (int i = 0; i < Samples; i++)
            {
                int g = cells[i];
                if (n[g] < 2) return double.PositiveInfinity;
                double dx = (x[g] - positions[i].X) / (n[g] - 1) - positions[i].X;
                double dy = (y[g] - positions[i].Y) / (n[g] - 1) - positions[i].Y;
                double squared = dx*dx + dy*dy;
                worst = Math.Max(worst, squared);
                error += squared;
            }
            return error / Samples;
        }

        // A challenger can fit perfectly when an old question had only one
        // answer in its examples. Check every historically variable question,
        // including those the old fit left out. Missing answers give no support.
        internal bool HasContrasts(List<QuestionFrame[]> paths, int minimum)
        {
            foreach (var r in variable)
            {
                int yes = 0, no = 0;
                foreach (var path in paths)
                {
                    bool? value = r.Term.Read(path[r.Step]);
                    if (value == true) yes++;
                    if (value == false) no++;
                }
                if (yes < minimum || no < minimum) return false;
            }
            return true;
        }

        /// <summary>Supply successive observations since delivery. Unknown future
        /// readings stay unconditioned. Disagreeing models fall back to the prior.</summary>
        public KLEPEmotionVector Predict(IReadOnlyList<KLEPKeySnapshot> observed, out bool abstained)
        {
            if (observed == null) throw new ArgumentNullException(nameof(observed));
            if (observed.Count > Steps) throw new ArgumentOutOfRangeException(nameof(observed));
            var frames = observed.Select(Frame).ToArray();
            abstained = true;
            KLEPEmotionVector? agreed = null;
            foreach (var model in best)
            {
                var compatible = Enumerable.Repeat(true, Samples).ToArray();
                foreach (var r in model)
                {
                    if (r.Step >= frames.Length) continue;
                    bool? answer = r.Term.Read(frames[r.Step]);
                    if (!answer.HasValue) return Prior;
                    for (int i = 0; i < Samples; i++) compatible[i] &= r.Answers[i] == answer.Value;
                }
                int count = 0;
                double x = 0, y = 0;
                for (int i = 0; i < Samples; i++)
                {
                    if (!compatible[i]) continue;
                    x += positions[i].X;
                    y += positions[i].Y;
                    count++;
                }
                if (count == 0) return Prior;
                var prediction = new KLEPEmotionVector((float)(x/count), (float)(y/count));
                if (agreed.HasValue && prediction.DistanceTo(agreed.Value) > .00001f) return Prior;
                agreed = prediction;
            }
            abstained = !agreed.HasValue;
            return agreed ?? Prior;
        }
    }
}

namespace Roll4d4.Klep
{
    using Discovery;

    public sealed partial class KLEPCharacter
    {
        /// <summary>Study completed intervals from the current candidate's
        /// recalled replies. Null means that there is no comparable series.</summary>
        public KLEPReplyStudy StudyReply(string action)
        {
            var forecast = Forecasts.FirstOrDefault(f => f.Action == action);
            return forecast == null ? null : KLEPReplyStudy.From(Memory, forecast);
        }
    }
}
