Ã¯Â»Â¿# KLEP Community observing its constituent Neurons

A Community is an optional observer with its own evidence. It can estimate which contributions its members are likely to make from earlier permitted public work and returns. The designer chooses the participating Neurons, the facts they can disclose, the categories of work, the meanings of the receipts and the rules for combining contributions. The host still runs the members' independent decisions and settles actual work.

Use the `Roll4d4.Klep.Community` namespace. The `CommunityChecks` example describes a warehouse shipment. `CrossingRegressionChecks` exercises the known C35 panel through this API.

The 4.2 activity chooser and anonymous observer are separately enabled facilities. See [Activity](Activity.md) and [Anonymous](Anonymous.md) for their authority, evidence and separate checkpoints.

## Establish explicit membership and rights

```csharp
var roster = new KLEPCommunityRoster();
roster.Bind("packer", packer.Neuron);
roster.Bind("marker", marker.Neuron);
roster.Join("warehouse", "packer", "pack", KLEPCommunityRight.Observe | KLEPCommunityRight.Use, tick);
roster.Join("warehouse", "marker", "mark", KLEPCommunityRight.Observe, tick);
```

Use trusted stable owner IDs. They belong to the same individuals across save and reload. Live Neurons are validated by reference identity. For World integration use stable owner IDs equal to the Neurons' `StableId`. Two owners can join multiple communities. Each role is a unique contribution slot within one Community. Repeated occupations can have distinct slots such as `packer.1` and `packer.2`.

Check the return values of `Bind`, `Join`, `Leave` and `Unbind`. The same live Neuron cannot represent different owner IDs. Updating a membership through `Join` changes its current rights or slot. `Leave` ends a membership. Unbind a live owner only after leaving all of its communities. A replacement resident receives a new owner ID. These are administrative operations on the host game thread. The host supplies the actual nonnegative event tick whenever joining or changing rights. `AllowsAt` checks the current rights and the continuous grant time of each requested purpose. Changing a separate right preserves the effective time of rights still granted. Revocation or reassignment closes that interval. Deliver reports while their sources are currently authorized; earlier revoked grants are not historical report permissions.

`Observe`, `Catalogue`, `Propagate`, `Teach`, `Use` and `Report` are separate rights. A member permitted to observe a shipment may have no right to distribute its method. `None` tests current live membership. World uses the same roster introduced by the host. See [World](World.md) for access checks, gaps, catalogue and settlement. No automatic propagation from the observer is built in.

## Admit evidence after the fact

```csharp
var menu = new[] {
    new KLEPCommunityOption("idle"),
    new KLEPCommunityOption("seal", new KLEPLock("sealer.ready", "sealer",
        new KLEPKeyPresent("sealer"))),
    new KLEPCommunityOption("label", new KLEPLock("labeller.ready", "labeller",
        new KLEPKeyPresent("labeller")))
};
var observer = new KLEPCommunityObserver("warehouse", roster, permittedReport, menu);
var cues = new KLEPCommunitySituation(observedBoardPayload, observedAvailableKeys);
var receipt = new KLEPCommunityObservation("batch-72", tick, "packer", "packer",
    "seal", normalizedObservedReturn, cues, "sealed", KLEPCommunityStage.Settled, true);
bool admitted = observer.ObserveMember(packer.Neuron, receipt);
```

Supply only facts observed under the host's designer-controlled disclosure policy. In member evidence the owner publishes its own observed category and return. Its Neuron is a live identity token and no properties of the member's memory or choices are consulted. `permittedReport` is called with a record stamped with the trusted source's current slot and membership token. A host-projected group outcome can separately enter `ObserveCollective(reportingOwnerId, sourceNeuron, fact)`, where the fact's subject is the Community ID and its source identifies the publishing member. The collective history is separate. It is never used as the member's learning history. The host remains responsible for the truth of reports, including the existence and timing of physical work.

