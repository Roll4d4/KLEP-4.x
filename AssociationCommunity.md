## Retrospective association and community guidance

Both opt-in APIs use the normal KLEP candidate scores and local retained experience. They require no Goal. The earlier witness API remains available. Neither feature changes eligibility, saves, personal preferences or world execution.

### Association discovery

Use namespaces Roll4d4.Klep, Roll4d4.Klep.Core and Roll4d4.Klep.Memory. The host provides two ordinary observing Executables and their registered delayed consequence Keys. For each actually observed earlier event, settle the earlier action's ticket with a receipt containing text source (actual actor), event (opaque unique event identity for that source), location (observable context), optional via (messenger) and public candidate attributes. For a later actual consequence, use the second observing Executable's ticket with source, event, optional via and a numeric result. The source must denote the same actor or explicitly comparable accountable unit on both reports. Use distinct event identities. An event need not identify its antecedent. Keep the receipt chronology faithful to when events were observed. The normal Memory records both action and settlement ticks. Never put untried options, hidden state or forecasts into a receipt.

For example, after the host has registered watch.work and watch.result and their ordinary consequence definitions:

```csharp
var model = new KLEPAssociationLearning("watch.work", workReceipt.Id,
    "watch.result", resultReceipt.Id, "pay",
    new[] { "repair", "weather", "outlet", "badge" });
person.SetAssociationValuation(model, (keys, action) =>
    // The host projects the current eligible option's observable attributes.
    DescribeCurrentOption(keys, action), scorePerUnit: .05f);
```

DescribeCurrentOption returns a KLEPAssociationCandidate(location, fields) or null for an unmeasured option. If all projections are null, the feature is inactive for that decision. Otherwise every eligible scored action must be covered. Use SetAssociationValuation() to turn it off. The host owns the comparison vocabulary, its meaning, current pre-choice projections, transfer assumption, outcome value and downstream work skill. Source, messenger and event identities, location and the outcome field cannot be selected as predictors. Location is a competing alignment, not an authored correct link.

The runtime considers prior observations from the same source, up to four preceding work events by action tick and the latest at any observed location. Earlier receipts must have been received strictly before the later action began. All alignments fit the same later events after the initial lag warm-up. No alignment may reuse an antecedent as independent support. For each alignment the fitter tries subsets of the supplied fields through five, starting with the constant case. It keeps all exact smallest repeat-supported tables, requiring two independent pairs for each represented group by default. Missing fields cannot be read as false. A duplicate event is counted once and conflicting retained reports cause abstention. A location fit applies only there; lag 1 can apply to the present action, older lags lack a present comparable antecedent. Every retained fit must cover every offered option and agree on every forecast before any score contribution is made. This is observational association under a shared mapping assumption, with no causal identification guarantee. A later episode missing its receipt is unavailable. A malformed observed receipt causes abstention.

Read AssociationForecast after Tick. Its status, earlier/later counts, compared consequence count, tried-table count, retained Rules, per-candidate Support and exact paired evidence include original source, optional messenger, event IDs and both observation/issue ticks. Predictions is empty on abstention. Supported predictions add a signed klep.association ExpectedBenefit in native score units. Ordinary preferences, witness and host valuations still run. Avoid double-counting a consequence. Direct Predict is also available for the same kind of menu and snapshot. Results are a description of retained experience, not a confidence probability. Missing coverage and conflicting evidence can suppress worthwhile purchases. An invisible reversal can give obsolete support.

The model scans only the newest settled entries of the normal recent ring, default 256 and at most 2,048, rather than searching archived clusters. Configure the ring accordingly (default personal memory is small). Search bounds are ten candidate fields, five per subset, eight locations, four lags, 32 eligible options and at most 16 minimum-support observations. Receipts can be public or personal and are identified by the actor who performed the original event, including oneself. The host authenticates provenance and controls receipt size and observation access. Within each query the runtime interns typed values once and reuses a bounded group table; only fitted rules and their evidence are retained in the forecast. No learned table is serialized or cached. Rebind the same model, projections and receipt definitions in a fresh character factory after reload. Default learning format and optional format 8 remain unchanged.

### Community guidance

A community can be another KLEPCharacter, with its own public experience and eligible actions for communication and silence. Members have separate KLEPCharacters and private preferences. Declare only authenticated communicating actions as issuing actions. The host runs that normal decision and pays actual communication cost when executing a communicating action. The recipient explicitly opens a bounded opportunity for that specific issuer instance, or can decline entirely. A message is addressable to exactly one live recipient and one scope. For one selected, successful issuer action the host can issue one envelope after the tick.

```csharp
community.SetCommunityGuidanceIssuer("announce");
member.OpenCommunityGuidance("job/42", community, maxAbsoluteAdjustment: .4f);
// Run community.Tick() with announce and silence eligible; pay the actual
// cost if announce executes. Only if it is selected and succeeds:
var message = community.IssueCommunityGuidance(member, "job/42",
    new KLEPCommunityAdjustment("repair", "repair.access", .2f),
    new KLEPCommunityAdjustment("haul", "haul.access", -.2f));
// Only on actual transport and reception:
var delivered = member.ReceiveCommunityGuidance(message);
var decision = member.Tick();
```

The receiver's permitted absolute sum is bounded, with at most 16 named action/Lock adjustments. Lifetime is 1 to 16 receiver decisions, including the next decision. The receiver controls which issuer and scope can influence its choices. The host defines which behaviors belong to which Locks and can drop transport, close the opportunity or skip reception. The message can be delivered only once and consumed on the next scored menu, with the receiver retaining ordinary arbitration and the ability to choose an opposing eligible action. A false Lock cannot become eligible. Only a matching action and Lock score component can receive a signed klep.community ObserverInfluence. The receiver's CommunityGuidance trace includes message provenance, status and applied adjustments. Work and receipts are recorded separately by the host. A delivered message alone does not establish benefit.

Opening a different scope invalidates earlier messages, even with the same scope name. A message cannot move to another actor, restored instance or reused pool lease. An inactive issuer is rejected. The envelope and window are ephemeral and not serialized. Hosts must open fresh opportunities after reload; do not retain old envelopes or keep actor objects alive solely for messages. This adapter is single-threaded like the existing Neuron lease. There is one pending message and one issuance per decision; multiple recipients require separate successful communications. These are deliberate limits. The host owns cost, source authority, opportunity definition, public observations and actual work. The runtime owns only choice, evidence search, scoped transport acceptance and scoring. Each actor retains personal agency. Native outcome credit with a communication cost remains available without any additional comparative community scorer.

See the bundled AssociationCommunityChecks for executable examples and the developer preview report for a continuing community trial.
