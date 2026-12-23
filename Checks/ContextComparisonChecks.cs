using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

public static class ContextComparisonChecks
{
    private static readonly KLEPKeyDefinition Board = new(new KLEPKeyId("view"), "View");

    private sealed class Work : KLEPExecutableBase
    {
        private readonly bool pass;
        public Work(bool pass) : base(new KLEPExecutableDefinition("job", "Job", KLEPExecutableKind.Action,
            executionLocks: new[] { new KLEPLock("ready", "Ready", new KLEPKeyPresent("view")) },
            baseAttractiveness: 10)) => this.pass = pass;

        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) =>
            pass ? KLEPExecutableTickStatus.Succeeded : KLEPExecutableTickStatus.Failed;
    }

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    private static KLEPCharacter Person() => new("worker", memory: new KLEPMemory(ringSize: 32));

    private static void Record(KLEPCharacter p, KLEPKeyPayload fields, bool pass)
    {
        p.Neuron.AddKey(Board, fields);
        p.Neuron.RegisterExecutable(new Work(pass));
        var trace = p.Tick().Decision;
        Check(trace.Fault == null && trace.SelectedExecutableId == "job", "Missing completed observation.");
        p.Neuron.RemoveExecutable("job");
    }

    private static void CompareResults()
    {
        KLEPKeyPayload View(bool x, bool y, bool z) => new(new Dictionary<string, KLEPKeyValue>
            { ["x"] = x, ["y"] = y, ["z"] = z });
        var person = Person();
        var fields = new[] { "z", "y", "x" };
        KLEPContextComparison Read(KLEPKeyPayload current, KLEPContextWindow window) =>
            KLEPContextComparison.Read(person.Memory, Board.Id, current, fields,
                e => e.State == KLEPExecutableState.Succeeded ? 1 : 0, 2, window);
        var query = View(false, true, true);
        Check(Read(query, KLEPContextWindow.All).Status == KLEPContextStatus.Missing,
            "Empty history must abstain.");
        Record(person, query, false);
        for (int i = 0; i < 8; i++)
        {
            bool x = (i & 1) == 1, y = (i & 2) != 0;
            Record(person, View(x, y, y), x != y);
        }
        var saved = person.SaveLearning();
        person = KLEPCharacter.LoadLearning(saved, Person);
        Check(Read(query, KLEPContextWindow.All).Status == KLEPContextStatus.Conflict,
            "A contradiction must survive saving and block a full-history fit.");
        var supported = Read(query, KLEPContextWindow.ConsistentRecent);
        Check(supported.Estimate == 1 && supported.Observations == 9 && supported.Retained == 8 &&
            supported.OldestRetainedTick == 2 && supported.Fits.Count == 2 &&
            supported.Fits.All(f => f.Support == 2 && f.Fields.Count == 2 && f.Fields[0] == "x"),
            "Keep both equally supported pairs and only exclude the contradicted prefix.");
        var ambiguous = Read(View(false, true, false), KLEPContextWindow.ConsistentRecent);
        Check(ambiguous.Status == KLEPContextStatus.Disagreement && !ambiguous.Estimate.HasValue &&
            ambiguous.Fits.Select(f => f.Prediction).Distinct().Count() == 2 &&
            person.SaveLearning().SequenceEqual(saved), "No winning explanation may be selected by cue order.");
        var invalid = Read(KLEPKeyPayload.Empty, KLEPContextWindow.All);
        Check(invalid.Status == KLEPContextStatus.InvalidEvidence && !invalid.Estimate.HasValue,
            "Missing current cues must not be silently defaulted.");
    }

    private static void CompareDurations()
    {
        KLEPKeyPayload Lot(bool marker, KLEPKeyValue cue) => new(new Dictionary<string, KLEPKeyValue>
            { ["marker"] = marker, ["cue"] = cue });
        var longRun = Lot(true, 1);
        var shortRun = Lot(false, "1");
        KLEPContextComparison Read(KLEPCharacter p, KLEPKeyPayload current) =>
            KLEPContextComparison.Duration(p.Memory, Board.Id, current, new[] { "cue" }, "marker",
                minimumSupport: 2, window: KLEPContextWindow.All);
        var full = Person();
        var wrapped = new KLEPCharacter("short", memory: new KLEPMemory(ringSize: 7));
        foreach (var p in new[] { full, wrapped })
        {
            for (int i = 0; i < 8; ++i)
                Record(p, i % 4 == 3 ? shortRun : longRun, i % 2 == 0);
        }
        var closed = Read(full, longRun);
        Check(closed.Estimate == 3 && closed.Observations == 4 && closed.Fits.Single().Support == 2,
            "Integer and text cues must remain distinct across completed runs.");
        Check(Read(full, shortRun).Observations == 3 && Read(full, shortRun).Status == KLEPContextStatus.Thin,
            "An open run is not a duration receipt.");
        var partial = Read(wrapped, longRun);
        Check(partial.Observations == 3 && partial.Status == KLEPContextStatus.Thin && !partial.Estimate.HasValue,
            "Do not mistake a truncated old run for a shorter complete one.");
        Check(Read(full, Lot(false, 1)).Status == KLEPContextStatus.InvalidEvidence,
            "Changed cues within an unchanged run invalidate the duration projection.");
        double uses = Math.Max(0, closed.Estimate.Value - 1);
        var quote = KLEPOpportunityValue.Inspection(.25, .9, 100, 36, futureUses: uses);
        Check(quote.Future == 27 && quote.Net == 16, "Only the remaining uses justify this attempt.");
    }

    public static void Run()
    {
        CompareResults();
        CompareDurations();
    }
}
