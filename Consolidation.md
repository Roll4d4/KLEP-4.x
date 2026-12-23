# Learning and attention in KLEP 4.1.0-preview.6

An NPC can keep a relationship it learned, let its estimate of a particular method change, and later pay to try that method again. A second NPC can see the same offer and decline. The game supplies the opportunities, costs and visible consequences. Each character brings its own history. Loading this preview alone leaves decisions unchanged.

## Choose the smallest feature you need

| Question | Optional API | Boundary |
|---|---|---|
| What did another chooser appear to prefer? | `KLEPChoiceObserver`, `KLEPChoiceModel`, `KLEPChoiceCalibration` | Uses received menus and results. Hidden access can make a prediction wrong. |
| Which visible differences still explain the results? | `KLEPContextComparison` | Checks exact fits on at most two candidate fields at once. Missing support and disagreement have explicit outcomes. |
| Is a view, trial or later receipt worth buying? | `KLEPOpportunityValue` | Prices a specified comparison. The host supplies units, costs and the available horizon. |
| Which relationship should survive loss of detail? | `KLEPRetainedAssociation` | Retains a qualifying personal association and a bounded table of trial summaries. |
| When should the Planner spend effort? | `KLEPPlannerAttention` | Uses loss on judgeable proposals. Passive advice is limited to eligible actions. |
| How much has this person seen or done? | `KLEPPracticeEvidence` | Separates personal results from observed practice. No access to another character's memory. |

The public types live in `Roll4d4.Klep`, `Roll4d4.Klep.Discovery` and `Roll4d4.Klep.Memory`. Core Key, Lock and Agent types live in `Roll4d4.Klep.Core`. The developer kits include a guide and a consumer check for each row.

## One worker through a change

The compiled example in `Checks/PlannerAttentionChecks.cs` uses the small history in `RetainedAssociationChecks.Fit`. The history is a test fixture. It lets you inspect the transition without running a research simulation.

1. The character observes its own work and payments. Native association learning picks a cue and a trial flag. Retain the supported grouping and seed it once from settled observations.
2. The Janitor values inspection from personal yield in that context. The host offers a pass worth 1.40 or inspection worth 1 plus the expected gain. In one context the worker inspects and earns four accurate results. The Planner's estimated loss falls below .10.
3. In the other context the observed yield estimate is .125. Passing 26 times gives no information about current yield. Recent memory turns over. The program saves and restores the character, the grouping and the attention state together.
4. The worker still proposes passing. In the fixture the cheap retry estimate has just risen past the .40 cost. A .30 polish changes the decision. The unaided replay keeps passing. With inspection locked, advice cannot open it.
5. Actual payment changes the worker's own next proposal. The original proposal missed a gain, so the Planner resumes checking. It can now abstain while the Janitor selects inspection. The receipt also appears in the personal practice summary.

The age rule, retry opportunity, payoff interpretation and advice strength are explicit design choices. These checks exercise the combined API. They do not establish the best policy or show that the worker discovered the rules for learning.

## Host contract

- Register the world actions, Keys, Locks and uniquely scoped receipt channels. Send a character only observations it could obtain. Mark hearsay explicitly. Never invent the result of a passed trial.
- Prepare valuations using settled personal evidence and public information. For exact comparisons choose a small stable vocabulary. On an unsupported fit, fall back to ordinary valuation or another explicit policy. A missing forecast is different from a prediction of zero.
- `SetActionValuation` replaces the prior host callback. Compose contributions in one callback. Native preferences and association scores still apply. Remove a duplicate source before charging a cost or awarding a premium a second time. Recompute estimates when the offer changes.
- The Planner may propose an adjustment. KLEP still checks eligibility and selects the final action. Compare `ProvisionalExecutableId`, `Decision.SelectedExecutableId` and the eventual receipt. Keep holds, abstentions and errors in traces.
- Rebuild transient estimates from personal memory as needed. Keep calibration counts per comparable situation, replaying known forecast and result pairs if they must persist. The host owns any records it keeps beyond the ring.

## Saving and pooling

Existing character learning formats are unchanged. An enabled reply archive still requires a reader supporting format 8. Books and community catalogues retain their own storage. Two optional companion records now have explicit save methods. Write them only at a completed decision boundary.

```csharp
var learning = worker.SaveLearning();
var grouping = fit.Save();
var attention = gate.Save();
// Store these bytes as a single versioned host checkpoint.
var restored = KLEPCharacter.LoadLearning(learning, makeWorker);
var restoredFit = KLEPRetainedAssociation.Load(restored, "yard.v1", grouping);
var restoredGate = KLEPPlannerAttention.Load(restored, "yard.v1", attention);
```

Use the same stable character ID, scope, factory and definitions. The loader checks each companion against the learning bytes. Save the records atomically. Checksums detect accidental corruption and mismatched learning snapshots. They cannot establish authorship or distinguish different companion histories attached to identical character bytes. Validate the host's own checkpoint version and identity. Store pending settlements with the corresponding observations.

Save at checkpoints, since each companion save recomputes the learning digest. Release references to personal objects and callbacks when returning a pooled neuron. On restore, recreate the character, attach matching records, rebuild transient estimates and bind callbacks again. Never reuse live state for the next renter. Older builds cannot restore these companion records.

KLEP was designed by Roll4d4. Codex assisted with the study implementations, runtime consolidation, documentation and checks.
