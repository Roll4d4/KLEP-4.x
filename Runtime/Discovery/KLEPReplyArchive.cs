using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;
using Roll4d4.Klep.Emotion;

namespace Roll4d4.Klep
{
    public sealed partial class KLEPCharacter
    {
        public KLEPReplyArchive ReplyArchive { get; private set; }

        /// <summary>Opt in to one private stream of comparable measured replies.
        /// Configure the same schema in the character factory on restore.</summary>
        public KLEPReplyArchive ConfigureReplyArchive(string streamId, int steps, int initialSamples,
            params string[] contextFields)
        {
            Neuron.EnsureActive();
            if (stepping || Agent.IsEvaluatingDecision || ReplyArchive != null)
                throw new InvalidOperationException("Configure one reply archive between decisions.");
            return ReplyArchive = new KLEPReplyArchive(this, streamId, steps, initialSamples, contextFields);
        }
    }
}

namespace Roll4d4.Klep.Discovery
{
    public enum KLEPReplySource { Unavailable, Current, Previous }

    /// <summary>A prospective estimate. No change to eligibility, score or learning.</summary>
    public sealed class KLEPReplyEstimate
    {
        internal KLEPReplyEstimate(long id, KLEPReplySource source, KLEPEmotionVector position,
            string field, bool? previousWhen)
        {
            ModelId = id;
            Source = source;
            Position = position;
            Field = field;
            PreviousWhen = previousWhen;
        }

        public long ModelId { get; }
        public KLEPReplySource Source { get; }
        public bool Abstained => Source == KLEPReplySource.Unavailable;
        public KLEPEmotionVector Position { get; }
        /// <summary>Unique supported Boolean field, or null if no unique rule is supported.</summary>
        public string Field { get; }
        public bool? PreviousWhen { get; }
    }

    /// <summary>One current fit, its immediate predecessor and a bounded record of
    /// which forecast was closer on actual replies. Uses fixed two-contrast review.</summary>
    public sealed partial class KLEPReplyArchive
    {
        public const int ComparisonCapacity = 64;
        private readonly KLEPCharacter owner;
        private readonly string[] fields;
        private readonly List<QuestionFrame[]> initial = new List<QuestionFrame[]>();
        private readonly List<KLEPEmotionVector> labels = new List<KLEPEmotionVector>();
        private readonly Queue<(int Bits, bool Older)> examples = new Queue<(int, bool)>();
        private KLEPReplyReview review;
        private KLEPReplyStudy previous;
        private long generation;
        private int field = -1;
        private bool previousWhen;
        private KLEPReplyEstimate pending;
        private KLEPKeySnapshot[] pendingPath;
        private int? bits;
        private KLEPEmotionVector activePosition, oldPosition;
        private bool comparable;

        internal KLEPReplyArchive(KLEPCharacter owner, string stream, int steps, int samples, string[] names)
        {
            if (!ValidName(stream)) throw new ArgumentException("Specify a short, versioned stream ID.", nameof(stream));
            if (steps < 1 || steps > 8) throw new ArgumentOutOfRangeException(nameof(steps));
            if (samples < KLEPReplyStudy.MinCases || samples > KLEPReplyStudy.MaxCases)
                throw new ArgumentOutOfRangeException(nameof(samples));
            if (names == null || names.Length < 1 || names.Length > 8 ||
                names.Any(n => !ValidName(n)) || names.Distinct(StringComparer.Ordinal).Count() != names.Length)
                throw new ArgumentException("Supply one to eight distinct Boolean context field names.", nameof(names));
            this.owner = owner;
            StreamId = stream;
            Steps = steps;
            InitialSamples = samples;
            fields = names.OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }

