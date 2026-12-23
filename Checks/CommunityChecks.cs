using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;

// A host outside the crossing vocabulary. The observer sees only settled public receipts.
public static class CommunityChecks
{
    private static void Check(bool ok, string reason)
    { if (!ok) throw new InvalidOperationException(reason); }

    private static readonly KLEPCommunityOption[] Options = {
        new KLEPCommunityOption("idle"),
        new KLEPCommunityOption("seal", new KLEPLock("seal.ready", "sealer", new KLEPKeyPresent("sealer"))),
        new KLEPCommunityOption("label", new KLEPLock("label.ready", "labeller", new KLEPKeyPresent("labeller")))
    };
    private static KLEPCommunitySituation Situation(params string[] keys) => new(new KLEPKeyPayload(
        new Dictionary<string, KLEPKeyValue> { ["batch"] = 8, ["warehouse"] = "north", ["cold"] = true, ["size"] = .5d }), keys);
    private static KLEPCommunityObservation Fact(string id, long tick, string source, string subject, string option,
        float? value, KLEPCommunitySituation cue, string result = "ready", KLEPCommunityStage stage = KLEPCommunityStage.Settled,
        bool? success = null) => new(id, tick, source, subject, option, value, cue, result, stage, success);

    private static KLEPCommunityJointRequirement Shipment()
    {
        var attempt = new KLEPAll(
            new KLEPKeyPresent(KLEPCommunityObserver.ExpectedKey("pack", "seal")),
            new KLEPKeyPresent(KLEPCommunityObserver.ExpectedKey("mark", "label")),
            new KLEPKeyPresent("sealer"), new KLEPKeyPresent("labeller"));
        return new KLEPCommunityJointRequirement("shipment", new KLEPLock("try", "compatible work", attempt),
            new KLEPLock("result", "dispatch", new KLEPAll(attempt, new KLEPKeyPresent("open"), new KLEPKeyPresent("timely"))));
    }

    private static KLEPCommunityRoster Roster(KLEPNeuron first, KLEPNeuron second, string firstToken = null, string secondToken = null)
    {
        var roster = new KLEPCommunityRoster();
        Check(roster.Bind("packer", first) && roster.Bind("marker", second), "Explicit binding");
        Check(roster.Join("dispatch", "packer", "pack", KLEPCommunityRight.All, membershipToken: firstToken) &&
            roster.Join("dispatch", "marker", "mark", KLEPCommunityRight.Observe, membershipToken: secondToken), "Explicit slots");
        return roster;
    }

