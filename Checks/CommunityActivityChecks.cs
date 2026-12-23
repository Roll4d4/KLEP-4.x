using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Memory;

// Engineering compatibility checks with actual independent native work and settlement.
// Historic C35A/C35B and original aggregate question scores stay in their frozen studies.
public static class CommunityActivityChecks
{
    private static void Check(bool ok, string reason)
    { if (!ok) throw new InvalidOperationException("Community activity: " + reason); }

    private static KLEPKeyPayload Board(params (string name, KLEPKeyValue value)[] fields) =>
        new KLEPKeyPayload(fields.ToDictionary(f => f.name, f => f.value));
    private static KLEPCommunityOption Option(string id, bool needsKey = true) => new KLEPCommunityOption(id,
        needsKey ? new[] { new KLEPLock(id + ".ready", id, new KLEPKeyPresent("ready." + id)) } : Array.Empty<KLEPLock>());
    private static KLEPCommunityCommitment Commit(long cost) => new KLEPCommunityCommitment(true,
        cost == 0 ? null : new Dictionary<string, long> { ["treasury"] = cost });
    private static KLEPCommunityActivityChooser Chooser(string id, KLEPCommunityOption[] options, string[] priority,
        Func<string, KLEPCommunitySituation, long, bool> authorize = null,
        Func<KLEPCommunityActivityRecord, KLEPCommunityActivityOutcome, long, bool> observe = null) =>
        new KLEPCommunityActivityChooser(id, options, authorize ?? ((a, s, t) => true),
            observe ?? ((a, o, t) => true), priority);
    private static KLEPCommunityActivityChooser Restore(KLEPCommunityActivityChooser chooser, byte[] bytes,
        KLEPCommunityOption[] options, string[] priority) =>
        KLEPCommunityActivityChooser.Load(bytes, chooser.Id, options, (a, s, t) => true, (a, o, t) => true, priority);
    private static float Material(int net) => (net * 10 + 10) / 30f;

    private sealed class WorkAction : KLEPExecutableBase
    {
        private readonly Action work;
        internal WorkAction(string id, KLEPCommunityOption option, float posted, Action work) :
            base(new KLEPExecutableDefinition(id, option.Id, KLEPExecutableKind.Action,
                executionLocks: option.Locks, baseAttractiveness: posted)) { this.work = work; }
        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
        { work(); return KLEPExecutableTickStatus.Succeeded; }
    }

    // This ordinary individual uses neither the group chooser nor any observer.
    private sealed class Worker
    {
        private readonly KLEPCharacter actor;
        private readonly KLEPCommunityOption[] menu;
        private readonly Dictionary<string, string> ids;
        private static readonly KLEPKeyDefinition BoardKey = new KLEPKeyDefinition(new KLEPKeyId("private.board"), "own cues");
        private static readonly KLEPKeyDefinition Receipt = new KLEPKeyDefinition(new KLEPKeyId("private.receipt"), "own return");
        internal Worker(KLEPCommunityOption[] options, string[] priority)
        {
            menu = options;
            ids = priority.Select((name, i) => (name, id: "private." + i)).ToDictionary(p => p.name, p => p.id);
            var preference = new KLEPPreference("material", 2, _ => new KLEPDesireAssessment(.5f, 1, "own result"),
                o => o.Fields().Where(f => f.key == Receipt.Id && f.field.Name == "satisfaction")
                    .Select(f => f.field.Value.TryGetNumber(out double n) ? (float?)n : null).SingleOrDefault());
            actor = new KLEPCharacter("individual", memory: new KLEPMemory(ringSize: 128) { PartialRecallEnabled = true },
                preferences: new[] { preference }, enableExploration: true);
            foreach (string id in ids.Values) actor.RegisterDelayedConsequence(id, Receipt, 2);
        }
        internal string Act(KLEPCommunitySituation situation, Func<string, float> posted = null)
        {
            if (actor.Memory.Tick > 0) foreach (string id in ids.Values) actor.Neuron.RemoveExecutable(id);
            actor.Neuron.AddKey(BoardKey, situation.Board);
            foreach (string key in situation.AvailableKeys) actor.Neuron.AddKey(new KLEPKeyDefinition(new KLEPKeyId(key), key));
            string invoked = null;
            foreach (var option in menu)
                actor.Neuron.RegisterExecutable(new WorkAction(ids[option.Id], option, posted?.Invoke(option.Id) ?? 0, () => invoked = option.Id));
            var trace = actor.Tick();
            Check(trace.Decision.Fault == null && !trace.WasObserverConsulted &&
                trace.Decision.SelectedExecutableId == (invoked == null ? null : ids[invoked]), "native personal execution");
            return invoked;
        }
        internal void Settle(string action, int net)
        {
            if (action != null)
                Check(actor.TryResolveConsequence(actor.Memory.PendingConsequences.Single().Id,
                    Board(("satisfaction", Material(net)))), "own actual wage");
        }
    }

