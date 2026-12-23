using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Roll4d4.Klep.Discovery;

namespace Roll4d4.Klep.Community
{
    /// <summary>A portable record of one demonstrated program. Host-owned data.
    /// A book has no authority to execute, award success or read an owner's memories.</summary>
    public sealed class KLEPRoutineBook
    {
        public string Community { get; }
        public string Topic { get; }
        public string Vocabulary { get; }
        public string Id { get; }
        /// <summary>First depositor in this community, not necessarily the inventor.</summary>
        public string Author { get; }
        public long AuthorTick { get; }
        public long RecordedAt { get; }
        public long LastUsed { get; }
        private readonly KLEPAssembledProgram program;

        internal KLEPRoutineBook(string community, string topic, string vocabulary, string id,
            string author, long tick, long at, long last, KLEPAssembledProgram code)
        {
            Community = community;
            Topic = topic;
            Vocabulary = vocabulary;
            Id = id;
            Author = author;
            AuthorTick = tick;
            RecordedAt = at;
            LastUsed = last;
            program = code;
        }

        internal KLEPRoutineBook Refresh(long at) =>
            new KLEPRoutineBook(Community, Topic, Vocabulary, Id, Author, AuthorTick, RecordedAt, at, program);

        /// <summary>Host validation on an isolated program. Never pass privileged host
        /// data to the candidate. Only hand authorized hosts a book or its bytes.</summary>
        public bool Compatible(Func<KLEPAssembledProgram, bool> validate) =>
            validate != null && validate(Copy());

