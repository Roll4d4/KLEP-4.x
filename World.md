# Asking World for a missing Capability

A World Neuron keeps validated executable knowledge for one game world. A resident or a community may ask for help and can still decline a good answer. An owned capability supplies an option. The host continues to run ordinary decisions, recheck Locks and settle physical effects.

The runtime is offline and opt-in. Use `Roll4d4.Klep.Community` and `Roll4d4.Klep.Discovery`. The developer kits include the complete [offline consumer](Checks/WorldChecks.cs). It gives a device subtraction and counting, tries all reachable local straight-line sequences for two required inputs, then asks for an ability no such sequence can implement. The in-process provider supplies a loop. The host checks the output for every input in its declared domain, a divisor from 2 to 4 and a total from the divisor through 9. It chooses whether to apply the result before touching stock. No network, model weights, real cargo or live save is involved.

## Decide locally first

Use one `KLEPNeuron` with a permanent, unique stable ID per individual or community. Supply a trusted `KLEPWorldPolicy`. Its callbacks run synchronously on the host thread. Keep them deterministic, side-effect free and non-reentrant. Bind them to the correct world on restore. Deny on missing evidence.

1. Identify the local goal, the missing ability and a meaningful revision of relevant circumstances. Keep these local. An unavailable ingredient, progression barrier, closed Lock or forbidden effect cannot justify inspiration. Model these with `KLEPGap`.
2. In `Review`, freshly inspect each permitted ordinary route. Return a `KLEPReview` with the gap, legitimacy, voluntary choice and one reason per `KLEPRoute`. Check held knowledge, objects, tools, books, peers, communities, local search and composition. Use `Solved` for **any** ordinary solution, even if expensive, unpopular or just rejected. An absent book or inaccessible peer can be `Unavailable`. Personal, search and composition must be checked to exhaustion. Skips, open questions, cutoffs and attempts alone cannot establish a gap.
3. Use actual search results. A `KLEPProcedureStop.Exhausted` establishes closure only in that domain. A limit, invalid trial or uncertain equivalence leaves the route open. Include other locally available approaches in the review. For a shelf use the ordinary `KLEPCommunityCatalogue.Available` and `Compatible` APIs with current membership and an isolated trial. A voluntary consultation may solve the problem without World.
4. Apply `Current` to each exact contract, including version, design revision, preprompt, operation grants and effects. Use `Permitted` for current individual authorization, `Roster` for current Community membership and the appropriate purpose (or `Member` for legacy hosts). `Approve` is the final local check before probing World. Enforce the designer's actual rules, eligible circumstances and frequency there. Guidance alone grants no rights. The same preprompt goes to the provider.

Only the host can establish whether a book exists, a search is complete, or someone asked voluntarily. The runtime checks the structured evidence and current policy. It cannot audit the truth of a host's declarations. For an unavailable rule return a denial, even on a cache hit.

## One current roster across Community and World

The Community observer, World and ordinary shelf can share the same `KLEPCommunityRoster`. The executable [World Community consumer](Checks/WorldCommunityChecks.cs) constructs an explicit roster for two overlapping communities and a small machine. On a roster-enabled World policy, the `Roster` property returns this live object. It replaces the older `Member` callback for community-scoped contracts. World and shelves use the Neuron's unique stable ID as the roster owner ID. Bind the exact live Neuron before joining. Roles and rights are set by the game designer at a game tick. On reload create fresh bindings for the same stable owners before restoring grants. Never use shared geography, a trade route, role labels or matching text IDs as proof of membership.

| Purpose | Required Community right in a current authorized audience |
|---|---|
| Submit an observation to Community | `Observe` and the observer's disclosure policy |
| Request and accept a World offer; discover or read an ordinary shelf | `Catalogue` |
| Receive immediate World notices; deposit local demonstrated knowledge on a shelf | `Propagate` |
| Teach a method through contact | `Teach` for each participant and the current contact policy |
| Use a held World capability or an ordinary method relying on shelf authority | `Use` |
| Disclose a shared outcome or exhausted capability gap from Community to World | `Report` and `Propagate` together, plus `MayDisclose`; observation-derived forwarding also requires `Observe` |

Every World contract still needs `Current` and `Permitted`, and requesting an offer still requires current `Review` and `Approve`. Ancestors are checked under the same purpose. Composing for a community catalogue requires catalogue and propagation rights on the result together with use and propagation rights on the parents. Rights required together must hold in one eligible community. A grant in a different membership cannot supply the missing right. Named-community contracts may list several authorized audiences; each participant independently qualifies for the particular purpose. Public and requester-only World reach keep the previous semantics and designer policy. They need no community affiliation.