    private static void CheckArchiveAndMembership()
    {
        var first = new KLEPNeuron("same");
        var second = new KLEPNeuron("same");
        var outsider = new KLEPNeuron("same");
        var roster = Roster(first, second);
        string firstToken = roster.MembershipToken("dispatch", "packer"), secondToken = roster.MembershipToken("dispatch", "marker");
        Check(!roster.Bind("another", first) && !roster.Bind("packer", outsider) && roster.Bind("outsider", outsider), "Identity alias");
        Check(!roster.Join("dispatch", "outsider", "pack", KLEPCommunityRight.Observe) &&
            roster.Join("night", "packer", "helper", KLEPCommunityRight.Observe), "Unique slot and overlapping membership");
        Check(roster.Allows("dispatch", "marker", KLEPCommunityRight.Observe) && !roster.Allows("dispatch", "marker", KLEPCommunityRight.Use) &&
            !roster.Allows("night", "packer", KLEPCommunityRight.Catalogue), "Independent purpose rights");
        bool allow = true;
        bool Policy(KLEPCommunityObservation f) => allow && f.Option != "private";
        var observer = new KLEPCommunityObserver("dispatch", roster, Policy, Options, 24);
        var overlap = new KLEPCommunityObserver("night", roster, _ => true, Options, 24);
        var pack = Situation("sealer");
        var mark = Situation("labeller");
        var open = Situation("sealer", "labeller", "open", "timely");
        var cues = new Dictionary<string, KLEPCommunitySituation> { ["packer"] = pack, ["marker"] = mark };
        for (int day = 1; day <= 8; day++)
        {
            string eventId = "batch-" + day;
            bool idle = day % 2 == 0;
            var a = Fact(eventId, day, "packer", "packer", idle ? "idle" : "seal", idle ? .1f : 1f, pack);
            var b = Fact(eventId, day, "marker", "marker", idle ? "idle" : "label", idle ? .1f : 1f, mark);
            Check(!observer.ObserveMember(outsider, a) && !observer.ObserveMember(first, b) &&
                !observer.ObserveMember(first, Fact(eventId, day, "packer", "packer", "private", .9f, pack)), "Boundary");
            Check(observer.ObserveMember(first, a) && observer.ObserveMember(second, b), "Actual receipt");
            Check(!observer.ObserveMember(first, a), "Exact report deduplication");
            if (day == 1) Check(overlap.ObserveMember(first, a), "Independent overlap admission");
        }
        Check(observer.MemberObservations("packer").Count == 8 && observer.MemberObservations("marker").Count == 8 &&
            overlap.MemberObservations("packer").Count == 1 && overlap.MemberObservations("marker").Count == 0, "Independent histories");
        Check(observer.MemberObservations("packer")[0].ObservedRole == "pack" &&
            observer.MemberObservations("packer")[0].MembershipToken == firstToken, "Retained membership provenance");
        var forecast = observer.Forecast(cues, open, 9, new[] { Shipment() });
        Check(forecast.Members["packer"].Selected == "seal" && forecast.Members["marker"].Selected == "label" &&
            forecast.Joints["shipment"].Attempt == true && forecast.Joints["shipment"].Feasible == true, "Compatible independent expectation");
        var closed = observer.Forecast(cues, Situation("sealer", "labeller", "timely"), 9, new[] { Shipment() });
        Check(closed.Joints["shipment"].Attempt == true && closed.Joints["shipment"].Feasible == false, "Physical closure");
        var late = observer.Forecast(cues, Situation("sealer", "labeller", "open"), 9, new[] { Shipment() });
        Check(late.Joints["shipment"].Attempt == true && late.Joints["shipment"].Feasible == false, "Late arrival");
        var missingTool = new Dictionary<string, KLEPCommunitySituation>(cues) { ["packer"] = Situation() };
        var withoutTool = observer.Forecast(missingTool, Situation("labeller", "open", "timely"), 9, new[] { Shipment() });
        Check(!withoutTool.Members["packer"].Candidates.Single(c => c.Option == "seal").Eligible &&
            withoutTool.Joints["shipment"].Attempt != true, "Missing personal tool");
        var missingCue = new Dictionary<string, KLEPCommunitySituation> { ["packer"] = pack };
        Check(observer.Forecast(missingCue, open, 9, new[] { Shipment() }).Joints["shipment"].Attempt == null, "Unknown member cue");
        Check(!observer.ObserveMember(first, Fact("stale", 8, "packer", "packer", "seal", .9f, pack)), "Sealed pre-commit chronology");
        foreach (var stage in new[] { KLEPCommunityStage.Eligibility, KLEPCommunityStage.IntendedContribution,
            KLEPCommunityStage.JointAttempt, KLEPCommunityStage.Command, KLEPCommunityStage.Execution, KLEPCommunityStage.Settled })
        {
            string result = stage == KLEPCommunityStage.Settled ? "blocked" : stage.ToString();
            Check(observer.ObserveCollective("packer", first, Fact("shipment-9", 9, "packer", "dispatch", "shipment",
                null, open, result, stage, stage == KLEPCommunityStage.Settled ? false : (bool?)null)), "Distinct collective stage");
        }
        Check(!observer.ObserveCollective("marker", second, Fact("shipment-9", 9, "marker", "dispatch", "shipment", null,
            open, "blocked", KLEPCommunityStage.Settled, false)), "Overlapping source and stage dedup");
        Check(observer.TryGetCollectiveObservation("shipment-9", KLEPCommunityStage.Settled, out var outcome) &&
            outcome.Successful == false && outcome.Completed == "blocked", "Command and actual settlement separate");
        Check(observer.ObserveMember(first, Fact("refusal-9", 9, "packer", "packer", "seal", null, pack, "declined", KLEPCommunityStage.Refused)), "Actual refusal");
        Check(observer.ObserveMember(first, Fact("reuse-10", 10, "packer", "packer", "seal", null, pack, "used", KLEPCommunityStage.Reuse)), "Later use");
        bool staleForecast = false;
        try { observer.ForecastMember("packer", pack, 10); } catch (InvalidOperationException) { staleForecast = true; }
        Check(staleForecast, "Same tick retrospective call disallowed");
        Check(observer.ForecastMember("packer", pack, 11).EvidenceCount == 8, "Refusal, command, execution and reuse are not extra learned receipts");
        var saved = observer.Save();
        var restoredFirst = new KLEPNeuron("same");
        var restoredSecond = new KLEPNeuron("same");
        var restoredRoster = Roster(restoredFirst, restoredSecond, firstToken, secondToken);
        var restored = KLEPCommunityObserver.Load(saved, "dispatch", restoredRoster, Policy, Options);
        Check(saved.SequenceEqual(restored.Save()), "Exact archive round trip");
        Check(!restored.ObserveMember(first, Fact("unbound-report", 11, "packer", "packer", "seal", .9f, pack)), "Stale live handle after restore");
        Check(restored.ForecastMember("packer", pack, 11).Selected == forecast.Members["packer"].Selected, "Forecast continuation");
        var corrupt = saved.ToArray(); corrupt[10] ^= 1;
        bool rejected = false;
        try { KLEPCommunityObserver.Load(corrupt, "dispatch", restoredRoster, Policy, Options); } catch (InvalidDataException) { rejected = true; }
        Check(rejected, "Corrupt observation archive");
        var newTenure = KLEPCommunityObserver.Load(saved, "dispatch", Roster(restoredFirst, restoredSecond), Policy, Options);
        Check(newTenure.MemberObservations("packer").Count == 0 && newTenure.CollectiveObservations().Count == 0, "Fresh tenure cannot alias archive");
        Check(restoredRoster.Join("dispatch", "packer", "pack", KLEPCommunityRight.Use, 12), "Rights changed");
        Check(restored.ForecastMember("packer", pack, 12) == null && !restored.ObserveMember(restoredFirst,
            Fact("revoked", 12, "packer", "packer", "seal", .9f, pack)), "Observe revoked independently of use");
        Check(restoredRoster.Join("dispatch", "packer", "pack", KLEPCommunityRight.All, 13) &&
            !restored.ObserveMember(restoredFirst, Fact("before-regrant", 12, "packer", "packer", "seal", .9f, pack)), "No backdated admission");
        Check(restoredRoster.Leave("dispatch", "packer") && restoredRoster.Join("dispatch", "packer", "pack", KLEPCommunityRight.All, 13), "Explicit rejoin");
        Check(restored.MemberObservations("packer").Count == 0 && restored.CollectiveObservations().Count == 0, "Departure resets local and collective records");
        Check(restoredRoster.Leave("dispatch", "marker") && restoredRoster.Join("dispatch", "packer", "mark", KLEPCommunityRight.Observe, 14), "Role reassignment");
        Check(restored.ForecastMember("packer", mark, 14).EvidenceCount == 0, "Role reassignment does not copy another account");
        allow = false;
        var scrubbed = KLEPCommunityObserver.Load(saved, "dispatch", Roster(new KLEPNeuron("same"), new KLEPNeuron("same"), firstToken, secondToken), Policy, Options);
        Check(scrubbed.MemberObservations("packer").Count == 0 && scrubbed.CollectiveObservations().Count == 0, "Reload reapplies disclosure policy");
        Console.WriteLine("Community: separate member/collective stages, refusal/reuse, forecast timing, physical constraints, membership identity and round trip passed.");
    }

