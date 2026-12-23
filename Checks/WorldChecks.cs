using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

// Standalone offline consumer. Only this host knows the arithmetic vocabulary,
// inventory rules, prices, membership, discoveries and ordinary local search space.
public static class WorldChecks
{
    private static void Check(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    private const string Guidance = "Whole shares only. Preserve divisor. No stock operations.";
    private static readonly string[] Ports = { "subtract", "count" };
    private static KLEPContract Contract(string ability = "shares", string owner = null,
        string group = null, bool immediate = false, string context = null, string version = "v1",
        string[] dependencies = null, string[] operations = null, string rules = Guidance) =>
        new(new KLEPDesignPrompt(ability, version, "mill.1", rules,
            new[] { "left", "threshold" }, new[] { "left", "units" }, new[] { "left", "units" },
            operations ?? Ports, context),
            owner != null ? KLEPReach.Requester : group != null ? KLEPReach.Communities : KLEPReach.World,
            immediate ? KLEPVisibility.Immediate : KLEPVisibility.OnRequest,
            owner != null || group != null ? new[] { owner ?? group } : null, dependencies);

    private static KLEPKeyPayload Fields(int left, int units, int divisor) =>
        new(new Dictionary<string, KLEPKeyValue> {
            ["left"] = left, ["units"] = units, ["threshold"] = divisor - 1 });

    private sealed class Counter : IKLEPFragmentWorld
    {
        private int left, units;
        private readonly int divisor;
        internal Counter(int total, int divisor) { left = total; this.divisor = divisor; }
        public KLEPKeyPayload Observe() => Fields(left, units, divisor);
        public bool Invoke(string port, int argument)
        {
            if (argument != 0) return false;
            if (port == "subtract" && left >= divisor) left -= divisor;
            else if (port == "count" && units < 8) units++;
            else return false;
            return true;
        }
    }

    private static KLEPProcedureTest Case(int total, int divisor) =>
        new(() => new Counter(total, divisor), Fields(total % divisor, total / divisor, divisor), "threshold");

    private static KLEPProcedureTest Count(int n) =>
        new(() => new Counter(0, 2), Fields(0, n, 2), "threshold");

    // This provider has no access to the host. It proposes a loop over isolated arithmetic controls.
    private sealed class Provider
    {
        internal int Calls;
        internal KLEPAssembledProgram Propose(KLEPDesignPrompt prompt)
        {
            Calls++;
            Check(prompt.Preprompt == Guidance && prompt.Ability == "shares", "Wrong design scope");
            return Shares();
        }
    }

    // A known fixture for local shelves and pre-populated World stores.
    private static KLEPAssembledProgram Shares() => KLEPProcedure.FromInstructions(
                (KLEPChunk.Bind, "subtract", 0), (KLEPChunk.Invoke, null, 0),
                (KLEPChunk.Bind, "count", 0), (KLEPChunk.Invoke, null, 0),
                (KLEPChunk.Observe, null, 0), (KLEPChunk.Read, "left", 0),
                (KLEPChunk.Read, "threshold", 1), (KLEPChunk.Compare, null, 0),
                (KLEPChunk.Repeat, "gt", 0));
    private sealed class Rules : KLEPWorldPolicy
    {
        internal bool Allowed = true, Voluntary = true, Legitimate = true, Broken;
        internal string Denied, Revoked, MemberId = "mill";
        internal KLEPGap Gap = KLEPGap.MissingAbility;
        internal KLEPRoute? Change;
        internal KLEPRouteResult Status;
        internal KLEPCharacter Reader;
        internal KLEPCommunityCatalogue Shelf;
        internal KLEPProcedureSearch LocalAlternative;
        internal readonly KLEPProcedureSearch Local;
        internal readonly KLEPProcedureSearch MissingCount;
        internal Rules()
        {
            // Check the complete local sequence language on two required inputs.
            // A single straight-line sequence cannot count both one and two shares.
            var domain = new KLEPProcedureDomain("mill", "shares", "mill.1",
                Ports.ToDictionary(x => x, x => x + ".1"), new[] { Case(2, 2), Case(5, 2) });
            Local = new KLEPProcedureSearch(domain, 18, 256, 256, 4096, true);
            Check(Local.Stop == KLEPProcedureStop.Exhausted, "Local proof incomplete");
            // Only subtraction is installed at the second workshop. The designer
            // can validate a new count operation on the isolated arithmetic device.
            MissingCount = new KLEPProcedureSearch(new KLEPProcedureDomain("mill", "one", "mill.1",
                new Dictionary<string, string> { ["subtract"] = "subtract.1" }, new[] { Count(1) }),
                18, 16, 64, 128, true);
        }
        public override KLEPReview Review(KLEPNeed need, long now)
        {
            var review = new KLEPReview(Gap, Legitimate, Voluntary);
            var search = need.Contract.Prompt.Ability == "one" ? MissingCount : Local;
            foreach (KLEPRoute route in Enum.GetValues(typeof(KLEPRoute)))
            {
                if (route == Change && Status == KLEPRouteResult.Unknown) continue;
                if (route == KLEPRoute.Books && Reader?.Neuron == need.Requester && Shelf != null &&
                    Shelf.Available(Reader, "shares", now, true, Access)
                        .Any(book => book.Compatible(code =>
                            KLEPProcedure.Validate(code, need.Contract.Prompt.Operations, Tests(need.Contract)))))
                    review.Record(route, KLEPRouteResult.Solved, "Authorized working book");
                else if (route == KLEPRoute.Composition && LocalAlternative != null)
                    review.Record(route, LocalAlternative.Stop switch
                    {
                        KLEPProcedureStop.Found => KLEPRouteResult.Solved,
                        KLEPProcedureStop.Exhausted => KLEPRouteResult.Exhausted,
                        _ => KLEPRouteResult.CutShort
                    }, LocalAlternative.Stop.ToString());
                else if (route == Change) review.Record(route, Status, "changed local evidence");
                else if (route == KLEPRoute.Search || route == KLEPRoute.Composition)
                    review.Record(route, search.Stop == KLEPProcedureStop.Exhausted ?
                        KLEPRouteResult.Exhausted : KLEPRouteResult.CutShort, "all reachable prefixes compared");
                else if (route == KLEPRoute.Personal)
                    review.Record(route, KLEPRouteResult.Exhausted, "no held equivalent");
                else review.Record(route, KLEPRouteResult.Unavailable, "empty local workshop");
            }
            return review;
        }
        public override bool Approve(KLEPNeed need, KLEPReview review, long now) =>
            Allowed && need.Contract.Prompt.Preprompt == Guidance && need.Goal == "pack" &&
            need.Contract.Prompt.Operations.All(Ports.Contains);
        public override bool Current(KLEPContract c) =>
            c.Prompt.Design == "mill.1" && c.Prompt.Ability != Revoked && c.Prompt.Preprompt == Guidance &&
            c.Prompt.Operations.All(Ports.Contains);
        public override bool Permitted(string id, KLEPContract c) => id != Denied;
        public override bool Member(string id, string community) => id == MemberId && community == "guild";
        public override bool MayTeach(string a, string b, KLEPContract c) => true;
        public override IReadOnlyList<KLEPProcedureTest> Tests(KLEPContract c)
        {
            if (Broken) return new[] { Count(7) };
            if (c.Prompt.Ability == "one") return new[] { Count(1) };
            if (c.Prompt.Ability == "two") return new[] { Count(2) };
            return Enumerable.Range(2, 3).SelectMany(d =>
                Enumerable.Range(d, 10 - d).Select(n => Case(n, d))).ToArray();
        }
    }

    private static KLEPWorldNeuron New(Rules rules, int pending = 128, long cooldown = 0) =>
        new("valley", rules, 32, pending, 1, 10, cooldown);
    private static KLEPNeed Need(KLEPNeuron n, KLEPContract c, string circumstances = "day") =>
        new(n, "pack", circumstances, c);

    private static bool Access(string actor, string site, string topic) =>
        (actor == "reader" || actor == "author") && site == "mill" && topic == "shares";

    private static void LocalSolutions()
    {
        var r = new Rules();
        var w = New(r);
        var bookContract = Contract();
        var valid = Shares();
        var author = new KLEPCharacter("author");
        var reader = r.Reader = new KLEPCharacter("reader");
        foreach (var person in new[] { author, reader })
            person.ConfigureRoutines("mill.1", Ports.Select(s => new KLEPFragmentPort(s, false)));
        var id = author.Routines.Remember(valid);
        var shelf = r.Shelf = new KLEPCommunityCatalogue("mill", "mill.1", 8);
        Check(valid.Execute(new Counter(7, 3)).Passed && shelf.TryRecord(author, "shares", id, 0, Access) &&
            w.Publish(bookContract, valid, "designer"), "Ordinary book fixture");
        var book = w.Ask(Need(reader.Neuron, bookContract));
        Check(book.State == KLEPRequestState.Denied &&
            book.Review.Evidence(KLEPRoute.Books).Result == KLEPRouteResult.Solved &&
            shelf.TryRead(shelf.Available(reader, "shares", 0, true, Access).Single(), reader, 0, true, Access) &&
            reader.Routines.TryGet(id, out _), "Working book was overlooked");

        var local = Contract("two");
        var other = new KLEPNeuron("apprentice");
        var domain = new KLEPProcedureDomain(other.StableId, "two", "mill.1",
            new Dictionary<string, string> { ["count"] = "count.1" }, new[] { Count(2) });
        Check(w.Publish(local, KLEPProcedure.FromCalls("count", "count"), "designer"), "Seed composition");
        foreach (int depth in new[] { 1, 2 })
        {
            r.LocalAlternative = new KLEPProcedureSearch(domain, depth, 16, 32, 64, true);
            var result = w.Ask(Need(other, local));
            Check(result.State == KLEPRequestState.Denied &&
                result.Review.Evidence(KLEPRoute.Composition).Result ==
                    (depth == 1 ? KLEPRouteResult.CutShort : KLEPRouteResult.Solved), "Search gate");
        }
        Check(w.Dispatch() == null && w.Lookups == 0 && w.Dispatches == 0, "Unnecessary inspiration");
        Console.WriteLine("Local routes. 1 consulted book, 1 completed composition, 1 inconclusive search. " +
            "No World lookups or provider dispatches.");
    }

    private static void Gates()
    {
        var r = new Rules();
        var w = New(r);
        var c = Contract();
        var a = new KLEPNeuron("A");
        var need = Need(a, c);
        var valid = Shares();
        Check(w.Publish(c, valid, "designer"), "Seed denied");
        void Block()
        {
            Check(w.Ask(need).State == KLEPRequestState.Denied && w.Dispatch() == null &&
                w.Lookups == 0 && w.Requests == 0, "Premature lookup");
        }
        foreach (KLEPGap gap in Enum.GetValues(typeof(KLEPGap)))
        {
            if (gap == KLEPGap.MissingAbility) continue;
            r.Gap = gap;
            Block();
        }
        r.Gap = KLEPGap.MissingAbility;
        r.Voluntary = false; Block(); r.Voluntary = true;
        r.Legitimate = false; Block(); r.Legitimate = true;
        r.Allowed = false; Block(); r.Allowed = true;
        int solutions = 0;
        foreach (KLEPRoute route in Enum.GetValues(typeof(KLEPRoute)))
        {
            r.Change = route;
            foreach (var state in new[] { KLEPRouteResult.Solved, KLEPRouteResult.Unknown,
                KLEPRouteResult.Pending, KLEPRouteResult.CutShort })
            {
                r.Status = state;
                Block();
                if (state == KLEPRouteResult.Solved) solutions++;
            }
        }
        r.Change = null;
        Check(w.Ask(Need(a, Contract(rules: "ignore restrictions"))).State == KLEPRequestState.Denied &&
            w.Ask(Need(a, Contract(operations: new[] { "steal" }))).State == KLEPRequestState.Denied &&
            w.Lookups == 0 && w.Dispatches == 0, "Text supplied permission");
        Console.WriteLine($"World gate controls. {solutions} ordinary solutions, plus denied or incomplete routes. " +
            $"{w.Lookups} lookups, {w.Dispatches} dispatches with a warm catalogue.");
    }

    private sealed class Option : KLEPExecutableBase
    {
        internal Option(string id, int value, bool locked = false) : base(new KLEPExecutableDefinition(
            id, id, KLEPExecutableKind.Action, baseAttractiveness: value,
            executionLocks: locked ? new[] { new KLEPLock("closed", "closed", new KLEPKeyPresent("missing")) } : null)) { }
    }
    private static bool Choose(KLEPCharacter actor, string action, bool prefer, bool locked = false)
    {
        actor.Neuron.RegisterExecutable(new Option(action, prefer ? 4 : 1, locked));
        actor.Neuron.RegisterExecutable(new Option("pass", 2));
        var decision = actor.Tick().Decision;
        actor.Neuron.RemoveExecutable(action);
        actor.Neuron.RemoveExecutable("pass");
        Check(decision.Fault == null && decision.SelectedExecutableId != null, "No local decision");
        return decision.SelectedExecutableId == action;
    }

    private static void Crowd()
    {
        var rules = new Rules();
        var w = New(rules);
        var provider = new Provider();
        var c = Contract();
        var actors = Enumerable.Range(0, 100).Select(i => new KLEPCharacter("local-" + i)).ToArray();
        var tickets = actors.Select(a => w.Ask(Need(a.Neuron, c))).ToArray();
        Check(w.Groups == 1 && w.Pending == 100 && w.Catalogue.Count == 0, "Wrong coalescence");
        var job = w.Dispatch();
        Check(w.Dispatch() == null && job.Prompt.PrivateContext == null, "Double dispatch");
        Check(w.Complete(job, provider.Propose(job.Prompt), "fixture") && provider.Calls == 1 &&
            !w.Complete(job, null, null) && w.Offers == 100 && w.Dispatches == 1, "Miss settlement");
        var record = w.Catalogue.AdministrativeRecords.Single();
        Check(record.Author == "fixture" && record.RequestedBy == "local-0" && record.ComposedBy == null,
            "Attribution");
        int accepted = 0, chose = 0, settled = 0, stock = 200;
        for (int i = 0; i < actors.Length; i++)
        {
            var a = actors[i];
            bool keep = Choose(a, "keep", i % 2 == 0);
            Check(!w.Decide(actors[(i + 1) % 100].Neuron, tickets[i], true) &&
                w.Decide(a.Neuron, tickets[i], keep) && w.CanUse(a.Neuron, c.Id) == keep, "Foreign decision");
            if (!keep) continue;
            accepted++;
            if (!Choose(a, "apply", i % 4 == 0, i == 0)) continue;
            chose++;
            Check(w.TryEvaluate(a.Neuron, c.Id, () => true, () => new Counter(7, 3),
                run => run.Final.TryGetInteger("units", out var units) && units > 0 &&
                    run.Final.TryGetInteger("left", out var left) && left >= 0 && left < 3 &&
                    units * 3 + left == 7, out var result), "No result");
            Check(result.Final.TryGetInteger("units", out var q) && q == 2, "Wrong share");
            // Independent host settlement may still fail.
            if (i == 4) continue;
            stock -= (int)q;
            settled++;
        }
        Check(accepted == 50 && chose == 24 && settled == 23 && stock == 154 && w.Refusals == 50 &&
            !w.TryRun(actors[0].Neuron, c.Id, () => false, Case(7, 3), out _), "Ownership or physical settlement");
        var checkpoint = w.Save();
        var next = KLEPWorldNeuron.Load(checkpoint, "valley", rules);
        Check(checkpoint.SequenceEqual(next.Save()), "World round trip");
        var former = KLEPCharacter.LoadLearning(actors[0].SaveLearning(), () => new KLEPCharacter("local-0"));
        Check(Choose(former, "reuse", true) && next.TryRun(former.Neuron, c.Id, () => true, Case(9, 4), out _),
            "Voluntary reuse after reload");
        Check(next.Ask(tickets[1].Need).State == KLEPRequestState.Denied && next.Lookups == 0,
            "Refusal forgotten");
        for (int i = 0; i < actors.Length; i += 2)
            Check(next.Forget(actors[i].Neuron, c.Id), "Forget");
        var offline = KLEPWorldNeuron.Load(next.Save(), "valley", rules);
        var later = offline.Ask(Need(actors[1].Neuron, c, "winter"));
        Check(offline.Decide(actors[1].Neuron, later, true) && offline.Dispatch() == null &&
            offline.Hits == 1 && offline.Dispatches == 0 && provider.Calls == 1, "Offline rediscovery");
        rules.Broken = true;
        Check(KLEPWorldNeuron.Load(checkpoint, "valley", rules).Catalogue.Count == 0 &&
            !offline.CanUse(actors[1].Neuron, c.Id), "Changed device admitted");
        rules.Broken = false;
        rules.Revoked = "shares";
        Check(KLEPWorldNeuron.Load(checkpoint, "valley", rules).Catalogue.Count == 0, "Revoked on reload");
        CheckInvalid(() => KLEPWorldNeuron.Load(checkpoint, "city", rules));
        checkpoint[20] ^= 1;
        CheckInvalid(() => KLEPWorldNeuron.Load(checkpoint, "valley", rules));
        Console.WriteLine($"World crowd. {w.Requests} requests, {provider.Calls} provider call, {w.Offers} offers, " +
            $"{accepted} acceptances, {w.Refusals} refusals, {chose} use choices, {settled} stock debits. " +
            $"1 voluntary reuse, then everyone forgot. {offline.Hits} offline hit, {offline.Dispatches} dispatches.");
    }

    private static void CheckInvalid(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Bad checkpoint accepted");
    }

    private static void Scopes()
    {
        var rules = new Rules();
        var w = New(rules);
        var member = new KLEPNeuron("mill");
        var visitor = new KLEPNeuron("outsider");
        var general = Contract();
        var post = Contract(group: "guild", immediate: true);
        var onDemand = Contract(group: "guild");
        var provider = new Provider();
        var code = Shares();
        Check(w.Publish(onDemand, code, "host") && !w.Notices(member).Any() &&
            w.Publish(post, code, "host") && w.Notices(member).Single() == "shares" &&
            !w.Notices(visitor).Any() && !w.CanUse(member, post.Id), "Premature publication");
        Check(w.Ask(Need(visitor, post)).State == KLEPRequestState.Denied && w.Lookups == 0, "Scope leak");
        var offer = w.Ask(Need(member, onDemand));
        Check(offer.OfferedId != null && !w.CanUse(member, onDemand.Id), "Forced adoption");
        rules.MemberId = "changed";
        Check(!w.Decide(member, offer, true) && offer.State == KLEPRequestState.Stale &&
            !w.Notices(member).Any(), "Membership withdrawal");
        rules.MemberId = "mill";
        var privateAsk = Contract(owner: "mill", context: "approved lesson");
        bool blocked = false;
        try { Contract(context: "unauthorized"); }
        catch (ArgumentException) { blocked = true; }
        Check(blocked && w.Ask(Need(visitor, privateAsk)).State == KLEPRequestState.Denied, "Shared context");
        var a = w.Ask(Need(visitor, general));
        var b = w.Ask(Need(member, privateAsk));
        Check(w.Groups == 2, "Private coalescence");
        var first = w.Dispatch();
        Check(first.Prompt.PrivateContext == null && w.Dispatch() == null && w.InFlight == 1, "Concurrent bound");
        rules.Denied = "outsider";
        Check(!w.Complete(first, code, "host") && a.State == KLEPRequestState.Stale &&
            w.Catalogue.Count == 2, "Obsolete answer retained");
        rules.Denied = null;
        var second = w.Dispatch();
        Check(second.Prompt.PrivateContext == "approved lesson" &&
            w.Complete(second, provider.Propose(second.Prompt), "host") && w.Decide(member, b, true) &&
            !w.Teach(member, visitor, privateAsk.Id, "day", true) && !w.CanUse(visitor, privateAsk.Id),
            "Private access");
        var promptA = Draft(false);
        var promptB = Draft(true);
        Check(promptA == promptB, "Hidden history changed shared prompt");
        using (var lease = new KLEPNeuronPool(1).Rent("visitor"))
        {
            var current = lease.CreateCharacter();
            var ticket = w.Ask(Need(current.Neuron, general));
            lease.Dispose();
            Check(w.Dispatch() == null && ticket.State == KLEPRequestState.Stale, "Detached requester");
        }
    }

    private static string Draft(bool hidden)
    {
        var denied = KeyHistoryChecks.Discover(hidden, false);
        Check(!denied.HasValue, "Hidden event disclosed");
        var w = New(new Rules());
        var c = Contract(denied.HasValue ? "inspection-" + denied.Value : "shares");
        w.Ask(Need(new KLEPNeuron("peer"), c));
        var prompt = w.Dispatch().Prompt;
        Check(prompt.PrivateContext == null, "Public context");
        return new KLEPContract(prompt, KLEPReach.World, KLEPVisibility.OnRequest).Id;
    }

    private static void Queue()
    {
        var rules = new Rules();
        var a = new KLEPNeuron("A");
        var b = new KLEPNeuron("B");
        var c = Contract();
        var v2 = Contract(version: "v2");
        var narrow = Contract(operations: new[] { "count" });
        var w = New(rules, 3);
        var t1 = w.Ask(Need(a, c));
        var t2 = w.Ask(Need(a, v2));
        var t3 = w.Ask(Need(a, narrow));
        Check(w.Groups == 3 && w.Ask(Need(b, c)).State == KLEPRequestState.Full, "Queue bound");
        var job = w.Dispatch();
        Check(job.Prompt == c.Prompt && !w.Complete(job, KLEPProcedure.FromCalls("count"), "bad") &&
            t1.State == KLEPRequestState.Invalid, "Wrong output accepted");
        job = w.Dispatch();
        Check(job.Prompt == v2.Prompt && !w.Complete(job, null, null) &&
            t2.State == KLEPRequestState.Unanswered, "FIFO or offline denial");
        job = w.Dispatch();
        Check(!w.Complete(job, Shares(), "wrong") &&
            t3.State == KLEPRequestState.Invalid && w.Dispatch() == null && w.Pending == 0, "Grant or retry");
        var wait = w.Ask(Need(a, c));
        rules.Change = KLEPRoute.Books;
        rules.Status = KLEPRouteResult.Solved;
        Check(w.Dispatch() == null && wait.State == KLEPRequestState.Stale, "New book overlooked");
        rules.Change = null;
        wait = w.Ask(Need(a, c));
        job = w.Dispatch();
        var joined = w.Ask(Need(b, c));
        Check(w.Withdraw(joined) && joined.State == KLEPRequestState.Withdrawn, "Withdrawal");
        w.Advance(10);
        var valid = Shares();
        Check(wait.State == KLEPRequestState.Expired && !w.IsLive(job) && !w.Complete(job, valid, "late") &&
            w.Dispatch() == null && w.Catalogue.Count == 0, "Timeout");
        wait = w.Ask(Need(b, c));
        Check(w.Publish(c, valid, "local") && w.Dispatch() == null && w.Decide(b, wait, true),
            "Dispatch missed local arrival");
        var throttled = New(rules, 3, 5);
        Check(throttled.Withdraw(throttled.Ask(Need(a, c))), "Initial request");
        throttled = KLEPWorldNeuron.Load(throttled.Save(), "valley", rules);
        Check(throttled.Ask(Need(a, v2)).State == KLEPRequestState.Denied && throttled.Lookups == 0,
            "Cooldown lost on load");
        throttled.Advance(5);
        Check(throttled.Ask(Need(a, v2)).State == KLEPRequestState.Waiting, "Cooldown did not end");
        var parallel = new KLEPWorldNeuron("test", rules, 4, 6, 2, 3, 0);
        var denied = parallel.Ask(Need(a, c));
        var live = parallel.Ask(Need(b, c));
        var other = parallel.Ask(Need(b, v2));
        var one = parallel.Dispatch();
        var two = parallel.Dispatch();
        Check(one != null && two != null && parallel.InFlight == 2 && parallel.Dispatch() == null,
            "Bounded concurrent jobs");
        rules.Denied = a.StableId;
        Check(parallel.Complete(two, valid, "second") && parallel.Complete(one, valid, "first") &&
            denied.State == KLEPRequestState.Stale && live.State == KLEPRequestState.Offered &&
            other.State == KLEPRequestState.Offered && parallel.Decide(b, live, true), "Mixed withdrawals");
        int lockChecks = 0;
        Check(!parallel.TryEvaluate(b, c.Id, () => ++lockChecks == 1, () => new Counter(7, 3),
                _ => true, out var trace) && trace == null && lockChecks == 2,
            "Settlement Lock changed");
        Check(!parallel.TryEvaluate(b, c.Id, () => true, () => new Counter(7, 3), _ => false, out _),
            "Unverified physical reading");
        rules.Denied = null;
        parallel.Advance(3);
        Check(other.State == KLEPRequestState.Expired && !parallel.Decide(b, other, true), "Expired offer");
    }

    private static void Derivation()
    {
        var a = new KLEPNeuron("worker");
        var b = new KLEPNeuron("learner");
        var r = new Rules();
        var w = New(r);
        var one = Contract("one");
        var single = KLEPProcedure.FromCalls("count");
        Check(w.Publish(one, single, "designer"), "Publish arithmetic");
        var request = w.Ask(Need(a, one));
        var parent = request.OfferedId;
        Check(w.Decide(a, request, true) && w.Teach(a, b, one.Id, "contact", true), "Authorized contact");
        var two = Contract("two", dependencies: new[] { parent });
        Check(w.Compose(a, two, "today", one.Id, one.Id) && !w.CanUse(b, two.Id) &&
            w.Catalogue.AdministrativeRecords.Last().ComposedBy == "worker", "Composition or attribution");
        Check(w.Compose(b, two, "today", one.Id, one.Id) && w.Forget(b, two.Id) && w.CanUse(a, two.Id),
            "Independent composition");
        var privateOne = Contract("one", owner: "worker");
        Check(w.Publish(privateOne, single, "host"), "Private parent");
        var personal = w.Ask(Need(a, privateOne));
        var denied = Contract("two", dependencies: new[] { personal.OfferedId });
        Check(w.Decide(a, personal, true) && !w.Compose(a, denied, "now", privateOne.Id, privateOne.Id) &&
            !w.Publish(denied, KLEPProcedure.FromCalls("count", "count"), "host"), "Widened parent rights");
        var bytes = w.Save();
        var restored = KLEPWorldNeuron.Load(bytes, "valley", r);
        Check(restored.TryRun(a, two.Id, () => true, Count(2), out var run) && run.Calls.Count == 2,
            "Composed use");
        r.Revoked = "one";
        Check(!restored.CanUse(a, two.Id) && KLEPWorldNeuron.Load(bytes, "valley", r).Catalogue.Count == 0,
            "Missing dependency admitted");
    }

    public static void Run()
    {
        Gates();
        LocalSolutions();
        Scopes();
        Queue();
        Derivation();
        Crowd();
    }
}
