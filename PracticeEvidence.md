# Recent practice and advice

`KLEPPracticeEvidence.Read` summarizes receipts in one chooser's recent memory. A successful execution can still earn a negative result. A partner's observed technique is a separate count. Seeing it grants no executable or permission.

## Record only what reached the chooser

Reserve a scoped Key exclusively for delayed receipts. Register it for the relevant actions with `RegisterDelayedConsequence`, including in the restore factory. After the chosen action, resolve its ticket with `TryResolveConsequence` when a result arrives. Use `TryCloseConsequence` for an unanswered ticket. Include a partner's practice only when the chooser actually witnessed it.

The reader checks the final added output, source action, Key ID and scope. The save format has no independent receipt tag. An ordinary action emitting that same Key can impersonate a receipt. Keep the Key out of ordinary outputs.

## Value an offer

This example uses an integer payment flag and an optional observation of a partner turning a workpiece. Read once before scoring. The example owns the character's action valuation callback.

```csharp
var evidence = KLEPPracticeEvidence.Read(worker.Memory, receipt.Id,
    result: p => p.TryGetInteger("paid", out long paid)
        ? (paid == 1 ? 1f : -1f) : (float?)null,
    observed: p => p.TryGetInteger("sawTurn", out long seen) && seen == 1 ? "turn" : null,
    recentLimit: 2, observedLimit: 24, scope: receipt.Scope);

worker.SetActionValuation((_, id) =>
{
    float own = evidence.WeightedTotal(id, 3, 1) / 10f;
    float partner = evidence.ObservedCount == 0 ? 0f
        : .2f * evidence.Observed(id) / evidence.ObservedCount;
    return new KLEPActionValue(own + partner, $"Practice {own}, observed {partner}");
});
try { worker.Tick(); }
finally { worker.SetActionValuation(null); }
```

The newest paid-work result has weight three. The preceding result has weight one, even when it belongs to a different action. Use pure decoders. Returning `null` excludes a record from that stream. Zero records a neutral result. Filter by topic or place in each decoder as needed.

## Let silence compete

Offer silence, mild advice and strong advice as ordinary actions. Set their costs in the menu. Give each a receipt for the outcome the issuer could observe, including after silence. Restrict `SetCommunityGuidanceIssuer` to speaking actions. For a matching context, use `perActionLimit: 8` and value each option with `evidence.Estimate(id, priorValue: 0, priorWeight: 1)`. This gives `Total(id) / (Count(id) + 1)`. A positive prior would be an explicit host assumption.

Only after a speaking action succeeds can the issuer send an adjustment through an open community guidance window. The recipient's Locks and choice still apply. A favorable subsequent report does not establish that the message caused the result.

All limits default to the available ring. Personal results use settlement order across actions before the per-action cap. Observations have their own limit. Rebuild the snapshot after new receipts or a restore. No snapshot or callback is serialized.

The implementation draws on C42Crossing for paid work, C37OpenTowns for personal observation and C35TwoWay for advice. The sample combines these ideas with illustrative host weights. The frozen studies retain their original scoring rules.
