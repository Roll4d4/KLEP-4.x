using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Emotion;
using Roll4d4.Klep.Ethics;
using Roll4d4.Klep.Memory;

// Host fixture. Stable physical identities and receipts are never fields on the public Keys.
public static class KeyHistoryChecks
{
    private static readonly KLEPKeyDefinition Front = new(new("front"), "Front Key",
        defaultLifetime: KLEPKeyLifetime.Persistent);
    private static readonly KLEPKeyDefinition Door = new(new("door"), "Working door",
        defaultLifetime: KLEPKeyLifetime.Persistent);
    private static readonly KLEPKeyDefinition Inspection = new(new("inspection"), "Inspection");
    private static readonly KLEPKeyDefinition Receipt = new(new("result"), "Result");

    private static KLEPKeyPayload Data(string field, KLEPKeyValue value) =>
        new(new Dictionary<string, KLEPKeyValue> { [field] = value });

    private static void Check(bool condition, string why)
    {
        if (!condition) throw new Exception("Key history: " + why);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("Key history expected " + typeof(T).Name);
    }

    private sealed class Step : KLEPExecutableBase
    {
        public Step(string id) : base(new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action,
            executionLocks: new[] { new KLEPLock("ready", "Ready", id == "use" ?
                new KLEPAll(new KLEPKeyPresent("front"), new KLEPKeyPresent("door")) :
                new KLEPKeyPresent("front")) }, baseAttractiveness: 1,
            declaredOutputs: id == "rewrite" ? new[] { Front } : null)) { }

        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext c)
        {
            if (StableId == "rewrite")
                foreach (var item in c.Keys.FindAll(Front.Id).Reverse())
                    c.Replace(item, Data("note", "oven"));
            return KLEPExecutableTickStatus.Succeeded;
        }
    }

    private static KLEPAgentTickTrace Tick(KLEPCharacter person, params string[] menu)
    {
        foreach (string action in menu) person.Neuron.RegisterExecutable(new Step(action));
        var trace = person.Tick();
        foreach (string action in menu) person.Neuron.RemoveExecutable(action);
        Check(trace.Decision.Fault == null, "fault in host option");
        return trace;
    }

    private static KLEPKeyFact Only(KLEPCharacter p) =>
        Tick(p).Decision.KeySnapshot.FindAll(Front.Id).Single();

    private static KLEPCharacter Person(string id)
    {
        bool Has(KLEPOutcome o, string field, bool flag) => o.Fields().Any(f =>
            f.field.Name == field && f.field.Value.TryGetBoolean(out var b) && b == flag);
        var value = new KLEPPreference("useful", 1, _ => new(.5f, 1, "tomorrow"),
            o => Has(o, "needed", true) ? 1f : Has(o, "needed", false) ? 0f : null);
        var ethics = new KLEPWeightedEthicsEvaluator<KLEPOutcome>("felt", "1", "valence", "arousal",
            KLEPEmotionVector.Zero, new[] { new KLEPWeightedEthicsRule<KLEPOutcome>("relief", 1,
                o => Has(o, "relief", true), new(.08f, 0), "relief") });
        var p = new KLEPCharacter(id, preferences: new[] { value }, outcomeEthics: ethics);
        p.RegisterDelayedConsequence("keep", Receipt, 2);
        p.RegisterDelayedConsequence("use", Receipt, 2);
        p.Neuron.KeyManager.RegisterModule("marks",
            new KLEPProperty("inspection", "opened", "bool", KLEPKeyValueKind.Boolean));
        p.Neuron.KeyManager.RegisterModule("surface",
            new KLEPProperty("front", "ridge", "mark", KLEPKeyValueKind.Integer));
        return p;
    }

    private static void Resolve(KLEPCharacter p, KLEPKeyPayload outcome) =>
        Check(p.TryResolveConsequence(p.Memory.PendingConsequences.Single().Id, outcome), "settlement");

    private static void Custody()
    {
        var history = new KLEPKeyHistory("town", 3, 8);
        history.SetTime(10);
        var a = Person("giver");
        var b = Person("recipient");
        var c = Person("visitor");
        KLEPKeyPayload Surface(string note) => Data("note", note).Merge(Data("ridge", 2));
        var pending = a.Neuron.AddKey(Front, Surface("stove"));
        var target = a.Neuron.AddKey(Front, Surface("stove")).OccurrenceId;
        a.Neuron.AddKey(Door);
        a.Neuron.AddKey(Inspection);
        Reject<InvalidOperationException>(() => history.Start(a.Neuron, pending));
        var snapshot = Tick(a).Decision.KeySnapshot;
        Reject<InvalidOperationException>(() => history.Start(a.Neuron, snapshot.FindAll(Inspection.Id).Single()));
        var twin = snapshot.FindAll(Front.Id).Single(f => f.OccurrenceId != target);
        var used = snapshot.FindAll(Front.Id).Single(f => f.OccurrenceId == target);
        long twinId = history.Start(a.Neuron, twin);
        long id = history.Start(a.Neuron, used, "smith");
        var personal = new KLEPPersonalLearning(a, "surface");
        var sight = personal.Observe(used.Payload);
        Reject<InvalidOperationException>(() => history.Start(a.Neuron, used));
        var grant = KLEPKeyExchange.CreateTakeGrant("stale", a.Neuron, used, b.Neuron);
        history.SetTime(20);
        var attempt = Tick(a, "use").Decision;
        // A physical latch sees only the second Key, despite two in the episode.
        var contact = attempt.KeySnapshot.FindAll(Front.Id).Single(f => f.OccurrenceId == target);
        bool opened = attempt.SelectedExecutableId == "use" && contact == used && attempt.KeySnapshot.Contains("door");
        Check(opened && history.ConfirmUse(a.Neuron, contact, 1, "opened door", opened) &&
            !history.ConfirmUse(a.Neuron, contact, 1, "replay", true) &&
            !history.ConfirmUse(b.Neuron, contact, 2, "stranger", true), "single participant");
        Resolve(a, Data("relief", opened));
        personal.Remember(sight, a.Memory.Recent(0));
        a.Neuron.KeyManager.Record("self", "my spare", "use", null, Data("opened", opened), true);
        var action = Tick(a, "rewrite").Decision;
        Check(action.Executions.SelectMany(e => e.Outputs).First().Target == used &&
            history.Inspect(id).Recent.Count == 1, "uncommitted output");
        Reject<InvalidOperationException>(() => history.Save());
        history.SetTime(22);
        var both = Tick(a).Decision.KeySnapshot.FindAll(Front.Id);
        var first = both.Single(f => history.SubjectOf(a.Neuron, f) == id);
        var second = both.Single(f => history.SubjectOf(a.Neuron, f) == twinId);
        var change = history.Inspect(id).Recent.Last();
        Check(change.Before == used.OccurrenceId && change.After == first.OccurrenceId &&
            first.OccurrenceId.Sequence < second.OccurrenceId.Sequence &&
            history.Inspect(twinId).Recent.Single().Before == twin.OccurrenceId &&
            both.All(f => f.Payload.TryGetText("note", out var note) && note == "oven") &&
            !KLEPKeyExchange.TakeKey("retry", grant, b.Neuron).Succeeded &&
            !history.ConfirmUse(a.Neuron, used, 2, "stale", true), "reversed identical replacements");
        var gift = KLEPKeyExchange.GiveKey("gift", a.Neuron, first, b.Neuron);
        Check(gift.Succeeded && !KLEPKeyExchange.GiveKey("again", a.Neuron, first, b.Neuron).Succeeded,
            "staged gift");
        var received = Only(b);
        Check(history.Inspect(id).Holder == "giver" && history.SubjectOf(b.Neuron, received) == null &&
            !history.ConfirmUse(b.Neuron, received, 2, "premature", false), "half delivery");
        Reject<InvalidOperationException>(() => history.Save());
        Check(Only(a) == second && history.SubjectOf(b.Neuron, received) == id &&
            history.Inspect(id).Holder == "recipient", "settled gift");
        var world = history.Save();
        var feeling = a.Position;
        a = KLEPCharacter.LoadLearning(a.SaveLearning(), () => Person("giver"));
        b = KLEPCharacter.LoadLearning(b.SaveLearning(), () => Person("recipient"));
        Check(feeling.X > 0 && a.Position == feeling && a.Neuron.KeyManager.Experiences.Single(e => e.Source == "self").Subject == "my spare" &&
            b.Position.X == 0 && b.Neuron.KeyManager.Experiences.Count == 0 && b.Memory.RecentCount == 0 &&
            Tick(b).Decision.KeySnapshot.Facts.Count == 0, "personal learning crossed custody");
        Reject<InvalidDataException>(() => KLEPKeyHistory.Load("elsewhere", world));
        history = KLEPKeyHistory.Load("town", world);
        world[0] ^= 1;
        Reject<InvalidDataException>(() => KLEPKeyHistory.Load("town", world));
        Reject<InvalidOperationException>(() => history.Save());
        b.Neuron.AddKey(Front, Surface("stove"));
        var wrong = Only(b);
        Check(!history.Rebind(id, b.Neuron, wrong) && b.Neuron.RemoveKey(wrong), "payload mismatch");
        a.Neuron.AddKey(Front, Surface("oven"));
        b.Neuron.AddKey(Front, Surface("oven"));
        var old = Only(a);
        var back = Only(b);
        Check(!history.Rebind(id, a.Neuron, old) && history.Rebind(id, b.Neuron, back) &&
            !history.Rebind(id, b.Neuron, back) && history.Rebind(twinId, a.Neuron, old) &&
            !history.ConfirmUse(b.Neuron, back, 1, "replay", true), "rebind");
        history.SetTime(null);
        var take = KLEPKeyExchange.CreateTakeGrant("take", b.Neuron, back, c.Neuron);
        Check(KLEPKeyExchange.TakeKey("collect", take, c.Neuron).Succeeded, "take");
        Tick(b);
        var third = Only(c);
        history.SetTime(25);
        Check(KLEPKeyExchange.TradeKeys("swap", a.Neuron, old, c.Neuron, third).Succeeded, "trade");
        var home = Only(a);
        var exchanged = Only(c);
        Check(history.SubjectOf(a.Neuron, home) == id && history.SubjectOf(c.Neuron, exchanged) == twinId,
            "trade identities");
        Check(KLEPKeyExchange.CopyKey("cut", a.Neuron, home, b.Neuron).Succeeded &&
            !KLEPKeyExchange.CopyKey("over capacity", a.Neuron, home, c.Neuron).Succeeded &&
            history.Count == 2, "bounded reservation");
        var copy = Only(b);
        long copyId = history.SubjectOf(b.Neuron, copy).Value;
        Check(copyId != id && history.SubjectOf(a.Neuron, Only(a)) == id, "copy stole identity");
        // The first owner sees the permitted ridges on both items. The copy fools them.
        personal = new KLEPPersonalLearning(a, "surface");
        var recognized = personal.Recognize(home.Payload, 1, 1);
        var mistake = personal.Recognize(copy.Payload, 1, 1);
        Check(personal.Recall(recognized.Encounter, "use").Single() ==
            personal.Recall(mistake.Encounter, "use").Single() &&
            new KLEPPersonalLearning(b, "surface").Recognize(copy.Payload, 1, 1).Encounter == null,
            "physical identity leaked into recognition");
        var restored = KLEPKeyHistory.Load("town", history.Save());
        var item = restored.Inspect(id);
        Check(item.Age == 15 && item.Origin.Detail == "smith" &&
            item.Recent.Select(e => e.Kind).SequenceEqual(new[] { KLEPKeyEventKind.Use, KLEPKeyEventKind.Replace,
                KLEPKeyEventKind.Give, KLEPKeyEventKind.Take, KLEPKeyEventKind.Trade }) &&
            item.Recent[0].Success == true && item.Recent[3].Time == null &&
            restored.Inspect(copyId).Recent.Count == 0 && restored.Inspect(copyId).CopiedFrom == id &&
            restored.Inspect(twinId).Age == null && restored.Inspect(twinId).LastUseReceipt == 0, "history chain");
        Console.WriteLine("Key custody: committed use counts original/twin/copy 1/0/0. Reversed rewrites, gift, reload, take and trade passed.");
    }

    private static KLEPKeyPayload Policy(string observer, string purpose, KLEPKeyRecord record)
    {
        if (observer != "reader" || purpose != "inspect") return null;
        var use = record.Recent.LastOrDefault(e => e.Kind == KLEPKeyEventKind.Use);
        return use == null ? null : Data("opened", use.Success.Value);
    }

    // Shared with the World consumer. A denied request yields no public fields,
    // even when the number, provenance and result of private attempts differ.
    public static bool? Discover(bool opened, bool authorized) =>
        Receive(Person(authorized ? "reader" : "peer"), opened).report;

    private static (KLEPKeyHistory history, long subject, bool? report) Receive(KLEPCharacter reader, bool opened)
    {
        var history = new KLEPKeyHistory("gift", 1, 4);
        var donor = Person("donor");
        donor.Neuron.AddKey(Front);
        var offered = Only(donor);
        long id = history.Start(donor.Neuron, offered, opened ? "secret maker" : "unknown maker");
        for (int i = 1; i <= (opened ? 9 : 1); ++i)
            Check(history.ConfirmUse(donor.Neuron, offered, i, "door", opened), "private use");
        Check(KLEPKeyExchange.GiveKey("offer", donor.Neuron, offered, reader.Neuron).Succeeded, "offer");
        Tick(donor);
        var held = Only(reader);
        Check(held.Payload.Count == 0 && history.SubjectOf(reader.Neuron, held) == id, "private payload leak");
        history = KLEPKeyHistory.Load("gift", history.Save());
        Check(history.Discover(id, "reader", "retell", Policy) == null &&
            history.Discover(id, "reader", "prompt", Policy) == null &&
            history.Discover(id, "reader", "inspect", null) == null, "onward permission");
        var report = history.Discover(id, reader.Neuron.StableId, "inspect", Policy);
        if (report == null) return (history, id, null);
        Check(report.Count == 1, "extra report data");
        Check(report.TryGetBoolean("opened", out var value), "report field");
        return (history, id, value);
    }

    private static (string evidence, string scores, string winner, string learning) Decide(bool opened, bool authorized)
    {
        var who = authorized ? "reader" : "peer";
        var reader = Person(who);
        foreach (bool success in new[] { true, false, false, true })
        {
            reader.Neuron.AddKey(Front);
            reader.Neuron.AddKey(Inspection, Data("opened", success));
            var trial = Tick(reader, "keep").Decision;
            Resolve(reader, Data("needed", success));
            Check(reader.Neuron.RemoveKey(trial.KeySnapshot.FindAll(Front.Id).Single()), "return spare");
        }
        var (history, subject, report) = Receive(reader, opened);
        Check(report.HasValue == authorized, "reader permission");
        if (report.HasValue) reader.Neuron.KeyManager.Record("inspection", "my spare", null, null,
            Data("opened", report.Value), true);
        reader = KLEPCharacter.LoadLearning(reader.SaveLearning(), () => Person(who));
        reader.Neuron.AddKey(Front);
        reader.Neuron.AddKey(Door);
        var inventory = Tick(reader).Decision.KeySnapshot;
        Check(history.Rebind(subject, reader.Neuron, inventory.FindAll(Front.Id).Single()), "reader rebind");
        var door = inventory.FindAll(Door.Id).Single();
        Check(reader.Neuron.RemoveKey(door), "remove door");
        var remembered = reader.Neuron.KeyManager.Experiences.LastOrDefault();
        if (remembered != null) reader.Neuron.AddKey(Inspection, remembered.After);
        var tick = Tick(reader, "keep", "give", "discard", "use");
        var decision = tick.Decision;
        var choices = decision.Candidates.ToDictionary(c => c.StableId);
        Check(!choices["use"].IsEligible && choices["use"].Score == null &&
            choices.Values.Count(c => c.IsEligible) == 3, "discovering history opened a Lock");
        string winner = decision.SelectedExecutableId;
        var item = decision.KeySnapshot.FindAll(Front.Id).Single();
        var donor = Person("donor");
        if (winner == "give")
            Check(KLEPKeyExchange.GiveKey("return", reader.Neuron, item, donor.Neuron).Succeeded, "give");
        else if (winner == "discard") Check(reader.Neuron.RemoveKey(item), "discard");
        else Resolve(reader, Data("needed", false));
        var mine = Tick(reader).Decision.KeySnapshot;
        var theirs = Tick(donor).Decision.KeySnapshot;
        Check(mine.Contains("front") == (winner == "keep") && theirs.Contains("front") == (winner == "give") &&
            !new Step("use").EvaluateEligibility(mine).IsEligible &&
            history.Inspect(subject).Holder == (winner == "keep" ? who : winner == "give" ? "donor" : null),
            "physical outcome");
        return (tick.EvidenceFingerprint.CanonicalId,
            string.Join(",", decision.Candidates.Select(c => c.StableId + "/" + c.Score?.ToString("R"))),
            winner, Convert.ToBase64String(reader.SaveLearning()));
    }

    private static void Boundaries()
    {
        var p = Person("owner");
        var history = new KLEPKeyHistory("test", 1, 3);
        p.Neuron.AddKey(Front);
        var key = Only(p);
        var id = history.Start(p.Neuron, key);
        var staged = p.Neuron.ReplaceKey(key, Data("note", "first"));
        p.Neuron.ReplaceKey(staged, Data("note", "last"));
        var changed = Only(p);
        Check(history.SubjectOf(p.Neuron, changed) == id &&
            history.Inspect(id).Recent.Single().Before == key.OccurrenceId, "collapsed pending edits");
        history.SetTime(99);
        history.SetTime(null);
        Reject<ArgumentOutOfRangeException>(() => history.SetTime(98));
        for (int i = 1; i <= 1000; i++)
            Check(history.ConfirmUse(p.Neuron, changed, i, "attempt", false), "bound");
        var record = KLEPKeyHistory.Load("test", history.Save()).Inspect(id);
        Check(record.Omitted == 998 && record.Recent.Count == 3 && record.Recent[0].Receipt == 998 &&
            record.Recent[2].Success == false && record.Recent[2].Time == null, "retention");
        Check(!history.ForgetRemoved(id) && p.Neuron.RemoveKey(changed), "remove");
        Tick(p);
        Check(KLEPKeyHistory.Load("test", history.Save()).Inspect(id).Holder == null &&
            history.ForgetRemoved(id), "retirement");
        p.Neuron.AddKey(Front);
        Check(history.Start(p.Neuron, Only(p)) > id, "reused subject");
    }

    private static void Interleaved(bool remove)
    {
        var from = Person("from");
        var to = Person("to");
        var history = new KLEPKeyHistory("world", 1, 4);
        from.Neuron.AddKey(Front);
        var item = Only(from);
        long subject = history.Start(from.Neuron, item);
        var clone = KLEPKeyHistory.Load("world", history.Save());
        Check(!clone.Rebind(subject, from.Neuron, item), "second ledger claimed a live store");
        var foreign = Person("foreign");
        foreign.Neuron.AddKey(Front);
        new KLEPKeyHistory("elsewhere", 1, 1).Start(foreign.Neuron, Only(foreign));
        Check(!KLEPKeyExchange.GiveKey("wrong", from.Neuron, item, foreign.Neuron).Succeeded &&
            KLEPKeyExchange.GiveKey("ok", from.Neuron, item, to.Neuron).Succeeded, "world routing");
        var incoming = Only(to);
        Check(!KLEPKeyExchange.GiveKey("early", to.Neuron, incoming, from.Neuron).Succeeded,
            "recipient re-gifted before departure");
        to.Neuron.ReplaceKey(incoming, Data("note", "edited"));
        var edited = Only(to);
        Check(history.SubjectOf(to.Neuron, edited) == null &&
            !history.ConfirmUse(to.Neuron, edited, 1, "early", false), "early use after incoming edit");
        if (remove)
        {
            Check(to.Neuron.RemoveKey(edited), "retire incoming");
            Tick(to);
        }
        Check(history.Inspect(subject).Recent.Count == 0, "partial chain exposed");
        Reject<InvalidOperationException>(() => history.Save());
        Tick(from);
        Check(history.ConfirmUse(to.Neuron, edited, 1, "late", false) == !remove, "recipient settlement");
        var final = KLEPKeyHistory.Load("world", history.Save()).Inspect(subject);
        Check(final.Holder == (remove ? null : "to") && final.Recent.Count == 3 &&
            final.Recent[0].Kind == KLEPKeyEventKind.Give &&
            final.Recent[1].Kind == KLEPKeyEventKind.Replace &&
            final.Recent[2].Kind == (remove ? KLEPKeyEventKind.Removed : KLEPKeyEventKind.Use),
            "recipient-first chain");
    }

    private static void SharedStore()
    {
        var global = new KLEPKeyStore("square", KLEPKeyScope.Global);
        var left = new KLEPCharacter("left", globalKeys: global);
        var right = new KLEPCharacter("right", globalKeys: global);
        var key = new KLEPKeyDefinition(new KLEPKeyId("well"), "Well", scope: KLEPKeyScope.Global,
            defaultLifetime: KLEPKeyLifetime.Persistent);
        global.CreateAndStage(key);
        global.CommitBoundary(1);
        var first = Tick(left).Decision.KeySnapshot.Facts.Single();
        var world = new KLEPKeyHistory("village", 1, 2);
        long id = world.Start(left.Neuron, first);
        var same = Tick(right).Decision.KeySnapshot.Facts.Single();
        Check(world.ConfirmUse(right.Neuron, same, 1, "draw", true), "shared participant");
        global.ReplaceAndStage(same, Data("full", false));
        global.CommitBoundary(2);
        var next = Tick(left).Decision.KeySnapshot.Facts.Single();
        var record = KLEPKeyHistory.Load("village", world.Save()).Inspect(id);
        Check(record.Holder == "square" && record.Recent[0].Holder == "right" &&
            world.SubjectOf(left.Neuron, next) == id, "shared replacement");
    }

    public static void Run()
    {
        Custody();
        Boundaries();
        Interleaved(false);
        Interleaved(true);
        SharedStore();
        Check(Decide(true, false) == Decide(false, false), "hidden evidence leaked");
        var a = Decide(true, true);
        var b = Decide(false, true);
        Check(a.evidence != b.evidence && a.scores != b.scores && a.winner == "keep" && b.winner != "keep" &&
            a.learning != b.learning, "authorized change");
        Console.WriteLine("Denied histories matched evidence, scores, choice and learning. Authorized inspection yielded " +
            a.winner + " versus " + b.winner + ". Door closed in all four decisions.");
    }
}
