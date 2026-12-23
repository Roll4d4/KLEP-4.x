using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Core;

namespace Roll4d4.Klep.Community
{
    // Archive values are the independent public reports, not a resident or private learner save.
    internal sealed class CommunityHistory
    {
        internal const int MaxCapacity = 128, MaxMembers = 64, MaxBytes = 4 * 1024 * 1024, MaxRow = 8192;
        internal readonly List<Row> Rows = new();
        internal long Revision;
        internal int Bytes;
        private CommunityInference.ForecastMemo memo;
        private long memoRevision, memoChangedAt;
        private KLEPCommunityRight memoRights;

        internal CommunityInference.ForecastMemo ForecastMemo => memo ??= new CommunityInference.ForecastMemo();
        internal void SynchronizeForecastMembership(KLEPCommunityRoster.Membership member)
        {
            if (member == null || (member.Rights & KLEPCommunityRight.Observe) == 0)
            {
                ClearForecast();
                return;
            }
            if (memoRevision != member.Revision || memoChangedAt != member.ChangedAt || memoRights != member.Rights)
            {
                ClearForecast();
                memoRevision = member.Revision; memoChangedAt = member.ChangedAt; memoRights = member.Rights;
            }
        }
        internal void ClearForecast() => memo?.Clear();
        internal sealed class Row
        {
            internal readonly KLEPCommunityObservation Fact;
            internal readonly string Role, Token;
            internal readonly int Size;
            internal long Revision;
            internal Row(KLEPCommunityObservation fact, string role, string token)
            {
                Fact = fact.WithRole(role, token); Role = role; Token = token;
                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                Write(writer);
                Size = checked((int)stream.Length);
            }
            internal void Write(BinaryWriter w)
            {
                w.Write(Role); w.Write(Token); w.Write(Fact.EventId); w.Write(Fact.Tick); w.Write(Fact.SourceId); w.Write(Fact.SubjectId);
                w.Write(Fact.Option); w.Write((byte)Fact.Stage);
                w.Write(Fact.Satisfaction.HasValue);
                if (Fact.Satisfaction.HasValue) w.Write(Fact.Satisfaction.Value);
                w.Write(Fact.Completed != null);
                if (Fact.Completed != null) w.Write(Fact.Completed);
                w.Write(Fact.Successful.HasValue);
                if (Fact.Successful.HasValue) w.Write(Fact.Successful.Value);
                w.Write(Fact.Situation.Board.Count);
                foreach (var field in Fact.Situation.Board.Fields)
                {
                    w.Write(field.Name);
                    w.Write((byte)field.Value.Kind);
                    switch (field.Value.Kind)
                    {
                        case KLEPKeyValueKind.Boolean: field.Value.TryGetBoolean(out bool b); w.Write(b); break;
                        case KLEPKeyValueKind.Integer: field.Value.TryGetInteger(out long i); w.Write(i); break;
                        case KLEPKeyValueKind.Number: field.Value.TryGetNumber(out double d); w.Write(d); break;
                        case KLEPKeyValueKind.Text: field.Value.TryGetText(out string s); w.Write(s); break;
                        default: throw new InvalidDataException("Unknown cue value.");
                    }
                }
                w.Write(Fact.Situation.AvailableKeys.Count);
                foreach (string key in Fact.Situation.AvailableKeys) w.Write(key);
            }
            internal static Row Read(BinaryReader r)
            {
                string role = BookFormat.Name(r), token = BookFormat.Name(r), eventId = BookFormat.Name(r);
                long tick = r.ReadInt64();
                string source = BookFormat.Name(r), subject = BookFormat.Name(r), option = BookFormat.Name(r);
                var stage = (KLEPCommunityStage)r.ReadByte();
                float? satisfaction = r.ReadBoolean() ? r.ReadSingle() : (float?)null;
                string completed = r.ReadBoolean() ? BookFormat.Name(r) : null;
                bool? successful = r.ReadBoolean() ? r.ReadBoolean() : (bool?)null;
                var fields = new Dictionary<string, KLEPKeyValue>(StringComparer.Ordinal);
                int count = Count(r, 32);
                for (int i = 0; i < count; i++)
                {
                    string field = BookFormat.Name(r);
                    KLEPKeyValue value = (KLEPKeyValueKind)r.ReadByte() switch
                    {
                        KLEPKeyValueKind.Boolean => KLEPKeyValue.FromBoolean(r.ReadBoolean()),
                        KLEPKeyValueKind.Integer => KLEPKeyValue.FromInteger(r.ReadInt64()),
                        KLEPKeyValueKind.Number => KLEPKeyValue.FromNumber(r.ReadDouble()),
                        KLEPKeyValueKind.Text => KLEPKeyValue.FromText(r.ReadString()),
                        _ => throw new InvalidDataException("Unknown archived cue value.")
                    };
                    fields.Add(field, value);
                }
                var keys = new string[Count(r, 64)];
                for (int i = 0; i < keys.Length; i++) keys[i] = BookFormat.Name(r);
                return new Row(new KLEPCommunityObservation(eventId, tick, source, subject, option, satisfaction,
                    new KLEPCommunitySituation(new KLEPKeyPayload(fields), keys), completed, stage, successful), role, token);
            }
        }
        internal static int Count(BinaryReader r, int limit)
        {
            int count = r.ReadInt32();
            if (count < 0 || count > limit) throw new InvalidDataException("Invalid observation count.");
            return count;
        }
        internal bool CanAdd(Row row, int capacity, int availableBytes) => row.Size <= MaxRow &&
            (Rows.Count == 0 || row.Fact.Tick >= Rows[Rows.Count - 1].Fact.Tick) &&
            !Rows.Any(r => r.Fact.EventId == row.Fact.EventId && r.Fact.Stage == row.Fact.Stage) &&
            (Rows.Count < capacity || row.Fact.Tick > Rows[0].Fact.Tick) &&
            row.Size - (Rows.Count == capacity ? Rows[0].Size : 0) <= availableBytes;

        internal void Add(Row row, int capacity)
        {
            ClearForecast();
            if (Rows.Count == capacity) { Bytes -= Rows[0].Size; Rows.RemoveAt(0); }
            Rows.Add(row); Bytes += row.Size;
        }
        internal void Write(BinaryWriter w)
        {
            w.Write(Rows.Count);
            foreach (var row in Rows) row.Write(w);
        }
        internal static CommunityHistory Read(BinaryReader r, int capacity, int availableBytes, Func<Row, bool> validate)
        {
            int count = Count(r, capacity);
            var history = new CommunityHistory();
            for (int i = 0; i < count; i++)
            {
                var row = Row.Read(r);
                if (!validate(row) || !history.CanAdd(row, capacity, availableBytes - history.Bytes))
                    throw new InvalidDataException("Invalid archived observation history.");
                history.Add(row, capacity);
            }
            return history;
        }
        internal void Filter(Func<Row, bool> permits)
        {
            if (Rows.RemoveAll(row => !permits(row)) != 0)
            {
                ClearForecast();
                Bytes = Rows.Sum(row => row.Size);
            }
        }
    }
}
