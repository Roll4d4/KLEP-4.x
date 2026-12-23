using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

public static class CommunityCatalogueChecks
{
    private const string Vocabulary = "bench.1", Site = "east", Topic = "repair";
    private static readonly KLEPFragmentPort[] Ports =
        { new("wash", false), new("bind", false), new("pack", false) };

    private sealed class Bench : IKLEPFragmentWorld
    {
        private readonly string first;
        private int step;
        public Bench(string first) => this.first = first;
        public static KLEPKeyPayload State(int at) =>
            new(new Dictionary<string, KLEPKeyValue> { ["step"] = at });
        public KLEPKeyPayload Observe() => State(step);
        public bool Invoke(string port, int argument)
        {
            if (argument != 0 || step > 1 || port != (step == 0 ? first : "pack")) return false;
            ++step;
            return true;
        }
    }

    private static KLEPCharacter Person(string id, string vocabulary = Vocabulary, int capacity = 8)
    {
        var person = new KLEPCharacter(id);
        person.ConfigureRoutines(vocabulary, Ports, capacity);
        return person;
    }

    private static string Learn(KLEPCharacter person, string first)
    {
        var trial = new KLEPChunkSearch(new[] { Bench.State(0) }, _ => Bench.State(2),
            Ports, _ => new Bench(first), Array.Empty<string>());
        Check(trial.Program != null && trial.Program.Execute(new Bench(first)).Passed,
            "The source must construct and execute the routine before deposit.");
        return person.Routines.Remember(trial.Program);
    }

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    private static void RejectDamage(byte[] saved, Action<byte[]> load)
    {
        var changed = (byte[])saved.Clone();
        changed[changed.Length / 2] ^= 1;
        foreach (var invalid in new[] { changed, saved.Take(saved.Length - 1).ToArray() })
        {
            try { load(invalid); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("Damaged or truncated record accepted.");
        }
    }

    public static void Run()
    {
        var maker = Person("maker");
        var reader = Person("reader");
        var visitor = Person("visitor");
        var east = new KLEPCommunityCatalogue(Site, Vocabulary, 4, 2);
        var west = new KLEPCommunityCatalogue("west", Vocabulary, 4);
        string wash = Learn(maker, "wash"), bind = Learn(maker, "bind");
        bool admitted = true;
        bool Local(string id, string site, string topic) => site == Site && topic == Topic &&
            (id == "maker" || (id == "reader" && admitted));
        bool Allow(string id, string site, string topic) => true;
        Check(!west.TryRecord(maker, Topic, wash, 10, Local) &&
            !east.TryRecord(reader, Topic, wash, 10, Local) &&
            !east.TryRecord(maker, "other", wash, 10, Local) && east.Count == 0,
            "Require current access to this site and topic and actual source ownership.");
        Check(east.TryRecord(maker, Topic, wash, 10, Local) &&
            east.TryRecord(maker, Topic, bind, 11, Local) && east.Count == 2 &&
            west.TryRecord(maker, Topic, wash, 10, Allow),
            "The same executable can have separate publication histories in two communities.");
        Check(west.TryRecord(maker, Topic, bind, 10, Allow) &&
            west.Available(reader, Topic, 10, false, Allow).Select(b => b.Id)
                .SequenceEqual(new[] { wash, bind }.OrderBy(id => id, StringComparer.Ordinal)) &&
            west.Available(reader, Topic, 9, true, Allow).Count == 0 &&
            west.Available(reader, Topic, 10, true, null).Count == 0,
            "Order simultaneous deposits by content ID, deny future information and require explicit access.");
        Check(!east.TryRecord(maker, Topic, wash, 10, Local) &&
            !east.TryRecord(maker, "other", wash, 12, Allow) && east.Count == 2,
            "Reject reversed time and overflow without silently evicting an older book.");
        Check(east.Available(visitor, Topic, 13, true, Local).Count == 0 &&
            east.Available(reader, "other", 13, true, Allow).Count == 0 &&
            east.Available(reader, Topic, 13, false, Local).Select(b => b.Id).SequenceEqual(new[] { bind, wash }),
            "Limit discovery by membership and topic and show recent books first.");
        var old = east.Available(reader, Topic, 13, false, Local).Last();
        var foreign = west.Available(reader, Topic, 13, true, Allow).Single(b => b.Id == wash);
        admitted = false;
        Check(!east.TryRead(old, reader, 13, false, Local) && !old.TryRead(reader, Local),
            "Recheck permission when the reader acts on an earlier offer.");
        admitted = true;
        Check(!east.TryRead(foreign, reader, 13, true, Allow) &&
            !east.TryRead(old, reader, 14, false, Local) && reader.Routines.Count == 0 &&
            east.Available(reader, Topic, 14, false, Local).Single().Id == bind &&
            east.Available(reader, Topic, 14, true, Local).Count == 2,
            "Reject another site's offer and expire the active view exactly at its boundary.");
        long tick = reader.Memory.Tick;
        Check(east.TryRead(old, reader, 14, true, Local) &&
            !east.TryRead(old, reader, 14, true, Local) && reader.Memory.Tick == tick &&
            reader.Routines.Ids.Single() == wash && reader.Routines.TryGet(wash, out var copy) &&
            copy.Execute(new Bench("wash")).Passed,
            "Archive access admits a single executable without creating a personal decision.");
        Check(east.TryRecord(reader, Topic, wash, 15, Local) && east.Count == 2 &&
            !east.TryRead(old, visitor, 15, true, Allow) && visitor.Routines.Count == 0,
            "A new success refreshes a full catalogue and invalidates the earlier offer.");
        var refreshed = east.Available(reader, Topic, 15, false, Local).Single();
        Check(refreshed.Id == wash && refreshed.Community == Site && refreshed.Topic == Topic &&
            refreshed.Vocabulary == Vocabulary && refreshed.Author == "maker" &&
            refreshed.AuthorTick == maker.Memory.Tick && refreshed.RecordedAt == 10 && refreshed.LastUsed == 15 &&
            west.Available(reader, Topic, 15, true, Allow).Single(b => b.Id == wash).LastUsed == 10,
            "Reactivation preserves first provenance and leaves other communities unchanged.");

        byte[] bookBytes = refreshed.Save(), catalogueBytes = east.Save();
        RejectDamage(bookBytes, bytes => KLEPRoutineBook.Load(bytes));
        RejectDamage(catalogueBytes, bytes => KLEPCommunityCatalogue.Load(bytes));
        Check(maker.Routines.Forget(wash) && reader.Routines.Forget(wash), "Remove the original holders.");
        var book = KLEPRoutineBook.Load(bookBytes);
        var restored = KLEPCommunityCatalogue.Load(catalogueBytes);
        Check(restored.Count == 2 && restored.Capacity == 2 && restored.Community == Site &&
            restored.Vocabulary == Vocabulary && restored.ActiveFor == 4 &&
            restored.Save().SequenceEqual(catalogueBytes) && book.Save().SequenceEqual(bookBytes) &&
            restored.Available(reader, Topic, 19, false, Local).Count == 0,
            "Round-trip both stores without renewing inactive knowledge.");
        var wrong = Person("wrong", "bench.2");
        var full = Person("full", capacity: 1);
        Learn(full, "bind");
        var restricted = new KLEPCharacter("restricted");
        restricted.ConfigureRoutines(Vocabulary, Ports, accepts: _ => false);
        var missing = new KLEPCharacter("missing");
        missing.ConfigureRoutines(Vocabulary, Ports.Skip(1));
        Check(!book.TryRead(visitor, Local) && !book.TryRead(wrong, Allow) &&
            !book.TryRead(full, Allow) && !book.TryRead(restricted, Allow) && !book.TryRead(missing, Allow) &&
            visitor.Routines.Count == 0 && wrong.Routines.Count == 0 &&
            full.Routines.Ids.Single() == bind && restricted.Routines.Count == 0 && missing.Routines.Count == 0,
            "Respect local admission, permission, vocabulary and personal capacity after restore.");
        var archived = restored.Available(reader, Topic, 19, true, Local).First();
        Check(book.TryRead(visitor, Allow) && !book.TryRead(visitor, Allow) &&
            restored.TryRead(archived, reader, 19, true, Local) && restored.Save().SequenceEqual(catalogueBytes) &&
            visitor.Routines.Forget(wash) && reader.Routines.TryGet(wash, out var retained) &&
            retained.Execute(new Bench("wash")).Passed,
            "Each reader owns a working copy. Reading alone cannot reactivate a stored procedure.");
    }
}
