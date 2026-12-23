using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

public static class EconomicRegressionChecks
{
    private static readonly KLEPKeyDefinition Posted = new KLEPKeyDefinition(new KLEPKeyId("posted"), "posted");
    private static readonly KLEPKeyDefinition Pay = new KLEPKeyDefinition(new KLEPKeyId("cash"), "cash");
    private static KLEPKeyPayload Fields(params (string name, KLEPKeyValue value)[] fields) =>
        new KLEPKeyPayload(fields.ToDictionary(p => p.name, p => p.value));

    private static void Check(bool value, string detail)
    {
        if (!value) throw new InvalidOperationException(detail);
    }

    private sealed class Job : KLEPExecutableBase
    {
        private readonly Func<bool> work;
        internal Job(string id, float bid, Func<bool> work) : base(new KLEPExecutableDefinition(id, id,
            KLEPExecutableKind.Action,
            executionLocks: new[] { new KLEPLock("posted", "legal job", new KLEPKeyPresent("posted")) },
            baseAttractiveness: 300 + bid)) { this.work = work; }
        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) => work()
            ? KLEPExecutableTickStatus.Succeeded : KLEPExecutableTickStatus.Failed;
    }

    private static KLEPCharacter PressPerson() => new KLEPCharacter("press-worker", enableExploration: false);

    private static (string Job, int Cash, float Bid) Press(KLEPCharacter p, bool ready, float bid, int n)
    {
        int tries = 0, cash = 0;
        p.Neuron.AddKey(Posted, Fields(("batch", n), ("fee", 4), ("safe", 36)));
        p.Neuron.RegisterExecutable(new Job("sort", 36, () => { cash = 36; return true; }));
        p.Neuron.RegisterExecutable(new Job("press", 0, () =>
        {
            tries++;
            cash = (ready ? 100 : 0) - 4;
            return ready;
        }));
        p.SetActionValuation((_, id) => id == "press" ? new KLEPActionValue(bid, "host expected repeat value") : null);
        var trace = p.Tick();
        p.SetActionValuation(null);
        var d = trace.Decision;
        var job = d.SelectedExecutableId;
        var actual = d.Executions.Single(e => e.Kind == KLEPExecutableStepKind.Solo);
        var episode = p.Memory.Recent(0);
        Check(!trace.WasObserverConsulted && d.Fault == null && episode.Action == job && episode.State == actual.State &&
            actual.ExecutableStableId == job && tries == (job == "press" ? 1 : 0), "settled press episode");
        Check(actual.State == (job == "press" && !ready ? KLEPExecutableState.Failed : KLEPExecutableState.Succeeded),
            "wrong physical execution status");
        p.Neuron.RemoveExecutable("sort");
        p.Neuron.RemoveExecutable("press");
        var candidate = d.Candidates.Single(c => c.StableId == "press");
        Check(candidate.IsEligible && Math.Abs(candidate.Score.Value - (300f + bid)) < .001f, "unexpected valuation");
        return (job, cash, bid);
    }

    private static void C23Loss()
    {
        // The fixture gives an explicit probability and one possible reuse. A
        // positive decision bid is an expected value, not an earned payment.
        var estimate = KLEPOpportunityValue.Inspection(.3, .8, 100, 40, 1);
        Check(estimate.Immediate == 30 && estimate.Future == 12 && estimate.Net == 2, "retry opportunity accounting");
        var withNoReuse = KLEPOpportunityValue.Inspection(.3, .8, 100, 40, 0);
        Check(withNoReuse.Net == -10 && withNoReuse.Gross - 4 < 36, "one-off retry did not cost the alternative");
        float retry = (float)(estimate.Gross - 4);
        var person = PressPerson();
        var closed = PressPerson();
        int recoveredCash = 0, closedCash = 0, recoveredWork = 0;
        const int shifts = 10;
        for (int n = 1; n <= shifts; n++)
        {
            // After the first failed work the worker alternates fresh attempts
            // and safe work under a fixed bounded host rule. No change signal.
            bool ready = n >= 9;
            bool hold = n % 2 == 0 && n < 9;
            float bid = hold ? (float)(withNoReuse.Gross - 4) : retry;
            // On the final shift choose from the preceding paid work, not the
            // evaluator's recovery flag. The closed twin has no repeat evidence.
            float Tail(KLEPCharacter worker) => worker.Memory.Recent(0).Action == "press" &&
                worker.Memory.Recent(0).State == KLEPExecutableState.Succeeded ? 76 : (float)(withNoReuse.Gross - 4);
            var a = Press(person, ready, n == 10 ? Tail(person) : bid, n);
            var b = Press(closed, false, n == 10 ? Tail(closed) : bid, n);
            Check(n == 10 ? a.Job == "press" && b.Job == "sort" :
                a.Job == b.Job && (hold ? a.Job == "sort" : a.Job == "press"), "retry or later reuse choice");
            if (n < 9) Check(a.Cash == b.Cash && person.SaveLearning().SequenceEqual(closed.SaveLearning()), "unannounced change leaked");
            if (a.Job == "press" && a.Cash > 0) recoveredWork++;
            recoveredCash += a.Cash;
            closedCash += b.Cash;
            if (n == 8) person = KLEPCharacter.LoadLearning(person.SaveLearning(), PressPerson);
        }
        const int alwaysSort = 36 * shifts;
        Check(recoveredWork == 2 && recoveredCash == 320 && closedCash == 160 &&
            recoveredCash - alwaysSort == -40 && closedCash - alwaysSort == -200,
            "recovered work confused with net lifetime profit");
        Console.WriteLine("C23 consumer: paid recovery and one subsequent reuse, four failures and four sorts, 320 cents against 360 sorting (loss 40); closure 160 (loss 200). Fees and displaced shifts charged.");
    }

    private static KLEPCharacter FreightPerson()
    {
        var p = new KLEPCharacter("freight-worker", memory: new KLEPMemory(ringSize: 64), enableExploration: false);
        p.RegisterDelayedConsequence("local", Pay, 2);
        p.RegisterDelayedConsequence("freight", Pay, 2);
        return p;
    }

    private static int LastFreightPay(KLEPMemory memory)
    {
        for (int i = 0; i < memory.RecentCount; i++)
        {
            var e = memory.Recent(i);
            if (e.Action != "freight") continue;
            Check(e.Outputs.Single().Payload.TryGetInteger("pay", out long cents), "unsettled freight receipt");
            return (int)cents;
        }
        return 0;
    }

    private static (string Job, float Bid, int Net) Freight(KLEPCharacter p, bool ready, bool checkDue)
    {
        int net = 0, inspections = 0;
        int previous = LastFreightPay(p.Memory);
        // As in C30, timing and the value of inspecting are host decisions.
        // The native menu receives the same evidence-derived score in both twins.
        float bid = previous > 0 ? 16 : checkDue ? 5 : -2;
        p.Neuron.AddKey(Posted, Fields(("gross", 18), ("fee", 2), ("safe", 4)));
        p.Neuron.RegisterExecutable(new Job("local", 4, () => { net = 4; return true; }));
        p.Neuron.RegisterExecutable(new Job("freight", 0, () =>
        {
            inspections++;
            net = (ready ? 18 : 0) - 2;
            return true; // A completed check can return a negative receipt.
        }));
        p.SetActionValuation((_, id) => id == "freight" ? new KLEPActionValue(bid, "host timed recheck") : null);
        var trace = p.Tick();
        p.SetActionValuation(null);
        var d = trace.Decision;
        string selected = d.SelectedExecutableId;
        Check(!trace.WasObserverConsulted && d.Fault == null && inspections == (selected == "freight" ? 1 : 0) &&
            d.Executions.Single(e => e.Kind == KLEPExecutableStepKind.Solo).State == KLEPExecutableState.Succeeded,
            "work or paid inspection must execute exactly once");
        var pending = p.Memory.PendingConsequences.Single();
        Check(pending.Action == selected && p.TryResolveConsequence(pending.Id, Fields(("pay", net))) &&
            p.Memory.PendingConsequences.Count == 0, "freight paid consequence");
        p.Neuron.RemoveExecutable("freight");
        p.Neuron.RemoveExecutable("local");
        return (selected, bid, net);
    }

    private static void C30Withdrawal()
    {
        var history = FreightPerson();
        Check(Freight(history, true, true).Net == 16 && Freight(history, false, false).Net == -2 &&
            Freight(history, false, true).Net == -2, "paid work then two losses");
        var seed = history.SaveLearning();
        var repaired = KLEPCharacter.LoadLearning(seed, FreightPerson);
        var shut = KLEPCharacter.LoadLearning(seed, FreightPerson);
        var noCheck = KLEPCharacter.LoadLearning(seed, FreightPerson);
        var noCheckShut = KLEPCharacter.LoadLearning(seed, FreightPerson);
        long revealed;
        for (int i = 0; i < 3; i++)
        {
            // Physical repair is hidden on the second shift. No passive report
            // or command of an unselected job reveals unused freight quality.
            var a = Freight(repaired, i > 0, false);
            var b = Freight(shut, false, false);
            var c = Freight(noCheck, i > 0, false);
            var d = Freight(noCheckShut, false, false);
            Check(a == b && b == c && c == d && a.Job == "local" && a.Net == 4 &&
                repaired.SaveLearning().SequenceEqual(shut.SaveLearning()), "withdrawal acquired hidden information");
        }
        var payment = Freight(repaired, true, true);
        var failure = Freight(shut, false, true);
        Check(payment.Job == failure.Job && payment.Job == "freight" && payment.Bid == failure.Bid &&
            payment.Net == 16 && failure.Net == -2 && !repaired.SaveLearning().SequenceEqual(shut.SaveLearning()),
            "the revealing decision must precede its receipt");
        revealed = repaired.Memory.Tick;
        var recovered = Freight(repaired, true, false);
        var withheld = Freight(shut, false, false);
        Check(recovered.Job == "freight" && recovered.Net == 16 && withheld.Job == "local" && withheld.Net == 4 &&
            repaired.Memory.Tick > revealed, "later choice did not use the paid evidence");
        for (int i = 0; i < 2; i++)
            Check(Freight(noCheck, true, false) == Freight(noCheckShut, false, false), "no-check control distinguished hidden change");
        Check(noCheck.SaveLearning().SequenceEqual(noCheckShut.SaveLearning()), "unobserved repair changed private learning");
        Console.WriteLine("C30 consumer: after withdrawal, three indistinguishable local shifts; same paid inspection choice, +16 versus -2 receipt, then distinct later jobs. No-inspection twins remained byte-identical across five local shifts.");
    }

    public static void Run()
    {
        C23Loss();
        C30Withdrawal();
    }
}
