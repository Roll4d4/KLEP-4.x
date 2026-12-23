using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

public static class OpportunityValueChecks
{
    private static readonly KLEPKeyDefinition Start = new(new KLEPKeyId("start"), "Start");
    private static readonly KLEPKeyDefinition Mark = new(new KLEPKeyId("mark"), "Mark",
        defaultPayload: new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { ["unit"] = "a" }));

    private sealed class Job : KLEPExecutableBase
    {
        private readonly bool pass;
        private readonly bool? mark;

        public Job(string id, string input, bool pass = true, bool? mark = null, float extra = 0)
            : base(new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action,
                executionLocks: new[] { new KLEPLock("ready", "Ready", new KLEPKeyPresent(input)) },
                baseAttractiveness: 10 + extra, declaredOutputs: mark.HasValue ? new[] { Mark } : null))
        {
            this.pass = pass;
            this.mark = mark;
        }

        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context)
        {
            if (mark.HasValue)
                context.Add(Mark, new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { ["bit"] = mark.Value }));
            return pass ? KLEPExecutableTickStatus.Succeeded : KLEPExecutableTickStatus.Failed;
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private static void Reject(Action invalid)
    {
        try { invalid(); }
        catch (ArgumentOutOfRangeException) { return; }
        throw new InvalidOperationException("A malformed opportunity estimate was accepted.");
    }

    private static KLEPCharacter Worker() => new("worker", memory: new KLEPMemory(ringSize: 64));

    private static void Work(KLEPCharacter worker, Job job, string id)
    {
        worker.Neuron.RegisterExecutable(job);
        var d = worker.Tick().Decision;
        Check(d.Fault == null && d.SelectedExecutableId == id, "Missing completed work.");
        worker.Neuron.RemoveExecutable(id);
    }

    private static void CompareOutputs()
    {
        var worker = Worker();
        KLEPOutputValue Read(KLEPCharacter who) => KLEPOpportunityValue.FromMemory(
            who.Memory, "read", e => e.State == KLEPExecutableState.Succeeded ? 1 : -1, 3);
        void Pair(bool bit, string response, bool pass)
        {
            worker.Neuron.AddKey(Start);
            Work(worker, new Job("read", "start", mark: bit), "read");
            Work(worker, new Job(response, "mark", pass), response);
        }

        Check(Read(worker).AsActionValue() == null, "An empty ring cannot earn a premium.");
        Pair(false, "a", true);
        Check(Read(worker).Status == KLEPOpportunityStatus.NoContrast, "One output has no contrast.");
        Pair(true, "b", true);
        Check(Read(worker).Status == KLEPOpportunityStatus.Uncovered, "Missing counterexamples were inferred.");
        Pair(false, "b", false);
        Pair(true, "a", false);
        Check(Read(worker).Status == KLEPOpportunityStatus.Thin, "The support floor was ignored.");
        for (int i = 0; i < 2; i++)
        {
            Pair(false, "a", true);
            Pair(true, "b", true);
        }
        // Eight observations of false and four of true. Fixed a earns 1/3.
        for (int i = 0; i < 4; i++) Pair(false, "a", true);
        var saved = worker.SaveLearning();
        KLEPCharacter Restore() => KLEPCharacter.LoadLearning(saved, Worker);
        var estimate = Read(Restore());
        Check(estimate.Status == KLEPOpportunityStatus.Supported && estimate.Evidence.Count == 12 &&
            estimate.Outputs == 2 && estimate.Responses == 2 && estimate.Adaptive == 1 &&
            Math.Abs(estimate.Premium - 2d / 3) < 1e-12 &&
            estimate.Evidence.All(e => e.Response.Tick == e.Producer.Tick + 1),
            "Retained, settled output pairs must survive reload and weight the actual output frequencies.");

        string Pick(bool value, bool blocked)
        {
            var p = Restore();
            p.Neuron.AddKey(Start);
            p.Neuron.RegisterExecutable(new Job("read", blocked ? "absent" : "start", mark: true));
            p.Neuron.RegisterExecutable(new Job("other", "start", extra: .4f));
            var quote = Read(p);
            bool considered = false;
            if (value) p.SetActionValuation((_, id) =>
            {
                if (id != "read") return null;
                considered = true;
                return quote.AsActionValue();
            });
            var decision = p.Tick().Decision;
            Check(decision.Fault == null && considered == (value && !blocked), "Bypassed a Lock.");
            return decision.SelectedExecutableId;
        }
        Check(Pick(false, false) == "other" && Pick(true, false) == "read" && Pick(true, true) == "other",
            "An optional premium can reverse an eligible choice only.");
        Pair(true, "b", false);
        Check(Read(worker).Status == KLEPOpportunityStatus.Conflict && Read(worker).AsActionValue() == null,
            "Conflicting returns must not produce a deterministic estimate.");
    }

    private static void CompareIntervals()
    {
        var p = Worker();
        void Call(int elapsed, bool pass)
        {
            p.Neuron.AddKey(Start, new KLEPKeyPayload(
                new Dictionary<string, KLEPKeyValue> { ["interval"] = elapsed }));
            Work(p, new Job("bid", "start", pass), "bid");
        }
        int? Interval(MemoryEpisode a, MemoryEpisode b) =>
            a.Inputs.Facts[0].Payload.TryGetInteger("interval", out var n) && n > 0 ? (int)n : (int?)null;
        KLEPRepeatability Read(int elapsed) =>
            KLEPOpportunityValue.Repeatability(p.Memory, "bid", elapsed, Interval, 2);
        Call(2, true);
        Call(0, true);
        Check(!Read(2).Probability.HasValue, "A thin bin should abstain.");
        Call(2, false);
        Call(0, false);
        Call(6, true);
        Call(0, false);
        Call(6, false);
        Call(0, false);
        var saved = p.SaveLearning();
        var early = Read(2);
        var late = Read(6);
        Check(early.Pairs == 4 && early.SplitAfter == 2 && early.Probability == 1 &&
            late.Support == 2 && late.Matches == 1 && late.Probability == .5 &&
            saved.SequenceEqual(p.SaveLearning()), "Elapsed time must affect the projection without erasing receipts.");
        var recent = KLEPOpportunityValue.Receipt(.5, early.Probability.Value, 100, 62);
        var stale = KLEPOpportunityValue.Receipt(.5, late.Probability.Value, 100, 62);
        Check(recent.Gross == 69 && recent.AfterSuccess == 100 && recent.AfterFailure == 0 &&
            stale.Gross == 50 && stale.AfterSuccess == stale.AfterFailure,
            "Both receipt branches and the next alternative matter.");
    }

    public static void Run()
    {
        var worker = Worker();
        var receipt = new KLEPKeyDefinition(new KLEPKeyId("pay"), "Pay");
        worker.RegisterDelayedConsequence("bid", receipt, 2);
        foreach (bool paid in new[] { true, false, true })
        {
            worker.Neuron.AddKey(Start);
            Work(worker, new Job("bid", "start"), "bid");
            var data = new KLEPKeyPayload(new Dictionary<string, KLEPKeyValue> { ["paid"] = paid });
            Check(worker.TryResolveConsequence(worker.Memory.PendingConsequences.Single().Id, data), "Receipt.");
        }
        var agreement = KLEPOpportunityValue.Repeatability(worker.Memory, "bid", 1, (a,b) => 1, 2,
            e => e.Outputs.Single().Payload.TryGetBoolean("paid", out bool won) ? won : (bool?)null);
        Check(agreement.Pairs == 2 && agreement.Probability == 0 &&
            KLEPOpportunityValue.Repeatability(worker.Memory, "bid", 1, (a,b) => 1, 1, e => null).Pairs == 0,
            "Successful delivery does not imply successful work.");
        Check(KLEPOpportunityValue.Receipt(.1, .5, 1, 0).Premium == 0 &&
            KLEPOpportunityValue.Receipt(.2, .6, 1, .3).Premium == 0 &&
            Math.Abs(KLEPOpportunityValue.Receipt(.1, .9, 1, .15).Premium - .045) < 1e-12,
            "Value both policies on the same later distribution.");
        var value = KLEPOpportunityValue.Inspection(.35, .9, 1, .4);
        Check(value.Immediate == .35 && Math.Abs(value.Gross - .525) < 1e-12 &&
            Math.Abs(value.Net - .125) < 1e-12, "Count the current attempt cost exactly once.");
        Check(KLEPOpportunityValue.Inspection(.25, .9, 100, 36, 2).Future == 27 &&
            KLEPOpportunityValue.Inspection(.25, .9, 100, 36, 0).Net == -11 &&
            KLEPOpportunityValue.Inspection(.25, .2, 100, 36).Future == 0,
            "A later use needs both time and a positive margin.");
        Reject(() => KLEPOpportunityValue.Inspection(1.1, .5, 1, 0));
        Reject(() => KLEPOpportunityValue.Inspection(.5, .5, 1, 0, -1));
        Reject(() => KLEPOpportunityValue.Receipt(.5, double.NaN, 1, 0));
        Reject(() => KLEPOpportunityValue.Receipt(.5, .5, double.PositiveInfinity, 0));
        CompareOutputs();
        CompareIntervals();
    }
}
