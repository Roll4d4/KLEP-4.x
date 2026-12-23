using System;
using System.IO;
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Memory;

// Executable consumer example. Only the host below knows whether an inspection paid.
// The numbers are fixture inputs and assertions, not a new evaluation of a research claim.
public static class PlannerAttentionChecks
{
    private static readonly KLEPKeyDefinition Permit = new(new KLEPKeyId("permit"), "permit",
        defaultLifetime: KLEPKeyLifetime.OneCycle);
    private static readonly KLEPKeyDefinition Result = new(new KLEPKeyId("inspected"), "result");
    private const string Scope = "yard";
    private static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    private static KLEPKeyPayload Fields(bool cue, bool trial = false) =>
        new(new System.Collections.Generic.Dictionary<string, KLEPKeyValue> { ["cue"] = cue, ["trial"] = trial });

    private sealed class Work : KLEPExecutableBase
    {
        internal Work(string id, float price, bool blocked = false) : base(new KLEPExecutableDefinition(
            id, id, KLEPExecutableKind.Action, executionLocks: new[] { new KLEPLock(id + ".lock",
            "permit", new KLEPKeyPresent(blocked ? "absent" : "permit")) }, baseAttractiveness: price)) { }
        protected override KLEPExecutableTickStatus OnTick(KLEPExecutionContext c) =>
            KLEPExecutableTickStatus.Succeeded;
    }

    private static KLEPCharacter Setup(KLEPCharacter p)
    {
        p.RegisterDelayedConsequence("inspect", Result, 2);
        return p;
    }

    private static KLEPAgentTickTrace Offer(KLEPCharacter p, KLEPRetainedAssociation fit,
        bool cue, bool blocked = false)
    {
        Check(fit.TryRead(p, Fields(cue), out var history), "Unknown context.");
        p.SetActionValuation((_, id) => id == "inspect" && history.Trials > 0
            ? new KLEPActionValue((float)history.ExpectedSuccess, "Personal yield in this context") : null);
        p.Neuron.AddKey(Permit);
        p.Neuron.RegisterExecutable(new Work("pass", 1.4f));
        p.Neuron.RegisterExecutable(new Work("inspect", 1f, blocked));
        var trace = p.Tick();
        p.Neuron.RemoveExecutable("pass");
        p.Neuron.RemoveExecutable("inspect");
        p.SetActionValuation(null);
        return trace;
    }

    private static void Settle(KLEPCharacter p, KLEPRetainedAssociation fit,
        KLEPPlannerAttention attention, KLEPAgentTickTrace trace, bool cue, bool? result)
    {
        bool tried = trace.Decision.SelectedExecutableId == "inspect";
        Check(tried == result.HasValue, "Only an inspection can be labelled.");
        double? loss = null;
        if (tried)
        {
            var receipt = new KLEPKeyPayload(new System.Collections.Generic.Dictionary<string, KLEPKeyValue>
                { ["cue"] = cue, ["won"] = result.Value });
            Check(p.TryResolveConsequence(p.Memory.PendingConsequences.Single().Id, receipt),
                "Missing personal receipt.");
            bool proposed = trace.ProvisionalExecutableId == "inspect";
            loss = proposed == result.Value ? 0 : proposed ? .4 : .6;
        }
        Check(fit.TryObserve(p, p.Memory.Tick, Fields(cue, tried), result), "Failed to remember.");
        Check(attention.TryObserve(p.Memory.Tick, loss), "Failed to update Planner.");
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Invalid Planner restore accepted.");
    }

