using System;
using System.Collections.Generic;
using System.IO;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Emotion;

namespace Roll4d4.Klep.Memory
{
    // The enclosing memory save owns the format version and total byte limit.
    // A restored occurrence keeps its identity but has no authority in a live store.
    internal static class MemoryCodec
    {
        internal static int ReadCount(BinaryReader r)
        {
            int count = r.ReadInt32();
            // Every item occupies at least one byte. Grow lists only as actual
            // records arrive, never reserve memory based on an untrusted count.
            var stream = r.BaseStream;
            if (count < 0 || (stream.CanSeek && count > stream.Length - stream.Position))
                throw new InvalidDataException("Invalid memory collection length.");
            return count;
        }

        internal static bool ReadFlag(BinaryReader r) => r.ReadByte() switch
        {
            0 => false,
            1 => true,
            _ => throw new InvalidDataException("Invalid memory flag.")
        };

        internal static void WritePayload(BinaryWriter w, KLEPKeyPayload payload)
        {
            w.Write(payload.Count);
            foreach (var field in payload.Fields)
            {
                w.Write(field.Name);
                var value = field.Value;
                w.Write((byte)value.Kind);
                if (value.TryGetBoolean(out bool flag)) w.Write(flag);
                else if (value.TryGetInteger(out long integer)) w.Write(integer);
                else if (value.TryGetNumber(out double number)) w.Write(number);
                else if (value.TryGetText(out string text)) w.Write(text);
                else throw new InvalidDataException("Unsupported memory property type.");
            }
        }

        internal static KLEPKeyPayload ReadPayload(BinaryReader r)
        {
            int count = ReadCount(r);
            if (count == 0) return KLEPKeyPayload.Empty;
            var fields = new Dictionary<string, KLEPKeyValue>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                string name = r.ReadString();
                var value = (KLEPKeyValueKind)r.ReadByte() switch
                {
                    KLEPKeyValueKind.Boolean => KLEPKeyValue.FromBoolean(ReadFlag(r)),
                    KLEPKeyValueKind.Integer => KLEPKeyValue.FromInteger(r.ReadInt64()),
                    KLEPKeyValueKind.Number => KLEPKeyValue.FromNumber(r.ReadDouble()),
                    KLEPKeyValueKind.Text => KLEPKeyValue.FromText(r.ReadString()),
                    _ => throw new InvalidDataException("Invalid memory property type.")
                };
                if (!fields.TryAdd(name, value))
                    throw new InvalidDataException("Duplicate memory property.");
            }
            return new KLEPKeyPayload(fields);
        }

        internal static void WriteDefinition(BinaryWriter w, KLEPKeyDefinition definition)
        {
            w.Write(definition.Id.Value);
            w.Write(definition.DisplayName);
            w.Write(definition.Description);
            w.Write((byte)definition.Scope);
            w.Write((byte)definition.DefaultLifetime);
            w.Write(definition.BaseAttractiveness);
            WritePayload(w, definition.DefaultPayload);
        }

        internal static KLEPKeyDefinition ReadDefinition(BinaryReader r) =>
            new KLEPKeyDefinition(new KLEPKeyId(r.ReadString()), r.ReadString(), r.ReadString(),
                (KLEPKeyScope)r.ReadByte(), (KLEPKeyLifetime)r.ReadByte(), r.ReadSingle(), ReadPayload(r));

        private static void WriteFact(BinaryWriter w, KLEPKeyFact fact)
        {
            w.Write(fact.OccurrenceId.StoreId);
            w.Write(fact.OccurrenceId.Sequence);
            WriteDefinition(w, fact.Definition);
            WritePayload(w, fact.Payload);
            w.Write((byte)fact.Lifetime);
            w.Write(fact.IssuedTick);
            w.Write(fact.ActivatedTick);
            w.Write(fact.SourceId);
        }

        private static KLEPKeyFact ReadFact(BinaryReader r)
        {
            var occurrence = new KLEPKeyOccurrenceId(r.ReadString(), r.ReadInt64());
            var definition = ReadDefinition(r);
            var payload = ReadPayload(r);
            var lifetime = (KLEPKeyLifetime)r.ReadByte();
            long issued = r.ReadInt64(), activated = r.ReadInt64();
            if (!Enum.IsDefined(typeof(KLEPKeyLifetime), lifetime) ||
                issued < 0 || activated < -1 || (activated >= 0 && activated < issued))
                throw new InvalidDataException("Invalid memory Key lifetime or timestamps.");
            return new KLEPKeyFact(new object(), occurrence, definition, payload, lifetime,
                issued, r.ReadString(), activated);
        }

        internal static void WriteInputs(BinaryWriter w, KLEPKeySnapshot inputs)
        {
            w.Write(inputs.Tick);
            w.Write(inputs.WaveIndex);
            w.Write(inputs.Facts.Count);
            foreach (var fact in inputs.Facts) WriteFact(w, fact);
        }

