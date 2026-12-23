# Forecast a public choice and value one observation

These opt-in types in `Roll4d4.Klep.Discovery` are included in preview.6. If you previously used the standalone observed-choice extension, remove its duplicate source references when upgrading. Existing character saves need no new fields.

## C17 · What might this visitor choose?

Give each observer a stable vocabulary of two to seven options. For A, B and C, use indices 0, 1 and 2. A menu is a bit mask. A and C together have mask 5. A choice of C has winner index 2.

```csharp
var report = new KLEPKeyDefinition(new KLEPKeyId("public.turn"), "Observed turn");
worker.RegisterDelayedConsequence("watch", report, 3);
var reader = new KLEPChoiceObserver(3, "watch", report.Id);
```

Register the same local delayed receipt in the restore factory. Reserve its Key exclusively for delivered observations. After the watch succeeds, resolve its ticket with `TryResolveConsequence` when the worker sees the result. Include `source` as stable public text, `menu` as an integer mask and `winner` as an integer index. A withheld menu uses zero and still requires a valid winner index. Close an unanswered ticket with `TryCloseConsequence`.

`reader.Fit(worker.Memory, "visitor")` reads that source's settled local watch receipts in the recent ring. Pending, missing, withheld and singleton observations impose no ranking constraint. Refit after a receipt, eviction or restore. The model starts with every strict ranking equally likely, at most 5,040. `Forecast(menu)` counts surviving rankings by winner. Divide by `Count` for probabilities. A zero count means conflicting evidence. Abstain from pricing that model.

## C18 · Would watching change the job?

Here the worker can earn .25 elsewhere or take a job paying +1 if C wins and −1 otherwise. The host has offered a watch and a skip action, included the fee once in the watch score and supplied the timing and identity checks. This example owns the valuation callback.

```csharp
var model = reader.Fit(worker.Memory, "visitor");
double[][] pay = { new[] { .25, .25, .25 }, new[] { -1d, -1d, 1d } };
if (model.Count > 0 && answerInTime && sameVisitor)
{
    var quote = model.Quote(observationMenu: 5, targetMenu: 5, pay: pay);
    worker.SetActionValuation((_, id) => id == "watch"
        ? new KLEPActionValue((float)quote.Gain, "Expected gain from changing jobs")
        : null);
}
try { worker.Tick(); }
finally { worker.SetActionValuation(null); }
```

Each row is an available job. Each column is its pay for that winner. Exact ties favor the first row. `Gain` compares adapting after the observation with the best fixed job before fees. Quote branches are hypothetical. Refit only on actual evidence when scoring the later job. With only A beating B on record, C beats A in one of three surviving orders. The best fixed job pays .25. Watching raises expected pay to .5 before fees.

## When the posting can mislead

Use a separate `KLEPChoiceCalibration(signals, outcomes, minimumSupport)` for each comparable context. The host matches each earlier prediction with its observed later outcome. Call `Record(prediction, actual)` once per settled pair, including misses. Omit unknown outcomes. Until every signal has enough examples, `Gain(pay)` and `Forecast(prediction, pay)` return null for valid inputs. The former prices the signal before observing it. The latter gives expected pay per job afterward. Use this estimate in place of the ranking model's gain. Rebuild the table from retained pairs after a restore or window change.

The C17 model assumes a stable order and truthful menus. In a matched comparison, hidden restrictions left the public record unchanged and reversed the later outcome in all 64 cases. A simple comparison graph also matched the clear forecasts. In the C18 truthful low-fee comparison, 32 of 128 purchases changed work. The other 96 still cost the fee. Calibration can also go stale after a silent change. These findings support a bounded forecast and conditional job valuation. The host supplies the source identities, possible questions, timing, horizon and payoffs.