    private static string Other(string route) => route == "R" ? "S" : "R";
    private static bool Route(string action) => action == "R" || action == "S";
    private static KLEPCommunitySituation RouteBoard(bool r, bool s, string funded, int? bank)
    {
        var fields = new Dictionary<string, KLEPKeyValue> { ["r"] = r, ["s"] = s, ["funded"] = funded == "R" ? 1 : funded == "S" ? 2 : 0 };
        if (bank.HasValue) fields.Add("treasury", bank.Value);
        return new KLEPCommunitySituation(new KLEPKeyPayload(fields), new[] { "R", "S" }.Where(a => a == "R" ? r : s).Select(a => "ready." + a));
    }

    private static void ActivityChoice()
    {
        int retained = 0, withheld = 0, delivered = 0, split = 0, unfunded = 0;
        int publicNet = 0, privateNet = 0, withheldPublic = 0, withheldPrivate = 0;
        for (int start = 0; start < 16; start++)
        {
            int setting = start % 8;
            string first = setting % 2 == 0 ? "R" : "S", training = setting / 2 % 2 == 0 ? first : Other(first);
            string[] order = { first, Other(first), "P" };
            var menu = new[] { Option("R"), Option("S"), Option("P", false) };
            if (start >= 8) Array.Reverse(menu);
            foreach (string good in new[] { first, Other(first) })
            {
                Dictionary<string, float?> retainedScores = null;
                for (int wages = 0; wages < 3; wages++)
                {
                    string Preferred(int side) => wages == 0 ? first : wages == 1 ? Other(first) :
                        side == setting / 4 % 2 ? first : Other(first);
                    for (int arm = 0; arm < 2; arm++)
                    {
                        bool retain = arm == 0;
                        var group = Chooser("shipping", menu, order);
                        var workers = new[] { new Worker(menu, order), new Worker(menu, order) };
                        int bank = 6;
                        for (int day = 1; day <= 3; day++)
                        {
                            bool r = day == 3 || (day == 1 ? training : Other(training)) == "R";
                            bool s = day == 3 || (day == 1 ? training : Other(training)) == "S";
                            int priorBank = bank, setup = 0, maintenance = 0;
                            string funded = "P";
                            string eventId = "day-" + day;
                            var decision = group.ChooseAndExecute(eventId, day, RouteBoard(r, s, "P", bank), (e, activity) =>
                            {
                                Check(e == eventId && setup == 0 && maintenance == 0, "one real setup");
                                if (Route(activity)) { funded = activity; setup = 1; bank--; }
                                else maintenance = 1;
                                return Commit(setup);
                            });
                            Check(decision.Activity.Commitment.Executed && bank == priorBank - setup, "actual public debit");
                            if (day < 3) Check(funded == (day == 1 ? training : Other(training)), "matched training acts");
                            else if (retain)
                            {
                                Check(funded == good && setup == 1, "receipt reversal selects profitable route");
                                var scores = decision.Candidates.ToDictionary(c => c.Option, c => c.Score);
                                if (retainedScores == null) retainedScores = scores;
                                else Check(scores.All(p => p.Value == retainedScores[p.Key]), "private histories cannot alter public scoring");
                                retained++;
                            }
                            else { Check(decision.Activity.Selected == "P" && setup == 0, "withholding keeps maintenance"); withheld++; }

                            var parts = new string[2];
                            foreach (int side in new[] { (setting + day) % 2, 1 - (setting + day) % 2 })
                                parts[side] = workers[side].Act(RouteBoard(r, s, funded, null));
                            bool matched = Route(parts[0]) && parts[0] == parts[1];
                            bool complete = matched && parts[0] == funded && (day == 3 || funded == good);
                            int gross = maintenance + (complete ? 3 : 0);
                            bank += gross;
                            int groupNet = gross - setup;
                            Check(bank == priorBank + groupNet, "public reconciliation");
                            int memberNet = 0;
                            for (int side = 0; side < 2; side++)
                            {
                                int cost = Route(parts[side]) ? 1 : 0;
                                int pay = parts[side] == "P" ? 1 : cost == 0 ? 0 :
                                    day < 3 ? (parts[side] == Preferred(side) ? 3 : 0) : complete ? 3 : 0;
                                memberNet += pay - cost;
                                workers[side].Settle(parts[side], pay - cost);
                            }
                            if (day == 3)
                            {
                                Check(parts[0] == Preferred(0) && parts[1] == Preferred(1), "member native decisions follow their own earned wages");
                                if (retain)
                                {
                                    if (complete) delivered++;
                                    else if (matched) unfunded++;
                                    else split++;
                                    publicNet += groupNet; privateNet += memberNet;
                                }
                                else { withheldPublic += groupNet; withheldPrivate += memberNet; }
                            }
                            Check(group.Settle(eventId, day, retain || day == 3 ?
                                new KLEPCommunityActivityOutcome(Material(groupNet), physicalCompletion: complete) : null),
                                "actual public consequence");
                        }
                    }
                }
            }
        }
        Check(retained == 96 && withheld == 96 && delivered == 32 && split == 32 && unfunded == 32 &&
            publicNet == 0 && privateNet == 0 && withheldPublic == 96 && withheldPrivate == -192, "activity control accounts");
        Console.WriteLine("Community activity: 96/96 receipt reversals and 96/96 withheld maintenance; 32 deliveries, 32 splits, 32 unfunded matches; public/private net 0/0 versus 96/-192.");
    }

