# Anonymous Community memory

KLEP 4.2 adds `KLEPCommunityAnonymousObserver` in `Roll4d4.Klep.Community`. The host opts into it independently of the member observer, aggregate observer and Community activity account. It retains public observations grouped by attempted Executable family within each actual settled event. It grants no ability to act, fund an activity, attend, teach or publish a World report.

## Admit a settled event

The real event and real attempts belong to the host. The host defines comparable public Executable families, normalized observed satisfaction, public consequence labels and context fields. Establish live `KLEPCommunityRoster` memberships with the `Observe` right before a report. For example, after independently chosen and settled workshop work, the host might observe two eastward attempts that each produce a part, but the shared shipment jams.

```csharp
var menu = new[] {
    new KLEPCommunityOption("east"),
    new KLEPCommunityOption("west"),
    new KLEPCommunityOption("wage")
};
var anonymous = new KLEPCommunityAnonymousObserver("workshop", roster,
    (eventId, tick, attempt) => MayObserveAttempt(eventId, tick, attempt),
    observation => MayRetainPublicBatch(observation), menu);

var attempts = new[] {
    new KLEPCommunityAnonymousAttempt("part-1", firstOwner, firstNeuron,
        "east", 0f, "produced-part", successful: true),
    new KLEPCommunityAnonymousAttempt("part-2", secondOwner, secondNeuron,
        "east", 0f, "produced-part", successful: true)
};
bool admitted = anonymous.ObserveSettledEvent("shipment-7", tick,
    firstOwner, firstNeuron, publicSituation, attempts,
    observedArrivals: 2, physicalOutcome: "jam", physicalCompletion: false);
```

The callback `MayObserveAttempt` receives the temporary source identity, nonpersonal attempt ID, event identity and tick so the host can apply its designer-defined permission. `MayRetainPublicBatch` sees the projected anonymous event with no contributor names or slots. It can withhold a rare family or event by denying the whole batch. Alternatively the host can omit a withheld attempt before the call. Each attempted action's source and the event reporter must be the exact current Neurons bound with continuously granted `Observe` authority covering the event tick. One call provides the complete set of disclosures for that event. A duplicate attempt ID within the batch, a duplicate event ID, an invalid bound, an unauthorized source or a denied policy rejects the admission. Check the returned `bool` before relying on it.

There is one record for the shared physical outcome and a separate family group for each observed executable. In the example `ObservedAttemptCount` is two and `Families` has one entry whose `AttemptCount` is two. Its `Consequences` contains one observed consequence with `Count` two. Distinct consequences within a family retain their separate multiplicities. The contribution success and physical completion fields are separate. A jam remains a physical failure even when both contributors produced a part. A split or a wage alongside failed work retains each family's own observations. Missing satisfaction is null and does not add a zero return. `ObservedReturnCount` and `MeanSatisfaction` describe the subset whose returns were observed. The event's `ObservedArrivals`, `ObservedDepartures` and `PhysicalCompletion` are nullable. A known zero can be supplied explicitly. An event with no attempts and no other observation is rejected. The number of admitted attempts is the observed subset and does not imply that all attempts were seen.

Use stable event IDs shared across observers of the same physical event. Event and attempt IDs, family names, consequence labels, public Keys and board fields must be nonpersonal designer-controlled values. The host is responsible for recognizing public labels or combinations of facts that could reveal someone, particularly in a small community. Names, owner IDs, slots, source Neuron references, attempt IDs and membership tokens from the admission inputs have no fields in the retained event or archive. Historical family grouping and consequence sorting use only public values. The runtime has no private member score or member learning input.

## Recall and lifecycle

The optional `anonymous.Forecast(publicSituation, nextTick)` uses native KLEP recall and appraisal once per observed family per event, with the mean of that family's observed normalized returns. It has no constituent models. The public menu describes eligible attempt families and native candidate scores, and `EvidenceCount` counts usable family receipts. The host should use Locks describing the eligibility of the modeled attempt. Public physical requirements and the stronger forecast of completed work remain a separate host decision. The forecast produces an estimated family selection only and spends no resources. As for the other observer modes, issue forecasts before observations at that tick, and treat cold selections with zero evidence accordingly.

Use `Observations()` for the trusted administrative view and `Save()` for the independent companion checkpoint. Store it with the matching host event ledger. Restore using `KLEPCommunityAnonymousObserver.Load(bytes, communityId, currentRoster, attemptPolicy, eventPolicy, menu, priority)`. Rebind new sources as usual. The retained batches are already anonymous, so they do not move to the account of a replacement member or depend on a restored actor membership token. A departed member cannot admit new reports. Prior anonymous observations remain group knowledge because identity-based removal is unavailable. For current retention policy changes, deny the affected anonymous event through the batch policy or use `ForgetEvent` or `Forget`. A current policy is reapplied on administrative reads, recall, save and restore. Attempt admission policy applies to new source attestations. Forgetting does not reopen the current tick's event identity window.

The default account stores up to 128 events with a total of at most 128 distinct retained family groups. Each event has at most 128 actual attempts, 64 families and 8 KiB of evidence. Older whole events roll out to preserve these bounds. The current tick holds at most 1,024 nonpersonal event stamps even if the records have since been forgotten. The immutable event tick prevents older reports from being replayed as new evidence. The trusted host must use the actual occurrence tick and the canonical event identity consistently.

There is no automatic connection between anonymous observations and the Community activity investment account or World. The World API continues to require separately authorized physical outcome reports (`Report` and `Propagate` under the existing host disclosure policy). If two communities observe a shipment, the trusted host uses the same canonical event ID when separately reporting the actual shared outcome. The existing World ledger rejects duplicates regardless of observer or reporter.

## Evidence

`AnonymousCommunityChecks` compares actual anonymous family grouping, the original aggregate representation and the same-count attribution-removed representation on a small warehouse engineering fixture. It tests identity removal, source rights, retention, unknown observations, native receipt recall, unchanged member learning, persistence and separate World permissions. It provides no new research score for the original C35 claim.

The frozen anonymous attribution study retained 22/22 actual deliveries and scored 130/144 on its expanded information panel. The original encoding scored 32/144 and attribution-removed scored 22/144 on that panel. The strongest rival scored 126/144, with margins below the original requirements. The original aggregate delivery forecast remains unresolved. See `Release/4.2-consolidation.md` in the development project for the preserved research record and limits.

Roll4d4 designed KLEP and proposed anonymous memory of attempted Executables. Codex implemented and checked the study and the optional runtime facility.
