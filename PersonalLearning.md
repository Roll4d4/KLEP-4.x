# Personal recognition, sensory learning and transfer between actions

The same Key can remind one person of relief, another of distress and a third of nothing. These are three independent opt-ins. Recognition compares visible evidence. Sensory learning associates an observation with a personal response. Transfer estimates what a different action might do using the individual's own earlier and later experiences. The host still verifies the actual object, permissions, cost and outcome.

The executable example in `Checks/PersonalLearningChecks.cs` runs a former holder, an unexposed recipient and residents with different childhood experiences. All support requirements, fees, mood targets and impulse sizes in these examples are local design choices.

## Remember what this person saw

Register a module of permitted marks in your character factory. Use the same declaration on restore. Provide a view for this observer, after applying the game's inspection or witness policy. A payload can contain any supported Key value type. Fields absent from the module are filtered out. Never put a private history ID, occurrence, ownership record or undisclosed event into visible facts, callbacks, shared messages or prompts.

```csharp
person.Neuron.KeyManager.RegisterModule("surface",
    new KLEPProperty("view", "ridge", "shape", KLEPKeyValueKind.Integer),
    new KLEPProperty("view", "nick", "shape", KLEPKeyValueKind.Integer),
    new KLEPProperty("view", "note", "label", KLEPKeyValueKind.Text));
var personal = new KLEPPersonalLearning(person, "surface");
var visit = personal.Observe(firstView);
personal.Observe(secondView, visit);

// After this person's own action has settled, identify its actual episode.
personal.Remember(visit, completedEpisode);
```

Only extend a visit while the person can follow the same subject. The host chooses what they can track. `Remember` rejects another person's episode and repeat credit for the same retained action in this module. Pass an actual retained result from `KLEPLivedExperience.Completed(person.Memory, action)` or the matching recent episode. Check the originating tick, especially when receipts arrive out of order. Waiting for a reply supplies no result. Reserve Key Manager sources beginning with `klep.personal.` for this API.

After an absence, compare before recording another view. A changed note has no identifying power if it varied during the remembered visit.

```csharp
var match = personal.Recognize(currentView, minimumMarks: 2, minimumSightings: 2);
var uses = personal.Recall(match.Encounter, "use");
```

For each sufficiently observed visit, a field must have appeared at least the requested number of times with a single value to count as stable. A conflicting stable mark excludes that visit. A missing field leaves it possible. A unique remaining visit still needs enough agreements. Inspect `Status`, `Compared`, `Remaining`, `MatchingMarks` and the matching encounter's `Observations`. Failing to match leaves `Encounter` null and `Recall` empty. A perfectly convincing replacement can recall the original encounter. No tie uses storage order or physical identity. Neither the mark count nor the recognition status supplies a score.

## Learn a consequence of another action

Suppose a sound heard while using an item predicted a later consequence of retaining it. For each practice visit, call `Remember` for the use and then for the actual keeping result. On the item now offered, a remembered use may supply the sound while the consequence of keeping remains unknown.

```csharp
string Sound(MemoryEpisode e) =>
    e.Outputs.Count == 1 && e.Outputs[0].Payload is KLEPKeyPayload p &&
    p.TryGetText("sound", out var s) ? s : null;
string Consequence(MemoryEpisode e) =>
    e.Outputs.Count == 1 && e.Outputs[0].Payload is KLEPKeyPayload p &&
    p.TryGetText("effect", out var s) ? s : null;

var estimate = personal.Forecast(match, "use", "keep", Sound, Consequence, minimumPairs: 3);
person.SetActionValuation((keys, candidate) => personal.Value(estimate, keys, candidate));
try { person.Tick(); }
finally { person.SetActionValuation(null); }
```

When an outcome is directly available, `personal.ForecastObserved(completedEpisode, "keep", Sound, Consequence, 3)` bypasses recognition. The host identifies which personal episode supplies the relevant observation. The same training requirements apply. A result from another observer is rejected.

Use pure rules over the person's observations. Return null for missing evidence. One option is to classify an earlier personal appraisal using `KLEPLivedExperience.OutcomeImpulse(e)` for episodes with a settled outcome. The selectors define the measurements. The observed pairs determine the mapping. For an existing valuation callback, combine estimates in that callback and avoid counting the same result twice.