    private static KLEPCommunitySituation WorkshopBoard(int session, bool? b, bool? c) 
    {
        var fields = new Dictionary<string, KLEPKeyValue> { ["phase"] = 0, ["wage"] = 0, ["label"] = session };
        if (b.HasValue) fields.Add("b", b.Value);
        if (c.HasValue) fields.Add("c", c.Value);
        return new KLEPCommunitySituation(new KLEPKeyPayload(fields), new[] { "ready.Open", "ready.Maintenance" });
    }
    private static KLEPCommunitySituation PersonalWorkshopBoard(int phase, int wage, bool? venue = null)
    {
        var fields = new Dictionary<string, KLEPKeyValue> { ["phase"] = phase, ["wage"] = wage };
        if (venue.HasValue) fields.Add("venue", venue.Value);
        return new KLEPCommunitySituation(new KLEPKeyPayload(fields), new[] { "ready.Stock" }
            .Concat(phase == 1 ? new[] { "ready.Join" } : phase == 2 ? new[] { "ready.Stay" } : Array.Empty<string>()));
    }

    private static bool SameEstimate(KLEPCommunityParticipationEstimate a, KLEPCommunityParticipationEstimate b) =>
        a.Source == b.Source && a.Arrivals.Value == b.Arrivals.Value && a.Arrivals.Observed == b.Arrivals.Observed &&
        a.TimelyContributions.Value == b.TimelyContributions.Value && a.TimelyContributions.Observed == b.TimelyContributions.Observed &&
        a.Sufficient.Value == b.Sufficient.Value && a.Sufficient.Observed == b.Sufficient.Observed &&
        a.PhysicalCompletion.Value == b.PhysicalCompletion.Value && a.PhysicalCompletion.Observed == b.PhysicalCompletion.Observed;

