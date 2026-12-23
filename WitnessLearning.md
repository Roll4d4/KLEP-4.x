## Learning from a witness

This optional feature predicts one Boolean consequence for an eligible action. For example, a traveler may have arrived with a broken parcel. An observer who values arrival can keep the crossing. Another observer who values an intact parcel can pay for a cart. The host defines the actions, constraints, visible facts, effect to value and score amounts. Each observer fits its own prediction from retained experiences.

### Configure a character

Use `Roll4d4.Klep`, `Roll4d4.Klep.Core` and `Roll4d4.Klep.Memory`. Here `person` is a KLEPCharacter. The host registers the ordinary watch and ferry Executables and runs the actual work.

```csharp
var board = new KLEPKeyDefinition(new KLEPKeyId("station"), "Readings",
    defaultLifetime: KLEPKeyLifetime.OneCycle);
var seen = new KLEPKeyDefinition(new KLEPKeyId("sighting"), "Other delivery");
var own = new KLEPKeyDefinition(new KLEPKeyId("delivery"), "My delivery");
person.RegisterDelayedConsequence("watch", seen, 2);
person.RegisterDelayedConsequence("ferry", own, 2);

var model = new KLEPWitnessLearning("watch", "ferry", board.Id, seen.Id, own.Id);
person.SetWitnessValuation(new KLEPWitnessValuation(model, "intact", .35f, -.35f));
```

Use distinct local Keys. Keep one context fact for each decision. Supply only information available to this individual.

| When | Local context or receipt |
| --- | --- |
| Before watching | Give the board text fields `case` and `method` and the demonstrator's observable readings. |
| After a successful watch | Settle the watch ticket with `source` (original worker ID), optional `via` (messenger ID), and visible Boolean consequences such as `arrived` and `intact`. Omit hidden fields. |
| Before choosing work | Use the same case and method IDs for the same opportunity, now with the observer's own readings. A new opportunity needs a fresh case ID. |
| After actual work | Settle only the selected action's ticket with its actual consequences. Never settle an unchosen action or use a forecast as a receipt. |

Use `person.Neuron.AddKey(board, payload)` before the decision. Match tickets from `person.Memory.PendingConsequences` to the originating action and issue tick. Call `person.TryResolveConsequence(ticket.Id, payload)` between decisions, or close missing observations with `TryCloseConsequence`. Check the return value. Keep personal and watch channels separate. A successful execution alone says nothing about the condition of the parcel.

### Choose a transfer assumption

- **Paired** is the default. A current report must name this case and method. For older cases the report must have arrived before the observer began work. The runtime tries a constant personal result, then a table conditioned on the reported result, then a table per reading that combines reported result with equality of the two workers' readings. Each bin needs two distinct agreeing examples. A full four-bin comparison therefore needs at least eight pairs. If equally simple comparisons disagree or a required reading is missing, the runtime abstains.
- **SharedContext** projects other workers' results onto the observer's readings using the existing transparency rules. It assumes the outcome mapping is shared. It can work without personal trials or a report about the current case. Request this mode explicitly as the fifth valuation argument. Paired never falls back to it.

Case, method, source and messenger IDs are excluded from predictors. Only explicit Boolean receipt fields qualify. The host is responsible for truthful provenance, comparable measurements and binding a method ID to the right operation. The runtime pools distinct cases across sources for one method. It does not estimate trust. Repeated identical observations count once and conflicting accounts of a case are withheld. The observer's own ID is refused as source or messenger. A retained personal result on the focal case suppresses social scoring for that effect within the history window.

### Inspect a decision

After `person.Tick()`, inspect `person.WitnessForecasts` for each eligible bound action. Read `Status`, nullable `Prediction`, `Rule`, `Inputs`, `PairCount` and `Evidence`. The evidence lists the cases consulted, origin, messenger, issue and observation ticks, and any paired personal result. A constant rule can succeed regardless of the witness's result. The list alone does not prove that removing a particular report would change the choice.

A supported prediction adds one signed `klep.witness` component to the candidate score in native score units. A missing prediction adds nothing. Eligibility, ownership, execution confidence and personal work counts stay separate. Ordinary preferences and `SetActionValuation` still run. Avoid valuing the same consequence twice. Set all bindings together, one per action, and call `person.SetWitnessValuation()` to clear them. For a read-only query use `model.Predict(person, decision.KeySnapshot, "intact")` with that individual's decision snapshot. Use the recorded forecast for an exact past decision because later memory eviction can change a reconstruction.

### Lifetime and limits

The model holds configuration. It reads the latest 64 settled episodes per action by default, before filtering by method or field. The configurable range is 2 to 256, with a 32-field limit for fitting. Rebind tickets' definitions and valuations in the character factory after loading or leasing. This feature adds no save fields. The optional personal reply archive still writes format 8, which stable 4.0.0 cannot read.

The host supplies the observation opportunities and the comparison language. The runtime can learn a useful relation, abstain when it lacks coverage or apply a once-valid relation after an invisible change. In the bundled checks that last case costs a fare. For working examples see `Checks/WitnessChecks.cs` and `Checks/WitnessBoundaryChecks.cs` in the developer kits.
