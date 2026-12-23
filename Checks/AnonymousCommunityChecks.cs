using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Roll4d4.Klep;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

public static class AnonymousCommunityChecks
{
    private static void Check(bool condition, string reason)
    { if (!condition) throw new InvalidOperationException(reason); }

    private static readonly KLEPCommunityOption[] Menu = {
        new KLEPCommunityOption("outside"), new KLEPCommunityOption("east"), new KLEPCommunityOption("west")
    };
    private static readonly string[] Priority = { "outside", "east", "west" };
    private static readonly KLEPCommunitySituation Public = new(new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> {
        ["board"] = "warehouse", ["open"] = true, ["distance"] = 2, ["price"] = .25d }), new[] { "dock", "open" });

    private static KLEPCommunityRoster Roster(KLEPNeuron a, KLEPNeuron b, bool reversed = false)
    {
        var roster = new KLEPCommunityRoster();
        foreach (var actor in reversed ? new[] { b, a } : new[] { a, b })
        {
            Check(roster.Bind(actor.StableId, actor) && roster.Join("workshop", actor.StableId, "slot-" + actor.StableId,
                KLEPCommunityRight.Observe, membershipToken: "token-" + actor.StableId), "Anonymous roster binding");
        }
        return roster;
    }

    private static KLEPCommunityAnonymousAttempt Attempt(string id, KLEPNeuron source, string family,
        float? satisfaction, string consequence = null, bool? success = null) =>
        new(id, source.StableId, source, family, satisfaction, consequence, success);

    private static KLEPCommunityAnonymousObserver Observer(KLEPCommunityRoster roster,
        Func<string, long, KLEPCommunityAnonymousAttempt, bool> permitAttempt = null,
        Func<KLEPCommunityAnonymousEvent, bool> permitEvent = null, int capacity = 128) =>
        new("workshop", roster, permitAttempt ?? ((_, _, _) => true), permitEvent ?? (_ => true), Menu, Priority, capacity);

    private static void Admit(KLEPCommunityAnonymousObserver observer, KLEPNeuron a, KLEPNeuron b, bool reversed)
    {
        int tick = 0;
        void Event(string result, bool complete, params KLEPCommunityAnonymousAttempt[] attempts)
        {
            tick++;
            var reporter = reversed ? b : a;
            Check(observer.ObserveSettledEvent("event-" + tick, tick, reporter.StableId, reporter, Public,
                reversed ? attempts.Reverse() : attempts, physicalOutcome: result, physicalCompletion: complete), "Anonymous settlement");
        }
        Event("blocked", false, Attempt("private-attempt-1", a, "east", .0f, "spent", true),
            Attempt("private-attempt-2", b, "west", .0f, "spent", true));
        Event("blocked", false, Attempt("private-attempt-3", a, "east", .0f, "spent", true),
            Attempt("private-attempt-4", b, "outside", 1f, "wage", true));
        Event("delivered", true, Attempt("private-attempt-5", a, "east", .75f, "part", true),
            Attempt("private-attempt-6", b, "east", .75f, "part", true));
        Event("jam", false, Attempt("private-attempt-7", a, "east", .0f, "part", true),
            Attempt("private-attempt-8", b, "east", .0f, "part", true));
    }

    private static KLEPCommunityObservation AggregateFact(string eventId, long tick, string group, string option,
        float? satisfaction, KLEPCommunityAnonymousEvent observation) => new(eventId, tick, group, group, option,
        satisfaction, Public, observation.PhysicalOutcome, successful: observation.PhysicalCompletion);

    private static void AttributionAndPrivacy()
    {
        var a = new KLEPCharacter("private-first"); var b = new KLEPCharacter("private-second");
        var beforeA = a.SaveLearning(); var beforeB = b.SaveLearning();
        var roster = Roster(a.Neuron, b.Neuron);
        var anonymous = Observer(roster);
        Admit(anonymous, a.Neuron, b.Neuron, false);
        var events = anonymous.Observations();
        Check(events.Count == 4 && events[0].ObservedAttemptCount == 2 && events[0].Families.Count == 2 &&
            events[0].Families.All(f => f.AttemptCount == 1 && f.MeanSatisfaction == 0) &&
            events[0].PhysicalCompletion == false, "Split actual expenses lost their family attribution");
        Check(events[1].Families.Single(f => f.Family == "east").MeanSatisfaction == 0 &&
            events[1].Families.Single(f => f.Family == "outside").MeanSatisfaction == 1 &&
            events[1].PhysicalCompletion == false, "A wage hid a route loss");
        Check(events[2].Families.Count == 1 && events[2].Families[0].AttemptCount == 2 &&
            events[2].Families[0].Consequences.Single().Count == 2 && events[2].PhysicalCompletion == true &&
            events[3].Families[0].Consequences.Single().Successful == true && events[3].PhysicalCompletion == false &&
            events.Count(e => e.PhysicalCompletion == true) == 1, "Shared completion multiplied or jam hid actual work");

        var aggregate = new KLEPCommunityAggregateObserver("baseline", _ => true, Menu, Priority);
        var removed = new KLEPCommunityAggregateObserver("ablation", _ => true, Menu, Priority);
        foreach (var observation in events)
        {
            string category = observation.Families.Count == 1 ? observation.Families[0].Family : "outside";
            float mean = observation.Families.Sum(f => f.MeanSatisfaction.Value * f.AttemptCount) / observation.ObservedAttemptCount;
            Check(aggregate.Observe(AggregateFact(observation.EventId, observation.Tick, "baseline", category, mean, observation)), "Aggregate-only control");
            int row = 0;
            foreach (var family in observation.Families)
                Check(removed.Observe(AggregateFact(observation.EventId + "/" + row++, observation.Tick,
                    "ablation", category, family.MeanSatisfaction, observation)), "Matched attribution-removed control");
        }
        var expected = anonymous.Forecast(Public, 5);
        var original = aggregate.Forecast(Public, 5);
        var obscured = removed.Forecast(Public, 5);
        Check(expected.EvidenceCount == 6 && original.EvidenceCount == 4 && obscured.EvidenceCount == 6,
            "One native receipt per actual family per event");
        Check(expected.Candidates.Any(c => c.Score != obscured.Candidates.Single(d => d.Option == c.Option).Score),
            "Removing attribution changed neither native recall nor score");
        Check(beforeA.SequenceEqual(a.SaveLearning()) && beforeB.SequenceEqual(b.SaveLearning()), "Anonymous observations changed private learning");

        var renamedA = new KLEPNeuron("different-first"); var renamedB = new KLEPNeuron("different-second");
        var renamedRoster = Roster(renamedA, renamedB, true);
        var renamed = Observer(renamedRoster);
        Admit(renamed, renamedA, renamedB, true);
        var renamedForecast = renamed.Forecast(Public, 5);
        var saved = anonymous.Save();
        Check(saved.SequenceEqual(renamed.Save()) && expected.Selected == renamedForecast.Selected &&
            expected.Candidates.Select(c => c.Score).SequenceEqual(renamedForecast.Candidates.Select(c => c.Score)),
            "Anonymous output retains contributor names, reporter or ordering");
        string serialized = Encoding.UTF8.GetString(saved);
        foreach (string privateText in new[] { a.Neuron.StableId, b.Neuron.StableId, "token-", "slot-", "private-attempt-" })
            Check(!serialized.Contains(privateText), "Contributor provenance in anonymous archive: " + privateText);
        Check(roster.Leave("workshop", a.Neuron.StableId) && roster.Leave("workshop", b.Neuron.StableId) &&
            anonymous.Save().SequenceEqual(saved), "Departure changed irreversibly anonymous records");
        var restored = KLEPCommunityAnonymousObserver.Load(saved, "workshop", renamedRoster,
            (_, _, _) => true, _ => true, Menu, Priority);
        Check(restored.Save().SequenceEqual(saved) && restored.Forecast(Public, 5).Candidates.Select(c => c.Score)
            .SequenceEqual(expected.Candidates.Select(c => c.Score)), "Anonymous save and forecast continuation");
        Check(!restored.ObserveSettledEvent("event-new", 5, a.Neuron.StableId, a.Neuron, Public,
            new[] { Attempt("stale", a.Neuron, "east", 1f) }), "Restored account accepted stale source");
        Check(!restored.ObserveSettledEvent("event-new", 5, renamedA.StableId, renamedA, Public,
            Array.Empty<KLEPCommunityAnonymousAttempt>()), "No observation invented an event or refusal");
        Check(restored.ObserveSettledEvent("event-zero", 5, renamedA.StableId, renamedA, Public,
            Array.Empty<KLEPCommunityAnonymousAttempt>(), observedArrivals: 0, physicalCompletion: false), "Observed zero turnout rejected");
        Check(restored.ObserveSettledEvent("event-partial", 6, renamedA.StableId, renamedA, Public, new[] {
            Attempt("attempt-a", renamedA, "east", null, "part"), Attempt("attempt-b", renamedB, "east", 0, "loss", false),
            Attempt("attempt-c", renamedB, "east", .5f, "reuse", true) }, observedDepartures: 1), "Partial return, repeated actor and departure");
        var partial = restored.Observations().Last();
        Check(partial.ObservedArrivals == null && partial.ObservedDepartures == 1 && partial.PhysicalCompletion == null &&
            partial.Families[0].AttemptCount == 3 && partial.Families[0].ObservedReturnCount == 2 &&
            partial.Families[0].MeanSatisfaction == .25f && partial.Families[0].Consequences.Any(c => c.Satisfaction == null),
            "Missing observations treated as zero, zero erased or physical result fabricated");
        Check(restored.Observations().Single(e => e.EventId == "event-zero").ObservedArrivals == 0, "Observed zero lost");
        Check(restored.Forecast(Public, 7).EvidenceCount == 7, "Partial learning or observed no-show invented a receipt");
        Console.WriteLine("Anonymous Community: grouped attribution 6 receipts, aggregate 4, attribution removed 6; 1 physical delivery; renamed/reordered archive identical; private learning unchanged.");
    }

    private static void PermissionAndBounds()
    {
        var a = new KLEPNeuron("first"); var b = new KLEPNeuron("second"); var stranger = new KLEPNeuron("first");
        var roster = Roster(a, b);
        bool acceptAttempt = true, acceptEvent = true;
        var observer = Observer(roster, (_, _, _) => acceptAttempt, _ => acceptEvent, 2);
        var aAttempt = Attempt("act", a, "east", .2f);
        var bAttempt = Attempt("act2", b, "west", .7f);
        bool Admit(string id, long tick, params KLEPCommunityAnonymousAttempt[] attempts) =>
            observer.ObserveSettledEvent(id, tick, a.StableId, a, Public, attempts);
        Check(!observer.ObserveSettledEvent("fake", 1, a.StableId, stranger, Public, new[] { aAttempt }) &&
            !Admit("fake", 1, Attempt("fake", stranger, "east", 1f)) && !Admit("duplicate", 1, aAttempt, aAttempt),
            "Source or within-event attempt identity boundary");
        Check(roster.Join("workshop", b.StableId, "slot-" + b.StableId, KLEPCommunityRight.Use, 1) &&
            !Admit("mixed", 1, aAttempt, bAttempt) && observer.Observations().Count == 0, "Unauthorized batch partially admitted");
        Check(roster.Join("workshop", b.StableId, "slot-" + b.StableId, KLEPCommunityRight.Observe, 2) &&
            !Admit("backdated", 1, bAttempt), "Interrupted grant accepted historical attempt");
        acceptAttempt = false;
        Check(!Admit("withheld", 2, aAttempt), "Host could not withhold a rare contribution");
        acceptAttempt = true; acceptEvent = false;
        Check(!Admit("withheld", 2, aAttempt), "Host could not withhold a rare event");
        acceptEvent = true;
        Check(Admit("one", 2, aAttempt, bAttempt) && !Admit("one", 2, bAttempt), "Event not atomically deduplicated");
        Check(Admit("two", 3, aAttempt) && Admit("three", 4, bAttempt) &&
            observer.Observations().Select(e => e.EventId).SequenceEqual(new[] { "two", "three" }) && !Admit("one", 2, aAttempt),
            "Bounded rolling event history");
        Check(observer.ForgetEvent("three") && !Admit("three", 4, bAttempt), "Forgotten current event entered twice");
        var packed = observer.Save();
        var after = KLEPCommunityAnonymousObserver.Load(packed, "workshop", roster, (_, _, _) => true, _ => true, Menu, Priority);
        Check(packed.SequenceEqual(after.Save()) && !after.ObserveSettledEvent("three", 4, a.StableId, a, Public, new[] { bAttempt }),
            "Current event stamp lost at restore");
        acceptEvent = false;
        Check(observer.Observations().Count == 0 && observer.Forecast(Public, 5).EvidenceCount == 0, "Current anonymous record policy ignored");
        var denied = KLEPCommunityAnonymousObserver.Load(packed, "workshop", roster, (_, _, _) => true, _ => false, Menu, Priority);
        Check(denied.Observations().Count == 0, "Current policy ignored on restore");
        var corrupted = packed.ToArray(); corrupted[10] ^= 1;
        try { KLEPCommunityAnonymousObserver.Load(corrupted, "workshop", roster, (_, _, _) => true, _ => true, Menu, Priority);
            throw new InvalidOperationException("Corrupted anonymous archive accepted"); } catch (InvalidDataException) { }
        try { KLEPCommunityAnonymousObserver.Load(packed, "other", roster, (_, _, _) => true, _ => true, Menu, Priority);
            throw new InvalidOperationException("Anonymous archive moved to another owner"); } catch (InvalidDataException) { }
        acceptEvent = true;
        Check(!Admit("too-many", 5, Enumerable.Range(0, KLEPCommunityAnonymousObserver.MaxAttemptsPerEvent + 1)
            .Select(i => Attempt("act-" + i, a, "east", .5f)).ToArray()), "Unbounded event batch");
        var maxFamilies = Enumerable.Range(0, KLEPCommunityAnonymousObserver.MaxFamiliesPerEvent)
            .Select(i => Attempt("act-" + i, a, "family-" + i, .5f)).ToArray();
        var bounded = Observer(roster);
        for (int tick = 5; tick <= 7; tick++) Check(bounded.ObserveSettledEvent("batch-" + tick, tick, a.StableId, a,
            Public, maxFamilies), "Anonymous family retention");
        Check(bounded.Observations().Count == 2 && bounded.Observations().Sum(e => e.Families.Count) == 128 &&
            bounded.Save().Length < 100000, "Family replay exceeds bound or partial event evicted");
        Console.WriteLine("Anonymous Community: live Observe, policy, current event dedup after forgetting/reload, bounded families and owner-scoped archives passed.");
    }

    private sealed class WorldRules : KLEPWorldPolicy
    {
        public override KLEPCommunityRoster Roster { get; }
        internal WorldRules(KLEPCommunityRoster roster) { Roster = roster; }
        public override KLEPReview Review(KLEPNeed need, long now) => null;
        public override bool Approve(KLEPNeed need, KLEPReview review, long now) => false;
        public override bool Current(KLEPContract contract) => false;
        public override bool Permitted(string owner, KLEPContract contract) => false;
        public override IReadOnlyList<KLEPProcedureTest> Tests(KLEPContract contract) => Array.Empty<KLEPProcedureTest>();
        public override bool MayDisclose(string owner, string community, KLEPWorldFact fact) => true;
    }

    private static void WorldBoundary()
    {
        var a = new KLEPNeuron("reporter"); var b = new KLEPNeuron("helper"); var roster = Roster(a, b);
        Check(roster.Join("another", a.StableId, "one", KLEPCommunityRight.Observe) &&
            roster.Join("another", b.StableId, "two", KLEPCommunityRight.Observe), "Overlapping Community");
        var world = new KLEPWorldNeuron("anonymous-boundary", new WorldRules(roster), 12, 16, 1, 10, 0);
        var anonymous = Observer(roster);
        var overlap = new KLEPCommunityAnonymousObserver("another", roster, (_, _, _) => true, _ => true, Menu, Priority);
        var attempts = new[] { Attempt("actA", a, "east", .5f), Attempt("actB", b, "east", .5f) };
        Check(anonymous.ObserveSettledEvent("shipment", 0, a.StableId, a, Public, attempts, physicalCompletion: true) &&
            overlap.ObserveSettledEvent("shipment", 0, a.StableId, a, Public, attempts, physicalCompletion: true) &&
            !world.ReportOutcome("workshop", a, "shipment", "freight", 0, true) &&
            world.AdministrativeCommunityFacts.Count == 0 && world.Lookups == 0 && world.Dispatches == 0,
            "Anonymous observation conferred World authority or initiated a request");
        var reportRights = KLEPCommunityRight.Observe | KLEPCommunityRight.Report | KLEPCommunityRight.Propagate;
        Check(roster.Join("workshop", a.StableId, "slot-" + a.StableId, reportRights) &&
            roster.Join("another", a.StableId, "one", reportRights) && world.ReportOutcome("workshop", a, "shipment", "freight", 0, true) &&
            !world.ReportOutcome("another", a, "shipment", "freight", 0, true) && world.AdministrativeCommunityFacts.Count == 1,
            "A shared physical result became multiple permitted World facts");
        Console.WriteLine("Anonymous Community: overlapping anonymous observations require independent World permission and one canonical physical report.");
    }

    public static void Run()
    {
        AttributionAndPrivacy();
        PermissionAndBounds();
        WorldBoundary();
    }
}