Use a stable event ID across all reports of the same physical event. `KLEPCommunityObservation` has an explicit stage, source, subject, time, work category, optional normalized return, public cue and optional completed result and success flag. The stages distinguish eligibility, intended contribution, joint attempt, command, execution, physical settlement, reuse, refusal and capability gap. Keep each stage separately. A command or a join forecast is never inserted as an actual physical settlement. `Settled` can represent a failed return and can have null satisfaction to preserve facts without learning from them. `Successful` explicitly records a physical result for World reporting. The host chooses the meaning of `Completed`. Event IDs and their occurrence times are immutable. Repeated event/subject/stage reports are rejected in the retained history. A bounded current-tick identity window survives forgetting and reload. Reports with earlier ticks are rejected. A report with a falsified ID or occurrence tick is outside the trusted host contract.

Native inference learns from permitted `Settled` records with a normalized satisfaction in [0, 1] and a category in the observation menu whose Locks were satisfied in that observed situation. Other stages are available as audit evidence. An unavailable or unrecognized settled category can be retained as evidence without being replayed as a native action. Observations at the same tick must be admitted before moving to a later tick. A late publisher cannot register a fictional current occurrence for an earlier event.

The runtime keeps immutable cue payloads and visible Key IDs. They include only information the host explicitly passed. The observer has no subscription to global or private Neuron state, forecasts, current hidden intentions, ranks or private decisions. The public options and Locks are the observer's model of visible eligibility. The observer uses their Lock expressions for eligibility and native appraisal of the observed return. It does not copy authored attraction weights or a member's personal values. Default tie order is alphabetical; the member observer receives no personal tie preferences. Different observed returns, hidden motives and individual tie conventions can produce differences between observed and actual choices.

## Issue a forecast before members commit

```csharp
var memberSituations = new Dictionary<string, KLEPCommunitySituation> {
    ["packer"] = currentPackerPublicCues,
    ["marker"] = currentMarkerPublicCues
};
var attempt = new KLEPAll(
    new KLEPKeyPresent(KLEPCommunityObserver.ExpectedKey("pack", "seal")),
    new KLEPKeyPresent(KLEPCommunityObserver.ExpectedKey("mark", "label")),
    new KLEPKeyPresent("sealer"), new KLEPKeyPresent("labeller"));
var shipment = new KLEPCommunityJointRequirement("shipment",
    new KLEPLock("work", "compatible contributions", attempt),
    new KLEPLock("dispatch", "physical delivery", new KLEPAll(attempt,
        new KLEPKeyPresent("open"), new KLEPKeyPresent("timely"))));
var expected = observer.Forecast(memberSituations, currentSharedPublicCues, nextTick, new[] {shipment});
```

The Community derives each estimate from that member's permitted bounded history. It can reuse an earlier native estimate when the admitted evidence and public situation still match. Current observation policy, grants, membership, forecast timing and joint requirements are checked on each call. It uses native partial recall, exploration, appraisal and selection from the known categories. The public result reports selected options, eligible candidates and scores, learned evidence count, timestamp and the evaluated joint Locks. It supplies internal expected contribution Keys to the host-authored joint requirements. Such Keys cannot be supplied in the host's public situation. A separate physical Lock can block delivery even when both members are expected to make compatible contributions. If any current member lacks permitted cues or a selection, the joint results are unknown. An eligible cold learner can make a default call with zero evidence; use `EvidenceCount` when interpreting it. A `ForecastMember` can inspect one member without evaluating the joint requirements.

Forecasts are issued at a tick later than every observation admitted so far. Existing facts at that tick close its prediction window. Repeated forecasts before settlement have no training effect. A host can make a forecast and then perform or omit actual work. It must settle the actual events and disclose only those facts. No forecast issues a member command, executes a physical action, alters a member's scores, grants Keys, calls a provider or infers a missing capability on its own. Optional advice is a separate host-chosen mechanism through the existing Community guidance facilities and its own authorization. A predicted closed route and an observed refusal remain distinct from an exhausted local capability gap.

## The aggregate-only control

`KLEPCommunityAggregateObserver` has a separate history and API. The designer supplies an already projected group observation and its group tie order. Both source and subject must equal the group ID. It has no roster, member estimate or access to a member observer's evidence. Its `Forecast(situation, tick)` represents a group category learned from its own group receipts. Define that menu and its Locks for what a group-level decision means. Its separate `Save` and `Load` archives retain only its aggregate records. The C35 control groups split contributions into an outside-work category before this model receives anything. This is the original group information condition.

