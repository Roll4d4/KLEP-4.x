using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;

// This consumer owns the physical rules. The portable package only sees readings,
// can attempt named controls and never has direct access to the desired result.
public static class ProcedureChecks
{
    private static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    private static void Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new InvalidOperationException("Expected " + typeof(T).Name);
    }

    private static KLEPKeyPayload State(int step, int size, bool intact = true) =>
        new(new Dictionary<string, KLEPKeyValue> { ["step"] = step, ["size"] = size, ["intact"] = intact });

    private static readonly string[] Path = { "open", "turn", "turn", "fold", "push", "turn", "seal" };

    private sealed class Bench : IKLEPFragmentWorld
    {
        internal int Step;
        internal bool Enabled = true;
        internal bool Intact = true;
        public KLEPKeyPayload Observe() => State(Step, Path.Length, Intact);
        public bool Invoke(string port, int argument)
        {
            if (!Enabled || argument != 0) return false;
            if (port == "idle") return true;
            if (port == "break") { Intact = false; return true; }
            if (port == "mend") { Intact = true; return true; }
            if (Step >= Path.Length || Path[Step] != port) return false;
            ++Step;
            return true;
        }
    }

    private static KLEPProcedureDomain Workshop(string owner = "Sia", string design = "rev.1",
        string version = "turn.1", string omit = null, Func<Bench> fresh = null, bool reverse = false,
        string job = "seal.1", bool protect = true)
    {
        var names = Path.Append("idle").Append("break").Where(x => x != omit).Distinct();
        var grants = (reverse ? names.Reverse() : names).ToDictionary(x => x, x => x == "turn" ? version : x + ".1");
        var test = new KLEPProcedureTest(fresh ?? (() => new Bench()), State(Path.Length, Path.Length),
            protect ? new[] { "intact", "size" } : Array.Empty<string>());
        return new KLEPProcedureDomain(owner, job, design, grants, new[] { test });
    }

    private static KLEPProcedureSearch Search(KLEPProcedureDomain domain, int steps = 12,
        int states = 64, int transitions = 200, int calls = 2000) =>
        new(domain, steps, states, transitions, calls, mergeEquivalentStates: true);

    private static void Construction()
    {
        var domain = Workshop();
        var live = new Bench();
        var search = Search(domain);
        Check(search.Stop == KLEPProcedureStop.Found && search.Result.Calls.SequenceEqual(Path) &&
            search.ValidationCalls == Path.Length && search.States == Path.Length + 1 && live.Step == 0,
            "Missing independently replayed procedure.");
        Check(Search(domain, steps: 5).Stop == KLEPProcedureStop.DepthLimit &&
            Search(domain, calls: search.DeviceCalls - 1).Stop == KLEPProcedureStop.CallLimit &&
            Search(domain, states: 2).Stop == KLEPProcedureStop.StateLimit &&
            Search(domain, transitions: 2).Stop == KLEPProcedureStop.TransitionLimit,
            "Work cutoff confused with completed search.");
        var closed = Search(Workshop(omit: "push"));
        Check(closed.Result == null && closed.Stop == KLEPProcedureStop.Exhausted && closed.States == 5,
            "Reachable states with the remaining controls.");
        var none = new KLEPProcedureDomain(domain.Owner, domain.Contract, domain.DesignRevision,
            new Dictionary<string, string>(), domain.Tests);
        Check(Search(none).Stop == KLEPProcedureStop.NoControls &&
            Search(Workshop(fresh: () => new Bench { Step = Path.Length })).Stop == KLEPProcedureStop.AlreadySatisfied,
            "Empty grant or already complete work.");
        int opened = 0;
        var unstable = Workshop(fresh: () => new Bench { Step = opened++ == 0 ? 0 : 1 });
        Check(Search(unstable).Stop == KLEPProcedureStop.InvalidTrial, "Changing initial state.");
        int proofs = 0;
        var inconsistent = Workshop(fresh: () => new Bench { Enabled = ++proofs <= 1 + search.Transitions });
        Check(Search(inconsistent).Stop == KLEPProcedureStop.InvalidTrial && proofs == search.Transitions + 2,
            "Final interpreter replay is mandatory.");

        var record = search.Result;
        var bytes = record.Save();
        Check(record.Owner == domain.Owner && record.Dependencies["turn"] == "turn.1" &&
            !record.Dependencies.ContainsKey("idle") && !record.Dependencies.ContainsKey("break") &&
            bytes.SequenceEqual(Search(Workshop(reverse: true)).Result.Save()), "Provenance or unstable ordering.");
        var restored = KLEPProcedureRecord.Load(bytes, Workshop(omit: "idle"));
        Check(restored.Save().SequenceEqual(bytes) && restored.TryOpen(domain, out _), "Restore with unrelated change.");
        foreach (var stale in new[] { Workshop("Nia"), Workshop(omit: "push"), Workshop(version: "turn.2"),
            Workshop(design: "rev.2"), Workshop(job: "other"), Workshop(protect: false),
            Workshop(fresh: () => new Bench { Enabled = false }), Workshop(fresh: () => null) })
        {
            Check(!restored.TryOpen(stale, out _), "Accepted stale or foreign procedure.");
            Reject<InvalidDataException>(() => KLEPProcedureRecord.Load(bytes, stale));
        }
        byte[] damaged = (byte[])bytes.Clone();
        damaged[damaged.Length / 2] ^= 1;
        Reject<InvalidDataException>(() => KLEPProcedureRecord.Load(damaged, domain));
        Check(restored.TryOpen(domain, out var program), "Current grant rejected.");
        var actor = new KLEPCharacter(restored.Owner);
        actor.ConfigureRoutines("bench.1", domain.Grants.Keys.Select(p => new KLEPFragmentPort(p, false)));
        var id = actor.Routines.Remember(program);
        var offer = KLEPRoutineOption.InstallUse(actor, "make", id, 10, () => new Bench(), () => live,
            r => r.Final.TryGetInteger("step", out long step) && step == Path.Length);
        Check(actor.Tick().Decision.SelectedExecutableId != "make" && live.Step == 0,
            "Holding a sequence opened a Lock.");
        Check(offer.Stage() && live.Step == 0, "Preview had live effects.");
        live.Enabled = false;
        Check(actor.Tick().Decision.SelectedExecutableId == "make" && !offer.Succeeded && live.Step == 0,
            "Stale grant bypassed the device.");
        live.Enabled = true;
        Check(offer.Stage() && actor.Tick().Decision.SelectedExecutableId == "make" &&
            offer.Succeeded && live.Step == Path.Length, "Selected local routine did not execute.");
        Console.WriteLine($"Local construction passed. {record.Calls.Count} controls, {search.States} states, " +
            $"{search.Transitions} transitions, {search.DeviceCalls} calls including {search.ValidationCalls} proof calls.");
    }

    private sealed class Counter : IKLEPFragmentWorld
    {
        internal int Value;
        internal readonly int Size;
        internal Counter(int size) => Size = size;
        public KLEPKeyPayload Observe() => State(Value, Size);
        public bool Invoke(string port, int argument)
        {
            if (argument != 0 || port != "advance") return false;
            ++Value;
            return true;
        }
    }

    private static void Validation()
    {
        var tamper = KLEPProcedure.FromCalls(new[] { "break", "mend" }.Concat(Path).ToArray());
        Check(tamper.Execute(new Bench()).Passed, "Fixture should end intact.");
        var allowed = Workshop().Grants.Keys.Append("mend").ToArray();
        Check(!KLEPProcedure.Validate(tamper, allowed, Workshop().Tests), "Transient damage was hidden.");
        var good = KLEPProcedure.FromCalls(Path);
        Check(!KLEPProcedure.Validate(good, allowed, Array.Empty<KLEPProcedureTest>()) &&
            !KLEPProcedure.Validate(good, allowed.Where(x => x != "push").ToArray(), Workshop().Tests) &&
            !KLEPProcedure.Validate(good, allowed, new[] { new KLEPProcedureTest(() => new Bench(), State(2, 7)) }),
            "Missing input coverage, withdrawn control or wrong output.");

        // The program compares two readings. No target is passed to the interpreter.
        var count = KLEPProcedure.FromInstructions(
            (KLEPChunk.Bind, "advance", 0), (KLEPChunk.Invoke, null, 0),
            (KLEPChunk.Observe, null, 0), (KLEPChunk.Read, "step", 0),
            (KLEPChunk.Read, "size", 1), (KLEPChunk.Compare, null, 0),
            (KLEPChunk.Repeat, "lt", 0));
        var controls = new[] { "advance" };
        KLEPProcedureTest Test(int n) => new(() => new Counter(n), State(n, n), "size", "intact");
        var tests = Enumerable.Range(1, KLEPFragmentProgram.CallLimit).Select(Test).ToArray();
        Check(KLEPProcedure.Validate(count, controls, tests) &&
            !KLEPProcedure.Validate(KLEPProcedure.FromCalls("advance"), controls, tests) &&
            !KLEPProcedure.Validate(count, controls, new[] { Test(KLEPFragmentProgram.CallLimit + 1) }),
            "Bounded loop validation failed.");
        Reject<InvalidDataException>(() => KLEPProcedure.FromInstructions((KLEPChunk.Repeat, "lt", 0)));
        Reject<InvalidDataException>(() => KLEPProcedure.FromInstructions((KLEPChunk.Invoke, null, 0)));
        Reject<ArgumentOutOfRangeException>(() => KLEPProcedure.FromCalls(
            Enumerable.Repeat("advance", KLEPProcedure.MaxCallsInSequence + 1).ToArray()));
        int limit = KLEPProcedure.MaxCallsInSequence;
        var offset = new KLEPProcedureTest(() => new Counter(limit + 2) { Value = 2 },
            State(limit + 2, limit + 2), "intact", "size");
        var domain = new KLEPProcedureDomain("Tao", "tally", "v1",
            new Dictionary<string, string> { ["advance"] = "advance.1" },
            new[] { Test(limit), offset });
        var full = new KLEPProcedureSearch(domain, limit, 32, 32, 1000);
        Check(full.Stop == KLEPProcedureStop.Found && full.ValidationCalls == 2 * limit,
            "Multi-input proof missing or portable limit too small.");
    }

    public static void Run()
    {
        Construction();
        Validation();
    }
}