    private static void CheckRightsTiming()
    {
        var worker = new KLEPNeuron("worker");
        var roster = new KLEPCommunityRoster();
        var observeCatalogue = KLEPCommunityRight.Observe | KLEPCommunityRight.Catalogue;
        Check(roster.Bind("worker", worker) && roster.Join("dock", "worker", "pack", observeCatalogue, 1), "Timed roster grant");
        var observer = new KLEPCommunityObserver("dock", roster, _ => true, Options);
        Check(roster.Join("dock", "worker", "pack", KLEPCommunityRight.Observe, 3) &&
            roster.AllowsAt("dock", "worker", KLEPCommunityRight.Observe, 2) &&
            !roster.AllowsAt("dock", "worker", KLEPCommunityRight.Catalogue, 2) &&
            observer.ObserveMember(worker, Fact("work-2", 2, "worker", "worker", "seal", .8f, Situation("sealer"))),
            "Unrelated catalogue revocation preserves continuous Observe grant");
        Check(roster.Join("dock", "worker", "pack", observeCatalogue, 5) &&
            roster.AllowsAt("dock", "worker", KLEPCommunityRight.Observe, 2) &&
            !roster.AllowsAt("dock", "worker", observeCatalogue, 4) &&
            roster.AllowsAt("dock", "worker", observeCatalogue, 5), "Purposes have separate effective times");
        Check(roster.Join("dock", "worker", "pack", KLEPCommunityRight.Catalogue, 6) &&
            roster.Join("dock", "worker", "pack", observeCatalogue, 7) &&
            !roster.AllowsAt("dock", "worker", KLEPCommunityRight.Observe, 6) &&
            roster.AllowsAt("dock", "worker", KLEPCommunityRight.Observe, 7) &&
            roster.AllowsAt("dock", "worker", KLEPCommunityRight.Catalogue, 5), "A new grant cannot backdate interrupted authority");
        Check(roster.Join("dock", "worker", "label", observeCatalogue, 8) &&
            !roster.AllowsAt("dock", "worker", KLEPCommunityRight.None, 7) &&
            !roster.AllowsAt("dock", "worker", KLEPCommunityRight.Observe, 7), "New role starts a new membership interval");
    }

