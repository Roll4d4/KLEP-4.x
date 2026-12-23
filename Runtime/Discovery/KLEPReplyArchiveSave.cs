using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Discovery
{
    // Stored with the character's identity and checksum. Persist observations,
    // never delegates, active Keys, scores supplied by a host or a live execution.
    public sealed partial class KLEPReplyArchive
    {
        internal static void ValidateFrame(QuestionFrame frame)
        {
            int remaining = 4096;
            foreach (var pair in frame.Keys)
            {
                remaining -= Encoding.UTF8.GetByteCount(pair.Key) + 8;
                foreach (var item in pair.Value.Fields)
                {
                    remaining -= Encoding.UTF8.GetByteCount(item.Name) + 10;
                    if (item.Value.TryGetText(out string text)) remaining -= Encoding.UTF8.GetByteCount(text);
                    if (remaining < 0) break;
                }
                if (remaining < 0) throw new ArgumentException("Reply frame exceeds the observation budget.");
            }
        }

        internal static void WriteCases(BinaryWriter w, IReadOnlyList<QuestionFrame[]> paths,
            IReadOnlyList<KLEPEmotionVector> positions)
        {
            w.Write(paths.Count);
            for (int i = 0; i < paths.Count; i++)
            {
                foreach (var frame in paths[i])
                {
                    w.Write(frame.Keys.Count);
                    foreach (var pair in frame.Keys.OrderBy(p => p.Key, StringComparer.Ordinal))
                    {
                        w.Write(pair.Key);
                        MemoryCodec.WritePayload(w, pair.Value);
                    }
                }
                w.Write(positions[i].X);
                w.Write(positions[i].Y);
            }
        }

        internal static void ReadCases(BinaryReader r, int steps, List<QuestionFrame[]> paths,
            List<KLEPEmotionVector> positions)
        {
            int count = MemoryCodec.ReadCount(r);
            if (count > KLEPReplyStudy.MaxCases) throw new InvalidDataException("Too many reply cases.");
            for (int i = 0; i < count; i++)
            {
                var path = new QuestionFrame[steps];
                for (int j = 0; j < steps; j++)
                {
                    int n = MemoryCodec.ReadCount(r);
                    if (n > 512) throw new InvalidDataException("Invalid reply frame.");
                    var keys = new Dictionary<string, KLEPKeyPayload>(StringComparer.Ordinal);
                    for (int k = 0; k < n; k++)
                    {
                        string id = r.ReadString();
                        if (string.IsNullOrEmpty(id) || !keys.TryAdd(id, MemoryCodec.ReadPayload(r)))
                            throw new InvalidDataException("Invalid reply Key.");
                    }
                    path[j] = new QuestionFrame(keys);
                    ValidateFrame(path[j]);
                }
                paths.Add(path);
                positions.Add(new KLEPEmotionVector(r.ReadSingle(), r.ReadSingle()));
            }
        }

        internal void Write(BinaryWriter w)
        {
            EnsureWritable();
            if (pending != null) throw new InvalidOperationException("Settle or cancel the archive prediction before saving.");
            w.Write(StreamId);
            w.Write(Steps);
            w.Write(InitialSamples);
            w.Write(fields.Length);
            foreach (string name in fields) w.Write(name);
            w.Write(generation);
            if (review == null)
            {
                WriteCases(w, initial, labels);
                return;
            }
            review.WriteArchive(w);
            previous?.WriteFit(w);
            w.Write(examples.Count);
            foreach (var e in examples) { w.Write((byte)e.Bits); w.Write(e.Older); }
        }

        internal void Read(BinaryReader r)
        {
            if (r.ReadString() != StreamId || r.ReadInt32() != Steps || r.ReadInt32() != InitialSamples ||
                r.ReadInt32() != fields.Length || fields.Any(name => r.ReadString() != name))
                throw new InvalidDataException("Reply archive schema mismatch.");
            generation = r.ReadInt64();
            if (generation < 0 || generation == long.MaxValue) throw new InvalidDataException("Invalid reply generation.");
            try
            {
                if (generation == 0)
                {
                    ReadCases(r, Steps, initial, labels);
                    if (initial.Count >= InitialSamples) throw new InvalidDataException("Invalid initial reply count.");
                    return;
                }
                review = KLEPReplyReview.ReadArchive(r, Steps);
                if (generation > 1) previous = KLEPReplyStudy.ReadFit(r, Steps);
                int count = MemoryCodec.ReadCount(r);
                if (count > ComparisonCapacity || (previous == null && count != 0))
                    throw new InvalidDataException("Invalid comparison count.");
                for (int i = 0; i < count; i++)
                {
                    int reading = r.ReadByte();
                    if (reading >= (1 << fields.Length)) throw new InvalidDataException("Unknown context field.");
                    examples.Enqueue((reading, MemoryCodec.ReadFlag(r)));
                }
                FindField();
            }
            catch (ArgumentException e) { throw new InvalidDataException("Invalid saved observations.", e); }
        }
    }

    public sealed partial class KLEPReplyStudy
    {
        internal void WriteFit(BinaryWriter w) => KLEPReplyArchive.WriteCases(w, Records, positions);

        internal static KLEPReplyStudy ReadFit(BinaryReader r, int steps)
        {
            var paths = new List<QuestionFrame[]>();
            var labels = new List<KLEPEmotionVector>();
            KLEPReplyArchive.ReadCases(r, steps, paths, labels);
            if (paths.Count < MinCases) throw new InvalidDataException("Insufficient reply examples.");
            var model = new KLEPReplyStudy(paths, labels.ToArray(), true);
            if (model.Rivals != 1 || !model.AllGroupsSupported)
                throw new InvalidDataException("No unique supported reply model.");
            return model;
        }
    }

    public sealed partial class KLEPReplyReview
    {
        internal void CancelArchivePrediction() => pending = null;

        internal void WriteArchive(BinaryWriter w)
        {
            Current.WriteFit(w);
            w.Write(balance);
            KLEPReplyArchive.WriteCases(w, evidence, outcomes);
        }

        internal static KLEPReplyReview ReadArchive(BinaryReader r, int steps)
        {
            var result = new KLEPReplyReview(KLEPReplyStudy.ReadFit(r, steps), true) { balance = r.ReadInt32() };
            KLEPReplyArchive.ReadCases(r, steps, result.evidence, result.outcomes);
            if (result.balance < 0 || result.balance > result.Evidence || (result.balance == 0 && result.Reviewing))
                throw new InvalidDataException("Invalid review balance.");
            if (result.Evidence >= KLEPReplyStudy.MinCases)
                result.alternative = new KLEPReplyStudy(result.evidence, result.outcomes.ToArray(), true);
            return result;
        }
    }
}
