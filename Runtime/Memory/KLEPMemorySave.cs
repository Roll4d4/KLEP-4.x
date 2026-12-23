using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Memory
{
    public sealed partial class MemoryCluster
    {
        internal void WriteTo(BinaryWriter w)
        {
            w.Write(Created);
            w.Write(Count);
            w.Write(Heat);
            w.Write(Strongest.Tick);
            w.Write(samples.Count);
            foreach (var e in samples) w.Write(e.Tick);
            w.Write(hits.Count);
            foreach (var hit in hits.OrderBy(p => p.Key.Item1).ThenBy(p => p.Key.Item2)
                .ThenBy(p => p.Key.Item3).ThenBy(p => p.Key.Item4, StringComparer.Ordinal))
            {
                w.Write(hit.Key.Item1);
                w.Write((byte)hit.Key.Item2);
                w.Write(hit.Key.Item3.Value);
                w.Write(hit.Key.Item4);
                w.Write(hit.Value);
            }
        }

        internal static MemoryCluster ReadFrom(BinaryReader r, Func<MemoryEpisode> readReference, long tick)
        {
            var c = new MemoryCluster(r.ReadInt64())
            {
                Count = r.ReadInt64(), Heat = r.ReadSingle(), Strongest = readReference()
            };
            int size = MemoryCodec.ReadCount(r);
            if (c.Created <= 0 || c.Created > tick || c.Count < 1 || size != Math.Min(32L, c.Count) ||
                !(c.Heat >= 0f && c.Heat <= 10f)) throw new InvalidDataException("Invalid memory cluster.");
            for (int i = 0; i < size; i++)
            {
                c.Latest = readReference();
                if (!c.Latest.Matches(c.Strongest)) throw new InvalidDataException("Invalid episode reference.");
                c.samples.Enqueue(c.Latest);
            }
            for (int left = MemoryCodec.ReadCount(r); left > 0; left--)
            {
                bool output = r.ReadBoolean();
                var scope = (KLEPKeyScope)r.ReadByte();
                var key = new KLEPKeyId(r.ReadString());
                string field = r.ReadString();
                long count = r.ReadInt64();
                if (!Enum.IsDefined(typeof(KLEPKeyScope), scope) || count <= 0 || count > c.Count ||
                    !c.hits.TryAdd((output, scope, key, field), count))
                    throw new InvalidDataException("Invalid cluster property count.");
            }
            return c;
        }
    }

    public sealed partial class KLEPMemory
    {
        internal void WriteLearning(BinaryWriter w)
        {
            if (runStart != null) throw new InvalidOperationException("Finish the active run before saving learning.");
            w.Write(Tick);
            w.Write(Capacity);
            w.Write(repetitions);
            w.Write(freshTicks);
            w.Write(swingThreshold);
            w.Write(cooling);
            w.Write(Target);
            w.Write(PartialRecallEnabled);
            w.Write(QuestionSynthesisEnabled);

            // The ring, long-term samples and strongest reference can share
            // one episode. Serialize each originating decision exactly once.
            var episodes = Enumerable.Range(0, RecentCount).Select(Recent)
                .Concat(archive.SelectMany(c => c.Samples.Append(c.Strongest)))
                .Concat(pending.Select(p => p.Delivery)).Distinct().OrderBy(e => e.Tick).ToArray();
            w.Write(episodes.Length);
            foreach (var e in episodes)
            {
                w.Write(e.Tick);
                w.Write(e.ObservedAt);
                w.Write(e.Action ?? "");
                w.Write(e.State.HasValue ? (int)e.State.Value : -1);
                MemoryCodec.WriteInputs(w, e.Inputs);
                MemoryCodec.WriteOutputs(w, e.Outputs);
                MemoryCodec.WriteEmotion(w, e.Emotion);
                w.Write(e.Intense);
            }
            w.Write(RecentCount);
            for (int i = RecentCount - 1; i >= 0; --i) w.Write(Recent(i).Tick);
            w.Write(archive.Count);
            foreach (var c in archive) c.WriteTo(w);
            w.Write(pending.Count);
            foreach (var p in pending)
            {
                w.Write(p.Id.ToByteArray());
                w.Write(p.IssuedAt);
                w.Write(p.ExpiresAt);
                MemoryCodec.WriteDefinition(w, p.Result);
            }
        }

        internal void ReadLearning(BinaryReader r, long cycle)
        {
            if (Tick != 0 || r.ReadInt64() != cycle || r.ReadInt32() != Capacity ||
                r.ReadInt32() != repetitions || r.ReadInt32() != freshTicks ||
                r.ReadSingle() != swingThreshold || r.ReadSingle() != cooling)
                throw new InvalidDataException("Incompatible memory clock or retention settings.");
            Tick = cycle;
            Target = r.ReadInt32();
            PartialRecallEnabled = r.ReadBoolean();
            QuestionSynthesisEnabled = r.ReadBoolean();
            var episodes = new Dictionary<long, MemoryEpisode>();
            for (int left = MemoryCodec.ReadCount(r); left > 0; left--)
            {
                long tick = r.ReadInt64(), received = r.ReadInt64();
                string action = r.ReadString();
                int state = r.ReadInt32();
                if (tick <= 0 || tick > received || received > Tick ||
                    (state != -1 && !Enum.IsDefined(typeof(KLEPExecutableState), state)))
                    throw new InvalidDataException("Invalid decision in memory.");
                var episode = new MemoryEpisode(tick, received, action.Length == 0 ? null : action,
                    state == -1 ? (KLEPExecutableState?)null : (KLEPExecutableState)state,
                    MemoryCodec.ReadInputs(r), MemoryCodec.ReadOutputs(r), MemoryCodec.ReadEmotion(r), r.ReadBoolean());
                if (!episodes.TryAdd(tick, episode)) throw new InvalidDataException("Duplicate memory decision.");
            }
            MemoryEpisode Reference() => episodes.TryGetValue(r.ReadInt64(), out var e)
                ? e : throw new InvalidDataException("Unknown memory decision.");
            RecentCount = MemoryCodec.ReadCount(r);
            if (RecentCount > Capacity) throw new InvalidDataException("Invalid short-term count.");
            for (int i = 0; i < RecentCount; i++) ring[i] = Reference();
            cursor = RecentCount % Capacity;
            for (int left = MemoryCodec.ReadCount(r); left > 0; left--)
                archive.Add(MemoryCluster.ReadFrom(r, Reference, Tick));
            var ids = new HashSet<Guid>();
            var decisions = new HashSet<long>();
            for (int left = MemoryCodec.ReadCount(r); left > 0; left--)
            {
                var id = new Guid(r.ReadBytes(16));
                var original = Reference();
                long expires = r.ReadInt64();
                var result = MemoryCodec.ReadDefinition(r);
                if (id == Guid.Empty || !ids.Add(id) || !decisions.Add(original.Tick) || expires <= Tick ||
                    original.State != KLEPExecutableState.Succeeded || !delayed.TryGetValue(original.Action, out var rule) ||
                    rule.result.Id != result.Id || rule.result.Scope != result.Scope)
                    throw new InvalidDataException("Invalid or incompatible delayed consequence.");
                pending.Add(new KLEPPendingConsequence(id, original, result, expires));
            }
        }
    }
}
