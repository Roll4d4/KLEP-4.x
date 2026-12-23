using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Discovery
{
    /// <summary>
    /// Personal evidence for one method on one subject. The host supplies
    /// nondecreasing, observable revisions of the circumstances being tested.
    /// A revision can contain many measurements of the same underlying condition.
    /// </summary>
    public sealed class KLEPInquiryEvidence
    {
        private static readonly Func<MemoryEpisode, bool, float> FullWeight = (_, __) => 1f;
        private int current = -1, sampled = -1;
        private bool informative;
        private KLEPInquiryAnalogy compared;
        private int supporting, examples;
        public int Changes { get; private set; }
        public int Span { get; private set; }
        public float Rate => Changes / (1f + Span);
        // Freeze the counts at the time of comparison. Later successes must
        // not retroactively strengthen a sighting, even across save/load.
        public float Inference => supporting / (1f + examples);

        private void Advance(int revision)
        {
            if (revision < 0 || revision < current) throw new ArgumentOutOfRangeException(nameof(revision));
            if (current == revision) return;
            current = revision;
            supporting = examples = 0;
            compared = null;
        }

        /// <summary>Call on the actual result, even when its eventual value is still pending.
        /// Only the first measurement per revision contributes to the change rate.
        /// A gap between samples establishes at most one change.</summary>
        public void Observe(int revision, bool informative)
        {
            Advance(revision);
            if (!informative) supporting = 0;
            if (sampled == revision) return;
            if (sampled >= 0)
            {
                Span += revision - sampled;
                if (this.informative != informative) Changes++;
            }
            sampled = revision;
            this.informative = informative;
        }

        internal bool Compare(int revision, KLEPInquiryAnalogy model)
        {
            Advance(revision);
            // Replaying one indirect outcome cannot override direct disconfirmation.
            if (compared != null || model == null || model.Supporting == 0) return false;
            compared = model;
            supporting = model.Supporting;
            examples = model.Examples;
            return true;
        }

        internal void WriteLearning(BinaryWriter w, IReadOnlyDictionary<KLEPInquiryAnalogy, string> ids)
        {
            w.Write(current);
            w.Write(sampled);
            w.Write(informative);
            w.Write(Changes);
            w.Write(Span);
            w.Write(compared != null);
            if (compared == null) return;
            if (!ids.TryGetValue(compared, out string id))
                throw new InvalidOperationException("Register the active comparison before saving evidence.");
            w.Write(id);
            w.Write(supporting);
            w.Write(examples);
        }

        internal void ReadLearning(BinaryReader r, IReadOnlyDictionary<string, KLEPInquiryAnalogy> models)
        {
            if (current != -1) throw new InvalidDataException("Evidence requires a fresh method.");
            current = r.ReadInt32();
            sampled = r.ReadInt32();
            informative = MemoryCodec.ReadFlag(r);
            Changes = r.ReadInt32();
            Span = r.ReadInt32();
            if (sampled < -1 || current < sampled || Changes < 0 || Changes > Span ||
                Span > Math.Max(0, sampled) || (sampled < 0 && informative))
                throw new InvalidDataException("Invalid inquiry observations.");
            if (!MemoryCodec.ReadFlag(r)) return;
            if (!models.TryGetValue(r.ReadString(), out compared))
                throw new InvalidDataException("Unknown comparison.");
            supporting = r.ReadInt32();
            examples = r.ReadInt32();
            if (current < 0 || examples < 1 || examples > compared.Examples ||
                supporting < 0 || supporting > examples || supporting > compared.Supporting ||
                compared.Supporting == 0 || (supporting == 0 && sampled != current) ||
                (supporting > 0 && examples - supporting > compared.Examples - compared.Supporting))
                throw new InvalidDataException("Invalid comparison history.");
        }

        public float Retention(int age) => Retention(age, Rate);

        private static float Retention(int age, float rate)
        {
            if (age < 0) throw new ArgumentOutOfRangeException(nameof(age));
            return (float)Math.Pow(1f - rate, age);
        }

        /// <summary>Pass the returned function to Method.Quote as yieldWeight.
        /// Supply the original measurement revision to enable aging. Without a
        /// selector, only indirect evidence discounts prior inconclusive results.
        /// This snapshots the weights and leaves receipts and earned value intact.</summary>
        public Func<MemoryEpisode, bool, float> Weights(int revision,
            Func<MemoryEpisode, int> originalRevision = null)
        {
            Advance(revision);
            float rate = Rate, inference = Inference;
            if (inference == 0f && (rate == 0f || originalRevision == null)) return FullWeight;
            return (episode, useful) =>
            {
                float weight = useful ? 1f : 1f - inference;
                if (rate == 0f || originalRevision == null) return weight;
                int original = originalRevision(episode);
                if (original < 0 || original > revision) throw new ArgumentOutOfRangeException(nameof(originalRevision));
                return weight * Retention(revision - original, rate);
            };
        }
    }

    /// <summary>One individual's evidence linking a class of outcomes to comparable
    /// methods. Use a separate instance for each comparison. The host identifies
    /// which outcomes match and which visible circumstances break the analogy.</summary>
    public sealed class KLEPInquiryAnalogy
    {
        private readonly KLEPInquiryPortfolio portfolio;
        private readonly Dictionary<KLEPInquiryPortfolio.Method, int> lastUse =
            new Dictionary<KLEPInquiryPortfolio.Method, int>();

        public KLEPInquiryAnalogy(KLEPInquiryPortfolio portfolio) =>
            this.portfolio = portfolio ?? throw new ArgumentNullException(nameof(portfolio));

        public int Examples { get; private set; }
        public int Supporting { get; private set; }
        public float Support => Supporting / (1f + Examples);
        internal bool BelongsTo(KLEPInquiryPortfolio owner) => owner == portfolio;

        /// <summary>Count a successful outcome once per local method and revision.
        /// Set supported when the individual's own evidence implicates this method.
        /// An alternative explanation contributes one counterexample.</summary>
        public bool RecordUse(KLEPInquiryPortfolio.Method method, int revision, bool supported)
        {
            portfolio.RequireOwn(method);
            if (revision < 0) throw new ArgumentOutOfRangeException(nameof(revision));
            if (lastUse.TryGetValue(method, out int prior) && revision <= prior) return false;
            lastUse[method] = revision;
            Examples = checked(Examples + 1);
            if (supported) Supporting++;
            return true;
        }

        /// <summary>Compare a visible outcome to prior local examples. A match
        /// weakens old misses for the current revision. It grants no observation
        /// of the hidden inputs and issues no action or reward.</summary>
        public bool Observe(KLEPInquiryPortfolio.Method method, KLEPKeyValue subject, int revision,
            KLEPKeyValue observedSubject, int observedRevision, bool sameOutcome, bool alternativeVisible)
        {
            portfolio.RequireOwn(method);
            bool comparable = subject.Kind != KLEPKeyValueKind.None && subject.Equals(observedSubject) &&
                revision == observedRevision && sameOutcome && !alternativeVisible;
            return method.Evidence.Compare(revision, comparable ? this : null);
        }

        internal void WriteLearning(BinaryWriter w)
        {
            w.Write(Examples);
            w.Write(Supporting);
            w.Write(lastUse.Count);
            foreach (var use in lastUse.OrderBy(p => p.Key.StableId, StringComparer.Ordinal))
            {
                w.Write(use.Key.StableId);
                w.Write(use.Value);
            }
        }

        internal void ReadLearning(BinaryReader r, IReadOnlyDictionary<string, KLEPInquiryPortfolio.Method> methods)
        {
            if (lastUse.Count != 0) throw new InvalidDataException("Comparison requires a fresh history.");
            Examples = r.ReadInt32();
            Supporting = r.ReadInt32();
            int count = MemoryCodec.ReadCount(r);
            if (Supporting < 0 || Supporting > Examples || count > methods.Count || count > Examples)
                throw new InvalidDataException("Invalid comparison counts.");
            long maximum = 0;
            for (int i = 0; i < count; i++)
            {
                if (!methods.TryGetValue(r.ReadString(), out var method))
                    throw new InvalidDataException("Unknown method in comparison.");
                int revision = r.ReadInt32();
                if (revision < 0 || !lastUse.TryAdd(method, revision))
                    throw new InvalidDataException("Invalid method revision.");
                maximum += 1L + revision;
            }
            if (Examples > maximum) throw new InvalidDataException("Too many comparison examples.");
        }
    }
}
