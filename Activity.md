# Community activity choice and participation

`Roll4d4.Klep.Community.KLEPCommunityActivityChooser` enables a Community to choose its own activity. Each chooser owns one native KLEPCharacter with its own public material preference, exploration and memory. Existing member observation, aggregate observation and anonymous observation are independently optional. A Community may use any of these without enabling activity execution. No individual Neuron or private account is given to the activity chooser.

## Define activity options and authority

The host defines its public resources, current eligible activities, costs, setup, actual returns and completion requirements. For example, a Community can reserve a venue, with maintenance as an alternative. Supply actual public eligibility Keys, including affordability if booking has a cost. Tie priority lists every stable activity option. Registration order is independent of tie priority.

```csharp
var options = new[] {
    new KLEPCommunityOption("book", new KLEPLock("available", "available venue",
        new KLEPKeyPresent("funds-and-venue-ready"))),
    new KLEPCommunityOption("maintenance")
};
var activities = new KLEPCommunityActivityChooser("local-club", options,
    (option, situation, tick) => clubMayExecute(option, tick),
    (attempt, outcome, tick) => clubMayRememberPublicOutcome(attempt, tick),
    new[] { "book", "maintenance" });
```

The two required callbacks authorize actual public execution and admission of the Community's own receipt. Supplying approved observations alone does not permit execution. Authority is checked during choice and again immediately before invoking the chosen action. Receipt permission is checked at settlement. The host supplies only disclosed public fields. Restoring activity learning rebinds the current policies and rules. As with the ordinary individual character, use stable, semantically versioned option IDs when definitions change.

## Choose and actually commit

```csharp
var situation = new KLEPCommunitySituation(publicBoardPayload, publicKeys);
var estimate = activities.EstimateParticipation("book", situation, tick);
var decision = activities.ChooseAndExecute(eventId, tick, situation, (id, option) =>
{
    if (!tryExecuteClubActivityAtomically(id, option, out var actualPublicDebit))
        return new KLEPCommunityCommitment(false);
    return new KLEPCommunityCommitment(true, actualPublicDebit);
});
```

The example's application functions belong to the trusted host. `actualPublicDebit` is an `IReadOnlyDictionary<string,long>` of positive resource quantities in designer-defined units, using resource names and accounts belonging to the Community. An actual free execution may supply an empty map. A failed or rejected execution returns `new KLEPCommunityCommitment(false)`, which has an empty debit map. A selection can be absent. Only the native selected Executable can call the host callback. A second selection at the same tick is rejected. The native action's actual setup result and its later physical consequence are distinct.

`ChooseAndExecute` is synchronous and for use on the host's game thread. The physical callback must atomically perform the actual commitment and report its debit, or reject it without spending. Treat the Community and nonpersonal event IDs as an idempotency key in the host's own account ledger. Keep that ledger and the activity archive in the same game checkpoint so recovery from an interrupted host transaction cannot debit twice. The runtime cannot roll back arbitrary host callbacks or detect a host reusing an evicted event ID with a fabricated new occurrence tick. IDs and occurrence ticks must be immutable in the host's ledger. A callback fault requires host reconciliation before advancing the chooser.

`decision.Activity` reports the selected option, execution result, committed public resource quantities, tick and event ID. `decision.Candidates` supplies native eligibility and scores. An optional final `postedAttractiveness` argument supplies current explicit choice values, such as an immediate sponsor payment posted in the public contract. It belongs to the native decision score. Charge and credit the actual material accounts only in the physical host and appraise each public consequence once, avoiding double-counting immediate and later learning.

## Estimate participation and settle actual work

`estimate` is the conditional native recall for the requested eligible activity, using only the Community's earlier public outcomes and the presently disclosed cues. The returned `decision.Participation` is the same kind of estimate for the actual selection at its native pre-execution decision boundary. The host may log it before opening individual decisions. The pure conditional read leaves the saved activity learning and actual account unchanged. It can be inspected even when the host has withheld execution authority.

Each measure has a nullable `Value` and its own `Observed` sample count.

