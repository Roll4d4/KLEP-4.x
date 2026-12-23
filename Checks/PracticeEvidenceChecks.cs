using System;
using System.Collections.Generic;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;

public static class PracticeEvidenceChecks
{
    private static readonly KLEPKeyDefinition Receipt = new(new KLEPKeyId("practice.result"), "Receipt");
    private static readonly string[] Advice = { "quiet", "hint", "urge" };

    private sealed class Option : KLEPExecutableBase
    {
        public Option(string id) : base(new KLEPExecutableDefinition(id, id, KLEPExecutableKind.Action,
            executionLocks: new[] { new KLEPLock("access", "Permit", new KLEPKeyPresent(id + ".open")) },
            baseAttractiveness: id == "rest" ? 3.1f : 3f)) { }

        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext context) =>
            KLEPExecutableTickStatus.Succeeded;
    }

    private static KLEPCharacter Fresh(string id)
    {
        var person = new KLEPCharacter(id);
        foreach (var name in Advice.Concat(new[] { "pack", "mend", "rest", "turn" }))
            person.RegisterDelayedConsequence(name, Receipt, 6);
        person.SetCommunityGuidanceIssuer("hint", "urge");
        return person;
    }

    private static void Check(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    private static string Choose(KLEPCharacter person, string[] menu,
        Func<string, KLEPActionValue> valuation = null, string blocked = null)
    {
        foreach (var id in menu)
        {
            person.Neuron.RegisterExecutable(new Option(id));
            if (id != blocked) person.Neuron.AddKey(new KLEPKeyDefinition(new KLEPKeyId(id + ".open"), id));
        }
        if (valuation != null) person.SetActionValuation((_, id) => valuation(id));
        var decision = person.Tick().Decision;
        person.SetActionValuation(null);
        foreach (var id in menu) person.Neuron.RemoveExecutable(id);
        Check(decision.Fault == null && decision.Candidates.Count == menu.Length &&
            decision.Candidates.All(c => c.IsEligible == (c.StableId != blocked)), "Unexpected menu.");
        return decision.SelectedExecutableId;
    }

    private static void Settle(KLEPCharacter person, string action, int score, int seen = 0, int area = 1)
    {
        var ticket = person.Memory.PendingConsequences.Single(t => t.Action == action);
        var fields = new Dictionary<string, KLEPKeyValue> { ["score"] = score, ["seen"] = seen, ["area"] = area };
        Check(person.TryResolveConsequence(ticket.Id, new KLEPKeyPayload(fields)), "Receipt rejected.");
    }

    private static float? Local(KLEPKeyPayload p) =>
        p.TryGetInteger("area", out long area) && area == 1 && p.TryGetInteger("score", out long n)
            ? (float)n : (float?)null;

    private static string Witness(KLEPKeyPayload p) =>
        p.TryGetInteger("seen", out long seen) && seen == 1 ? "turn" : null;

    public static void Run()
    {
        var worker = Fresh("worker");
        Choose(worker, new[] { "pack" });
        Choose(worker, new[] { "mend" });
        Settle(worker, "mend", 1, 1);
        var earlier = KLEPPracticeEvidence.Read(worker.Memory, Receipt.Id, Local, Witness);
        Settle(worker, "pack", -1, 1);
        Choose(worker, new[] { "rest" });
        Check(worker.TryCloseConsequence(worker.Memory.PendingConsequences.Single().Id), "Close failed.");
        Choose(worker, new[] { "pack" });
        Settle(worker, "pack", 1, area: 2);
        var saved = worker.SaveLearning();
        var work = KLEPPracticeEvidence.Read(worker.Memory, Receipt.Id, Local, Witness, recentLimit: 2);
        Check(earlier.Count("pack") == 0 && earlier.ObservedCount == 1, "Pending or later data leaked.");
        Check(work.Count("rest") == 0 && work.Count("pack") == 1 && work.Count("mend") == 1 &&
            work.WeightedTotal("pack", 3, 1) == -3 && work.WeightedTotal("mend", 3, 1) == 1,
            "Results must follow settlement order and share a single personal clock.");
        Check(work.Count("turn") == 0 && work.Observed("turn") == 2 && work.ObservedCount == 2 &&
            saved.SequenceEqual(worker.SaveLearning()), "Observing practice changed personal experience.");
        var witnessOnly = KLEPPracticeEvidence.Read(worker.Memory, Receipt.Id, Local, Witness, recentLimit: 0);
        Check(witnessOnly.ObservedCount == 2 && witnessOnly.Count("pack") == 0 &&
            witnessOnly.Estimate("pack", .5f, 1) == .5f, "Independent observations or explicit prior lost.");
        var otherScope = KLEPPracticeEvidence.Read(worker.Memory, Receipt.Id, Local, Witness, scope: KLEPKeyScope.Global);
        Check(otherScope.Count("pack") == 0 && otherScope.ObservedCount == 0, "Wrong receipt scope.");
        var capped = KLEPPracticeEvidence.Read(worker.Memory, Receipt.Id, _ => 1f, perActionLimit: 1);
        Check(capped.Count("pack") == 1 && capped.WeightedTotal("mend", 3, 2, 1) == 1,
            "Capping one action moved another result forward in time.");
        bool invalid = false;
        try { KLEPPracticeEvidence.Read(worker.Memory, Receipt.Id, _ => float.NaN); }
        catch (ArgumentOutOfRangeException) { invalid = true; }
        Check(invalid, "Non-finite receipt value accepted.");
        worker = KLEPCharacter.LoadLearning(saved, () => Fresh("worker"));
        var restored = KLEPPracticeEvidence.Read(worker.Memory, Receipt.Id, Local, Witness,
            recentLimit: 1, observedLimit: 1);
        Check(restored.Total("pack") == -1 && restored.Count("mend") == 0 && restored.ObservedCount == 1,
            "Bounded windows changed after restore.");
        var menu = new[] { "rest", "turn" };
        KLEPActionValue Match(string id) => new(restored.Observed(id) * .2f, "Partner's practice");
        Check(Choose(worker, menu, Match, "turn") == "rest" && Choose(worker, menu, Match) == "turn",
            "Matching should affect only eligible work.");

        var town = Fresh("town");
        Check(KLEPPracticeEvidence.Read(town.Memory, Receipt.Id, Local, Witness).ObservedCount == 0,
            "A separate chooser inherited someone else's observations.");
        foreach (var action in Advice)
        {
            Choose(town, new[] { action });
            Settle(town, action, action == "quiet" ? 1 : action == "urge" ? -1 : 0);
        }
        string Advise()
        {
            var history = KLEPPracticeEvidence.Read(town.Memory, Receipt.Id, Local, perActionLimit: 1);
            Check(Advice.All(id => history.Count(id) == 1), "Lost a neutral result or exceeded the cap.");
            return Choose(town, Advice, id => new KLEPActionValue(history.Estimate(id, 0, 1), "Local results"));
        }
        var listener = Fresh("listener");
        listener.OpenCommunityGuidance("work", town, 1f);
        var adjustment = new KLEPCommunityAdjustment("turn", "access", .25f);
        Check(Advise() == "quiet", "Successful silence must compete with speech.");
        bool rejected = false;
        try { town.IssueCommunityGuidance(listener, "work", adjustment); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "Silence authorized guidance.");
        Settle(town, "quiet", -1);
        Check(Advise() == "hint", "A changed outcome for silence must affect the next bid.");
        var note = town.IssueCommunityGuidance(listener, "work", adjustment);
        Check(note.IssuingAction == "hint" &&
            listener.ReceiveCommunityGuidance(note) == KLEPCommunityDeliveryStatus.Received &&
            Choose(listener, menu) == "turn" && listener.CommunityGuidance.Applied.Count == 1,
            "Selected advice did not reach the recipient's own decision.");
    }
}
