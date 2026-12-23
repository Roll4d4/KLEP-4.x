using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;

public static class ObserverPerformanceChecks
{
    private static readonly KLEPCommunityOption[] Options = {
        new KLEPCommunityOption("idle"),
        new KLEPCommunityOption("seal", new KLEPLock("seal.lock", "seal", new KLEPKeyPresent("sealer"))),
        new KLEPCommunityOption("label", new KLEPLock("label.lock", "label", new KLEPKeyPresent("labeller")))
    };

    private static KLEPCommunitySituation Cue(string board = "normal", params string[] keys) =>
        new KLEPCommunitySituation(new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> {
            ["board"] = board, ["numeric"] = 1.125, ["open"] = true, ["count"] = 1
        }), keys);

    private static KLEPCommunityObservation Fact(string owner, int tick, string option, float value, KLEPCommunitySituation cue) =>
        new KLEPCommunityObservation("job-" + tick, tick, owner, owner, option, value, cue, option, successful: value > .5f);

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Community forecast invalidation: " + message);
    }

    private static string Owner(int i) => "worker-" + i;
    private static string Role(int i) => "slot-" + i;
    private static string Token(int i) => "membership-" + i;

    private sealed class Fixture
    {
        internal readonly KLEPNeuron[] Neurons;
        internal readonly KLEPCommunityRoster Roster = new KLEPCommunityRoster();
        internal KLEPCommunityObserver Observer;
        internal readonly Dictionary<string, KLEPCommunitySituation> Input;
        internal readonly KLEPCommunitySituation Shared = Cue("normal", "sealer", "labeller", "pass");
        internal readonly KLEPCommunityJointRequirement[] Rules;
        internal int? DeniedTick;
        internal int PolicyReads;

        internal Fixture(int members, bool retain = false, bool mixed = false)
        {
            Neurons = new KLEPNeuron[members];
            Input = new Dictionary<string, KLEPCommunitySituation>(StringComparer.Ordinal);
            for (int i = 0; i < members; i++)
            {
                Neurons[i] = new KLEPNeuron("resident");
                Check(Roster.Bind(Owner(i), Neurons[i]) &&
                    Roster.Join("floor", Owner(i), Role(i), KLEPCommunityRight.Observe, 0, Token(i)), "roster");
                Input.Add(Owner(i), Shared);
            }
            var expected = new KLEPKeyPresent(KLEPCommunityObserver.ExpectedKey(Role(0), "seal"));
            Rules = new[] {
                new KLEPCommunityJointRequirement("shipment", new KLEPLock("work", "work", expected),
                    new KLEPLock("physical", "physical", new KLEPAll(expected, new KLEPKeyPresent("pass"))))
            };
            Observer = new KLEPCommunityObserver("floor", Roster, Permits, Options, 8, retain);
            for (int tick = 1; tick <= 32; tick++)
                for (int i = 0; i < members; i++)
                {
                    bool idle = mixed && tick % 4 == 0;
                    string option = idle ? "idle" : mixed && i % 2 != 0 ? "label" : "seal";
                    Check(Observer.ObserveMember(Neurons[i], Fact(Owner(i), tick, option, idle ? .1f : .8f, Shared)),
                        "rolling reports");
                }
        }

        internal bool Permits(KLEPCommunityObservation fact)
        {
            PolicyReads++;
            return fact.Tick != DeniedTick;
        }

        internal KLEPCommunityForecast Forecast(int tick, KLEPCommunitySituation shared = null) =>
            Observer.Forecast(Input, shared ?? Shared, tick, Rules);

        internal void Report(int owner, int tick, string option, float value)
        {
            Check(Observer.ObserveMember(Neurons[owner], Fact(Owner(owner), tick, option, value, Input[Owner(owner)])),
                "changed receipt");
        }

        internal KLEPCommunityObserver Restore(bool retain = false) =>
            KLEPCommunityObserver.Load(Observer.Save(), "floor", Roster, Permits, Options, retain);
    }

    // Include exact nullable score bits, candidate ordering and forecast clock in
    // the public trace used for cross-runtime and pinned-version comparison.
    private static string Describe(KLEPCommunityMemberForecast result, bool includeTick = true)
    {
        if (result == null) return "<denied>";
        string Score(float? score) => score.HasValue ? BitConverter.SingleToInt32Bits(score.Value).ToString("X8", CultureInfo.InvariantCulture) : "?";
        return (includeTick ? result.Tick.ToString(CultureInfo.InvariantCulture) + "/" : "") +
            result.Selected + "/" + result.EvidenceCount.ToString(CultureInfo.InvariantCulture) + "/" +
            string.Join(",", result.Candidates.Select(c => c.Option + "=" + c.Eligible + ":" + Score(c.Score)));
    }

    private static string Describe(KLEPCommunityForecast result)
    {
        return string.Join("|", result.Members.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => p.Key + "=" + Describe(p.Value))) + "|" +
            string.Join("|", result.Joints.OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => p.Key + "=" + p.Value.Attempt + "/" + p.Value.Feasible));
    }

    private static string Digest(byte[] bytes)
    {
        using var hash = SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
    }

    private static void Throws(Action act, string name)
    {
        bool caught = false;
        try { act(); } catch (InvalidOperationException) { caught = true; }
        Check(caught, name);
    }

    public static void Run()
    {
        var trace = new StringBuilder();
        var trial = new Fixture(2, mixed: true);
        void Record(KLEPCommunityMemberForecast result) => trace.AppendLine(Describe(result));
        KLEPCommunityForecast Observe(string scenario, int tick, KLEPCommunitySituation shared = null)
        {
            var result = trial.Forecast(tick, shared);
            var fresh = trial.Restore().Forecast(trial.Input, shared ?? trial.Shared, tick, trial.Rules);
            Check(Describe(result) == Describe(fresh), scenario + " differs from independent restored replay");
            trace.AppendLine(scenario + "=" + Describe(result));
            return result;
        }

        var baseline = Observe("cold", 33);
        int reads = trial.PolicyReads;
        var baselineBytes = trial.Observer.Save();
        trial.Input[Owner(0)] = Cue("normal", "pass", "labeller", "sealer");
        var equivalent = Observe("equivalent cue", 33);
        Check(Describe(equivalent) == Describe(baseline), "structural cue equality");
        Check(!ReferenceEquals(equivalent.Members[Owner(0)], baseline.Members[Owner(0)]) &&
            !ReferenceEquals(equivalent.Members[Owner(0)].Candidates[0], baseline.Members[Owner(0)].Candidates[0]),
            "public result instances are independent");
        Check(trial.PolicyReads > reads, "warm read must apply current policy");
        Check(trial.Observer.Save().SequenceEqual(baselineBytes), "same-tick warm read changes archival bytes");
        var later = Observe("later tick", 35);
        Check(later.Tick == 35 &&
            Describe(later.Members[Owner(0)], false) == Describe(baseline.Members[Owner(0)], false), "time update or score drift");
        Throws(() => trial.Forecast(34), "forecast backdating allowed");
        var obstructed = Observe("shared physical change", 35, Cue("normal", "sealer", "labeller"));
        Check(obstructed.Joints["shipment"].Feasible == false, "stale shared physical rule");
        trial.Input[Owner(0)] = Cue("normal", "labeller");
        var ineligible = Observe("changed eligibility", 35);
        Check(!ineligible.Members[Owner(0)].Candidates.Single(c => c.Option == "seal").Eligible, "stale personal Lock");
        trial.Input[Owner(0)] = Cue("other public signal", "labeller", "sealer");
        Observe("changed board", 35);
        trial.Input[Owner(0)] = trial.Shared;
        trial.Report(0, 35, "label", 0f);
        Throws(() => trial.Forecast(35), "retrospective report forecast");
        Observe("changed evidence", 36);
        trial.DeniedTick = 32;
        var scrubbed = Observe("policy narrows", 36);
        Check(scrubbed.Members.Values.All(v => v.EvidenceCount == 7), "warm estimate ignores current disclosure");
        trial.DeniedTick = null;
        Check(Observe("policy reopened", 36).Members.Values.All(v => v.EvidenceCount == 7), "filtered member evidence resurrected");
        Check(trial.Roster.Join("floor", Owner(0), Role(0), KLEPCommunityRight.Use, 37), "revoke Observe");
        Check(Observe("revoked", 37).Members[Owner(0)] == null, "stale permission");
        Check(trial.Roster.Join("floor", Owner(0), Role(0), KLEPCommunityRight.Observe, 38), "regrant Observe");
        Check(trial.Observer.ForecastMember(Owner(0), trial.Shared, 37) == null, "backdated regrant");
        Check(Observe("regained", 38).Members[Owner(0)].EvidenceCount == 7, "valid grant lost retained account");
        Check(trial.Roster.Leave("floor", Owner(0)) &&
            trial.Roster.Join("floor", Owner(0), Role(0), KLEPCommunityRight.Observe, 39, "new-tenure"), "new membership");
        Check(Observe("new tenure", 39).Members[Owner(0)].EvidenceCount == 0, "former tenure leaks");
        Check(trial.Roster.Leave("floor", Owner(1)) &&
            trial.Roster.Join("floor", Owner(0), Role(1), KLEPCommunityRight.Observe, 40, "switched-tenure"), "reassignment");
        var changedRole = Observe("different role", 40);
        Check(changedRole.Members.Count == 1 && changedRole.Members[Owner(0)].EvidenceCount == 0, "other owner history moved");

        var retain = new Fixture(1, retain: true);
        Record(retain.Observer.ForecastMember(Owner(0), retain.Shared, 33));
        Check(retain.Roster.Leave("floor", Owner(0)) &&
            retain.Observer.ForecastMember(Owner(0), retain.Shared, 33) == null, "departed retained owner still forecastable");
        Check(retain.Roster.Join("floor", Owner(0), Role(0), KLEPCommunityRight.Observe, 33, "retained-tenure"),
            "retained owner returns");
        var returned = retain.Observer.ForecastMember(Owner(0), retain.Shared, 33);
        Check(returned.EvidenceCount == 8 &&
            Describe(returned) == Describe(retain.Restore(true).ForecastMember(Owner(0), retain.Shared, 33)), "retained same-owner return");
        Record(returned);
        Check(retain.Observer.ForgetMember(Owner(0)), "forget owner");
        var forgotten = retain.Observer.ForecastMember(Owner(0), retain.Shared, 33);
        Check(forgotten.EvidenceCount == 0, "forgotten estimate leaks");
        Record(forgotten);

        bool allow = true;
        var priority = new[] { "seal", "label", "idle" };
        var aggregate = new KLEPCommunityAggregateObserver("ledger", o => allow || o.Option != "seal", Options, priority, 8);
        for (int tick = 1; tick <= 8; tick++)
            Check(aggregate.Observe(Fact("ledger", tick, tick % 2 == 0 ? "label" : "seal", .8f, trial.Shared)), "aggregate receipt");
        var original = aggregate.Forecast(trial.Shared, 9);
        Record(original);
        Check(Describe(aggregate.Forecast(Cue("normal", "labeller", "sealer", "pass"), 9)) == Describe(original),
            "aggregate warm result");
        allow = false;
        var partial = aggregate.Forecast(trial.Shared, 9);
        Check(partial.EvidenceCount == 4, "aggregate warm filter");
        Record(partial);
        allow = true;
        Check(Describe(aggregate.Forecast(trial.Shared, 9)) == Describe(original), "aggregate temporary filtering corrupted account");
        var aggregateBytes = aggregate.Save();
        var reloaded = KLEPCommunityAggregateObserver.Load(aggregateBytes, "ledger", _ => true, Options, priority);
        Check(aggregateBytes.SequenceEqual(reloaded.Save()) &&
            Describe(reloaded.Forecast(trial.Shared, 9)) == Describe(original), "aggregate restore");
        Record(reloaded.Forecast(Cue("normal", "sealer"), 10));
        trace.AppendLine(Digest(trial.Observer.Save()));
        trace.AppendLine(Digest(aggregate.Save()));
        Console.WriteLine("Community observer exact public trace SHA256 " + Digest(Encoding.UTF8.GetBytes(trace.ToString())));
    }

    private sealed class Sample
    {
        internal double Milliseconds;
        internal long Allocated;
        internal long Retained;
    }

    private static Sample Timed(Fixture fixture, Action action)
    {
        long initialHeap = GC.GetTotalMemory(true);
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        action();
        double milliseconds = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        long retained = GC.GetTotalMemory(true) - initialHeap;
        GC.KeepAlive(fixture);
        return new Sample { Milliseconds = milliseconds, Allocated = allocated, Retained = retained };
    }

    // Two independent cold calls for the temporary phase instrumentation of
    // the pinned predecessor. The second call excludes initial JIT setup.
    public static void Profile()
    {
        for (int pass = 0; pass < 2; pass++)
        {
            Console.WriteLine("Profile pass " + pass);
            var fixture = new Fixture(16);
            Check(fixture.Forecast(33).Members.Count == 16, "profile forecast");
        }
    }

    // Invoked by the standalone offline performance harness, apart from Run().
    public static void Measure()
    {
        const int repeats = 7;
        const int warmCalls = 12;
        var samples = new Dictionary<string, List<Sample>>(StringComparer.Ordinal);
        void Add(string phase, Sample sample, int pass, int divisor = 1)
        {
            if (pass < 0) return; // Exercise the exact phases for JIT warm-up before recording.
            sample.Milliseconds /= divisor;
            sample.Allocated /= divisor;
            if (!samples.TryGetValue(phase, out var group)) samples.Add(phase, group = new List<Sample>());
            group.Add(sample);
        }
        for (int pass = -1; pass < repeats; pass++)
        {
            var fixture = new Fixture(16);
            Check(fixture.Observer.MemberObservations(Owner(0)).Count == 8, "benchmark evidence size");
            int savedBytes = fixture.Observer.Save().Length;
            void Forecast(int tick)
            {
                var result = fixture.Forecast(tick);
                Check(result.Members.Count == 16 && result.Members.Values.All(x => x.EvidenceCount == 8), "benchmark forecast");
            }
            Add("cold", Timed(fixture, () => Forecast(33)), pass);
            // Reconstruct the cue objects outside the timed interval, as a host
            // can publish new immutable snapshots with the same visible content.
            foreach (string owner in fixture.Input.Keys.ToArray())
                fixture.Input[owner] = Cue("normal", "pass", "sealer", "labeller");
            Add("warm same/equivalent", Timed(fixture, () => {
                for (int i = 0; i < warmCalls; i++) Forecast(33);
            }), pass, warmCalls);
            Add("warm later tick", Timed(fixture, () => Forecast(34)), pass);
            fixture.Report(0, 34, "label", .1f);
            Add("one owner new evidence", Timed(fixture, () => Forecast(35)), pass);
            for (int i = 0; i < 16; i++) fixture.Report(i, 35, "seal", .8f);
            Add("all owners new evidence", Timed(fixture, () => Forecast(36)), pass);
            foreach (string owner in fixture.Input.Keys.ToArray())
                fixture.Input[owner] = Cue("changed", "labeller", "pass");
            Add("all public cues changed", Timed(fixture, () => Forecast(36)), pass);
            fixture.Observer = fixture.Restore();
            Add("restored cold", Timed(fixture, () => Forecast(36)), pass);
            if (pass == 0) Console.WriteLine("Performance archive bytes before forecast: " + savedBytes + "; 16 x 8 reports");
        }

        Console.WriteLine("Performance samples: 7 per phase incl. 12 same-cue reads/sample; median [min,max], milliseconds and bytes per forecast.");
        foreach (var pair in samples)
        {
            var time = pair.Value.Select(x => x.Milliseconds).OrderBy(x => x).ToArray();
            var allocation = pair.Value.Select(x => x.Allocated).OrderBy(x => x).ToArray();
            var heap = pair.Value.Select(x => x.Retained).OrderBy(x => x).ToArray();
            string F(double value) => value.ToString("0.000", CultureInfo.InvariantCulture);
            int mid = repeats / 2;
            Console.WriteLine(pair.Key + " | " + F(time[mid]) + " [" + F(time[0]) + "," + F(time[repeats - 1]) +
                "] ms | " + allocation[mid] + " [" + allocation[0] + "," + allocation[repeats - 1] +
                "] allocated | " + heap[mid] + " [" + heap[0] + "," + heap[repeats - 1] + "] retained delta");
        }
    }
}
