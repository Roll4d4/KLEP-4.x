using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Roll4d4.Klep.Memory;

namespace Roll4d4.Klep.Core
{
    public sealed partial class KLEPKeyHistory
    {
        private const int ByteLimit = 64 * 1024 * 1024;
        private const int Format = 1;

        private static byte[] PayloadStamp(KLEPKeyFact fact)
        {
            using var digest = SHA256.Create();
            using var stream = new CryptoStream(Stream.Null, digest, CryptoStreamMode.Write);
            using var writer = new BinaryWriter(stream, Utf8, true);
            MemoryCodec.WritePayload(writer, fact.Payload);
            writer.Flush();
            stream.FlushFinalBlock();
            return digest.Hash;
        }

        /// <summary>Rebind explicitly from the matching host inventory after a load. Identical Keys
        /// still require separate host inventory slots carrying the correct subject numbers.</summary>
        public bool Rebind(long subject, KLEPNeuron owner, KLEPKeyFact activated)
        {
            var store = StoreFor(owner, activated);
            string holder = HolderFor(owner, store);
            if (!records.TryGetValue(subject, out var row) || row.SavedPayload == null ||
                row.Holder != holder || !CanBind(store, holder, activated) ||
                row.Key != activated.KeyId.Value || row.Scope != store.Scope ||
                !row.SavedPayload.SequenceEqual(PayloadStamp(activated))) return false;
            Bind(row, store, activated);
            return true;
        }

        private static void WriteOccurrence(BinaryWriter writer, KLEPKeyOccurrenceId? id)
        {
            writer.Write(id.HasValue);
            if (!id.HasValue) return;
            writer.Write(id.Value.StoreId);
            writer.Write(id.Value.Sequence);
        }

        private static void WriteEvent(BinaryWriter writer, KLEPKeyEvent entry)
        {
            writer.Write((byte)entry.Kind);
            writer.Write(entry.Time ?? -1);
            writer.Write(entry.Holder);
            writer.Write(entry.Detail);
            WriteOccurrence(writer, entry.Before);
            WriteOccurrence(writer, entry.After);
            if (entry.Kind == KLEPKeyEventKind.Use)
            {
                writer.Write(entry.Success.Value);
                writer.Write(entry.Receipt);
            }
        }

        /// <summary>Save at a settled host boundary, separately from inventory and personal learning.</summary>
        public byte[] Save()
        {
            if (incoming.Count != 0 || outgoing.Count != 0)
                throw new InvalidOperationException("Finish both exchange boundaries before saving.");
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream, Utf8, true);
            w.Write(Format);
            w.Write(World);
            w.Write(Capacity);
            w.Write(Window);
            w.Write(nextId);
            w.Write(Time ?? -1);
            w.Write(latest ?? -1);
            w.Write(Count);
            foreach (var row in records.Values.OrderBy(x => x.Id))
            {
                w.Write(row.Id);
                w.Write(row.Key);
                w.Write((byte)row.Scope);
                w.Write(row.Parent);
                w.Write(row.LastUse);
                w.Write(row.Omitted);
                w.Write(row.Holder ?? "");
                if (row.Holder != null)
                {
                    if (row.Active == null || !row.Store.OwnsAvailableActivatedFact(row.Active))
                        throw new InvalidOperationException("Bind or finish all tracked changes before saving.");
                    w.Write(PayloadStamp(row.Active));
                }
                WriteEvent(w, row.Origin);
                w.Write(row.Events.Count);
                foreach (var entry in row.Events) WriteEvent(w, entry);
            }
            w.Flush();
            if (stream.Length > ByteLimit - 32) throw new InvalidOperationException("History too large.");
            using var digest = SHA256.Create();
            w.Write(digest.ComputeHash(stream.GetBuffer(), 0, (int)stream.Length));
            return stream.ToArray();
        }

        private static void Require(bool ok)
        {
            if (!ok) throw new InvalidDataException("Invalid Key history or world.");
        }

        private static long? ReadTime(BinaryReader reader)
        {
            long value = reader.ReadInt64();
            Require(value >= -1);
            return value < 0 ? null : value;
        }

        private static KLEPKeyOccurrenceId? ReadOccurrence(BinaryReader reader)
        {
            if (!MemoryCodec.ReadFlag(reader)) return null;
            string store = reader.ReadString();
            Require(store.Length <= 262 && !string.IsNullOrWhiteSpace(store));
            return new KLEPKeyOccurrenceId(store, reader.ReadInt64());
        }