- `Arrivals` and `TimelyContributions` use the native recalled observed mean counts (people who arrived and who contributed on time).
- `Sufficient` and `PhysicalCompletion` use native recalled frequencies of true among usable actual Boolean observations.
- Unknown values have zero observed samples. A measured zero can have positive support. Missing fields stay missing. `Source` identifies the native recall condition, including an abstention in ambiguous contexts.

The result is an expectation based on recalled outcomes under similar permitted public conditions. An invisible earlier individual setback or a concealed physical obstruction cannot enter the forecast. Counts refer to observed individuals participating in one activity, even if one individual makes multiple physical parts. The host decides what sufficient contribution and eventual physical completion mean.

After the Community acts, the host can make resulting setup public and let each individual decide with its own Neuron, Keys, Locks, resources and experience. An individual may arrive, leave, decline, work elsewhere or complete work. A physical obstruction can block completion despite sufficient participation. The chooser performs no individual decisions or physical participation tests itself.

```csharp
bool closed = activities.Settle(eventId, completionTick,
    new KLEPCommunityActivityOutcome(
        satisfaction: normalizedActualPublicReturn,
        arrivals: observedArrivalCount,
        timelyContributions: observedTimelyCount,
        sufficient: observedRequirementsMet,
        physicalCompletion: observedPhysicalResult));
```

Only a previously executed pending activity can settle. `Satisfaction` is the host's normalized public material return in [0, 1]. Every field accepts null independently. Supply only measured facts. Passing null, or denying an offered receipt through the observation policy, closes the attempt without learned material or participation fields. An executed booking may settle as unsuccessful work. A rejected booking has no pending settlement. Repeating a settlement returns false. Member receipts, anonymous attempts and World disclosures are separate APIs and never re-credit this Community outcome. A prediction or an activity record does not establish a World capability gap, a teaching permission or an actual delivered product.

## Checkpoints and bounds

Keep `activities.Save()` separately alongside the existing individual and Community observer saves. `KLEPCommunityActivityChooser.Load(bytes, communityId, options, executionPolicy, observationPolicy, tiePriority)` restores this chooser and native learning with matching owner and option vocabulary. It performs no callback or setup. `Pending` exposes an already executed event awaiting settlement and `Activities()` returns the bounded decision and settlement journal. A still pending event blocks a second Community activity. A later settlement resumes its native delayed consequence without replaying its debit. This API accepts one decision per increasing host tick and allows an activity to settle at that tick or a later one; subsequent decisions must follow the last settlement. A prospective estimate for the already-settled tick is rejected. There is no dependency on anonymous observation or a current member roster.

The activity chooser keeps a 128-decision journal, one pending settlement, a 128-episode native recent-memory ring and a native long-term target of eight clusters with bounded detailed samples. The native agent's environment history is bounded to 128 distinct public Key sets. There may be 32 distinct public board field names over a chooser's lifetime and a bounded public context of 2,048 estimated bytes per reading. Use repeated stable designer-defined cues and Keys. Exceeding these context/menu bounds rejects configuration or a choice before commitment. A receipt has at most five typed fields and a commitment can list at most 16 resources. A bounded history and a host's stable occurrence times prevent stale replay at the real occurrence. Archives include integrity and owner checks and are for trusted saves.

## Compatibility checks and scope

`Checks/CommunityActivityChecks.cs` demonstrates the resource and physical callbacks with independent native individual workers. The first engineering panel recreates the C35A controlled reversal of prior public receipts, withheld-return maintenance control, and contrasting actual private wage histories. The second recreates the visible and masked C35B workshop information conditions and the independent no-show, departure and physical-obstruction outcomes. It also exercises owner boundaries, permission denial, zero versus missing observations, repeated pure reads, reversed registration, bounded journals and pending settlement reload. These checks preserve the earlier research criteria and grades. The original aggregate delivery forecast remains unresolved.

KLEP, Community memory and the distinction between public investment and independent participation were proposed by Roll4d4. The Codex models designed and implemented the controlled C35A/C35B experiments and the release checks and API.