        private KLEPAssembledProgram Copy()
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true)) program.WriteTo(writer);
            stream.Position = 0;
            using var reader = new BinaryReader(stream);
            return KLEPAssembledProgram.ReadFrom(reader);
        }

        /// <summary>Independent physical book access. The host rechecks possession,
        /// location and permission after selection. Use catalogue.TryRead for its live shelf.</summary>
        public bool TryRead(KLEPCharacter reader, Func<string, string, string, bool> permits)
        {
            var target = reader?.Routines;
            if (target == null || target.Vocabulary != Vocabulary || target.Count >= target.Capacity ||
                target.TryGet(Id, out _) || permits == null ||
                !permits(reader.Neuron.StableId, Community, Topic)) return false;
            return target.TryRemember(Copy(), out var key) && key == Id;
        }

        internal void Write(BinaryWriter w)
        {
            w.Write(Community);
            w.Write(Topic);
            w.Write(Vocabulary);
            w.Write(Id);
            w.Write(Author);
            w.Write(AuthorTick);
            w.Write(RecordedAt);
            w.Write(LastUsed);
            program.WriteTo(w);
        }

        internal static KLEPRoutineBook Read(BinaryReader r)
        {
            string community = BookFormat.Name(r), topic = BookFormat.Name(r);
            string vocabulary = BookFormat.Name(r), id = BookFormat.Name(r), author = BookFormat.Name(r);
            long tick = r.ReadInt64(), at = r.ReadInt64(), last = r.ReadInt64();
            if (at < 0 || last < at || tick < 0 || id.Length != 64) throw new InvalidDataException("Invalid book header.");
            var code = KLEPAssembledProgram.ReadFrom(r);
            // Verify canonical identity before accepting any detached or shelved record.
            using var encoded = new MemoryStream();
            using (var writer = new BinaryWriter(encoded, Encoding.UTF8, true))
            {
                writer.Write(vocabulary);
                code.WriteTo(writer);
            }
            using var hash = SHA256.Create();
            if (BitConverter.ToString(hash.ComputeHash(encoded.ToArray())).Replace("-", "") != id)
                throw new InvalidDataException("Book content does not match its identifier.");
            return new KLEPRoutineBook(community, topic, vocabulary, id, author, tick, at, last, code);
        }

        public byte[] Save() => BookFormat.Save(1, Write);
        public static KLEPRoutineBook Load(byte[] data) => BookFormat.Load(data, 1, Read);
    }

    /// <summary>One bounded community store with active and historical views.
    /// Host time and personal decision ticks are independent. All permission callbacks
    /// take actor ID, community ID, topic and must be pure. Mutate between decisions.</summary>
    public sealed class KLEPCommunityCatalogue
    {
        public string Community { get; }
        public string Vocabulary { get; }
        public long ActiveFor { get; }
        public int Capacity { get; }
        public int Count => books.Count;
        public long LatestUse { get; private set; } = -1;
        private readonly Dictionary<(string topic, string id), KLEPRoutineBook> books =
            new Dictionary<(string, string), KLEPRoutineBook>();
        private int bytes;
        private readonly KLEPCommunityRoster roster;

        public KLEPCommunityCatalogue(string community, string vocabulary, long activeFor, int capacity = 64)
            : this(community, vocabulary, activeFor, capacity, null) { }

        /// <summary>Use the same live roster as the observer and World. Keep the
        /// per-topic host policy in addition to these purpose-specific rights.</summary>
        public KLEPCommunityCatalogue(string community, string vocabulary, long activeFor,
            KLEPCommunityRoster roster, int capacity = 64)
            : this(community, vocabulary, activeFor, capacity, roster ?? throw new ArgumentNullException(nameof(roster))) { }

        private KLEPCommunityCatalogue(string community, string vocabulary, long activeFor,
            int capacity, KLEPCommunityRoster roster)
        {
            if (!BookFormat.Valid(community)) throw new ArgumentException("Missing or invalid community.", nameof(community));
            if (!BookFormat.Valid(vocabulary)) throw new ArgumentException("Missing or invalid vocabulary.", nameof(vocabulary));
            if (activeFor <= 0) throw new ArgumentOutOfRangeException(nameof(activeFor));
            if (capacity < 1 || capacity > 4096) throw new ArgumentOutOfRangeException(nameof(capacity));
            Community = community;
            Vocabulary = vocabulary;
            ActiveFor = activeFor;
            Capacity = capacity;
            this.roster = roster;
        }

        private bool RosterAllows(KLEPCharacter actor, KLEPCommunityRight right, long now) => roster == null ||
            actor != null && roster.IsBound(actor.Neuron.StableId, actor.Neuron) &&
            roster.AllowsAt(Community, actor.Neuron.StableId, right, now);

        /// <summary>Call only after a real local success. Reading never refreshes activity.
        /// The first deposit retains its provenance even when another worker succeeds.</summary>
        public bool TryRecord(KLEPCharacter source, string topic, string id, long at,
            Func<string, string, string, bool> permits)
        {
            if (at < 0 || at < LatestUse || !BookFormat.Valid(topic) || source?.Routines == null ||
                source.Routines.Vocabulary != Vocabulary || !source.Routines.TryGet(id, out var code) ||
                !BookFormat.Valid(source.Neuron.StableId) || !RosterAllows(source, KLEPCommunityRight.Propagate, at) ||
                permits == null ||
                !permits(source.Neuron.StableId, Community, topic)) return false;
            if (books.TryGetValue((topic, id), out var prior))
                books[(topic, id)] = prior.Refresh(at);
            else
            {
                if (Count >= Capacity) return false;
                var book = new KLEPRoutineBook(Community, topic, Vocabulary, id, source.Neuron.StableId,
                    source.Memory.Tick, at, at, code);
                if (!Add(book)) return false;
            }
            LatestUse = at;
            return true;
        }

        private bool Add(KLEPRoutineBook book)
        {
            // Bound serialized payload independently of record count. Reserve header space.
            int size = book.Save().Length;
            if (size > BookFormat.Limit - 4096 - bytes) return false;
            books.Add((book.Topic, book.Id), book);
            bytes += size;
            return true;
        }

        public bool IsActive(KLEPRoutineBook book, long now) =>
            book != null && now >= LatestUse && now >= book.LastUsed && now - book.LastUsed < ActiveFor &&
            books.TryGetValue((book.Topic, book.Id), out var current) && ReferenceEquals(current, book);

        /// <summary>Authorized metadata in recent-first order. No transfer, practice or clock advance.</summary>
        public IReadOnlyList<KLEPRoutineBook> Available(KLEPCharacter reader, string topic, long now,
            bool includeStored, Func<string, string, string, bool> permits)
        {
            if (now < 0 || now < LatestUse || reader?.Routines == null || reader.Routines.Vocabulary != Vocabulary ||
                !BookFormat.Valid(topic) || !RosterAllows(reader, KLEPCommunityRight.Catalogue, now) || permits == null ||
                !permits(reader.Neuron.StableId, Community, topic))
                return Array.Empty<KLEPRoutineBook>();
            return books.Values.Where(b => b.Topic == topic && (includeStored || now - b.LastUsed < ActiveFor))
                .OrderByDescending(b => b.LastUsed).ThenBy(b => b.Id, StringComparer.Ordinal).ToArray();
        }

        /// <summary>Recheck membership, time, shelf identity and local acceptance at the actual read.</summary>
        public bool TryRead(KLEPRoutineBook book, KLEPCharacter reader, long now, bool includeStored,
            Func<string, string, string, bool> permits)
        {
            if (book == null || now < LatestUse || !books.TryGetValue((book.Topic, book.Id), out var current) ||
                !ReferenceEquals(current, book) || !RosterAllows(reader, KLEPCommunityRight.Catalogue, now) ||
                (!includeStored && now - book.LastUsed >= ActiveFor)) return false;
            return book.TryRead(reader, permits);
        }

        /// <summary>For use relying on community authorization, check a retained
        /// routine and current topic-specific access at selection and settlement.
        /// The runtime cannot track provenance of every freely learned local copy.</summary>
        public bool CanUse(KLEPCharacter reader, string topic, string id, long now, Func<string, string, string, bool> permits) =>
            reader?.Routines != null && reader.Routines.Vocabulary == Vocabulary &&
            books.ContainsKey((topic, id)) && reader.Routines.TryGet(id, out _) &&
            RosterAllows(reader, KLEPCommunityRight.Use, now) && permits != null &&
            permits(reader.Neuron.StableId, Community, topic);

        /// <summary>Current authority to teach the held shelf method through actual
        /// contact. The host still checks voluntary acceptance and performs the transfer.</summary>
        public bool CanTeach(KLEPCharacter sender, KLEPCharacter receiver, string topic, string id, long now,
            Func<string, string, string, bool> permits) => sender?.Routines != null && receiver?.Routines != null &&
            sender.Neuron.StableId != receiver.Neuron.StableId && sender.Routines.Vocabulary == Vocabulary &&
            receiver.Routines.Vocabulary == Vocabulary && books.ContainsKey((topic, id)) &&
            sender.Routines.TryGet(id, out _) && RosterAllows(sender, KLEPCommunityRight.Teach, now) &&
            RosterAllows(receiver, KLEPCommunityRight.Teach, now) && permits != null &&
            permits(sender.Neuron.StableId, Community, topic) && permits(receiver.Neuron.StableId, Community, topic);

        /// <summary>Trusted host inspection for persistence and validation. Do not expose to actors.</summary>
        public IReadOnlyList<KLEPRoutineBook> Records =>
            books.Values.OrderBy(b => b.Topic, StringComparer.Ordinal).ThenBy(b => b.Id, StringComparer.Ordinal).ToArray();

        public byte[] Save() => BookFormat.Save(2, w =>
        {
            w.Write(Community);
            w.Write(Vocabulary);
            w.Write(ActiveFor);
            w.Write(Capacity);
            w.Write(Count);
            foreach (var book in Records) book.Write(w);
        });

        public static KLEPCommunityCatalogue Load(byte[] data) => Load(data, null);

        public static KLEPCommunityCatalogue Load(byte[] data, KLEPCommunityRoster roster) => BookFormat.Load(data, 2, r =>
        {
            var result = new KLEPCommunityCatalogue(BookFormat.Name(r), BookFormat.Name(r), r.ReadInt64(), r.ReadInt32(), roster);
            int count = r.ReadInt32();
            if (count < 0 || count > result.Capacity) throw new InvalidDataException("Invalid catalogue length.");
            for (int i = 0; i < count; ++i)
            {
                var book = KLEPRoutineBook.Read(r);
                if (book.Community != result.Community || book.Vocabulary != result.Vocabulary ||
                    result.books.ContainsKey((book.Topic, book.Id)) || !result.Add(book))
                    throw new InvalidDataException("Incompatible, duplicate or oversized book.");
                result.LatestUse = Math.Max(result.LatestUse, book.LastUsed);
            }
            return result;
        });
    }

    internal static class BookFormat
    {
        internal const int Limit = 8 * 1024 * 1024;
        private const int Magic = 0x424C504B;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        internal static bool Valid(string s) => !string.IsNullOrWhiteSpace(s) && s.Length <= 256;
        internal static string Name(BinaryReader r)
        {
            string s = r.ReadString();
            if (!Valid(s)) throw new InvalidDataException("Invalid book field.");
            return s;
        }

        internal static byte[] Save(byte kind, Action<BinaryWriter> write)
        {
            using var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream, Utf8, true))
            {
                w.Write(Magic);
                w.Write((byte)1);
                w.Write(kind);
                write(w);
            }
            int length = checked((int)stream.Length);
            if (length > Limit - 32) throw new InvalidDataException("Catalogue too large.");
            using var hash = SHA256.Create();
            byte[] digest = hash.ComputeHash(stream.GetBuffer(), 0, length);
            stream.Write(digest, 0, digest.Length);
            return stream.ToArray();
        }

        internal static T Load<T>(byte[] data, byte kind, Func<BinaryReader, T> read)
        {
            if (data == null || data.Length < 38 || data.Length > Limit)
                throw new InvalidDataException("Invalid archive length.");
            int length = data.Length - 32;
            using var hash = SHA256.Create();
            if (!hash.ComputeHash(data, 0, length).SequenceEqual(data.Skip(length)))
                throw new InvalidDataException("Archive checksum failed.");
            using var stream = new MemoryStream(data, 0, length, false);
            using var r = new BinaryReader(stream, Utf8);
            try
            {
                if (r.ReadInt32() != Magic || r.ReadByte() != 1 || r.ReadByte() != kind)
                    throw new InvalidDataException("Unexpected archive type or version.");
                T value = read(r);
                if (stream.Position != length) throw new InvalidDataException("Trailing archive data.");
                return value;
            }
            catch (Exception e) when (e is ArgumentException || e is EndOfStreamException || e is FormatException)
            {
                throw new InvalidDataException("Invalid archived routine.", e);
            }
        }
    }
}