    public static void Run()
    {
        var p = Setup(RetainedAssociationChecks.Fit());
        var forecast = p.AssociationForecast;
        Check(KLEPRetainedAssociation.TryCreate(p, Scope, forecast, "trial", out var fit), "Grouping.");
        foreach (var row in forecast.Rules.First(r => r.Lag == 1).Evidence)
        {
            Check(row.EarlierFields.TryGetBoolean("trial", out bool tried) &&
                fit.TryObserve(p, row.EarlierTick, row.EarlierFields, tried ? row.Result == 1 : (bool?)null),
                "Failed to replay training evidence.");
        }
        var attention = new KLEPPlannerAttention(p, Scope, .1);
        Check(!attention.TryObserve(p.Memory.Tick + 1, 0) && attention.ShouldPlan, "Future loss.");
        Check(!attention.TryPriceRetry(fit, KLEPKeyPayload.Empty, .95, 1, .4, out _), "Missing cue.");
        Check(!new KLEPPlannerAttention(p, "other", .1).TryPriceRetry(fit, Fields(false), .95, 1, .4, out _),
            "Cross-scope retry.");
        int searches = 0;
        attention.SetPassiveGuidance("yard", "1", .30f, _ => { ++searches; return null; });
        for (int i = 0; i < 4; ++i)
            Settle(p, fit, attention, Offer(p, fit, true), true, true);
        Check(!attention.ShouldPlan && attention.Observations == 4 && searches > 0, "Planner did not rest.");
        double quietLoss = attention.EstimatedLoss;
        int planned = searches;
        for (int i = 0; i < 26; ++i)
        {
            Check(attention.TryPriceRetry(fit, Fields(false), .95, 1, .4, out var quote) &&
                !quote.WorthRetrying, "Premature retry.");
            Settle(p, fit, attention, Offer(p, fit, false), false, null);
        }
        Check(searches == planned && quietLoss == attention.EstimatedLoss && attention.Observations == 4 &&
            !attention.TryObserve(p.Memory.Tick, .8), "A pass became evidence or ran a search.");
        Check(p.Memory.Recent(p.Memory.RecentCount - 1).Tick > fit.EarnedAt, "Training still in recent memory.");

        var learning = p.SaveLearning();
        var grouping = fit.Save();
        var watch = attention.Save();
        KLEPCharacter Restore() => KLEPCharacter.LoadLearning(learning, () => Setup(RetainedAssociationChecks.Fresh()));
        Reject(() => KLEPPlannerAttention.Load(p, "other", watch));
        Reject(() => KLEPPlannerAttention.Load(p, Scope, grouping));
        Reject(() => KLEPPlannerAttention.Load(p, Scope, watch.Take(watch.Length - 1).ToArray()));

        var plain = Restore();
        Check(Offer(plain, KLEPRetainedAssociation.Load(plain, Scope, grouping), false)
            .Decision.SelectedExecutableId == "pass", "Control switched.");
        Reject(() => KLEPPlannerAttention.Load(plain, Scope, watch));
        foreach (bool blocked in new[] { true, false })
        {
            var worker = Restore();
            var memory = KLEPRetainedAssociation.Load(worker, Scope, grouping);
            var gate = KLEPPlannerAttention.Load(worker, Scope, watch);
            Check(watch.SequenceEqual(gate.Save()) && !gate.ShouldPlan, "Planner state changed on load.");
            Check(gate.TryPriceRetry(memory, Fields(false), .95, 1, .4, out var quote) &&
                quote.WorthRetrying && quote.Evidence.Skipped == 26 && quote.Value.Future == 0 &&
                quote.Evidence.ExpectedSuccess == .125, "Wrong recovered price.");
            int cheap = 0, active = 0;
            gate.SetPassiveGuidance("yard", "1", .30f, _ => { ++active; return null; }, proposal =>
            {
                ++cheap;
                return proposal.Decision.SelectedExecutableId == "pass" && quote.WorthRetrying ? "inspect" : null;
            });
            var decision = Offer(worker, memory, false, blocked);
            Check(active == 0 && cheap == 1 && decision.ProvisionalExecutableId == "pass" &&
                decision.Decision.SelectedExecutableId == (blocked ? "pass" : "inspect"), "Invalid passive advice.");
            if (blocked) continue;
            Settle(worker, memory, gate, decision, false, true);
            var practice = KLEPPracticeEvidence.Read(worker.Memory, Result.Id,
                fields => fields.TryGetBoolean("won", out bool won) ? (won ? 1f : -1f) : (float?)null);
            Check(practice.Count("inspect") == 1 && practice.Total("inspect") == 1 &&
                gate.ShouldPlan && gate.EstimatedLoss > quietLoss, "Missing settlement or wake-up.");
            var next = Offer(worker, memory, false);
            Check(next.ProvisionalExecutableId == "inspect" && next.Decision.SelectedExecutableId == "inspect" &&
                active == 1 && cheap == 1, "Worker did not independently change its proposal.");
            Settle(worker, memory, gate, next, false, false);
            memory.Deactivate();
            Check(!gate.TryPriceRetry(memory, Fields(false), .95, 1, .4, out _), "Retired fit used.");
        }
    }
}