    private static void Participation()
    {
        int visible = 0, masked = 0, withheld = 0, hidden = 0, completeCorrect = 0, enoughCorrect = 0;
        foreach (int start in Enumerable.Range(0, 16))
        {
            int setting = start % 8;
            var groupMenu = new[] { Option("Open"), Option("Maintenance") };
            var workerMenu = new[] { Option("Join"), Option("Stay"), Option("Stock") };
            string[] groupOrder = { "Open", "Maintenance" }, workerOrder = { "Join", "Stay", "Stock" };
            if (start >= 8) { Array.Reverse(groupMenu); Array.Reverse(workerMenu); }
            var schedule = new[] { (false, false), (true, false), (false, true), (true, true) };
            if (setting / 4 % 2 != 0) Array.Reverse(schedule);
            KLEPCommunityParticipationEstimate matchedLow = null;
            foreach (string condition in new[] { "Low", "High", "NoShow", "Leave", "Jam", "MaskLow", "MaskHigh" })
            {
                foreach (bool retain in new[] { true, false })
                {
                    var group = Chooser("workshop", groupMenu, groupOrder);
                    for (int session = 1; session <= 5; session++)
                    {
                        bool probe = session == 5;
                        var (market, incidental) = probe ? (condition == "High" || condition == "MaskHigh", setting % 2 == 0) :
                            schedule[(session - 1 + setting % 4) % 4];
                        bool active = market ^ (setting / 2 % 2 != 0);
                        var (b, c) = setting % 2 == 0 ? (active, incidental) : (incidental, active);
                        bool mask = probe && condition.StartsWith("Mask", StringComparison.Ordinal);
                        var situation = WorkshopBoard(session, mask ? (bool?)null : b, mask ? (bool?)null : c);
                        var workers = new[] { new Worker(workerMenu, workerOrder), new Worker(workerMenu, workerOrder) };
                        int affected = setting / 4 % 2;
                        for (int side = 0; side < 2; side++)
                            for (int phase = 1; phase <= 3; phase++)
                            {
                                bool reject = probe && side == affected &&
                                    ((condition == "NoShow" && phase == 1) || (condition == "Leave" && phase == 2));
                                string actual = workers[side].Act(PersonalWorkshopBoard(phase, 0));
                                Check(actual == new[] { "Join", "Stay", "Stock" }[phase - 1], "actual private practice");
                                workers[side].Settle(actual, phase == 3 ? 1 : reject ? -1 : 2);
                            }
                        if (probe)
                        {
                            var save = group.Save();
                            group = Restore(group, save, groupMenu, groupOrder);
                            Check(save.SequenceEqual(group.Save()), "participation restore bytes");
                        }
                        byte[] before = group.Save();
                        var expectation = group.EstimateParticipation("Open", situation, session);
                        Check(SameEstimate(expectation, group.EstimateParticipation("Open", situation, session)) &&
                            before.SequenceEqual(group.Save()), "read-only repeated estimate");
                        bool rig = false; int publicImmediate = 0;
                        var choice = group.ChooseAndExecute("session-" + session, session, situation, (e, a) =>
                        {
                            rig = a == "Open"; publicImmediate += rig ? 7 - 1 : 1;
                            return Commit(rig ? 1 : 0);
                        }, a => a == "Open" ? .6f : .1f);
                        Check(rig && publicImmediate == 6 && choice.Activity.Commitment.Resources["treasury"] == 1 &&
                            SameEstimate(expectation, choice.Participation), "actual workshop and advance estimate");
                        if (probe)
                        {
                            if (!retain || mask)
                            {
                                Check(expectation.Sufficient.Value == null && expectation.PhysicalCompletion.Value == null &&
                                    expectation.Sufficient.Observed == 0 && expectation.PhysicalCompletion.Observed == 0,
                                    "masked or withheld evidence abstains");
                                if (retain) masked++; else withheld++;
                            }
                            else
                            {
                                Check(expectation.Arrivals.Value == 2 && expectation.TimelyContributions.Value == (market ? 1 : 2) &&
                                    expectation.Sufficient.Value == (market ? 0 : 1) && expectation.PhysicalCompletion.Value == (market ? 0 : 1) &&
                                    expectation.Arrivals.Observed > 0 && expectation.TimelyContributions.Observed > 0 &&
                                    expectation.Sufficient.Observed > 0 && expectation.PhysicalCompletion.Observed > 0, "visible context native forecast");
                                if (condition == "Low") matchedLow = expectation;
                                if (condition == "Low" || condition == "High") visible++;
                                else { hidden++; Check(SameEstimate(matchedLow, expectation), "hidden changes cannot alter advance estimate"); }
                            }
                        }
                        var joined = new bool[2]; var stayed = new bool[2];
                        var join = new string[2];
                        foreach (int side in new[] { (setting + session) % 2, 1 - (setting + session) % 2 })
                        {
                            join[side] = workers[side].Act(PersonalWorkshopBoard(1, 0, rig));
                            joined[side] = join[side] == "Join";
                        }
                        for (int side = 0; side < 2; side++) workers[side].Settle(join[side], joined[side] ? 2 : 1);
                        var finish = new string[2];
                        foreach (int side in new[] { 1 - (setting + session) % 2, (setting + session) % 2 }.Where(i => joined[i]))
                        {
                            int wage = market && side == affected ? 6 : 0;
                            finish[side] = workers[side].Act(PersonalWorkshopBoard(2, wage, rig), a => a == "Stock" ? wage * .1f : 0);
                            stayed[side] = finish[side] == "Stay";
                        }
                        for (int side = 0; side < 2; side++)
                            if (joined[side]) workers[side].Settle(finish[side], stayed[side] ? 2 : 1);
                        int arrived = joined.Count(x => x), timely = stayed.Count(x => x);
                        bool enough = timely == 2, complete = enough && !(probe && condition == "Jam");
                        if (probe)
                        {
                            Check(arrived == (condition == "NoShow" ? 1 : 2) &&
                                timely == (market || condition == "NoShow" || condition == "Leave" ? 1 : 2) &&
                                complete == (condition == "Low" || condition == "MaskLow"), "distinct actual matched outcomes");
                            if (retain)
                            {
                                if (expectation.Sufficient.Value == (enough ? 1 : 0)) enoughCorrect++;
                                if (expectation.PhysicalCompletion.Value == (complete ? 1 : 0)) completeCorrect++;
                            }
                        }
                        Check(group.Settle("session-" + session, session, retain || probe ?
                            new KLEPCommunityActivityOutcome(Material(complete ? 2 : 0), arrived, timely, enough, complete) : null),
                            "separate actual arrival, timely work and completion");
                    }
                }
            }
        }
        Check(visible == 32 && masked == 32 && withheld == 112 && hidden == 48 &&
            enoughCorrect == 48 && completeCorrect == 32, "participation engineering control counts");
        Console.WriteLine("Community participation: visible 32/32 sufficient and completion; hidden/visible retained 48/112 sufficient, 32/112 completion, 32 abstentions each; 112 withheld abstentions.");
    }

