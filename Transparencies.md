# Memory transparencies

One delivery can tell a worker two things. The state of the equipment may predict whether a trip succeeds. The order number may predict which receipt comes back. A fresh order number should not, by itself, make the worker forget how the equipment works.

Use `person.Memory.Transparencies(actionId, keys)` to ask separate questions of one individual's retained history. Here `person` is a `KLEPCharacter`, `keys` is its current `KLEPKeySnapshot`, and the host identifies the action and fields. The view fits each prediction independently. It leaves the original observations intact.

```csharp
var view = person.Memory.Transparencies("carry", keys);
var trip = view.PredictExecution();
var order = view.PredictField(new KLEPKeyId("receipt"), "order");
```

The first answer forecasts a successful executable run. The second forecasts a typed value **if that field is observed**. A forecast grants no Key, never issues a receipt and cannot unlock work. If a successful run can deliver the wrong item, check the forecast for that item separately. Use actual observations to settle the job.

## Applying a forecast

The host can let a forecast contribute to an eligible action's value. For example, install this callback when binding a character. Merge this branch into any existing valuation callback. Avoid counting an effect already valued elsewhere.

```csharp
person.SetActionValuation((current, id) =>
{
    if (id != "carry") return null;
    var prediction = person.Memory.Transparencies(id, current).PredictExecution();
    if (!prediction.Value.TryGetBoolean(out bool works)) return null;
    return new KLEPActionValue(works ? 0.3f : -0.3f, "Conditional delivery value");
});
```

The developer sets the stakes. The worker's evidence determines the forecast. A missing forecast leaves this contribution out. The character can still select the action. Rebind host callbacks after loading or leasing an individual. Rebuild the view when the prompt or history changes. Keep views local to one decision, especially when pooling.

## Reading the evidence

- `Episodes` holds up to the last 64 retained, settled observations for this action, deduplicated by action tick and ordered by observation time. `historyLimit` accepts 2 through 256. The view reads the memory ring and retained cluster samples. Their capacity still limits recall.
- `Observations` counts usable labels for this question. An unanswered request supplies no response label. `PredictField` selects one Key, field and scope, local by default. Conflicting values within a single observation cannot supply a unique label.
- `Rules` lists the simplest supported explanations. Each has typed input locations, a predicted value, a copy flag and supporting action ticks. Constants and direct copies cite the fitted sample. A categorical lookup cites the matching group.
- At least two observations must agree to predict a constant. For varying labels the view tests single inputs, then pairs only if no single input fits. A varying typed value copied exactly can predict a fresh value of the same type. Categorical groups must each have two or more observations and unanimous labels. These are associations. A small sample can fit accidentally.
- Only payload fields measured on every labelled row can explain a varying label. The limit is 32 varying complete fields. More returns `FieldLimit`. A missing prediction may also mean `InsufficientEvidence`, `NoConsistentRule`, `Uncovered` or `Disagreement`. Equally simple explanations must all cover the current prompt and agree before `Known` is true.

Conflicting observations can block a prediction indefinitely. A shorter window can change the answer without deleting memories. The host chooses the window. This API does not detect reversals automatically, infer motives or change existing scoring by default. It fits on demand, so limit queries to relevant actions and profile the host's workload.