Construct a roster-aware shelf using `new KLEPCommunityCatalogue(group, vocabulary, activeFor, roster)` and restore it with `KLEPCommunityCatalogue.Load(bytes, roster)`. The same topic-specific permission callbacks remain necessary. `Available` only exposes catalogue-authorized metadata. `TryRead` rechecks membership when reading a live book. Before actual use or teaching of a method that relies on this community's authority, check `CanUse` or `CanTeach` with the current tick and topic policy. A personal routine may have been learned independently or received from a freely transferable physical book. The host must track the intended source of authority at selection and settlement. Use World held capabilities for executable access that must be enforced by the runtime on every run; keep restricted World grants out of unrestricted personal routine stores and detached books.

`Ask`, `Dispatch`, `Complete`, `Decide`, `CanUse`, `TryRun`, `TryEvaluate`, `Teach` and `Compose` consult current rights for their particular purposes. One authorized member can sustain an otherwise-compatible running request when a peer leaves. The peer receives no offer. The queue passes just the exact approved prompt to the provider. An accepted program may be retained while its use right is temporarily absent. A member who holds a grant can forget independently. Restore drops accepted Community holdings if the stable owner is no longer a current authorized member of any named audience. With no roster on the policy the legacy membership callback and World checkpoint behavior continue.

## Explicit outcome and capability gap disclosure

Community forecasts help a host choose whom to consult. The host still must check real tools, willing choices, joint dependencies and actual delivery. A prediction, refusal, blocked route, uncompleted search or unsuccessful settlement alone cannot establish that a capability is missing. Keep eligibility, intent, command, execution and physical settlement distinct. A Community forecast cannot authorize a request or perform any member's work.

For a trusted host directly attesting to a shared physical settlement, call `world.ReportOutcome(communityId, reportingNeuron, eventId, topic, world.Now, successful)`. This direct admission requires current report and propagation rights at the event tick. To forward a retained observation instead, call `world.ReportOutcome(observer, reportingNeuron, eventId)`. The observer must use the same roster and hold a permitted collective `Settled` observation with an explicit `Successful` boolean. The current representative needs observation, report and propagation rights. The observer's retention and disclosure rules also govern whether the historical settlement is still available. The host must call `Advance` before reporting.

`world.ReportGap(communityId, eventId, need)` discloses a functional gap only after a fresh legitimate voluntary review establishes ordinary exhaustion and the designer approves the exact design. Requester-only or private-context gaps stay local. The named community must be an authorized audience when the contract is community-scoped. All fact admission requires explicit `KLEPWorldPolicy.MayDisclose(owner, community, fact)` approval. That callback defaults to denial and is independent of `Approve`, `Permitted` and catalogue permissions. A permitted report never creates a ticket. The requester must still choose to `Ask` under present rules.

Use one canonical, world-wide event ID for each actual physical settlement or capability gap. Choose nonpersonal topic and event names. World retains at most 512 facts, rejects repeated identities of the same kind across overlapping communities, and preserves the first authorized source community. Conflicting repeats cannot overwrite it. New admissions stop at the bound. The administrative fact list contains ID, kind, topic, settled tick, optional result truth and source community. It contains no member identity, private history, personal value, review details, commands, member scores or predicted consequences. The list belongs to the trusted host. No record is sent to the provider or offered to a member by default. Each independent Community retains its own evidence and source attribution.

Save admitted historical facts with `world.SaveCommunityFacts()` as a separate bounded companion to the World checkpoint. Restore the same world and tick first, rebind the roster and call `RestoreCommunityFacts`. The admission and duplicate identities survive departure and restore, so the same shipment cannot count twice. The companion preserves already authorized historical disclosures; future reporting uses current membership and policy. If the designer wishes to keep less historical material, that is a host retention decision. The old `world.Save()` format remains byte-compatible and includes no Community fact payload. No pending job resumes automatically.

## Contract and privacy

```csharp
var prompt = new KLEPDesignPrompt("shares", "v1", "mill.1",
    "Whole shares only. Preserve divisor. No stock operations.",
    new[] { "left", "threshold" }, new[] { "left", "units" },
    new[] { "left", "units" }, new[] { "subtract", "count" });
var contract = new KLEPContract(prompt, KLEPReach.World, KLEPVisibility.OnRequest);
var world = new KLEPWorldNeuron("valley", rules, capacity: 32,
    maxPending: 128, concurrent: 1, lifetime: 10, cooldown: 5);
world.Advance(gameTick);
var ticket = world.Ask(new KLEPNeed(actor.Neuron, "pack", circumstances, contract));
```

Use stable vocabulary names whose meanings, types and ranges are fixed by the design revision. Specify inputs, required outputs, mutable readings in `Effects`, and an operation allowlist. Supply a non-empty set of `KLEPProcedureTest` cases through `Tests` for each currently supported contract. A fresh device exposes only permitted readings, accepts or rejects each call, and mutates isolated state only. Targets are complete expected payloads. Each declared output must exist. A changed reading outside the allowed effects invalidates the trial, even if a later call would restore it. Check coverage, protected fields, real permissions and actual results in the host. Finite tests give evidence over the tested cases.

