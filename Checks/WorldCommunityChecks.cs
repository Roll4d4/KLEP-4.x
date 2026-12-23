using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

public static class WorldCommunityChecks
{
    private static void Check(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private const string Guild = "guild", Union = "union", Topic = "raise";
    private const KLEPCommunityRight Discover = KLEPCommunityRight.Catalogue;
    private const KLEPCommunityRight Notice = KLEPCommunityRight.Propagate;
    private const KLEPCommunityRight Use = KLEPCommunityRight.Use;
    private const KLEPCommunityRight Teach = KLEPCommunityRight.Teach;
    private const KLEPCommunityRight Observe = KLEPCommunityRight.Observe;
    private const KLEPCommunityRight Report = KLEPCommunityRight.Report;

    private static KLEPKeyPayload Fields(int count) =>
        new(new Dictionary<string, KLEPKeyValue> { ["count"] = count });

    private sealed class Machine : IKLEPFragmentWorld
    {
        private int count;
        public KLEPKeyPayload Observe() => Fields(count);
        public bool Invoke(string port, int argument)
        {
            if (argument != 0) return false;
            if (port == "raise" && count < 2) count++;
            else if (port == "lower" && count > 0) count--;
            else return false;
            return true;
        }
    }

    private static KLEPProcedureTest Trial() => new(() => new Machine(), Fields(1));
    private static KLEPContract Contract(bool immediate = true, KLEPReach reach = KLEPReach.Communities,
        string[] audience = null) => new(new KLEPDesignPrompt(Topic, "v1", "machine.1",
            "One increment only on this isolated machine.", new[] { "count" }, new[] { "count" },
            new[] { "count" }, new[] { "raise" }), reach,
            immediate ? KLEPVisibility.Immediate : KLEPVisibility.OnRequest,
            audience ?? (reach == KLEPReach.Communities ? new[] { Guild, Union } : null));
    private static KLEPNeed Need(KLEPNeuron neuron, KLEPContract contract, string circumstance = "first") =>
        new(neuron, "increment", circumstance, contract);

    private sealed class Rules : KLEPWorldPolicy
    {
        public override KLEPCommunityRoster Roster { get; }
        public KLEPGap Gap = KLEPGap.MissingAbility;
        public KLEPRouteResult Peer = KLEPRouteResult.Unavailable;
        public bool Approved = true, Voluntary = true, Complete = true, Disclose = true;
        private readonly KLEPProcedureSearch local;
        internal Rules(KLEPCommunityRoster roster)
        {
            Roster = roster;
            // The initial machine is at zero and the only installed local control lowers it.
            // All permitted local prefixes are exhausted for this required output.
            local = new KLEPProcedureSearch(new KLEPProcedureDomain("test", Topic, "machine.1",
                new Dictionary<string, string> { ["lower"] = "lower.1" }, new[] { Trial() }),
                18, 16, 64, 128, true);
            Check(local.Stop == KLEPProcedureStop.Exhausted, "Local search was inconclusive");
        }
        public override KLEPReview Review(KLEPNeed need, long now)
        {
            var review = new KLEPReview(Gap, true, Voluntary);
            foreach (KLEPRoute route in Enum.GetValues(typeof(KLEPRoute)))
            {
                var result = KLEPRouteResult.Unavailable;
                if (route == KLEPRoute.Peers) result = Peer;
                if (route == KLEPRoute.Personal) result = KLEPRouteResult.Exhausted;
                if (route == KLEPRoute.Search || route == KLEPRoute.Composition)
                    result = Complete && local.Stop == KLEPProcedureStop.Exhausted ?
                        KLEPRouteResult.Exhausted : KLEPRouteResult.CutShort;
                review.Record(route, result, result.ToString());
            }
            return review;
        }
        public override bool Approve(KLEPNeed need, KLEPReview review, long now) => Approved;
        public override bool Current(KLEPContract c) => c.Prompt.Design == "machine.1";
        public override bool Permitted(string owner, KLEPContract c) => true;
        // Deliberately broad legacy fallback. The opt-in roster must take precedence.
        public override bool Member(string owner, string community) => true;
        public override bool MayTeach(string sender, string receiver, KLEPContract c) => true;
        public override IReadOnlyList<KLEPProcedureTest> Tests(KLEPContract c) => new[] { Trial() };
        public override bool MayDisclose(string owner, string community, KLEPWorldFact fact) =>
            Disclose && (fact.Topic == Topic || fact.Topic == "freight");
    }

    private static void Bind(KLEPCommunityRoster roster, params KLEPNeuron[] neurons)
    {
        foreach (var neuron in neurons) Check(roster.Bind(neuron.StableId, neuron), "Roster binding");
    }
    private static void Grant(KLEPCommunityRoster roster, string community, KLEPNeuron neuron,
        KLEPCommunityRight rights, long tick = 0) =>
        Check(roster.Join(community, neuron.StableId, neuron.StableId, rights, tick), "Roster change");
    private static bool Access(string owner, string community, string topic) => topic == Topic;
    private static KLEPWorldNeuron New(Rules rules) => new("explicit-test-world", rules, 12, 16, 1, 10, 0);

    private static void Shelf()
    {
        var roster = new KLEPCommunityRoster();
        var writer = new KLEPCharacter("writer");
        var reader = new KLEPCharacter("reader");
        var outsider = new KLEPCharacter("reader");
        foreach (var actor in new[] { writer, reader, outsider })
            actor.ConfigureRoutines("machine.1", new[] { new KLEPFragmentPort("raise", false) });
        Bind(roster, writer.Neuron, reader.Neuron);
        Grant(roster, Guild, writer.Neuron, Observe);
        Grant(roster, Guild, reader.Neuron, Discover);
        var code = KLEPProcedure.FromCalls("raise");
        var id = writer.Routines.Remember(code);
        var shelf = new KLEPCommunityCatalogue(Guild, "machine.1", 10, roster);
        Check(code.Execute(new Machine()).Passed && !shelf.TryRecord(writer, Topic, id, 0, Access),
            "Observation was sufficient to propagate");
        Grant(roster, Guild, writer.Neuron, Notice | Teach);
        Check(shelf.TryRecord(writer, Topic, id, 0, Access), "Authorized successful deposit");
        var book = shelf.Available(reader, Topic, 0, true, Access).Single();
        Check(!shelf.Available(outsider, Topic, 0, true, Access).Any() &&
            !shelf.TryRead(book, outsider, 0, true, Access), "Same-name outsider read");
        Check(roster.Leave(Guild, reader.Neuron.StableId), "Reader left");
        Check(!shelf.TryRead(book, reader, 0, true, Access), "Old handle read after leaving");
        Grant(roster, Guild, reader.Neuron, Discover);
        Check(shelf.TryRead(book, reader, 0, true, Access) && !shelf.CanUse(reader, Topic, id, 0, Access) &&
            !shelf.CanTeach(writer, reader, Topic, id, 0, Access), "Catalogue authority leaked into use/teaching");
        Grant(roster, Guild, reader.Neuron, Use | Teach, 1);
        shelf = KLEPCommunityCatalogue.Load(shelf.Save(), roster);
        Check(!shelf.Available(reader, Topic, 1, true, Access).Any() &&
            shelf.CanUse(reader, Topic, id, 1, Access) && shelf.CanTeach(writer, reader, Topic, id, 1, Access),
            "Purpose-separated retained book access");
        Grant(roster, Guild, reader.Neuron, Teach, 2);
        Check(!shelf.CanUse(reader, Topic, id, 2, Access) && reader.Routines.TryGet(id, out _),
            "Revocation rewrote personal learning or retained unrestricted use");
        Console.WriteLine("Community shelf. Current membership checked at deposit, lookup, read, teaching and use; stale book and same-ID read denied.");
    }

    private static void QueueAndOwnership()
    {
        var roster = new KLEPCommunityRoster();
        var a = new KLEPNeuron("a"); var b = new KLEPNeuron("b"); var c = new KLEPNeuron("c");
        var d = new KLEPNeuron("d"); var e = new KLEPNeuron("e"); var stranger = new KLEPNeuron("d");
        Bind(roster, a, b, c, d, e);
        Grant(roster, Guild, a, Discover); Grant(roster, Union, a, Observe);
        Grant(roster, Guild, b, Discover); Grant(roster, Union, c, Discover);
        Grant(roster, Guild, d, Discover | Notice); Grant(roster, Union, e, Teach);
        var rules = new Rules(roster);
        var world = New(rules);
        var contract = Contract();
        Check(world.Ask(Need(stranger, contract)).State == KLEPRequestState.Denied && world.Lookups == 0,
            "Stable name was treated as live membership");
        var ta = world.Ask(Need(a, contract)); var tb = world.Ask(Need(b, contract));
        Check(ta.State == KLEPRequestState.Waiting && tb.State == KLEPRequestState.Waiting && world.Groups == 1,
            "Compatible shared contract failed to coalesce");
        Check(roster.Leave(Guild, "a"), "Queued member did not leave");
        var job = world.Dispatch();
        Check(job != null && ta.State == KLEPRequestState.Stale && tb.State == KLEPRequestState.Designing,
            "Other membership leaked access or canceled an authorized job");
        var tc = world.Ask(Need(c, contract));
        Grant(roster, Guild, b, Observe);
        Check(tc.State == KLEPRequestState.Designing && world.Complete(job, KLEPProcedure.FromCalls("raise"), "offline-fixture") &&
            !world.Complete(job, null, null) && tb.State == KLEPRequestState.Stale && tc.State == KLEPRequestState.Offered &&
            world.Dispatches == 1 && world.AdministrativeCommunityFacts.Count == 0,
            "Queue completion used stale membership");
        Check(!world.Notices(c).Any() && world.Notices(d).Single() == Topic && !world.Notices(stranger).Any(),
            "Catalogue or spoofed membership authorized immediate propagation");
        Check(roster.Leave(Union, "c") && !world.Decide(c, tc, true) && tc.State == KLEPRequestState.Stale,
            "Revocation between offer and acceptance");
        var td = world.Ask(Need(d, contract));
        Check(td.State == KLEPRequestState.Offered && world.Decide(d, td, true) && !world.CanUse(d, contract.Id),
            "Adoption granted use without the use right");
        Grant(roster, Guild, d, Use | Teach, 1);
        Check(!world.CanUse(d, contract.Id) && !world.Forget(stranger, contract.Id), "Future rights or same-name forgetting");
        world.Advance(1);
        Check(world.CanUse(d, contract.Id) && !world.Notices(d).Any() && !world.CanUse(stranger, contract.Id),
            "Current independent use or identity");
        Check(world.Teach(d, e, contract.Id, "meeting", false) && !world.CanUse(e, contract.Id) &&
            !world.Teach(d, e, contract.Id, "meeting", true), "Independent lesson refusal");
        Grant(roster, Union, e, Teach | Use);
        Check(world.Teach(d, e, contract.Id, "next-meeting", true) && world.CanUse(e, contract.Id) &&
            world.TryRun(d, contract.Id, () => true, Trial(), out var run) && run.Passed &&
            !world.TryRun(d, contract.Id, () => false, Trial(), out _), "Authorized method or physical Lock");
        Grant(roster, Guild, d, Observe, 1);
        var saved = world.Save();
        // Fresh host roster and live Neurons. IDs are stable, handles are not.
        var rebound = new KLEPCommunityRoster(); var d2 = new KLEPNeuron("d"); var e2 = new KLEPNeuron("e");
        Bind(rebound, d2, e2);
        Grant(rebound, Guild, d2, Observe); Grant(rebound, Union, e2, Teach | Use);
        var after = KLEPWorldNeuron.Load(saved, "explicit-test-world", new Rules(rebound));
        Check(saved.SequenceEqual(after.Save()) && after.Pending == 0 && !after.CanUse(d2, contract.Id) &&
            !after.CanUse(e, contract.Id) && after.CanUse(e2, contract.Id), "Restore used stale rights or handle");
        Grant(rebound, Guild, d2, Use);
        Check(after.TryRun(d2, contract.Id, () => true, Trial(), out _) && after.Forget(d2, contract.Id) &&
            !after.CanUse(d2, contract.Id) && after.CanUse(e2, contract.Id), "Independent use and forgetting");
        Grant(rebound, Guild, d2, Discover | Use);
        var reuse = after.Ask(Need(d2, contract, "later"));
        Check(reuse.State == KLEPRequestState.Offered && after.Decide(d2, reuse, true) &&
            after.TryRun(d2, contract.Id, () => true, Trial(), out _) && after.Dispatch() == null &&
            after.Dispatches == 0 && after.Hits == 1, "No-provider later reuse");
        Check(rebound.Leave(Union, "e") && !after.CanUse(e2, contract.Id), "Use after leaving");
        var departed = KLEPWorldNeuron.Load(after.Save(), "explicit-test-world", new Rules(rebound));
        Grant(rebound, Union, e2, Use);
        Check(!departed.CanUse(e2, contract.Id), "Departed grant restored implicitly");
        var publicContract = Contract(false, KLEPReach.World);
        Check(after.Publish(publicContract, KLEPProcedure.FromCalls("raise"), "host") &&
            after.Ask(Need(new KLEPNeuron("unrostered"), publicContract)).State == KLEPRequestState.Offered,
            "Opt-in roster changed unrestricted World reach");
        Console.WriteLine("Community queue. 3 authorized miss tickets, 1 offline design, 3 access-revoked tickets; independent teaching refusal, rebind, forget and 1 no-provider reuse verified.");
    }

    private static void Disclosure()
    {
        var roster = new KLEPCommunityRoster(); var worker = new KLEPNeuron("worker");
        Bind(roster, worker); Grant(roster, Guild, worker, Observe | Report); Grant(roster, Union, worker, Notice);
        var policy = new Rules(roster); var world = New(policy); var contract = Contract();
        var need = Need(worker, contract);
        Check(!world.ReportOutcome(Guild, worker, "trip", "freight", 0, false), "Combined rights across memberships");
        Grant(roster, Guild, worker, Observe | Report | Notice);
        Grant(roster, Union, worker, Report | Notice);
        var community = new KLEPCommunityObserver(Guild, roster, fact => fact.Option == "freight",
            new[] { new KLEPCommunityOption("freight") });
        var situation = new KLEPCommunitySituation(Fields(0));
        Check(community.ObserveCollective("worker", worker, new KLEPCommunityObservation("trip", 0,
            "worker", Guild, "freight", null, situation, null, KLEPCommunityStage.Command)) &&
            !world.ReportOutcome(community, worker, "trip"), "A command was classified as physical outcome");
        world.Advance(1);
        Check(community.ObserveCollective("worker", worker, new KLEPCommunityObservation("trip", 1,
            "worker", Guild, "freight", null, situation, "blocked", successful: false)) &&
            !world.ReportOutcome(Guild, worker, "trip-old", "freight", 0, false) &&
            !world.ReportOutcome(Guild, worker, "secret", "hidden", 1, true) &&
            world.ReportOutcome(community, worker, "trip") &&
            !world.ReportOutcome(Guild, worker, "trip", "freight", 1, false) &&
            !world.ReportOutcome(Union, worker, "trip", "freight", 1, false) &&
            !world.ReportOutcome(Union, worker, "trip", "freight", 1, true), "Settled disclosure, dedup or policy");
        policy.Gap = KLEPGap.Lock;
        Check(!world.ReportGap(Guild, "gap", need) && world.Ask(need).State == KLEPRequestState.Denied,
            "Closed route established capability gap");
        policy.Gap = KLEPGap.MissingAbility; policy.Peer = KLEPRouteResult.Solved;
        Check(!world.ReportGap(Guild, "gap", need), "Known voluntary peer refused, but capability exists");
        policy.Peer = KLEPRouteResult.Unknown;
        Check(!world.ReportGap(Guild, "gap", need), "Predicted failure or unknown local source established gap");
        policy.Peer = KLEPRouteResult.Unavailable; policy.Complete = false;
        Check(!world.ReportGap(Guild, "gap", need), "Cutoff established gap");
        policy.Complete = true; policy.Approved = false;
        Check(!world.ReportGap(Guild, "gap", need), "Unapproved design reported gap");
        policy.Approved = true; policy.Disclose = false;
        Check(!world.ReportGap(Guild, "gap", need), "Designer blocked report");
        policy.Disclose = true;
        Check(world.ReportGap(Guild, "gap", need) && !world.ReportGap(Union, "gap", need) &&
            world.AdministrativeCommunityFacts.Count == 2 && world.Lookups == 0 && world.Dispatches == 0 &&
            world.Ask(need).State == KLEPRequestState.Denied, "Report automatically requested or authorized discovery");
        var facts = world.SaveCommunityFacts(); var save = world.Save();
        var restored = KLEPWorldNeuron.Load(save, "explicit-test-world", policy);
        restored.RestoreCommunityFacts(facts);
        Check(restored.SaveCommunityFacts().SequenceEqual(facts) &&
            !restored.ReportOutcome(Union, worker, "trip", "freight", 1, false) &&
            restored.AdministrativeCommunityFacts.Single(f => f.Kind == KLEPWorldFactKind.Outcome).Community == Guild,
            "Report provenance or dedup after reload");
        Grant(roster, Guild, worker, Discover | Observe, 1);
        Check(!restored.ReportOutcome(Guild, worker, "trip2", "freight", 1, true) &&
            !restored.ReportGap(Guild, "gap2", need), "Disclosure right revoked");
        Check(restored.Ask(need).State == KLEPRequestState.Waiting && restored.AdministrativeCommunityFacts.Count == 2,
            "Separate legitimate voluntary request after disclosed gap");
        Console.WriteLine("World disclosures. One failed physical freight result and one exhausted capability gap; duplicates across two communities, denied policy and negative gap controls verified. No automatic Inspiration.");
    }

    private static void DisclosureBounds()
    {
        var roster = new KLEPCommunityRoster(); var reporter = new KLEPNeuron("reporter");
        Bind(roster, reporter); Grant(roster, Guild, reporter, Report | Notice);
        var policy = new Rules(roster); var world = New(policy);
        for (int i = 0; i < KLEPWorldNeuron.MaxCommunityFacts; i++)
            Check(world.ReportOutcome(Guild, reporter, "shipment-" + i, "freight", 0, true), "Fact bound reached early");
        var packed = world.SaveCommunityFacts();
        Check(!world.ReportOutcome(Guild, reporter, "overflow", "freight", 0, true) &&
            packed.SequenceEqual(world.SaveCommunityFacts()) && world.Save().SequenceEqual(New(policy).Save()),
            "Bound, replacement or unrequested change to World save");
        var later = New(policy); later.Advance(1);
        try { later.RestoreCommunityFacts(packed); throw new InvalidOperationException("Wrong fact checkpoint admitted"); }
        catch (InvalidDataException) { }
        var disabled = New(new Rules(null));
        Check(!disabled.ReportOutcome(Guild, reporter, "disabled", "freight", 0, true) &&
            disabled.AdministrativeCommunityFacts.Count == 0, "Disabled feature disclosed fact");
        Console.WriteLine($"World fact bound. {KLEPWorldNeuron.MaxCommunityFacts} facts, {packed.Length} companion bytes; no growth in ordinary checkpoint, overflow denied.");
    }

    public static void Run()
    {
        Shelf();
        QueueAndOwnership();
        Disclosure();
        DisclosureBounds();
    }
}