        internal static KLEPKeySnapshot ReadInputs(BinaryReader r)
        {
            long tick = r.ReadInt64();
            int wave = r.ReadInt32(), count = ReadCount(r);
            var facts = new List<KLEPKeyFact>();
            var seen = new HashSet<(KLEPKeyScope, KLEPKeyOccurrenceId)>();
            for (int i = 0; i < count; i++)
            {
                var fact = ReadFact(r);
                if (!fact.IsActivated || fact.ActivatedTick > tick || !seen.Add((fact.Scope, fact.OccurrenceId)))
                    throw new InvalidDataException("Invalid or duplicate recorded Key occurrence.");
                facts.Add(fact);
            }
            return new KLEPKeySnapshot(tick, wave, facts);
        }

        internal static void WriteOutputs(BinaryWriter w, IReadOnlyList<KLEPExecutableOutput> outputs)
        {
            w.Write(outputs.Count);
            foreach (var output in outputs)
            {
                w.Write((byte)output.Kind);
                w.Write(output.SourceExecutableId);
                if (output.Kind == KLEPExecutableOutputKind.Add) WriteDefinition(w, output.Definition);
                else WriteFact(w, output.Target);
                if (output.Kind == KLEPExecutableOutputKind.Remove) continue;
                w.Write(output.Payload != null);
                if (output.Payload != null) WritePayload(w, output.Payload);
            }
        }

        internal static IReadOnlyList<KLEPExecutableOutput> ReadOutputs(BinaryReader r)
        {
            int count = ReadCount(r);
            var outputs = new List<KLEPExecutableOutput>();
            KLEPKeyPayload OptionalPayload() => ReadFlag(r) ? ReadPayload(r) : null;
            for (int i = 0; i < count; i++)
            {
                var kind = (KLEPExecutableOutputKind)r.ReadByte();
                string source = r.ReadString();
                var output = kind switch
                {
                    KLEPExecutableOutputKind.Add => KLEPExecutableOutput.Add(ReadDefinition(r), OptionalPayload()),
                    KLEPExecutableOutputKind.Remove => KLEPExecutableOutput.Remove(ReadFact(r)),
                    KLEPExecutableOutputKind.Replace => KLEPExecutableOutput.Replace(ReadFact(r), OptionalPayload()),
                    _ => throw new InvalidDataException("Invalid memory output kind.")
                };
                outputs.Add(source.Length == 0 ? output : output.BindSource(source));
            }
            return outputs.AsReadOnly();
        }

        private static void WriteVector(BinaryWriter w, KLEPEmotionVector vector)
        {
            w.Write(vector.X);
            w.Write(vector.Y);
        }

        private static KLEPEmotionVector ReadVector(BinaryReader r) =>
            new KLEPEmotionVector(r.ReadSingle(), r.ReadSingle());

        internal static void WriteEmotion(BinaryWriter w, KLEPEmotionSnapshot snapshot)
        {
            var config = snapshot.Configuration;
            w.Write(config.AxisXName);
            w.Write(config.AxisYName);
            w.Write(config.FrictionPerTick);
            w.Write(config.MaximumSpeed);
            w.Write(config.SnapshotCapacity);
            w.Write(snapshot.Tick);
            w.Write(snapshot.UnchangedPositionTickCount);
            WriteVector(w, snapshot.PositionBefore);
            WriteVector(w, snapshot.VelocityBefore);
            w.Write(snapshot.Influences.Count);
            foreach (var influence in snapshot.Influences)
            {
                w.Write(influence.SourceId);
                w.Write((byte)influence.Origin);
                WriteVector(w, influence.Impulse);
            }
            WriteVector(w, snapshot.NetInfluence);
            WriteVector(w, snapshot.IntegratedVelocity);
            WriteVector(w, snapshot.Position);
            WriteVector(w, snapshot.Velocity);
        }

        internal static KLEPEmotionSnapshot ReadEmotion(BinaryReader r)
        {
            var config = new KLEPEmotionConfiguration(r.ReadString(), r.ReadString(),
                r.ReadSingle(), r.ReadSingle(), r.ReadInt32());
            long tick = r.ReadInt64(), unchanged = r.ReadInt64();
            if (tick < 0 || unchanged < 0 || unchanged > tick)
                throw new InvalidDataException("Invalid memory emotion timestamps.");
            var position = ReadVector(r);
            var velocity = ReadVector(r);
            int count = ReadCount(r);
            var influences = new List<KLEPEmotionInfluence>();
            for (int i = 0; i < count; i++)
                influences.Add(new KLEPEmotionInfluence(r.ReadString(),
                    (KLEPEmotionInfluenceOrigin)r.ReadByte(), ReadVector(r)));
            return new KLEPEmotionSnapshot(config, tick, position, velocity, influences.AsReadOnly(),
                ReadVector(r), ReadVector(r), ReadVector(r), ReadVector(r), unchanged);
        }
    }
}