The estimate requires agreement among the current visit's earlier observations. It checks other visits linked to the candidate for one earlier observation and one later result, in that order. Unpaired examples, missing labels, inconsistent results for one signal, insufficient support in any category, or a lack of contrasting outcomes all cause abstention. Repeated uses on a practice subject require a more specific practice unit than this one-pair model supports. The current subject never trains its own transfer estimate. Inspect `Status`, `Signal`, `Pairs`, `Prediction` and the actual later episodes in `Evidence`.

`Value` is a fallback during ordinary action valuation. It abstains when normal recall already found outcomes or reported ambiguity. It reappraises the selected later outcomes with the character's current preferences, emotional dynamics, optional reply timing, confidence and score scale. Only eligible candidates reach the callback. Inspect the candidate score contribution, then check the selected Executable and its eventual settlement separately. Repeat recognition and estimation after observations change and before each new choice. A predicted welcome never supplies a receipt.

## Learn a sensory response and credit a trip

Use a factual one-cycle sample confirmation and distinct factual cues. Confirmation alone means a quiet observation. No confirmation means unknown. Here the host defines sample, flower, fern, outside and contact as separate Key definitions. The character factory configures the activities and outcome ethics.

```csharp
person.RegisterDelayedConsequence("notice", outside, 3);
person.RegisterDelayedConsequence("walk", contact, 3);
var senses = new KLEPSensoryLearning(person, "notice", outside.Id, contact.Id,
    sample.Id, new[] { flower.Id, fern.Id }, minimumSamples: 3, minimumContrast: .05f);
```

1. Publish the sample and actual cues at a notice decision. Resolve its delayed consequence with the actual external event. Outcome ethics appraises that event for this person. Repeat with quiet samples. The training activity needs exactly one external Add output. Reserve the `klep.sensory.` fields for the response.
2. Query `senses.Association(flower.Id)` without changing mood. This compares the mean recorded valence impulse in sampled flower visits with quiet visits. Missing observations and simultaneous different cues are excluded. Both groups need enough samples. Contradictory contrasts, equality and differences below the requested minimum abstain. Inspect sample counts, contrast, status and sign.
3. Offer a walk alongside ordinary alternatives. Value, cost, Locks and choice remain in the normal decision path. Enjoyment alone supplies no direction. When a journey resolves, publish a fresh one-cycle sample and whatever is present at the actual destination. After that character tick, pass the originating open `KLEPPendingConsequence` to `senses.SettleContact(receipt)`. Select the receipt by the actual action and issue tick. One sample can settle one journey per character decision. Confirmed absence records a real miss. An unavailable sensor leaves the receipt open for a later sample, explicit closure or expiry.
4. The contact output contains `KLEPSensoryLearning.CueField` (observed Key name or empty), `AmbiguousField` (multiple cues) and `ResponseField` (integer −1, 0 or 1). Supply ordinary outcome ethics rules for these signed responses. For example, the checks map ±1 to ±0.18 valence and 0 to no impulse. Read `LastOutcomeAppraisal` and `Position` after settlement. The external training result and contact receipt have distinct IDs. Repeated contact alone cannot increase the conditioning sample count.

The existing action memory learns what actually followed each walk. Check `person.Forecasts` for the remembered route, `person.Agent.LastTrace.Decision` for the choice, and completed episodes for the outcome. Historical responses can remain in ordinary recall after a route changes. How fast this adapts depends on the host's observation vocabulary and memory retention. A false expectation can cost money.

## Persistence, ownership and limits

Use `SaveLearning()` and `KLEPCharacter.LoadLearning(bytes, factory)` as before. Recreate these query objects against the restored character. Rebind marks, sensory roles, outcome ethics, preferences, delayed consequences, timing and valuation callbacks to the matching definitions. Open receipts can survive reload. A new sensory observation is required to settle them. Persistent world Keys and their private histories are saved separately.

The Key Manager's bounded observation queue stores visits and episode references. They compete with other observations for space. The personal ring and archive retain the episodes under their existing limits. Evicting observations can prevent recognition even when some episodes remain. Losing episodes can leave recognition intact with no forecast. Transferring an object carries none of this personal evidence. A lease return invalidates its live query objects. Do not share encounter handles, forecasts or private episode data between people or publish them to World.
