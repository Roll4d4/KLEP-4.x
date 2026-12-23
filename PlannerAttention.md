## Give the Planner its own evidence

`KLEPPlannerAttention` budgets the optional passive Planner callback on a single character. The Agent keeps its own confidence, known here as the Janitor's confidence. Requested guidance keeps priority and can bypass passive planning entirely. No new Planner is installed by constructing this object.

### One policy per decision

Create a gate between decisions, for example `var gate = new KLEPPlannerAttention(worker, "yard.v1", threshold: .1);`. The initial expected loss defaults to .5. Retain the gate across opportunities in that scope. These settings reproduce the attention calculation used in the Planner watch study. Adjust the scale to the game.

When a settled outcome can judge the **pre-advice proposal**, supply its normalized loss in [0, 1]. The gate updates its estimate to `(2 * old + loss) / 3`. The full callback runs only when that estimate exceeds the threshold and the Agent considers passive advice. At or below the threshold, the gate calls the optional cheaper callback or stays silent. These callbacks are read-only. They return an eligible Solo ID to suggest or null to abstain. KLEP applies its existing one-turn polish and eligibility checks. A suggestion can lose.

For example, given a retained `fit` in the same scope and the current visible `fields`, bind the following between decisions. `project` is the host's existing read-only planning function of type `Func<KLEPAgentTickTrace, string>`. The cheaper option makes a fresh estimate only when needed.

```csharp
gate.SetPassiveGuidance("yard", "1", .30f, project, proposal =>
{
    if (proposal.Decision.SelectedExecutableId != "pass") return null;
    if (!gate.TryPriceRetry(fit, fields, retentionPerPass: .95,
            gainOnSuccess: 1, attemptCost: .4, retry: out var retry)) return null;
    return retry.WorthRetrying ? "inspect" : null;
});
```

`TryPriceRetry` uses `.5 + (ExpectedSuccess - .5) * retentionPerPass ^ Skipped`, where ^ denotes exponentiation. Skips count comparable opportunities since the last attempt. The stored estimate stays intact. The call abstains on unseen or retired contexts. `WorthRetrying` requires strictly positive net value. The retry helper defaults to zero future uses. Pass `futureUses: 1` for a single possible repeat priced using the retained estimate of success after success. The C30 comparison also worked with zero future uses. This calculation cannot reveal a hidden recovery.

### Settle after observation

Suppose a paid inspection reveals whether freight was there. The fee is .4 and a load earns one extra unit. Keep the original tick and `trace.ProvisionalExecutableId` until the receipt settles. In this two-action menu a correct proposal costs zero. An unnecessary inspection costs .4. Passing when a load could have been collected costs .6. If the board remained hidden, there is no label.

```csharp
double? loss = null;
if (freightSeen.HasValue && (original == "inspect" || original == "pass"))
{
    bool proposedCheck = original == "inspect";
    loss = proposedCheck == freightSeen.Value ? 0 : proposedCheck ? .4 : .6;
}
if (!gate.TryObserve(opportunityTick, loss))
    throw new InvalidOperationException("Invalid opportunity order.");
```

Here `freightSeen` is a nullable Boolean. Record one observation per opportunity in increasing personal tick order. A null observation closes that tick without changing loss or sample count. Wait for unresolved payments. Never score an unavailable alternative as an error. Update the retained association separately with the actual attempt or pass. The gate tracks the quality of original proposals. The retained summary tracks the yield of actual trials.

Use `worker.Agent.ClearPassiveGuidance()` when leaving the menu. Installing a new passive policy replaces the previous one. Save `gate.Save()` beside the matching character learning record. Restore with `KLEPPlannerAttention.Load(worker, "yard.v1", bytes)`, then rebind callbacks. See `Checks/PlannerAttentionChecks.cs` in the developer kits for a complete, compiled example with an unaided replay and a locked action.