## Save and restore safely

Save the Community separately using `observer.Save()`. Keep the observer checkpoint with the matching host roster and member saves. Save the host's stable owner IDs, slot identities, current rights/effective tick, and `roster.MembershipToken(communityId, ownerId)`. The token is generated for each new membership or slot. The restored host first binds the correct reconstructed Neurons, rejoins explicit current members and passes the saved token to `Join` for a continuing membership. Set the restored membership effective tick to the current trusted bound; permissions are checked for new reports from there. The runtime rebuilds current grants and does not restore historical grants for backdated reporting. A genuine departure/rejoin or reassigned slot uses a fresh token. Never transfer a membership token or stable owner identity to a different individual. Then call `KLEPCommunityObserver.Load(bytes, id, currentRoster, currentPolicy, options, retainDepartedEvidence)`. The observer will reject old live Neuron handles. You must deliberately reconstruct current rules. Keep option IDs semantically versioned if the vocabulary changes. The current Locks are reapplied when deciding whether a prior settlement can be replayed. Archive checks detect corruption, not malicious save modifications.

The default retention removes a departed or role-reassigned member's account and collective reports attributed to that membership. Restoration with a different membership token also drops those records. If the designer selects `retainDepartedEvidence: true`, permitted former member and collective reports stay in the bounded observer archive. A later return by the same owner in the same slot can again use that owner's retained reports. The former member has no current forecast while absent. Retention never moves a former holder's record to a new owner. A current policy may additionally remove any stored report at readback, recall or save. `ForgetMember` and `ForgetCollective` give the trusted host explicit deletion. The aggregate observer has the same bounded report replay and current-policy checks, without member lifecycle.

## Work and storage bounds

The observer supports up to 64 member histories and a separate collective history, with 1Ã¢â‚¬â€œ128 reports per history and 4 MiB of serialized report content in total. Each admitted record is limited to 8 KiB, the public situation to 32 payload fields and 64 distinct public Keys, and an individual identifier or text value to 256 characters. The current-tick event window permits 1,024 distinct observations before refusing excess reports. The group aggregate observer has one history and the same per-record limits. The roster admits at most 4,096 owner bindings and 4,096 memberships. The host can remove expired bindings and disable optional observers. Full storage refuses admission when it cannot evict that account's old records within the budget. Old records roll out independently for each account. Its optional in-process callbacks, administrative reports and saves belong to trusted host code, not an isolated security boundary against arbitrary game scripts.

On a changed or cold estimate, forecasting reconstructs native learners from retained settled reports. An unchanged estimate may reuse one bounded in-memory result per existing history. Admission, policy removal or changed membership invalidates the affected memo. Changes to public cues require a fresh native replay for that owner. Joint requirements are evaluated afresh from the current forecasts and shared cues. Work is bounded by the number of requested members, their retained records and option menus (up to 64 each), and native Lock/recall costs. Repeated calls add no simulated experience; the in-memory estimates are transient and are absent from saves. The release consumer measures allocations and elapsed time for matched host receipt construction with the observer omitted and with observation enabled. It also records approximate managed heap change, actual retained rows and archive size. C35 also compares actual resident decisions and persistent bytes with the feature omitted. See [Observer performance](ObserverPerformance.md) for the 4.2 comparison and remaining costs. Unity frame budgets and larger-game workloads need their own measurement.

## Evidence and credit

The C35 compatibility check repeats known two-resident conditions with the actual runtime. The original aggregate-only C35 question failed. A successful member observer uses richer observations and more internal models; the panel does not isolate these two changes or establish prediction of unfamiliar communities. C35's study-local observers, actor valuation and crossing mechanics stay in that frozen study. The reusable runtime supports other designers' vocabularies and physical dependencies. `Regression.md` identifies additional tested conditions, independent learning histories and the scope of the numeric results. The Community can inform World only with separate explicit permitted reports and exhausted local search. It supplies no new evidence for recursive prediction or broader C42 claims.

Roll4d4 designed KLEP and proposed Community observing its constituent Neurons. Codex models implemented the Community prototype, the release runtime, studies and consumer checks.