        private KLEPKeyEvent ReadEvent(BinaryReader reader, Row row, bool origin, ref long? when, ref long lastReceipt)
        {
            var kind = (KLEPKeyEventKind)reader.ReadByte();
            long? date = ReadTime(reader);
            string holder = reader.ReadString(), detail = reader.ReadString();
            var before = ReadOccurrence(reader);
            var after = ReadOccurrence(reader);
            Require(kind <= KLEPKeyEventKind.Removed && origin == (kind <= KLEPKeyEventKind.Copy) &&
                Valid(holder) && (!date.HasValue || latest.HasValue && date <= latest && !(date < when)) &&
                before.HasValue == (kind >= KLEPKeyEventKind.Copy) &&
                after.HasValue == (kind != KLEPKeyEventKind.Removed));
            when = date ?? when;
            long receipt = 0;
            bool? success = null;
            if (kind == KLEPKeyEventKind.Use)
            {
                success = MemoryCodec.ReadFlag(reader);
                receipt = reader.ReadInt64();
                Require(before == after && Valid(detail) && receipt > lastReceipt && receipt <= row.LastUse);
                lastReceipt = receipt;
            }
            else
            {
                Require(kind == KLEPKeyEventKind.Created ? Valid(detail) : detail.Length == 0);
                if (after.HasValue) Require(after.Value.StoreId ==
                    (row.Scope == KLEPKeyScope.Local ? holder + ".local" : holder));
                if (kind == KLEPKeyEventKind.Replace) Require(before.Value.StoreId == after.Value.StoreId &&
                    before.Value.Sequence < after.Value.Sequence);
                if (kind == KLEPKeyEventKind.Copy || kind >= KLEPKeyEventKind.Give && kind <= KLEPKeyEventKind.Trade)
                    Require(row.Scope == KLEPKeyScope.Local && before.Value.StoreId != after.Value.StoreId);
            }
            return new KLEPKeyEvent(kind, date, holder, detail, before, after, success, receipt);
        }

        private void ReadRow(BinaryReader r)
        {
            var row = new Row
            {
                Id = r.ReadInt64(), Key = r.ReadString(), Scope = (KLEPKeyScope)r.ReadByte(),
                Parent = r.ReadInt64(), LastUse = r.ReadInt64(), Omitted = r.ReadInt64(), Holder = r.ReadString()
            };
            Require(row.Id > 0 && row.Id <= nextId && row.Parent >= 0 && row.Parent < row.Id &&
                records.TryAdd(row.Id, row) && Valid(row.Key) && row.Scope <= KLEPKeyScope.Global &&
                row.LastUse >= 0 && row.Omitted >= 0);
            if (row.Holder.Length == 0) row.Holder = null;
            else
            {
                Require(Valid(row.Holder));
                row.SavedPayload = r.ReadBytes(32);
                Require(row.SavedPayload.Length == 32);
            }
            long lastReceipt = 0;
            long? when = null;
            row.Origin = ReadEvent(r, row, true, ref when, ref lastReceipt);
            Require((row.Parent > 0) == (row.Origin.Kind == KLEPKeyEventKind.Copy));
            int count = MemoryCodec.ReadCount(r);
            Require(count <= Window && (row.Omitted == 0 || count == Window));
            string store = row.Omitted > 0 ? null : row.Origin.After.Value.StoreId;
            for (int i = 0; i < count; i++)
            {
                var entry = ReadEvent(r, row, false, ref when, ref lastReceipt);
                Require((store == null || entry.Before.Value.StoreId == store) &&
                    (entry.Kind != KLEPKeyEventKind.Removed || i == count - 1));
                row.Events.Enqueue(entry);
                store = entry.After?.StoreId;
            }
            Require(store == (row.Holder == null ? null :
                row.Scope == KLEPKeyScope.Local ? row.Holder + ".local" : row.Holder));
            Require(lastReceipt == row.LastUse || row.Omitted > 0 && lastReceipt == 0);
        }

        public static KLEPKeyHistory Load(string world, byte[] bytes)
        {
            Require(bytes != null && bytes.Length > 32 && bytes.Length <= ByteLimit);
            int length = bytes.Length - 32;
            using var hash = SHA256.Create();
            Require(hash.ComputeHash(bytes, 0, length).SequenceEqual(bytes.Skip(length)));
            using var stream = new MemoryStream(bytes, 0, length, false);
            using var reader = new BinaryReader(stream, Utf8);
            try
            {
                Require(reader.ReadInt32() == Format && reader.ReadString() == world);
                var result = new KLEPKeyHistory(world, reader.ReadInt32(), reader.ReadInt32())
                {
                    nextId = reader.ReadInt64(), Time = ReadTime(reader), latest = ReadTime(reader)
                };
                int count = MemoryCodec.ReadCount(reader);
                Require(result.nextId >= count && count <= result.Capacity &&
                    (!result.Time.HasValue || result.Time == result.latest));
                for (int i = 0; i < count; i++) result.ReadRow(reader);
                Require(stream.Position == stream.Length);
                return result;
            }
            catch (Exception e) when (e is IOException || e is ArgumentException ||
                e is FormatException || e is OverflowException)
            {
                throw new InvalidDataException("Invalid Key history.", e);
            }
        }
    }
}