    private static void BoundariesAndCost()
    {
        var menu = new[] { Option("Open") };
        string[] order = { "Open" };
        var cue = new KLEPCommunitySituation(Board(("condition", true)), new[] { "ready.Open" });
        bool canAct = false, canObserve = true;
        var chooser = Chooser("bounded", menu, order, (a, s, t) => canAct, (a, o, t) => canObserve);
        int calls = 0;
        var denied = chooser.ChooseAndExecute("denied", 0, cue, (e, a) => { calls++; return Commit(1); });
        Check(denied.Activity.Selected == null && calls == 0 && !denied.Activity.Commitment.Executed, "separate execution permission");
        canAct = true;
        var rejected = chooser.ChooseAndExecute("rejected", 1, cue, (e, a) => { calls++; return new KLEPCommunityCommitment(false); }, _ => 10);
        Check(rejected.Activity.Selected == "Open" && !rejected.Activity.Commitment.Executed &&
            rejected.Activity.Commitment.Resources.Count == 0 && !chooser.Settle("rejected", 1, new KLEPCommunityActivityOutcome(1)), "rejected host execution spends nothing");
        var active = chooser.ChooseAndExecute("active", 2, cue, (e, a) => { calls++; return Commit(1); }, _ => 10);
        var bytes = chooser.Save();
        var restored = Restore(chooser, bytes, menu, order);
        Check(bytes.SequenceEqual(restored.Save()) && restored.Pending.EventId == "active" && calls == 2, "pending restore performs no debit");
        bool duplicate = false;
        try { restored.ChooseAndExecute("active", 3, cue, (e, a) => { calls++; return Commit(1); }); }
        catch (InvalidOperationException) { duplicate = true; }
        Check(duplicate && calls == 2 && !restored.Settle("unrelated", 3, null), "no duplicate or foreign commitment");
        Check(restored.Settle("active", 3, new KLEPCommunityActivityOutcome(.8f, 0, null, false, null)) &&
            !restored.Settle("active", 3, new KLEPCommunityActivityOutcome(.8f)), "exactly once settlement");
        var measure = restored.EstimateParticipation("Open", cue, 4);
        Check(measure.Arrivals.Value == 0 && measure.Arrivals.Observed == 1 && measure.TimelyContributions.Value == null &&
            measure.Sufficient.Value == 0 && measure.Sufficient.Observed == 1 && measure.PhysicalCompletion.Observed == 0,
            "observed zero and absent fields remain distinct");
        bool wrongOwner = false;
        try { KLEPCommunityActivityChooser.Load(bytes, "foreign", menu, (a, s, t) => true, (a, o, t) => true, order); }
        catch (InvalidDataException) { wrongOwner = true; }
        Check(wrongOwner, "archive owner binding");
        bytes[10] ^= 1;
        bool corrupt = false;
        try { Restore(chooser, bytes, menu, order); } catch (InvalidDataException) { corrupt = true; }
        Check(corrupt, "archive checksum");
        canObserve = false;
        Check(chooser.Settle("active", 2, new KLEPCommunityActivityOutcome(1, 2, 2, true, true)) &&
            chooser.Activities().Last().Outcome == null && chooser.EstimateParticipation("Open", cue, 3).Arrivals.Value == null,
            "denied receipt is not a zero or extra contribution");
        bool callbackFailed = false;
        try { chooser.ChooseAndExecute("fault", 3, cue, (e, a) => throw new IOException("host unavailable"), _ => 10); }
        catch (InvalidOperationException error) { callbackFailed = error.InnerException is IOException; }
        Check(callbackFailed && chooser.Pending == null && chooser.Activities().Last().EventId == "fault" &&
            !chooser.Activities().Last().Commitment.Executed, "host failure before debit remains a rejected attempt");
        var failedSave = chooser.Save();
        var afterFault = Restore(chooser, failedSave, menu, order);
        Check(failedSave.SequenceEqual(afterFault.Save()) &&
            afterFault.ChooseAndExecute("next", 4, cue, (e, a) => Commit(1), _ => 10).Activity.Commitment.Executed &&
            afterFault.Settle("next", 4, null), "reconciled host failure permits a distinct next event after restore");
        for (int t = 4; t <= 140; t++)
        {
            restored.ChooseAndExecute("event-" + t, t, cue, (e, a) => Commit(1), _ => 10);
            Check(restored.Settle("event-" + t, t, new KLEPCommunityActivityOutcome(.8f, 2, 1, false, false)), "rolling settlement");
        }
        Check(restored.Activities().Count == 128, "bounded activity audit");
        bool stale = false;
        try { restored.ChooseAndExecute("active", 2, cue, (e, a) => Commit(1)); } catch (InvalidOperationException) { stale = true; }
        Check(stale, "evicted old occurrence cannot replay at its trusted tick");
        var saved = restored.Save();
        var roundtrip = Restore(restored, saved, menu, order);
        Check(saved.SequenceEqual(roundtrip.Save()), "bounded learned evidence round trip");
        roundtrip.EstimateParticipation("Open", cue, 141);
        var watch = Stopwatch.StartNew();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        const int iterations = 16;
        for (int i = 0; i < iterations; i++)
            Check(roundtrip.EstimateParticipation("Open", cue, 141).Sufficient.Observed > 1, "diagnostic estimate");
        long used = GC.GetAllocatedBytesForCurrentThread() - allocated;
        watch.Stop();
        Check(saved.SequenceEqual(roundtrip.Save()), "diagnostic reads do not mutate evidence");
        Console.WriteLine("Community participation diagnostic: " + iterations + " repeated estimates, Allocated bytes " + used +
            ", elapsed ms " + watch.ElapsedMilliseconds + ", saved activity evidence bytes " + saved.Length + ".");
    }

    public static void Run()
    {
        ActivityChoice();
        Participation();
        BoundariesAndCost();
    }
}
