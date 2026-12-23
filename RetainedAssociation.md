## Keep a relationship after its receipts leave recent memory

`Roll4d4.Klep.Memory.KLEPRetainedAssociation` retains one individual's learned grouping for one task. Keep one instance per owner and scope. The host supplies the trial flag, interprets observed outcomes and chooses whether the estimate should influence a bid.

After a decision with `SetAssociationValuation`, use the current `AssociationForecast`. Each observation and consequence needs a unique event ID, the owner's stable ID as `source` and no intermediary. The smallest supported fits must agree on the fields and the same pairs of receipts, including a lag-one fit. The selected fields must include the Boolean trial flag. The remaining fields are the context. Two otherwise interchangeable cues cause retention to abstain even when today's predictions agree.

### Seed from settled observations

This example uses a receipt channel where a positive result means success on an attempted trial. Use the host's actual outcome mapping. For each pair use the original opportunity tick. Keep only a completely seeded fit.

```csharp
var forecast = worker.AssociationForecast;
if (KLEPRetainedAssociation.TryCreate(worker, "task.v1", forecast, "trial", out var fit))
{
    var rule = forecast.Rules.First(r => r.Lag == 1);
    foreach (var e in rule.Evidence)
    {
        e.EarlierFields.TryGetBoolean("trial", out bool tried);
        bool? success = tried ? e.Result > 0 : (bool?)null;
        if (!fit.TryObserve(worker, e.EarlierTick, e.EarlierFields, success))
            throw new InvalidOperationException("Cannot seed this task.");
    }
}
```

`TryCreate` starts empty. To include earlier settled work omitted by the search window, replay one complete chronological stream instead. Submit each later opportunity once, between decisions. The tick is the deduplication key. Keep pending attempts outside the fit until settled. A passed opportunity requires a false trial flag and a null result. An attempted failure requires a true trial flag and a false result.

### Read before bidding

Call `fit.TryRead(worker, fields, out var summary)` with the learned cues, preserving their types. The trial flag may be omitted. A new context starts at 0.5 with zero trials. Each attempt averages the previous estimate with 1 for success or 0 for failure. A pass leaves `ExpectedSuccess` unchanged and increments `Skipped`. A trial resets that count. `RepeatProbability` is `(1 + RepeatWins) / (2 + RepeatPairs)` for attempts immediately following a success in this context. A pass breaks that sequence. Check support before acting. No bid, drift, timer or Planner intervention is automatic.

### Boundaries

Contexts default to 32 with a maximum of 256. Text values and names are limited to 256 UTF-16 code units. A full fit rejects new contexts and keeps existing ones. Invalid observations and duplicate, out-of-order or future ticks return false. The host is responsible for accurate receipts and for keeping tasks separate.

Store `fit.Save()` beside the same `worker.SaveLearning()` checkpoint. Restore learning first, then call `KLEPRetainedAssociation.Load(worker, "task.v1", bytes)`. The separate data checks owner, scope, learning digest, bounds and checksum. It stores grouping, support count, earning tick and summaries. Keep any required raw evidence separately. Never accept externally supplied saves on the strength of a checksum.

C30 tested changing outcomes under a fixed grouping. C22 and RetainedAssociation also found that old relationships could mislead. When the grouping itself becomes obsolete, call `Deactivate()` between decisions and earn a fresh fit. Retirement persists across reload. The host decides when to retire a fit.
