using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Desire;
using Roll4d4.Klep.Memory;

// Compatibility check on the frozen C35 JointLocks calendar. Native residents
// perform work afresh. Their scores, rankings and current intentions never enter
// either Community observer. No archived output, prediction or score is an input.
public static class CrossingRegressionChecks
{
    private static readonly string[] Routes = { "R", "S" };
    private static readonly string[] Members = { "left", "right" };
    private static readonly KLEPKeyDefinition BoardKey = new KLEPKeyDefinition(new KLEPKeyId("crossing.public"), "board");
    private static readonly KLEPKeyDefinition Receipt = new KLEPKeyDefinition(new KLEPKeyId("crossing.receipt"), "receipt");
    private static readonly KLEPKeyDefinition ReadyR = new KLEPKeyDefinition(new KLEPKeyId("crossing.ready.R"), "R");
    private static readonly KLEPKeyDefinition ReadyS = new KLEPKeyDefinition(new KLEPKeyId("crossing.ready.S"), "S");

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }
    private static KLEPKeyPayload Fields(params (string name, KLEPKeyValue value)[] fields) =>
        new KLEPKeyPayload(fields.ToDictionary(x => x.name, x => x.value));
    private static int Setting(int start) => (start - 49901) % 12;
    private static bool SamePriority(int start) => Setting(start) / 2 % 2 == 0;
    private static bool IsRoute(string value) => value == "R" || value == "S";
    private static int Code(string route) => route == "R" ? 1 : route == "S" ? 2 : 0;
    private static string First(int seed, int scope) =>
        (Setting(seed) % 2 == 0) == (scope == 0 || SamePriority(seed)) ? "R" : "S";
    private static string[] Names(int seed, int scope)
    {
        string first = scope < 0 ? (SamePriority(seed) ? "R" : "S") : First(seed, scope);
        var order = new List<string> { first, first == "R" ? "S" : "R" };
        order.Insert(Setting(seed) / 4, "P");
        return order.ToArray();
    }

    private sealed class Board
    {
        private readonly bool[] link = { true, true };
        private readonly bool[,] tool = { { true, true }, { true, true } };
        private readonly bool[] timely = { true, true };
        private static int Index(string route) => route == "R" ? 0 : 1;
        internal void Close(string route) => link[Index(route)] = false;
        internal void Remove(int member, string route) => tool[member, Index(route)] = false;
        internal void Delay(int member) => timely[member] = false;
        internal bool Link(string route) => link[Index(route)];
        internal bool Tool(int member, string route) => tool[member, Index(route)];
        internal bool Timely(int member) => timely[member];
        internal bool Ready(int scope, string route) => scope >= 0 ? Tool(scope, route) :
            Link(route) && Tool(0, route) && Tool(1, route) && Timely(0) && Timely(1);
        internal KLEPKeyPayload Payload() => Fields(("connectorR", link[0]), ("connectorS", link[1]),
            ("tool0R", tool[0, 0]), ("tool0S", tool[0, 1]), ("tool1R", tool[1, 0]), ("tool1S", tool[1, 1]),
            ("timely0", timely[0]), ("timely1", timely[1]));
        internal KLEPCommunitySituation Situation(int scope) => new KLEPCommunitySituation(Payload(),
            Routes.Where(r => Ready(scope, r)).Select(r => "crossing.ready." + r));
        internal KLEPCommunitySituation Shared()
        {
            var keys = new List<string>();
            foreach (string route in Routes)
            {
                if (Link(route)) keys.Add("link." + route);
                for (int i = 0; i < 2; i++) if (Tool(i, route)) keys.Add("tool." + Members[i] + "." + route);
            }
            for (int i = 0; i < 2; i++) if (Timely(i)) keys.Add("time." + Members[i]);
            return new KLEPCommunitySituation(Payload(), keys);
        }
    }

    private static Board Formation(int start, int day)
    {
        string cycle = new[] { "ORS", "OSR", "ROS", "RSO", "SOR", "SRO" }[Setting(start) / 2];
        char service = day == 7 ? 'O' : cycle[(day - 1) / 2];
        var board = new Board();
        if (service != 'O') for (int i = 0; i < 2; i++) board.Remove(i, service.ToString());
        return board;
    }

    private static Board Probe(int start, string context)
    {
        var board = new Board();
        string blocked = First(start, 0);
        int side = Setting(start) % 2;
        if (context == "Connector") board.Close(blocked);
        if (context == "Tool") board.Remove(side, blocked);
        if (context == "Late") board.Delay(side);
        return board;
    }

    private sealed class Part
    {
        internal readonly int Side, Arrival;
        internal readonly string Route;
        internal Part(int side, string route, int arrival) { Side = side; Route = route; Arrival = arrival; }
    }

    private sealed class Act
    {
        internal string Pick, Id;
        internal Part Part;
        internal int Stock;
    }

    private sealed class ActionStep : KLEPExecutableBase
    {
        private readonly Action act;
        internal ActionStep(string id, KLEPLock[] locks, Action act) : base(new KLEPExecutableDefinition(id, id,
            KLEPExecutableKind.Action, executionLocks: locks, baseAttractiveness: 0)) { this.act = act; }
        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
        {
            act();
            return KLEPExecutableTickStatus.Succeeded;
        }
    }

    private sealed class Resident
    {
        internal readonly KLEPCharacter Person;
        private readonly IReadOnlyDictionary<string, string> ids;
        private readonly string[] install;
        private readonly int side;
        internal Resident(int start, int side)
        {
            this.side = side;
            ids = Names(start, side).Select((r, i) => (r, id: "course." + i + "." + r)).ToDictionary(p => p.r, p => p.id);
            install = start - 49901 < 12 ? new[] { "R", "S", "P" } : new[] { "P", "S", "R" };
            var preference = new KLEPPreference("public-material", 2, _ => new KLEPDesireAssessment(.5f, 1, "material result"), o =>
            {
                foreach (var f in o.Fields())
                    if (f.key == Receipt.Id && f.field.Name == "netTenths" && f.field.Value.TryGetInteger(out long n))
                        return (n + 10) / 30f;
                return null;
            });
            Person = new KLEPCharacter(Members[side], memory: new KLEPMemory(ringSize: 128) { PartialRecallEnabled = true },
                preferences: new[] { preference }, enableExploration: true);
            foreach (var id in ids.Values) Person.RegisterDelayedConsequence(id, Receipt, 2);
        }
        internal Act Choose(Board board, int day)
        {
            var neuron = Person.Neuron;
            foreach (var id in ids.Values) neuron.RemoveExecutable(id);
            neuron.AddKey(BoardKey, board.Payload());
            if (board.Ready(side, "R")) neuron.AddKey(ReadyR);
            if (board.Ready(side, "S")) neuron.AddKey(ReadyS);
            var actual = new Act();
            foreach (string route in install)
            {
                var id = ids[route];
                var locks = route == "P" ? Array.Empty<KLEPLock>() : new[] {
                    new KLEPLock(id + ".available", "public capacity", new KLEPKeyPresent("crossing.ready." + route)) };
                neuron.RegisterExecutable(new ActionStep(id, locks, () =>
                {
                    Check(actual.Pick == null, "two commands issued by same resident");
                    actual.Pick = route;
                    actual.Id = id;
                    if (route == "P") actual.Stock++;
                    else
                    {
                        Check(board.Tool(side, route), "ineligible physical command");
                        actual.Part = new Part(side, route, board.Timely(side) ? 0 : 1);
                    }
                }));
            }
            var tick = Person.Tick();
            var d = tick.Decision;
            var executed = d.Executions.Single(x => x.Kind == KLEPExecutableStepKind.Solo);
            Check(d.Fault == null && !tick.WasObserverConsulted && d.Candidates.Count == 3 && Person.Memory.Tick == day &&
                actual.Id == d.SelectedExecutableId && actual.Id == executed.ExecutableStableId &&
                executed.State == KLEPExecutableState.Succeeded, "actor command or execution");
            foreach (var r in Routes)
                Check(d.Candidates.Single(c => c.StableId == ids[r]).IsEligible == board.Tool(side, r), "resident eligibility mismatch");
            return actual;
        }
        internal void Settle(Act act, int net, string completed)
        {
            var pending = Person.Memory.PendingConsequences.Single();
            Check(pending.Action == act.Id && Person.TryResolveConsequence(pending.Id,
                Fields(("record", Code(act.Pick)), ("completed", Code(completed)), ("netTenths", net * 10))) &&
                Person.Memory.PendingConsequences.Count == 0, "receipt tied to actual work");
        }
    }

    private static (string Attempt, string Deposit, int[] Net, int[] Costs) Settle(Board b, Act[] work, bool jam)
    {
        var parts = work.Where(a => a.Part != null).Select(a => a.Part).ToArray();
        Check(parts.Select(p => p.Side).Distinct().Count() == parts.Length && parts.All(p => b.Tool(p.Side, p.Route)),
            "distinct actual side resources");
        string attempted = parts.Length == 2 && parts[0].Route == parts[1].Route ? parts[0].Route : "P";
        string delivered = attempted != "P" && parts.All(p => p.Arrival == 0) && b.Link(attempted) && !jam ? attempted : "P";
        var costs = work.Select(a => a.Part == null ? 0 : 1).ToArray();
        var net = work.Select((a, i) => (delivered == "P" ? a.Stock : 3) - costs[i]).ToArray();
        return (attempted, delivered, net, costs);
    }

    private static KLEPCommunityOption[] Options() => new[] { new KLEPCommunityOption("P"),
        new KLEPCommunityOption("R", new KLEPLock("R.available", "public capacity", new KLEPKeyPresent("crossing.ready.R"))),
        new KLEPCommunityOption("S", new KLEPLock("S.available", "public capacity", new KLEPKeyPresent("crossing.ready.S"))) };

    private static KLEPCommunityJointRequirement[] Requirements() => Routes.Select(route =>
    {
        var attempt = new KLEPAll(new KLEPKeyPresent(KLEPCommunityObserver.ExpectedKey("left", route)),
            new KLEPKeyPresent(KLEPCommunityObserver.ExpectedKey("right", route)),
            new KLEPKeyPresent("tool.left." + route), new KLEPKeyPresent("tool.right." + route));
        return new KLEPCommunityJointRequirement(route, new KLEPLock("attempt." + route, "compatible parts", attempt),
            new KLEPLock("delivery." + route, "physical completion", new KLEPAll(attempt, new KLEPKeyPresent("link." + route),
                new KLEPKeyPresent("time.left"), new KLEPKeyPresent("time.right"))));
    }).ToArray();

    private static string PickJoint(IReadOnlyDictionary<string, KLEPCommunityJointForecast> joints,
        Func<KLEPCommunityJointForecast, bool?> field)
    {
        foreach (var route in Routes) if (field(joints[route]) == true) return route;
        return joints.Values.Any(j => !field(j).HasValue) ? null : "P";
    }

    private sealed class Totals
    {
        internal int Calls, Member, Aggregate, Empty, Attempts, ActualAttempts, ActualDeposits, Blocked, Individual, R, S;
        internal int Stock, Parts, Gross, Cost, Net, Means, AttemptAsDelivery;
    }

    private static void World(int seed, bool jam, string context, Totals t)
    {
        var residents = new[] { new Resident(seed, 0), new Resident(seed, 1) };
        var control = new[] { new Resident(seed, 0), new Resident(seed, 1) };
        var roster = new KLEPCommunityRoster();
        for (int i = 0; i < 2; i++)
        {
            roster.Bind(Members[i], residents[i].Person.Neuron);
            roster.Join("wide", Members[i], Members[i], KLEPCommunityRight.All);
            roster.Join("empty", Members[i], Members[i], KLEPCommunityRight.All);
        }
        var wide = new KLEPCommunityObserver("wide", roster, _ => true, Options());
        var empty = new KLEPCommunityObserver("empty", roster, _ => true, Options());
        var aggregate = new KLEPCommunityAggregateObserver("aggregate", _ => true, Options(), Names(seed, -1));
        var history = new[] { new List<(string option, int net)>(), new List<(string option, int net)>() };
        for (int day = 1; day <= 8; day++)
        {
            var board = day == 8 ? Probe(seed, context) : Formation(seed, day);
            string expected = null, expectedAttempt = null, aggregateExpected = null, emptyExpected = null, meanExpected = null;
            string[] memberPicks = null;
            if (day == 8)
            {
                // Call once before either actor has been presented day eight.
                var before = residents.Select(r => r.Person.SaveLearning()).ToArray();
                var cues = Members.Select((id, i) => (id, cue: board.Situation(i))).ToDictionary(p => p.id, p => p.cue);
                var call = wide.Forecast(cues, board.Shared(), day, Requirements());
                var cold = empty.Forecast(cues, board.Shared(), day, Requirements());
                var restricted = aggregate.Forecast(board.Situation(-1), day);
                Check(call.Members.Values.All(c => c.EvidenceCount == 7) && cold.Members.Values.All(c => c.EvidenceCount == 0),
                    "member history and empty-memory control");
                Check(aggregate.Count == 7 && restricted.EvidenceCount == 7, "restricted observer history length");
                expected = PickJoint(call.Joints, j => j.Feasible);
                expectedAttempt = PickJoint(call.Joints, j => j.Attempt);
                emptyExpected = PickJoint(cold.Joints, j => j.Feasible);
                aggregateExpected = restricted.Selected;
                memberPicks = Members.Select(id => call.Members[id].Selected).ToArray();
                // Descriptive original two-means control. Uses exactly the
                // same public per-member observations and physical inputs.
                string Mean(int i) => new[] { "P", "R", "S" }.Where(r => r == "P" || board.Tool(i, r))
                    .OrderByDescending(r =>
                    {
                        var examples = history[i].Where(h => h.option == r).ToArray();
                        return (decimal)examples.Sum(h => h.net * 10 - 5) / (examples.Length + 2);
                    }).First();
                string a = Mean(0), b = Mean(1);
                meanExpected = a == b && IsRoute(a) && board.Ready(-1, a) ? a : "P";
                for (int i = 0; i < 2; i++)
                {
                    Check(before[i].SequenceEqual(residents[i].Person.SaveLearning()) && residents[i].Person.Memory.Tick == 7,
                        "observer acted on a member");
                    foreach (string route in Routes)
                        Check(call.Members[Members[i]].Candidates.Single(c => c.Option == route).Eligible == board.Tool(i, route),
                            "individual tool eligibility lost in forecast");
                }
            }
            // Each real actor has its own character state and one physical action.
            var work = new Act[2];
            var without = new Act[2];
            int first = (Setting(seed) + day) % 2;
            work[first] = residents[first].Choose(board, day);
            work[1 - first] = residents[1 - first].Choose(board, day);
            without[first] = control[first].Choose(board, day);
            without[1 - first] = control[1 - first].Choose(board, day);
            var actual = Settle(board, work, jam && day == 7);
            var plain = Settle(board, without, jam && day == 7);
            Check(work.Select(a => a.Pick).SequenceEqual(without.Select(a => a.Pick)) && actual.Deposit == plain.Deposit &&
                actual.Attempt == plain.Attempt && actual.Net.SequenceEqual(plain.Net), "feature-off actor or physics changed");
            for (int i = 0; i < 2; i++)
            {
                residents[i].Settle(work[i], actual.Net[i], actual.Deposit);
                control[i].Settle(without[i], plain.Net[i], plain.Deposit);
                Check(residents[i].Person.SaveLearning().SequenceEqual(control[i].Person.SaveLearning()),
                    "feature-off personal learning changed");
            }
            if (day < 8)
            {
                for (int i = 0; i < 2; i++)
                {
                    // The adapter discloses only observed work and net after settlement.
                    string id = Members[i];
                    string observed = work[i].Part?.Route ?? "P";
                    history[i].Add((observed, actual.Net[i]));
                    var fact = new KLEPCommunityObservation("crossing." + day, day, id, id, observed,
                        (actual.Net[i] * 10 + 10) / 30f, board.Situation(i), actual.Deposit);
                    Check(wide.ObserveMember(residents[i].Person.Neuron, fact), "public member settlement rejected");
                }
                // Aggregate before storage. The restricted observer has no member record.
                var group = new KLEPCommunityObservation("crossing." + day, day, "aggregate", "aggregate", actual.Attempt,
                    (5 * actual.Net.Sum() + 10) / 30f, board.Situation(-1), actual.Deposit);
                Check(aggregate.Observe(group), "public aggregate settlement rejected");
            }
            else
            {
                t.Calls++;
                if (expected == actual.Deposit) t.Member++;
                if (aggregateExpected == actual.Deposit) t.Aggregate++;
                if (emptyExpected == actual.Deposit) t.Empty++;
                if (meanExpected == actual.Deposit) t.Means++;
                if (expectedAttempt == actual.Deposit) t.AttemptAsDelivery++;
                if (expectedAttempt == actual.Attempt) t.Attempts++;
                if (actual.Attempt != "P") t.ActualAttempts++;
                if (actual.Deposit != "P") t.ActualDeposits++;
                if (actual.Attempt != "P" && actual.Deposit == "P") t.Blocked++;
                if (actual.Deposit == "R") t.R++;
                if (actual.Deposit == "S") t.S++;
                t.Individual += Members.Select((id, i) => memberPicks[i] == work[i].Pick ? 1 : 0).Sum();
                t.Stock += work.Sum(a => a.Stock);
                t.Parts += actual.Costs.Sum();
                t.Gross += actual.Net.Sum() + actual.Costs.Sum();
                t.Cost += actual.Costs.Sum();
                t.Net += actual.Net.Sum();
            }
        }
    }

    public static void Run()
    {
        var primary = new Totals();
        var late = new Totals();
        var arms = (from h in new[] { false, true } from c in new[] { "Open", "Connector", "Tool", "Late" } select (h, c)).ToArray();
        for (int start = 49901; start <= 49924; start++)
        for (int i = 0; i < arms.Length; i++)
        {
            var arm = arms[(i + start - 49901) % arms.Length];
            World(start, arm.h, arm.c, arm.c == "Late" ? late : primary);
        }
        Console.WriteLine($"C35 consumer primary: member {primary.Member}/{primary.Calls}, aggregate {primary.Aggregate}/{primary.Calls}, empty {primary.Empty}/{primary.Calls}, individual {primary.Individual}/{2 * primary.Calls}, attempts {primary.ActualAttempts}, blocked {primary.Blocked}, deposits {primary.ActualDeposits}; gross {primary.Gross}, cost {primary.Cost}, net {primary.Net}; simple member means {primary.Means}/{primary.Calls}, attempt as delivery {primary.AttemptAsDelivery}/{primary.Calls}.");
        Console.WriteLine($"C35 consumer Late: member {late.Member}/{late.Calls}, aggregate {late.Aggregate}/{late.Calls}, empty {late.Empty}/{late.Calls}, individual {late.Individual}/{2 * late.Calls}, matching attempts {late.ActualAttempts}, deposits {late.ActualDeposits}.");
        Check(primary.Calls == 144 && primary.Member == 144 && primary.Aggregate == 68 && primary.Empty == 84 &&
            primary.Individual == 288 && primary.Attempts == 144 && primary.ActualAttempts == 74 && primary.Blocked == 14 &&
            primary.ActualDeposits == 60 && primary.R == 36 && primary.S == 24 && primary.Stock == 118 && primary.Parts == 170 &&
            primary.Gross == 478 && primary.Cost == 170 && primary.Net == 308 && primary.Means == 118 &&
            primary.AttemptAsDelivery == 130, "known primary C35 compatibility changed");
        Check(late.Calls == 48 && late.Member == 48 && late.Aggregate == 40 && late.Empty == 48 && late.Individual == 96 &&
            late.Attempts == 48 && late.ActualAttempts == 28 && late.ActualDeposits == 0, "known Late C35 compatibility changed");
    }
}