The queue compares canonical contract IDs including all those fields, version, exact rules, private context, reach, audience, visibility and dependency content IDs. A different operation grant or disclosure scope requires a separate answer. Use approved, anonymous, functional terms only. Never insert histories, raw observations, personal facts, IDs or host callbacks into shared names or text. `PrivateContext` requires requester-only reach with one owner. The host controls what even that provider is allowed to learn. Use Key History discovery separately for each authorized purpose. Passing an inspection result to another observer or a model requires its own permission.

## Dispatch without blocking play

```csharp
// At a host update, on the game thread.
world.Advance(gameTick);
var job = world.Dispatch();
if (job != null)
{
    // In-process test provider. A real transport runs separately.
    var program = provider.Propose(job.Prompt);
    world.Complete(job, program, "fixture");
}

// Later, for this ticket's requester only.
if (ticket.State == KLEPRequestState.Offered)
    world.Decide(actor.Neuron, ticket, choseToAccept);
```

`Ask` can offer a cache hit immediately. Only a miss queues. Requests arriving during an equivalent job join it. `Dispatch` rechecks need, policy and the catalogue in FIFO order and returns at most one job. Call it again up to the configured concurrency bound. Pass **only** `job.Prompt` across the boundary. Never execute generated source or give the model callbacks. Marshal the proposed interpreter data and job handle back to the game thread. `Complete(job, null, null)` settles refusal or transport failure. Every ticket has its own deadline. Advance time before handling replies. Withdraw obsolete tickets and cancel detached transport work when `IsLive` becomes false. The service limits outstanding job handles. The host controls thread scheduling, transport timeouts and cancellation of any remaining physical work.

There are no automatic retries. A rejected proposal, unresolved gap, exhausted capacity or unavailable provider leaves ordinary play intact. Revalidation applies at dispatch, completion, decision, restore and use. Counters distinguish qualified requests, catalogue probes including rechecks, hits, dispatched jobs, offers and refusals. Count actual calls in the provider and outcomes at host settlement. Counters are session diagnostics.

## Publication, ownership and use

- `Publish` is a trusted host deposit. `Immediate` permits scoped notices through `Notices`. `OnRequest` has no notice. A notice returns an ability name only. Every direct World retrieval still needs a qualifying request. `Requester` takes one owner ID, `Communities` takes an explicit set of group IDs and `World` has no audience list.
- Each decision belongs to its stable owner. A refusal suppresses the same contract under unchanged circumstances, including after reload. Use a meaningful change in circumstances, never an increment per failed attempt. `Forget` drops an accepted local grant. The World record remains. The recipient inherits no memory, valuation, usage or authority.
- `Teach` is a separate voluntary local transfer from an actual holder. Both parties need current access and `MayTeach` must authorize contact. It cannot transfer a requester-only grant. Keep restricted programs out of legacy unrestricted shelves. Ordinary books remain independent.
- `Compose` joins held contract IDs in call order. Declare the distinct parent **content IDs** from accepted offers as dependencies of the result. It checks inherited guards, rights, design, each parent and the combined program. The selected result must be on-request. A private parent can produce only a private result for the same owner. Community derivatives stay within the authorized groups. Authorship, first requesting owner and first composer are separate administrative fields. Record subsequent uses with the host's own receipts.
- `CanUse` supplies an availability check. Offer a normal executable under its ordinary Locks alongside competing actions. After selection use `TryEvaluate` on a fresh device with a trusted invariant, or `TryRun` for an exact expected target. Recheck permission and physical preconditions in the settlement transaction. For division the consumer checks nonnegative remainder smaller than the divisor and conservation before applying any debit. A failed run, refused choice and failed physical settlement are different outcomes.

## Bounds and saving

Use a monotonic nonnegative game clock. The constructor permits 1â€“4,096 catalogue entries, 1â€“4,096 outstanding tickets including undecided offers and up to that many concurrent jobs. Cooldown is per owner. The service bounds live cooldowns at 1,024 and local decisions including refusals at 1,536. A full store refuses new admissions. Names and route reasons are limited to 256 characters, preprompt and private context to 4,096 each, and each contract list to 64 distinct values. Catalogue entries share a 4 MiB budget within an 8 MiB archive. Procedure limits are described in the procedures guide.

Save `world.Save()` separately alongside the matching world and character saves. Restore with `KLEPWorldNeuron.Load(bytes, "valley", rules)`. Use the same stable owner IDs and current trusted rules. The world checkpoint includes local holdings, refusals and cooldowns. Pending work and offers are transient. Discard old handles and reestablish need on a fresh voluntary request. Restore replays definitions in dependency order. Revoked or incompatible entries and dependent holdings are omitted. Preserve an original checkpoint if changed rules are temporary. The checksum detects accidental damage. Authenticate untrusted saves separately.

The world instance, administrative catalogue, tickets, evidence, saves and native decision traces belong to the trusted host. They are not access-controlled storage against code running inside the same process. Supply only filtered views to observers.

KLEP design by Roll4d4. Implementation and checks assisted by Codex.