        private static bool ValidName(string name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 128;
        public string StreamId { get; }
        public int Steps { get; }
        public int InitialSamples { get; }
        public int ComparisonCount => examples.Count;
        public int ReviewEvidence => review?.Evidence ?? 0;
        public bool AwaitingReply => pending != null;
        public long CurrentId => generation;
        public long PreviousId => previous == null ? 0 : generation - 1;
        internal bool Empty => generation == 0 && initial.Count == 0 && pending == null;

        private void EnsureWritable()
        {
            owner.Neuron.EnsureActive();
            if (owner.IsStepping || owner.Agent.IsEvaluatingDecision)
                throw new InvalidOperationException("Record replies between completed decisions.");
        }

        /// <summary>Optionally initialize an empty archive from the owner's current
        /// forecast for the action named by StreamId. Never import another actor's fit.</summary>
        public bool TryStartFromMemory()
        {
            EnsureWritable();
            if (!Empty) throw new InvalidOperationException("The archive already has a history.");
            var forecast = owner.Forecasts.FirstOrDefault(f => f.Action == StreamId);
            var fit = forecast == null ? null : KLEPReplyStudy.From(owner.Memory, forecast, true);
            if (fit == null || fit.Steps != Steps || fit.Samples < InitialSamples ||
                fit.Rivals != 1 || !fit.AllGroupsSupported) return false;
            foreach (var path in fit.Records)
                foreach (var frame in path) ValidateFrame(frame);
            review = new KLEPReplyReview(fit, true);
            generation = 1;
            return true;
        }

        private int? ReadBits(KLEPKeyPayload context)
        {
            if (context == null) return null;
            int result = 0;
            for (int i = 0; i < fields.Length; i++)
            {
                if (!context.TryGetBoolean(fields[i], out bool value)) return null;
                if (value) result |= 1 << i;
            }
            return result;
        }

        // A field must separate both winners without an exception. Correlated
        // fields leave the choice unresolved until the individual sees a contrast.
        private void FindField()
        {
            field = -1;
            for (int i = 0; i < fields.Length; i++)
            {
                int yes = 0, correct = 0;
                foreach (var sample in examples)
                {
                    bool on = (sample.Bits & (1 << i)) != 0;
                    if (on) yes++;
                    if (on == sample.Older) correct++;
                }
                if (yes < 2 || examples.Count - yes < 2 || (correct != 0 && correct != examples.Count)) continue;
                if (field >= 0) { field = -1; return; }
                field = i;
                previousWhen = correct != 0;
            }
        }

        /// <summary>Read without committing. Missing context or ambiguous support
        /// leaves the current fit in charge. A prior alone cannot supply a bid.</summary>
        public KLEPReplyEstimate Quote(IReadOnlyList<KLEPKeySnapshot> path, KLEPKeyPayload context = null)
        {
            owner.Neuron.EnsureActive();
            if (path == null || path.Count != Steps || path.Any(p => p == null))
                throw new ArgumentException("Supply the full observed path.", nameof(path));
            string name = field < 0 ? null : fields[field];
            bool? when = field < 0 ? (bool?)null : previousWhen;
            int? observed = ReadBits(context);
            if (name != null && observed.HasValue && ((observed.Value & (1 << field)) != 0) == previousWhen)
            {
                var old = previous.Predict(path, out bool missing);
                if (!missing) return new KLEPReplyEstimate(PreviousId, KLEPReplySource.Previous, old, name, when);
            }
            if (review != null)
            {
                var current = review.Current.Predict(path, out bool missing);
                if (!missing) return new KLEPReplyEstimate(CurrentId, KLEPReplySource.Current, current, name, when);
            }
            return new KLEPReplyEstimate(0, KLEPReplySource.Unavailable, KLEPEmotionVector.Zero, name, when);
        }

        /// <summary>Commit only the chosen opportunity, before its measured reply is known.
        /// Finish with Settle or Cancel using exactly this estimate.</summary>
        public KLEPReplyEstimate Begin(IReadOnlyList<KLEPKeySnapshot> path, KLEPKeyPayload context = null)
        {
            EnsureWritable();
            if (pending != null) throw new InvalidOperationException("Finish the pending reply first.");
            var estimate = Quote(path, context);
            foreach (var step in path) ValidateFrame(KLEPReplyStudy.Frame(step));
            pendingPath = path.ToArray();
            bits = ReadBits(context);
            comparable = false;
            if (review != null)
            {
                activePosition = review.Predict(pendingPath, out bool missing);
                if (!missing && previous != null && bits.HasValue)
                {
                    oldPosition = previous.Predict(pendingPath, out bool oldMissing);
                    comparable = !oldMissing;
                }
            }
            return pending = estimate;
        }

        private void RequirePending(KLEPReplyEstimate estimate)
        {
            EnsureWritable();
            if (estimate == null || !ReferenceEquals(pending, estimate))
                throw new InvalidOperationException("Expected this individual's outstanding reply.");
        }

        public void Cancel(KLEPReplyEstimate estimate)
        {
            RequirePending(estimate);
            review?.CancelArchivePrediction();
            pending = null;
            pendingPath = null;
        }

        /// <summary>Supply a personally observed position. Null result during initial fitting.
        /// A retrieved model can guide a choice without replacing the current explanation.</summary>
        public KLEPReviewResult? Settle(KLEPReplyEstimate estimate, KLEPEmotionVector actual)
        {
            RequirePending(estimate);
            var path = pendingPath;
            pendingPath = null;
            pending = null;
            if (review == null)
            {
                initial.Add(path.Select(KLEPReplyStudy.Frame).ToArray());
                labels.Add(actual);
                if (initial.Count == InitialSamples)
                {
                    var fit = new KLEPReplyStudy(initial, labels.ToArray(), true);
                    if (fit.Rivals == 1 && fit.AllGroupsSupported)
                    {
                        review = new KLEPReplyReview(fit, true);
                        generation = 1;
                        initial.Clear();
                        labels.Clear();
                    }
                    else { initial.RemoveAt(0); labels.RemoveAt(0); }
                }
                return null;
            }
            var earlier = review.Current;
            var result = review.Settle(actual);
            if (result == KLEPReviewResult.Revised)
            {
                previous = earlier;
                generation = checked(generation + 1);
                examples.Clear();
                field = -1;
            }
            else if (comparable)
            {
                float difference = activePosition.DistanceTo(actual) - oldPosition.DistanceTo(actual);
                if (Math.Abs(difference) > .00001f)
                {
                    if (examples.Count == ComparisonCapacity) examples.Dequeue();
                    examples.Enqueue((bits.Value, difference > 0));
                    FindField();
                }
            }
            return result;
        }
    }
}