    private static void CheckBoundsAndAggregate()
    {
        var aggregate = new KLEPCommunityAggregateObserver("ledger", _ => true, Options, new[] { "idle", "label", "seal" }, 2);
        var cue = Situation("sealer", "labeller");
        Check(!aggregate.Observe(Fact("private", 0, "packer", "packer", "seal", .8f, cue)), "Aggregate rejects constituent feed");
        for (int tick = 1; tick <= 5; tick++)
            Check(aggregate.Observe(Fact("collective-" + tick, tick, "ledger", "ledger", "label", .9f, cue)), "Aggregate evidence");
        Check(aggregate.Count == 2 && !aggregate.Observe(Fact("collective-1", 1, "ledger", "ledger", "label", .9f, cue)), "Bounded aggregate and stale replay");
        var aggregateSaved = aggregate.Save();
        var again = KLEPCommunityAggregateObserver.Load(aggregateSaved, "ledger", _ => true, Options, new[] { "idle", "label", "seal" });
        Check(again.Save().SequenceEqual(aggregateSaved) && again.Forecast(cue, 6).Selected == aggregate.Forecast(cue, 6).Selected, "Aggregate independent restore");

        long offAllocated = GC.GetAllocatedBytesForCurrentThread();
        var starts = new List<KLEPNeuron>();
        var roster = new KLEPCommunityRoster();
        for (int i = 0; i < 16; i++)
        {
            var neuron = new KLEPNeuron("worker-" + i);
            starts.Add(neuron); Check(roster.Bind("worker-" + i, neuron) && roster.Join("floor", "worker-" + i, "slot-" + i,
                KLEPCommunityRight.Observe), "Performance roster");
        }
        offAllocated = GC.GetAllocatedBytesForCurrentThread() - offAllocated;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var watch = Stopwatch.StartNew();
        for (int tick = 1; tick <= 32; tick++)
            for (int i = 0; i < starts.Count; i++)
            {
                var fact = Fact("job-" + tick, tick, "worker-" + i, "worker-" + i, "seal", .8f, cue);
                Check(fact.Tick == tick, "Matched host receipt with observer omitted");
            }
        long offReceiptBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        long offReceiptMs = watch.ElapsedMilliseconds;
        long heapBefore = GC.GetTotalMemory(true);
        before = GC.GetAllocatedBytesForCurrentThread(); watch.Restart();
        var observer = new KLEPCommunityObserver("floor", roster, _ => true, Options, 8, retainDepartedEvidence: true);
        for (int tick = 1; tick <= 32; tick++)
            for (int i = 0; i < starts.Count; i++)
                Check(observer.ObserveMember(starts[i], Fact("job-" + tick, tick, "worker-" + i, "worker-" + i,
                    "seal", .8f, cue)), "Bounded rolling member history");
        var saved = observer.Save();
        long admissionBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        long admissionMs = watch.ElapsedMilliseconds;
        long heapChange = GC.GetTotalMemory(true) - heapBefore;
        var input = Enumerable.Range(0, starts.Count).ToDictionary(i => "worker-" + i, _ => cue);
        before = GC.GetAllocatedBytesForCurrentThread(); watch.Restart();
        var forecast = observer.Forecast(input, cue, 33, Array.Empty<KLEPCommunityJointRequirement>());
        long forecastBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(forecast.Members.Count == 16 && forecast.Members.Values.All(x => x.EvidenceCount == 8) && saved.Length < 100000, "Bounded records and size");
        Check(roster.Leave("floor", "worker-0") && observer.MemberObservations("worker-0").Count == 8 &&
            observer.ForecastMember("worker-0", cue, 33) == null, "Designer retention with no current authority");
        Check(roster.Join("floor", "worker-0", "slot-0", KLEPCommunityRight.Observe, 33) &&
            observer.ForecastMember("worker-0", cue, 33).EvidenceCount == 8, "Retained experience remains with the same owner if designer permits");
        Check(observer.ObserveMember(starts[0], Fact("job-33", 33, "worker-0", "worker-0", "seal", .8f, cue)) &&
            observer.ForgetMember("worker-0") && !observer.ObserveMember(starts[0], Fact("job-33", 33, "worker-0", "worker-0", "seal", .8f, cue)), "Forgetting does not admit current duplicate");
        Console.WriteLine($"Community storage: off 0 rows/0-byte observer save; on 16 members x 8 rows/{saved.Length} bytes, approximate live heap change including save {heapChange} bytes.");
        Console.WriteLine($"Community allocation diagnostics: roster {offAllocated} bytes; 512 receipt constructions off {offReceiptBytes} bytes/{offReceiptMs} ms; 512 constructions + admissions + save on {admissionBytes} bytes/{admissionMs} ms; 16 member forecast {forecastBytes} bytes/{watch.ElapsedMilliseconds} ms.");
    }

    public static void Run() { CheckArchiveAndMembership(); CheckRightsTiming(); CheckBoundsAndAggregate(); }
}
