using System;
using System.IO;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

public static class RetainedAssociationChecks
{
    private static readonly KLEPKeyDefinition Permit = Key("permit"), Start = Key("start"), End = Key("end");
    private static KLEPKeyDefinition Key(string id) => new(new KLEPKeyId(id), id,
        defaultLifetime: KLEPKeyLifetime.OneCycle);
    private static KLEPKeyPayload Data(params (string name, KLEPKeyValue value)[] values) =>
        new(values.ToDictionary(v => v.name, v => v.value));
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private sealed class Step : KLEPExecutableBase
    {
        internal Step(string id) : base(new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action,
            executionLocks: new[] { new KLEPLock("use", "use", new KLEPKeyPresent("permit")) },
            baseAttractiveness: 1)) { }
        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext c) =>
            KLEPExecutableTickStatus.Succeeded;
    }

    internal static KLEPCharacter Fresh(string id = "owner")
    {
        var p = new KLEPCharacter(id, memory: new KLEPMemory(ringSize: 24));
        p.RegisterDelayedConsequence("start", Start, 2);
        p.RegisterDelayedConsequence("end", End, 2);
        return p;
    }

    private static void RunStep(KLEPCharacter p, params string[] options)
    {
        foreach (var id in options) p.Neuron.RegisterExecutable(new Step(id));
        p.Neuron.AddKey(Permit);
        Check(options.Contains(p.Tick().Decision.SelectedExecutableId), "Missing action");
        foreach (var id in options) p.Neuron.RemoveExecutable(id);
    }

    private static void Receipt(KLEPCharacter p, string action, KLEPKeyPayload payload)
    {
        RunStep(p, action);
        Check(p.TryResolveConsequence(p.Memory.PendingConsequences.Single().Id, payload), "Receipt");
    }

    internal static KLEPCharacter Fit(bool alias = false, string source = "owner", int rows = 8)
    {
        var p = Fresh();
        for (int i = 0; i < rows; ++i)
        {
            bool trial = i >= 4, cue = (i & 1) != 0;
            Receipt(p, "start", Data(("source", source), ("event", "a" + i), ("location", "here"),
                ("trial", trial), ("cue", cue), ("noise", alias ? cue : (i & 2) != 0)));
            Receipt(p, "end", Data(("source", source), ("event", "b" + i), ("result", trial && cue ? 1 : 0)));
        }
        var model = new KLEPAssociationLearning("start", Start.Id, "end", End.Id,
            "result", new[] { "noise", "trial", "cue" }, maxLag: 1);
        p.SetAssociationValuation(model, (_, id) => new KLEPAssociationCandidate("here",
            Data(("trial", id == "try"), ("cue", true), ("noise", true))));
        RunStep(p, "try", "pass");
        p.SetAssociationValuation();
        return p;
    }

    private static void Reject(KLEPCharacter p, string scope, byte[] bytes)
    {
        try { KLEPRetainedAssociation.Load(p, scope, bytes); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid association accepted");
    }

    public static void Run()
    {
        var weak = Fit(rows: 0);
        var ambiguous = Fit(alias: true);
        var other = Fit(source: "other");
        Check(ambiguous.AssociationForecast.Status == KLEPAssociationStatus.Supported &&
            !KLEPRetainedAssociation.TryCreate(ambiguous, "task", ambiguous.AssociationForecast, "trial", out _) &&
            !KLEPRetainedAssociation.TryCreate(weak, "task", weak.AssociationForecast, "trial", out _) &&
            !KLEPRetainedAssociation.TryCreate(other, "task", other.AssociationForecast, "trial", out _),
            "Ambiguous, unsupported or foreign evidence retained");

        var p = Fit();
        var f = p.AssociationForecast;
        Check(!KLEPRetainedAssociation.TryCreate(p, "task", f, "noise", out _) &&
            !KLEPRetainedAssociation.TryCreate(p, "task", f, "trial", out _, 0) &&
            !KLEPRetainedAssociation.TryCreate(Fresh(), "task", f, "trial", out _), "Invalid fit accepted");
        Check(KLEPRetainedAssociation.TryCreate(p, "task", f, "trial", out var fit, 2), "Fit rejected");
        var cue = Data(("cue", true));
        Check(fit.Cues.SequenceEqual(new[] { "cue" }) && fit.Support == 8 &&
            fit.TryRead(p, cue, out var empty) && empty.ExpectedSuccess == .5 &&
            empty.RepeatProbability == .5 && fit.Count == 0, "Inferred trials or wrong grouping");
        var unchanged = p.SaveLearning();
        foreach (var e in f.Rules.First(r => r.Lag == 1).Evidence)
        {
            Check(e.EarlierFields.TryGetBoolean("trial", out bool tried), "Trial marker");
            Check(fit.TryObserve(p, e.EarlierTick, e.EarlierFields, tried ? e.Result == 1 : (bool?)null),
                "Settled history rejected");
        }
        Check(fit.TryRead(p, cue, out var yes) && fit.Count == 2 && yes.Trials == 2 && yes.Passes == 2 &&
            yes.Successes == 2 && yes.ExpectedSuccess == .875 && yes.RepeatProbability == 2d / 3 &&
            fit.TryRead(p, Data(("cue", false), ("noise", true)), out var no) &&
            no.Failures == 2 && no.ExpectedSuccess == .125 && no.RepeatPairs == 0, "Evidence mixed");
        var skip = Data(("trial", false), ("cue", true));
        var trial = Data(("trial", true), ("cue", true));
        var before = fit.Save();
        Check(!fit.TryRead(p, KLEPKeyPayload.Empty, out _) && !fit.TryRead(Fresh(), cue, out _) &&
            !fit.TryRead(p, Data(("cue", true), ("trial", 1)), out _) &&
            !fit.TryRead(p, Data(("cue", true), ("source", "other")), out _) &&
            !fit.TryRead(p, Data(("cue", true), ("via", "other")), out _) &&
            !fit.TryObserve(p, fit.LastTick, trial, true) && !fit.TryObserve(p, 17, trial, null) &&
            !fit.TryObserve(p, 17, skip, false) && !fit.TryObserve(p, 18, trial, true) &&
            !fit.TryObserve(p, 17, Data(("trial", true), ("cue", "True")), true) &&
            before.SequenceEqual(fit.Save()) && unchanged.SequenceEqual(p.SaveLearning()),
            "Rejection mutated state, key type collapsed, or native learning changed");
        Check(fit.TryObserve(p, 17, skip, null) && fit.TryRead(p, cue, out var passed) &&
            passed.Skipped == 1 && passed.ExpectedSuccess == yes.ExpectedSuccess && !passed.LastSuccess,
            "Pass treated as negative");

        RunStep(p, "wait");
        bool readOnly = false;
        p.SetActionValuation((keys, id) =>
        {
            readOnly = fit.TryRead(p, cue, out _) && !fit.TryObserve(p, 18, trial, true);
            try { fit.Deactivate(); readOnly = false; }
            catch (InvalidOperationException) { }
            return null;
        });
        RunStep(p, "wait");
        p.SetActionValuation(null);
        Check(readOnly && fit.Active, "A valuation could modify its own evidence");
        for (int i = 2; i < 24; ++i) RunStep(p, "wait");
        Check(p.Memory.Recent(p.Memory.RecentCount - 1).Tick > fit.EarnedAt &&
            !KLEPRetainedAssociation.TryCreate(p, "task", f, "trial", out _), "Stale fit accepted");
        var learning = p.SaveLearning();
        var saved = fit.Save();
        var q = KLEPCharacter.LoadLearning(learning, () => Fresh());
        var restored = KLEPRetainedAssociation.Load(q, "task", saved);
        Check(saved.SequenceEqual(restored.Save()) && restored.TryRead(q, cue, out var old) &&
            old.Skipped == 1 && !restored.TryObserve(q, 17, trial, true) &&
            restored.TryObserve(q, 40, trial, true) && restored.TryObserve(q, 41, trial, false) &&
            restored.TryRead(q, cue, out var next) && next.Skipped == 0 && next.ExpectedSuccess == .46875 &&
            next.RepeatWins == 1 && next.RepeatPairs == 2 && next.RepeatProbability == .5,
            "Reload, gap, or adjacency");
        Reject(q, "other task", saved);
        Reject(Fresh("other"), "task", saved);
        Reject(KLEPCharacter.LoadLearning(unchanged, () => Fresh()), "task", saved);
        Reject(q, "task", saved.Take(saved.Length - 1).ToArray());
        saved[12] ^= 1;
        Reject(q, "task", saved);
        restored.Deactivate();
        var retired = KLEPRetainedAssociation.Load(q, "task", restored.Save());
        Check(!retired.Active && !retired.TryRead(q, cue, out _) && !retired.TryObserve(q, 42, trial, true),
            "Retired fit escaped");
    }
}
