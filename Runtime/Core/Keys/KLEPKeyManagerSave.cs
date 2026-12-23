using System;
using System.Collections.Generic;
using System.IO;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Core
{
    public sealed partial class KLEPKeyManager
    {
        // Register in the original order so Properties and each module keep
        // their order and independently declared shared slots stay canonical.
        internal void WriteLearning(BinaryWriter w)
        {
            w.Write(Capacity);
            w.Write(moduleOrder.Count);
            foreach (string id in moduleOrder)
            {
                w.Write(id);
                w.Write(modules[id].Count);
                foreach (var p in modules[id])
                {
                    w.Write(p.KeyId);
                    w.Write(p.Field);
                    w.Write(p.Domain);
                    w.Write((byte)p.Kind);
                }
            }
            w.Write(sequence);
            w.Write(history.Count);
            foreach (var e in history)
            {
                w.Write(e.Source);
                w.Write(e.Subject);
                w.Write(e.Action ?? string.Empty);
                w.Write(e.Succeeded);
                w.Write(e.BeforeTick.HasValue);
                if (e.BeforeTick.HasValue)
                {
                    w.Write(e.BeforeTick.Value);
                    w.Write(e.AfterTick.Value);
                }
                MemoryCodec.WritePayload(w, e.Argument.Kind == KLEPKeyValueKind.None
                    ? KLEPKeyPayload.Empty
                    : new KLEPKeyPayload(new[] { new KeyValuePair<string, KLEPKeyValue>("argument", e.Argument) }));
                MemoryCodec.WritePayload(w, e.Before);
                MemoryCodec.WritePayload(w, e.After);
            }
        }

        internal void ReadLearning(BinaryReader r)
        {
            if (sequence != 0 || r.ReadInt32() != Capacity)
                throw new InvalidDataException("Incompatible Key Manager history or capacity.");
            var restored = new KLEPKeyManager(Capacity);
            try
            {
                for (int left = MemoryCodec.ReadCount(r); left > 0; --left)
                {
                    string id = r.ReadString();
                    var declarations = new List<KLEPProperty>();
                    for (int n = MemoryCodec.ReadCount(r); n > 0; --n)
                    {
                        var p = new KLEPProperty(r.ReadString(), r.ReadString(), r.ReadString(),
                            (KLEPKeyValueKind)r.ReadByte());
                        if (fields.TryGetValue(p.Field, out var host))
                        {
                            if (!host.Matches(p)) throw new InvalidDataException("Incompatible Key property.");
                            p = host;
                        }
                        declarations.Add(p);
                    }
                    restored.RegisterModule(id, declarations.ToArray());
                    if (!modules.TryGetValue(id, out var configured)) continue;
                    if (configured.Count != declarations.Count)
                        throw new InvalidDataException("Incompatible Key module size.");
                    for (int i = 0; i < declarations.Count; i++)
                        if (configured[i] != declarations[i])
                            throw new InvalidDataException("Incompatible Key module declarations.");
                }

                // The bounded queue retains the final contiguous suffix. Begin
                // just before that suffix so Append continues the same sequence.
                long last = r.ReadInt64();
                int count = MemoryCodec.ReadCount(r);
                if (last < 0 || last == long.MaxValue || count != Math.Min(last, Capacity))
                    throw new InvalidDataException("Invalid observation sequence.");
                restored.sequence = last - count;
                for (int i = 0; i < count; i++)
                {
                    string source = r.ReadString(), subject = r.ReadString(), action = r.ReadString();
                    bool succeeded = MemoryCodec.ReadFlag(r);
                    long? first = null, final = null;
                    if (MemoryCodec.ReadFlag(r))
                    {
                        first = r.ReadInt64();
                        final = r.ReadInt64();
                        if (first < 0 || final < first)
                            throw new InvalidDataException("Invalid observation times.");
                    }
                    var entry = MemoryCodec.ReadPayload(r);
                    KLEPKeyValue argument = default;
                    if (entry.Count > 1 || (entry.Count == 1 && !entry.TryGetValue("argument", out argument)))
                        throw new InvalidDataException("Invalid observation argument.");
                    var before = MemoryCodec.ReadPayload(r);
                    var after = MemoryCodec.ReadPayload(r);
                    if (restored.Project(before).Count != before.Count || restored.Project(after).Count != after.Count)
                        throw new InvalidDataException("Undeclared observation property.");
                    restored.Append(source, subject, action.Length == 0 ? null : action,
                        before, after, succeeded, argument, first, final);
                }

                // Validate all historic fields before including new host modules.
                foreach (string id in moduleOrder)
                    if (!restored.modules.ContainsKey(id))
                        restored.RegisterModule(id, new List<KLEPProperty>(modules[id]).ToArray());
            }
            catch (Exception e) when (e is ArgumentException || e is InvalidOperationException)
            {
                throw new InvalidDataException("Incompatible Key Manager declarations or observations.", e);
            }

            foreach (string id in restored.moduleOrder)
                if (!modules.ContainsKey(id)) modules.Add(id, restored.modules[id]);
            moduleOrder.Clear();
            moduleOrder.AddRange(restored.moduleOrder);
            fields = restored.fields;
            Properties = restored.Properties;
            foreach (var row in restored.history) history.Enqueue(row);
            sequence = restored.sequence;
            historyView = null;
        }
    }
}
