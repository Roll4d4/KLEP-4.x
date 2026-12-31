# KLEP 4.3.0 runtime

# Learning from a choice and its review

Roll4d4 designed KLEP. Version 4.3.0 adds an optional personal memory in `Roll4d4.Klep.Discovery`. Give each individual a memory for each recurring decision with comparable rewards. The host owns observations, eligibility, prices, timing, execution and exploration. The memory proposes an available action, estimates how much an optional check has been worth, and learns from completed choices.

## A completed decision

A worker saw two prices, proposed buying, paid for a quote, changed to waiting and earned 6 before the fee. Another time the worker skipped the quote and earned 3 by buying. The following example records both experiences and prices the next quote.

```csharp
using Roll4d4.Klep.Discovery;

public static class ChoiceExample
{
    public static bool ReviewAgain()
    {
        var memory = new KLEPChoiceMemory();
        var menu = new[] {
            new KLEPChoiceOption("buy"),
            new KLEPChoiceOption("wait"),
            new KLEPChoiceOption("reserve", false)
        };
        var seen = new[] {
            KLEPReading.Number("offer", "coins", 14),
            KLEPReading.Number("limit", "coins", 18)
        };
        var reply = new[] { KLEPReading.Number("quote", "coins", 20) };
        memory.Learn(new KLEPChoiceRecord(seen, menu, "buy", "wait", 6,
            check: "quote", cost: 1, evidence: reply));
        memory.Learn(new KLEPChoiceRecord(seen, menu, "buy", "buy", 3));

        var forecast = memory.Predict(seen, menu);
        var review = memory.Review(seen, menu, "buy", "quote", 1);
        return review.PreferCheck;  // 6 - 3 - 1 = 2. One observation per side.
    }
}
```

Here the proposal comes from the worker's ordinary controller. To use the memory as that controller, take `forecast.Action` as the proposal. On a cold start this is null. Supply ordinary practice opportunities for both checking and skipping. After buying a check, pass the original readings plus the newly received fields to `Predict` for a revised choice. Call `Learn` once after settlement, keeping the original readings and evidence in their respective arguments. If a check confirms the proposal, enter the same action twice in that record. A skipped job has no earned outcome.

Use the available Executables from the individual's decision, including any acquired ones, and their actual eligibility. Include a visible blocked option with `available: false`. Omit invisible options. Only offer a check when it can actually run. Keep the original menu for each record. Use a separate decision if a check changes the legal menu. The ordinary controller handles eligibility and carries out the chosen action.

## Comparing unfamiliar readings

Name each reading once per record. Use stable field names, explicit units and finite numbers. `Number("offer", "coins", 14)` and `Number("limit", "coins", 18)` can be compared even when both amounts are new. For these operands `EqualTo` gives false, `Order` gives −1 and `Difference` gives −4. Use one consistent scale, for example integer cents. Counts and prices need distinct units. `Identifier("sender", "person", "14")` supports equality with another person identifier. Ordering, subtraction and incompatible comparisons return null. String keys use ordinal equality.

The learner tries equality between compatible fields, both directions of numeric order, signed differences cut at observed values, single-field tests and visible availability. It fits each performed action separately. A comparison can keep two success rates of 60% and 90% even though both groups favor success. Candidates compete by reduction in squared error. Up to `maxSplits` distinct partitions compete in a chronological replay against pooled predictions, using earlier outcomes to forecast each repeated branch. The best replay saving wins. If every split increases error, the learner uses the pooled estimate. Candidate selection uses the full retained sample, so this replay gives a ranking only. Check new predictions against later earned receipts before learning from them.

`forecast.For("buy")` exposes the selected `Comparison`, matching `Samples`, `TotalSamples` and mean `ExpectedReward`. For outcomes entirely in {0, 1}, `Probability` is the observed fraction of ones. A missing field supplies no answer to a comparison. Without a usable split the method pools the action's observations. A visible unavailable or absent action returns null from `For`. An available action with no receipts has zero samples and unknown reward. The largest observed estimate wins, with menu order breaking ties. To price a binary result in different units, use the probability with your current success and failure payoffs.

## How much is a check worth?

`Review` uses the individual's proposal, visible menu and prior readings. `EstimateCheck` omits menu comparisons. Both compare earlier purchases of this check with skips for the same initial action and horizon. Each candidate context needs both choices on each side. Differences in the observed premium determine the shortlist. Only readings supplied before checking can be used to form the current context. For example, carry an earlier visible proposal and submission into the next context as two identifier fields in the same action space. Retrieve them from `memory.Recall(0)` after checking `memory.Count`. The application controls how long these facts stay visible.

* `Samples` and `Skipped` count matching completed windows. `Changed` counts actual revisions across purchased windows, including later decisions. A confirmation can earn the same credit as a revision.
* `CheckedReward` and `SkippedReward` average actual returns across the two histories. `NetGain` subtracts the skipped average and the offered fee from the checked average. With either history missing, `Supported` is false and the zero gain is a placeholder. Skipping wins ties. A positive supported gain sets `PreferCheck`.
* For repeated use, pass `horizon: 3` on both the estimate and the record for an opening choice with two later opportunities. Supply `later: new[] { new KLEPChoiceOutcome("buy", "wait", 4), new KLEPChoiceOutcome("buy", "buy", 2) }` after the window closes. A shorter array represents unused opportunities. Include observed later pay only once in the window. Use the same window definition for skipped checks. Only the first reward trains the immediate action predictor.

Use one reward scale throughout. Record gross pay before the opening check fee and net of other costs. Debit the fee once in the host ledger. Comparing historical returns estimates an association. People can buy advice on unusually hard jobs, or earn more for reasons unrelated to advice. The memory cannot observe the reward for the action passed over, identify a causal effect, or supply missing experience.

## Bounds and replay

Defaults are 128 completed records, 16 fields including evidence per record, 16 visible options and four candidate splits per prediction. Horizon is at most capacity. The oldest record leaves first. Inputs are copied into read-only records. Save the fields of each record in `History` order and replay with `Learn` into an empty memory configured the same way. The caller owns persistence and observation order. Use `maxSplits: 0` for a pooled comparison. Search runs on demand and scans the retained rows for each candidate cut. Keep windows and menus small for frequent calls.


KLEP was created by Roll4d4. Implementation and verification assistance by OpenAI Codex. The source is provided under the included MIT license.

The runtime assembly is `Roll4d4.Klep`. Reference that assembly from the host. The runtime has no Unity engine dependency. The Unity tarball contains the runtime, its Unity assembly definition, metadata, this guide and the license. The optional developer kit contains example menu commands.

## One decision clock

Each individual owns one `KLEPCharacter`. Supply stable identifiers and register the operations that are possible in this environment. An operation declares its prerequisites and potential output Keys. Its implementation reads the selected input and reports the actual result. A Lock permits consideration. The Agent can choose an eligible alternative or abstain.

```csharp
using Roll4d4.Klep;
using Roll4d4.Klep.Core;
using Roll4d4.Klep.Discovery;
using Roll4d4.Klep.Community;

var a = new KLEPCharacter("A", enableExploration: true);
a.ConfigureRoutines(vocabulary, controls);
a.Memory.PartialRecallEnabled = true;
foreach (var operation in localExecutables)
    a.Neuron.RegisterExecutable(operation);
```

Here and below the host supplies the environment variables and callbacks. Use one character factory per compatible definition for both initial creation and restoration. Supply individual ethics, preferences and an optional guidance observer in the constructor. Default ethics are empty. A character can operate with no explicit Goal. Object capabilities enter its local menu by registering their Executables and providing their actual availability Keys.

Before a decision, publish only observations available to this individual. Stage any optional opportunities. Call `a.Tick()` once and inspect `trace.Decision.Candidates`, `SelectedExecutableId`, `Executions`, `a.Forecasts`, `a.Position` and `a.Exploration.Readings` as appropriate. Bound learners observe the same completed decision. Avoid a second Agent tick for a separate subsystem.

## Optional timing of delayed replies

By default the emotional forecast applies a remembered consequence on the next emotional step. When a one-decision action has a separate reply and no other outputs, a host can opt into a time-matched forecast. Register the delay and set the policy in the character factory used for both creation and restore.

```csharp
a.RegisterDelayedConsequence("invite", responseKey, waitTicks: 7);
a.ReplyTiming = Roll4d4.Klep.Desire.KLEPReplyTiming.Observed;
```

Supply an existing result Key, an outcome evaluator and an emotional preference. Between decisions, match the observed answer to its pending ID and call `a.TryResolveConsequence(id, payload)`. Close unanswered requests explicitly or let them expire. The timeout controls acceptance of a reply. The predictor has no access to its future delivery schedule.

* For each matching receipt, the predictor counts the decisions between issuance and observation from personal memory. It advances a private copy through delivery and that many intervening neutral decisions, then compares a neutral step with the expected impulse. Even an immediate reply follows delivery. `KLEPReplyTiming.Fixed(2)` supplies a comparison with a constant two-decision delay. Null restores the next-step policy.
* Inspect `forecast.Horizons[i]` for the observed delay, projected neutral step count and neutral position paired with `forecast.Positions[i]`. The list is empty with timing off. `forecast.Baseline` remains the next-step neutral position. Emotional benefit is computed per sample before averaging. Thus a welcome and a refusal can have different remembered times.
* The registered policy is host configuration. Personal timing evidence already survives save and restore in each retained episode. Pending invitations, unreturned calls and ordinary synchronous outcomes provide no measured reply delay. Other or compound outcomes keep the existing next-step appraisal. The forecast caps the intervening interval at 64 decisions and shares its neutral trajectory within a choice.
* A hidden change to timing, unrelated emotional impulses, other receipts and a change in what the person says can all invalidate the prediction. This model measures the individual's decision clock. Games must separately define when a decision occurs.

## Studying observations between delivery and reply

An optional diagnostic uses the same individual's retained episodes to estimate emotional position when a reply arrives. Enable observed reply timing and an emotional preference. After the candidate has a forecast on this decision, call `a.StudyReply(actionId)`. Freeze the returned study before observing any new events. A null result means there are too few comparable histories or their delays are incompatible.

```csharp
var study = a.StudyReply("invite");
var observed = new List<KLEPKeySnapshot>();
// After each intervening decision, append its own trace.Decision.KeySnapshot.
if (study != null && observed.Count <= study.Steps)
{
    var estimate = study.Predict(observed, out bool abstained);
    // Inspect study.Samples, Cues, Candidates, Rivals and OverBudget.
}
```

Use `System.Collections.Generic` for the list. Input must be a chronological prefix of this individual's observed decision snapshots. Keep test branches separate. The function cannot tell whether a host supplied future information. An empty prefix returns the historical mean. Disagreeing alternatives or unsupported observations fall back to that mean with `abstained` set. A constant estimate is a valid model. The diagnostic does not alter action selection, body state or memory.

The study needs at least four complete, matching, settled examples with the same interval of one to eight decisions. A retained input at each intermediate tick is necessary. Missing intervals are omitted. It uses up to 32 examples and 32 variable readings drawn from the existing question vocabulary, comparing the mean against every single reading and pair. Each group's prediction for a training example excludes that example. Equal errors favor fewer readings. Competing equally simple explanations remain available. Rebuild the study from local retained evidence after a reload. Run it only when needed.

The target is the emotional position recorded on receipt. Differences in starting state, the kind of reply and invisible events can all confound an association. For estimating the immediate effect of a known reply, compare the simpler `a.Forecast(impulse)` from current emotion first.

## Reviewing an established forecast

Keep one `Roll4d4.Klep.Discovery.KLEPReplyReview` for a single individual and a comparable stream of responses. Start from a completed study with `Rivals == 1`. Reuse the review across intervals. The host owns delivery, correlation and context. Do not mix individuals, listeners or unrelated decisions in one review.

```csharp
var review = new KLEPReplyReview(study, requireContrasts: true);
// For each subsequent interval, after its last observation and before the reply
var predicted = review.Predict(observed, out bool abstained);
// Once the matching consequence has settled
var result = review.Settle(a.Position);
```

Only one prediction may be pending. Supply the complete ordered interval. If the established study lacks support, `Predict` returns its prior and marks abstention. `Settle` evaluates the returned position. Use the diagnostic only where a corresponding reply can be measured. The host must keep later information out of the observations. The estimator does not consult current body state or choose an Executable.

An error exceeding the incumbent's worst leave-one-out error plus 0.00001 opens a review. Unexpected replies add one to a balance capped at 32. In-range replies remove one. Returning to zero closes the review. While open, at most 32 recent examples support an alternative using the same question vocabulary. One distinct best fit must cover every group with at least two examples and stay within the old error limit on held-out examples. With `requireContrasts`, every previously variable question must also have at least two examples of each answer. This can block revision indefinitely if variation disappears. The default is false.

Both forecasts are fixed before the answer. A rival takes over only when it predicts a later reply within the limit while the incumbent misses. `Revised` applies to the next forecast. The result concerns predictive associations. Noisy data or indistinguishable explanations can prevent revision. Inspect `Current`, `Reviewing` and `Evidence` to trace the active study and its dispute.

Review state is session-local. `SaveLearning()` retains the underlying character evidence. It does not checkpoint the incumbent, pending prediction or competing fit. Rebuilding a study from the latest history after loading can give different results from continuing an open review.

## Learning an evidence requirement

`KLEPReplyEvidence` is an optional diagnostic in `Roll4d4.Klep.Discovery`. Use the same single-stream contract as `KLEPReplyReview`. Create one instance per private experiment. Each alternative must be able to observe the same eventual outcome regardless of its own forecast. For predictions that change the game action, observing the chosen action does not reveal the outcomes of actions the character never took.

```csharp
var learner = new KLEPReplyEvidence(study);
// For each complete observation sequence, before delivering its reply
int required = learner.Required;
var forecast = learner.Predict(observed, out bool abstained);
// After settling the matching reply
var decision = learner.Settle(a.Position);
int next = learner.Required;
```

Each of 17 parallel reviews forecasts using a fixed requirement. The minimum counts examples of **each answer to every previously variable question** before accepting a replacement. The 32-example cap allows 0 through 16. The original review is 0 and the cautious version is 2. The learner has an additional review of its own. It uses the selected minimum to test its own replacement and never borrows another review's belief.

The initial tie starts at 0. Before each forecast the minimum with the lowest cumulative Euclidean prediction error wins. On a tie keep the previous winner if possible, otherwise use the lowest tied minimum. `BestCount` reports ties. `Comparisons` counts earlier replies on which at least two fixed predictions differed. Read `Loss` before a prediction and `LastErrors` after settlement. Both are live read-only views. Copy the values for historical traces. A change to `Required` can influence only a future adoption opportunity. It cannot undo the mistake that produced the score.

`ResetScores()` clears the record of comparison errors, count and tie preference between replies. All studies, including outstanding reviews, survive. The comparison belongs to the session and is outside the learning save. It uses more memory and computation than a single review. Synchronized fits using the same recent observations are shared only within one individual's settlement. No scores travel between individuals.

## Optional structural inquiry

```csharp
var view = a.InspectProblem(entryId, currentId, requestedId, budget: 32);
var problem = a.BindProblem(entryId, currentId, requestedId,
    controls, openTrial, openLive, observeKey,
    budget: 32, imagination: true, catalogue: true);
a.Neuron.AddKey(currentKey, lifetime: KLEPKeyLifetime.Persistent);
var trace = a.Tick();
```

The entry and requested Key IDs scope the search. The current ID names a single changing state. The host supplies its actual Key occurrence separately. The read-only inspection is optional. Binding performs a fresh inspection and can be done once per bound current ID on a given character. Use distinct, stable state IDs, port IDs and typed field names. Supply `fixedKeys` for context that remains true throughout the projection. Bind only a local interface the individual actually has.

* `controls` lists `KLEPFragmentPort` identifiers. Signed calls use −1 or +1 and unsigned calls use zero.
* `openTrial(int sample)` returns a fresh isolated `IKLEPFragmentWorld`. Reopening a sample must reproduce its initial state. The host's `Observe()` returns properties. `Invoke(port, argument)` applies a permitted operation and reports acceptance.
* `openLive()` supplies a real endpoint only when the learned Executable wins. `observeKey(world)` returns the observed state ID after any step, including failure. The host owns transaction boundaries. A failed program may already have made primitive calls.
* The partial advisers inspect declared Solo transitions with one changing Key plus fixed context. They retain short prefixes and tails. They cannot guarantee feasibility under arbitrary payloads, simultaneous prerequisites or hidden side effects. Reinspect when declarations change. A bound inquiry is a snapshot.
* `problem.Inquiry` is absent without paired evidence of a break or a compatible remembered program. The host never specifies the missing output to the learner. The learner tests up to 192 probes with prefixes up to five calls. Imagination currently extrapolates a measured integer change. A draft needs three fresh confirmations, then a real successful use. Only the live outcome emits the new state. The ordinary Agent selects each operation.

### Alternative ways to find and fill a gap

Both options below are off by default. Configure the binding once for the relevant current Key.

```csharp
var limits = new KLEPSearchLimits(KLEPFragmentSearch.Genetic,
    seed: 17, instructions: 360000, calls: 32768);
var probe = a.BindProblem(entryId, currentId, requestedId,
    controls, openTrial, openLive, observeKey, catalogue: true,
    construction: limits, allowExhaustedFallback: true);
```

* `allowExhaustedFallback` also works on `InspectProblem`. If the ordinary two-join test has no candidate, both advisers must have finished searching the disconnected sides and agreed on the open ends. Inspect `UsedExhaustedFallback`. An apparent gap is a reason to investigate. It cannot establish that a working transition exists.
* Omit `construction` for the original trace search. `ExactTrace` meters that search. `Independent` samples new instruction sequences. `Genetic` also mutates and recombines selected sequences. These last two share the same generator, learned model, fitness and trimming. They can reach a measured endpoint by a different sequence of calls. No external service or generated C# is involved.
* The model replays measured transitions. It can extrapolate a fixed change to one integer field after observing the same change from at least two states for a control and argument. It may be wrong about hidden state, activation conditions or boundaries. The `imagination` flag on the binding controls projections during probing. Endpoint search has its own model even with probe projections off.
* A candidate uses only ports from successful traces, reads comparable fields, and may loop. The search favors endpoint matches across observed cases, rewards consistent single-field errors during refinement, and breaks ties with completion, calls and code length. Drafts must match all tested final fields and survive applicable model challenges. Intermediate effects are possible. Enforce any side-effect restrictions in both trial and live hosts.
* `probe.Inquiry?.Work` reports cumulative construction counts, including corrections. `LastDraftSource` records sampling, mutation or crossover before optional trimming. Fitness does not grant permission to act. A program still needs fresh trials and a successful selected use for retention. Only the verified program can be saved for reuse. The host need not run synthesis to reuse it.
* The two caps count interpreted instructions and attempted Invoke instructions across construction passes. Defaults for a supplied limits object are 90,000 and 8,192. The cost of generating programs, fitting the model and sorting candidates is additional. A search is synchronous. Measure frame time before deploying it. Track `Probes`, `DeviceCalls` (including prefix replay), `VerificationCalls` and live effects separately. The interpreter still enforces 36 stored instructions, 512 steps and 32 calls per invocation.

### Letting the Agent choose a search

Pass `construction: new KLEPSearchLimits(KLEPFragmentSearch.Learned, seed, 360000, 32768)` to `BindProblem` on a character with exploration enabled. Vary the seed across problems if you want to counterbalance ties and vary genetic sampling. Keep `Exploration.UncertaintyEnabled` on for the default attraction. Other preferences and eligible work may also influence the Agent.

Once the first three successful traces are available, two Executables can compete under equivalent Locks. The Agent can choose metered trace search or genetic search. Both inherit the same desire to explain the gap. The same selected method owns any corrections, with one cumulative budget. The Agent gets one search result after verified live use or terminal failure. A cancelled draft, an unsolved probe before selection and reuse of a saved program give neither method another result.

* `problem.Inquiry?.SearchChoice` exposes the quoted context, both Executable IDs and both methods' previous results. The quote is made when evidence first permits construction. Compare the scores on the first construction decision. `Selected` stays empty until a method runs. `Work` is created on selection in learned mode. `Success` remains empty until settlement.
* `KLEPSearchRecall.TraceShape` groups the three traces by the sequence of equal-value group sizes per type and numbers of changed fields at each step. It sorts the examples and includes the work limits. The short displayed ID abbreviates a full digest. Different mechanisms can produce identical patterns. The host must keep tasks comparable. Names, literal readings and seed do not label the context.
* Each individual retains up to 64 paid searches across contexts. Under the default trace comparison each subsequent outcome in a matching context discounts an older one by 0.85. Base relevance is `(1 + weighted successes) / (1 + weighted attempts + weighted work)`. The one free optimistic success and work definition are authored. Neither method has an initial advantage in the score.
* Work is the larger of two fractions, instruction dispatches over the instruction cap and simulated calls over the call cap, plus post-selection device calls divided by 192. The last term includes correction probes, replay, fresh verification and the first live attempt. The denominator is a scale anchored to the inquiry's probe limit. A work value above one is possible. This proxy omits elapsed time, memory allocation and work before the choice.
* For controls, pass the optional `recall` argument to `KLEPSearchLimits`. `Pooled` combines all patterns with equal limits. `None` neither reads nor writes search history. `SuccessOnly` uses the same pattern history but omits work from relevance. Fixed search strategies leave the selection history alone.

Use `UnbindProblem(currentId)` between decisions to remove the inquiry's operations and local device bindings. Remove any associated host Keys and object capabilities separately. Verified crossings remain personal. Rebinding a known origin with compatible controls favors reuse. Assign distinct stable origins to genuinely different interfaces.

### Keeping consistent failures and reacting to new trouble

```csharp
var search = new KLEPSearchLimits(KLEPFragmentSearch.Learned, seed,
    instructions: 360000, calls: 32768, recall: KLEPSearchRecall.Heat);
```

Pass these limits to `BindProblem` as `construction`. The default runtime strategy remains unchanged. These two optional modes reuse the same personal history, matching pattern and limits.

* `Adaptive` estimates how quickly each method's success changes. A change is a flip between success and failure on two paid uses of that method. The rate is the number of changes divided by one plus the span of comparable problems between the first and last use. An outcome with `age` newer comparable results receives weight `(1 - rate)^age`. Consistent failures retain their weight while held in the 64-result history. Alternating results can reflect random search variation as well as a changing environment.
* `Heat` adds pressure to investigate an alternative after problems the chosen search failed to solve. Every retained search result cools both methods on every pattern by the character's memory cooling rate, normally 0.25. A failure adds one to the alternative's heat on its own pattern, capped at ten. Through heat one the multiplier stays at one. Higher heat multiplies base relevance by `1 + (heat - 1) / heat`, at most 1.9. This changes the uncertainty contribution. Eligibility and attribution stay intact. A successful run adds no heat, even if expensive.

Read `ChangeRate`, `Heat`, `HeatMultiplier`, `BaseRelevance` and `Relevance` on `SearchChoice.Trace` and `SearchChoice.Genetic`. In adaptive mode the heat can still be inspected while the multiplier stays at one. Both estimates are reconstructed from settled search receipts, including after loading. Repeated scoring and individual probes cannot add heat. A method that quietly becomes useful again can remain untried while the alternative keeps working.

### Watching another individual synthesize a program

Use `Learned` search with `Adaptive` or `Heat` recall on the observer. Give the two characters distinct stable IDs and independent devices. When the host can show B the search method, the problem pattern and the live result, call this between decisions while A is still present.

```csharp
if (inContact && demonstrationVisible)
    bProblem.Inquiry?.TryObserveSearch(aProblem.Inquiry, methodVisible);
```

The host owns contact, visibility and timing. Call after A has verified and used the newly assembled program and before B has gathered its first three successful examples. B may continue after A leaves. A previously retained program, a draft, a failure or an unknown method supplies no evidence here. This API is separate from sharing the program itself.

A true return stages one comparison for this inquiry. It requires a common origin, the same ordered controls and a possible landing. B must independently reach that landing and match the full trace pattern and work limits. A supplies no instructions, device state, personal credit or change to eligibility. A matching `SearchChoice.ObservedMethod` may still have zero influence.

For each method on the same pattern, B counts how often a personal success was followed by another success the next time it tried that method. The counts pool across the two methods. The observed method's `Inference` is `SupportingRepeats / (1 + RepeatExamples)`. Prior failed attempts and their costs keep the fraction `1 - Inference` of their usual weight for the first quote. Past successes, raw counts, heat and change rates are untouched. Compare `RelevanceWithoutSighting` and `Relevance` to isolate the effect while keeping heat. Only B's own settled result updates the history. Pending sightings expire with the inquiry and are outside the checkpoint.

This rule assumes repeatability across devices is informative across individuals and methods. A matching pattern can hide a difference in the actual conditions. The observer can make a costly mistake.

### Learning whose demonstrations transfer

The two-argument call keeps the demonstrator anonymous. To let the observer recognize individuals, opt in at each visible encounter.

```csharp
if (inContact && demonstrationVisible)
    bProblem.Inquiry?.TryObserveSearch(aProblem.Inquiry, methodVisible, sourceVisible: recognized);
```

Use a stable, distinct `Neuron.StableId` for each individual, including after reload. The observer needs to see both the method and its successful result. The source ID supplies no rating. A matching, identifiable example exposes `SearchChoice.ObservedSource`. The observer compares only its own earlier trials of this individual's examples with the same search method, trace pattern and limits.

* Everyone starts at `PooledInference`, the observer's existing repeatability estimate. For a new demonstration, the observed method's discount becomes `(PooledInference + SourceWins) / (1 + SourceTrials)`. This gives the pooled estimate as much weight as one trial.
* A source trial counts when the observer picks the demonstrated method and settles its own search. A successful live use counts as a win. A terminal failure counts as a miss. Choosing another method leaves this demonstration untested. Repeated scoring, abandoned searches, demonstrations by themselves and hidden identities give no source credit.
* These totals reflect the observer's last 64 settled search receipts. They estimate how often the observer reproduced a result. They do not measure honesty, establish causation or transfer instructions. Selecting which examples to try can bias the sample. The character may rarely revisit an individual whose examples have failed.

### When personal track records become outdated

Use `KLEPSearchRecall.HeatWithSourceAging` instead of `Heat` on a learned search to try a different weighting of identifiable demonstrations. The previous behavior remains available. Both modes read the same bounded receipts and use the same evidence for heat, eligibility, search costs and change rates of the engines themselves.

* On the current pattern and demonstrated method, compare each attributed trial with the previous paid trial after watching that same individual. Count a change when success becomes failure or failure becomes success. Alternating between reliable and unreliable individuals produces no changes by itself.
* Pool the number of changes and pairs across individuals. `SourceChangeRate` is changes divided by one plus pairs. This assumes that evidence of instability for one individual can make older judgments about others less reliable on that method and pattern. It grants nobody a success.
* In the optional mode, a trial with `age` newer settled searches on the pattern receives weight `(1 - SourceChangeRate)^age`. Both engines count toward age. With no observed contradictions all weights stay at one. Unpaid opportunities and elapsed frames have no effect. The estimate is `(PooledInference + WeightedSourceWins) / (1 + SourceWeight)`. Raw trial and win counts stay available on the quote.
* To isolate identity, compare the observed method's relevance with `SearchChoice.AnonymousRelevance`. It keeps the sighting and prior history and removes only the identity on this one choice. `RelevanceWithoutSighting` removes the entire sighting. The Agent can have other reasons for its choice.

The observer receives no signal about a change in conditions. A surprise can weaken past evidence without requiring an equal number of opposite results. If the observer never tests an example again, it may never observe a contradiction. A noisy outcome can also age an otherwise useful history. The discount is recomputed at each quote from the last 64 settled searches. Both raw and weighted estimates are local to the observer. No extra save format or external service is required.

### Reviewing the effect of reputation

Select `KLEPSearchRecall.HeatWithSourceReview` on a learned search to enable source aging plus a check of the observer's own forecasts. The default stays unchanged. With a matched, identifiable demonstration, inspect `SearchChoice.Review`. Otherwise it is null.

* The observer keeps a pair of estimates from before its decision. One uses the demonstrator's history and one uses `PooledInference`. Both predict whether the demonstrated method will work for the observer. Only trying that method and obtaining a personal result saves the pair. An untried method gains no evidence.
* For the same method and pattern across demonstrators, sum each estimate's squared errors on earlier tests where the estimates differed. `AnonymousWeight` is the named estimate's share of the total error. It starts at zero. These estimates are heuristics and the observer samples its own preferred cases.
* `Blocked` means the method loses by name and wins anonymously, strictly on search relevance. For this case only, `DecisionRelevance` moves that fraction of the distance from `Relevance` toward `AnonymousRelevance`. Other scores stay unchanged. The Agent still arbitrates with the full set of eligible Executables. Check its actual decision separately.

This is an authored way to challenge a negative reputation. It cannot identify a silent change from a sighting alone. A strong early record can keep the weight too low to uncover contradictory evidence. Hosts should measure the cost of unnecessary tests under stable conditions as well as the payoff after changes.

## Evidence and competing investigations

Use `KLEPAttentionLearner` on the same character to build questions over a stream of Boolean outcomes. Call `Stage` with the available input before the character tick. The host discloses the answer only when the sampling Executable runs.

Use `KLEPInquiryPortfolio` to price other competing measurements. Install each method once. Supply its ordinary Locks and receipt lifetime. For each current revision, pass `method.Evidence.Weights(revision, originalRevision)` to `Quote`. After a selected measurement, `portfolio.Record(informative, revision)` updates that method. Credit actual later savings once across contributing findings and retire them when their relevance ends. Use `KLEPInquiryAnalogy` to count comparable uses by this individual and appraise a local sighting. The host defines comparable subjects, visible alternatives and the revision clock. The observed change rate and local support determine the weighting. The analogy itself supplies no measured outcome.

## Programs, contact and local choice

Use `a.Routines` for compatible interpreted programs. When catalogue admission succeeds, a learned program has a content ID in `problem.Inquiry.RoutineId`. Catalogue membership grants no action on another individual. Components share a vocabulary version. Hosts should use different versions for incompatible semantics and enforce local port permissions on every call.

* `KLEPRoutineOption.InstallShare` supplies a potential handoff to a specific individual. The host checks pairwise contact at staging and at transfer. The sender keeps its copy.
* `InstallComposition` permits one existing program and additional unsigned controls in a bounded search. The host supplies an isolated device and a desired payload. Search runs only after selection. Inspect `Composition.UsedRoutine` and `CreatedId`. The interpreter bounds a portable program to 36 instructions and 32 primitive calls.
* `InstallUse` previews the local recipe on an independent device and checks a local acceptance predicate. The winning action must pass again on the live device. Keep preview and acceptance callbacks free of effects on the live environment.

Each installation returns an option. Call `option.Stage()` only when the opportunity exists, before the same character tick as other actions. Inspect `option.Succeeded` afterward. No global skill catalogue, transport, native code generation or external model is required.

## Saving

Call `SaveLearning()` between completed decisions. Restore with `KLEPCharacter.LoadLearning(bytes, createFresh)`. The factory supplies the compatible character configuration, delayed consequence registrations and routine vocabulary. Rebind endpoints and republish real current Keys. Loading alone performs no action.

Learning saves include personal evidence held in memory, delayed receipts, emotion, reinforcement, Key Manager experience, confirmed live programs and configured private catalogues.

Two opt-ins also preserve learned scheduling and evidence.

* When constructing `KLEPPlanner`, supply a stable `learningId` such as `"routes.1"` to retain preference, comparison phase and the random schedule. This uses a restartable random sequence. Unversioned planners keep their previous sequence and restart on load. Supply the same settings, seed, callback definitions and factories on restore. Change the ID when custom search semantics change.
* After installing the inquiry methods, call `portfolio.EnableEvidencePersistence("observations.1", ("group", analogy))`. Register every comparison group with a stable local ID. Recreate the portfolio, methods, vocabulary and groups in the fresh factory. This saves observation history, change-rate statistics and comparison evidence. Settle open portfolio findings before saving. A sighting can survive as unverified evidence. Restage current Keys and quotes after reload.

With settled search results (`a.SearchReceipts > 0`), format 7 records optional forecast pairs on attributed trials. Format 6 applies if any source is identified but no pairs remain. Each attributed result stores a SHA-256 digest of the source's stable ID. Forecasts and attribution expire with the associated search results, within 64 settled searches. Older results without recorded forecasts contribute no comparison. Histories without attribution use format 5. Without search results either planner or evidence persistence uses format 4. Otherwise the writer keeps format 2 or 3. Earlier checkpoints remain readable. Restore with compatible learning modules. Current world state, callbacks, in-progress searches, attention drafts and partially evaluated populations stay outside the checkpoint. The game remains responsible for the world and for the timing of legal opportunities.

## Using signed valuation, passive guidance and recall

All three are optional. The normal decision clock, request path, catalogue and learning formats stay in place. Register callbacks on the game thread between ticks. Callbacks should be read-only, deterministic for a given input and free of exceptions. A thrown callback can interrupt a tick after the Neuron has advanced. Restore a known complete checkpoint after such a fault. Avoid scheduling work, changing Keys or ticking a character inside a callback.

### Giving a consequence a value

A scout can expect the bridge to be slower than the track. If the scout is allowed to cross, that delay can count against the bridge. The game's estimate needs an explanation and a finite value in the same units as the ordinary scores.

```csharp
person.SetActionValuation((keys, action) =>
    action == "bridge" && scoutExpectsDelay
        ? new KLEPActionValue(-2f, "My last crossing cost two extra turns")
        : null);
```

The host supplies this estimate and the evidence behind it. The runtime calls the function once for each eligible scored Solo after normal preferences. Returning null leaves one score alone. A signed value appears under `host.action-value` in `ScoreEvaluation.Components`. It can change the winner or lead to abstention. Keep totals finite and take care to count a consequence only once if you already price a routine preview. Calling the setter again replaces the function. `person.SetActionValuation(null)` removes it.

### Offering help before the Agent asks

```csharp
person.Agent.SetPassiveGuidance("scout", "1", 1.5f, proposal =>
    scoutHasReport && proposal.Decision.SelectedExecutableId == "bridge"
        ? "track"
        : null);
```

A guidance request takes priority even when the ordinary observer declines or is absent. On a quiet proposal the callback can name one current Solo or return null. An unknown, unscored or locked target receives no influence. KLEP binds the positive increment to that registration, its Locks, current evidence and cycle. Normal arbitration chooses the result. This feature requires the executable confidence mode used by `KLEPCharacter`.

Compare `trace.ProvisionalExecutableId` with `trace.Decision.SelectedExecutableId`. Inspect `trace.Decision.GuidanceAdvice` for the application, scores and `passive.scout` source. `WasObserverConsulted` and `PreparedGuidanceAdvice` refer to requested help. A passive signal can affect a score while the winner stays the same. This callback supplies an intervention policy. KLEP makes no inference that the scout is accurate or that the time is right to intervene. Use `person.Agent.ClearPassiveGuidance()` to disable it.

### Reusing personal observations

`KLEPRoutineRecall` in `Roll4d4.Klep.Community` searches the character's recent and archived episodes. The host decodes observed steps into `KLEPTransitionReceipt` values, specifies permitted controls and opens a disposable trial. Each control uses argument zero. The latest decoded action at each origin for each control supersedes older evidence, including when it failed. The query proposes one bounded route and checks its entry and every step on the trial device. A contradiction ends the query. Different state IDs must capture every difference that matters.

```csharp
var route = new KLEPRoutineRecall(person, origin, destination, allowedControls,
    readReceipt, openIsolatedTrial, readState, maxSteps: 4,
    visitBudget: 32, memoryBudget: 256);
if (route.Program != null && person.Routines.TryRemember(route.Program, out var id))
    log(id);
```

Configure the catalogue before admission. Inspect `Reason` on failure and `EvidenceTicks` for provenance. Retention is a separate host decision. Only stage live use through an eligible opportunity with its own local checks. The game must ensure that a trial cannot affect the live device.

### Restoring a character

Use the same definition factory on creation and load. Bind valuation, passive guidance and any world readers again. The callbacks and the host's own facts stay outside the learning bytes. Save current game state separately, including transient inputs needed on the next decision. Loading a routine restores the program. The host still binds devices and supplies opportunities. No new format is required by these additions.

## Reuse Neuron storage in a population

Use a `KLEPNeuronPool` when many individuals take short turns and only a few need to act at once. Keep one pool per world on the game thread. Capacity is the maximum number of simultaneous leases. Leave room for participants in the same exchange, active encounters and nested previews. The pool refuses a duplicate active ID or a full pool. It never evicts a character.

Each rental creates a fresh public Neuron with a permanent ID, a fresh local Key store, and a fresh Character and Agent when you call `CreateCharacter`. Seven internal collections for registrations, removals, runtimes and run counters are cleared and reused. The pool owns no persistent NPC knowledge. The host saves learning by stable ID, rebuilds compatible actions and reconnects the world.

```csharp
using System;
using System.Collections.Generic;
using Roll4d4.Klep;

var pool = new KLEPNeuronPool(capacity: 5);
var learning = new Dictionary<string, byte[]>(StringComparer.Ordinal);

void OneTurn(string id, Action<KLEPCharacter> configure, Action<KLEPCharacter> observe)
{
    using var lease = pool.Rent(id);
    KLEPCharacter NewWorker()
    {
        var worker = lease.CreateCharacter();
        configure(worker);
        return worker;
    }

    var person = learning.TryGetValue(id, out var bytes)
        ? KLEPCharacter.LoadLearning(bytes, NewWorker)
        : NewWorker();
    observe(person);
    person.Tick();
    learning[id] = person.SaveLearning();
}
```

The example assumes synchronous actions and an accepted turn. `configure` registers fresh actions and any versioned vocabulary, policies and delayed consequence handlers. `observe` supplies local Keys for this turn. Restore host facts, inventories, source records and world state independently. Keep the same lease until a running action finishes. Use an ordinary persistent character for a global Key store or for an actor whose live state should stay resident.

- **Commit only accepted changes.** For a preview, open an isolated world, discard the lease and leave the existing learning bytes untouched. For a real transaction, publish the new bytes with the matching world state. Returning a lease performs no save, rollback or settlement.
- **Keep leases exclusive.** Use `CreateCharacter` once per lease, including in a load factory. Dispose even if configuration or loading failed. If a callback or running Solo or Tandem prevents disposal, keep the lease and finish that work before retrying. Never dispose while executing a callback. Use a separate lease for each participant.
- **Keep private state private.** Supply fresh stateful callbacks and memory per owner. Release all host references to the retired character. Old IDs and traces still describe the previous individual. Attempts to tick, register, save or transfer active Keys through a returned handle are rejected. A stale handle cannot become the next occupant.
- **Measure the whole turn.** `CreatedCount` and `ReuseCount` track storage reservations, including unused rentals. `ActiveCount` tracks outstanding leases. Collection capacity can remain at its peak. Loading, rebuilding actions, deciding and saving still allocate. Compare identical restored decisions in the target host before relying on performance gains.

## Lived experience (optional)

`Roll4d4.Klep.KLEPLivedExperience` provides read-only queries over the individual's retained completed outcomes. `Completed(memory, actionId)` returns the native episodes, excluding unsettled consequences. `Heat(memory, clock, group)` replays the selected clock in observation order, cooling all groups at each included episode and warming the selected group using native memory math. Return null from the grouping function to cool without warming. Use a stable semantic group across executable renamings. The clock contains distinct retained personal episodes and can include delayed settlements at their actual observation time. Menu exposures and internal deliberations should be excluded. The clock is bounded by native memory retention.

`OutcomeImpulse(episode)` reads the recorded outcome appraisal. Supply completed outcomes containing that appraisal (including a neutral appraisal). `Enjoyment(person, preference, assessment, episodes, heat)` uses native forecast, recall and benefit math. Supply an emotional-only preference (with no `SatisfactionAfter` callback), its assessment, personal completed samples with recorded outcome appraisal, and heat between 0 and 10. Its result exposes `Benefit`, `Baseline`, `Impulses`, `Positions`, `Heat`, `Satiation` and `Total`. Heat diminishes positive contribution by H/10. Negative contribution is preserved. These queries do not change learning bytes or create an automatic motive.

For a host that has recorded several real activity outcomes, prepare a quote before the next decision.

```csharp
using System.Linq;
using Roll4d4.Klep;

// person, activityIds, ActivityGroup, emotionalPreference and assessment
// are supplied by your character factory and current game context.
var episodes = activityIds.Distinct().SelectMany(id =>
    KLEPLivedExperience.Completed(person.Memory, id)).ToArray();
var heat = KLEPLivedExperience.Heat(person.Memory, episodes, ActivityGroup);
var forecast = KLEPLivedExperience.Enjoyment(person, emotionalPreference,
    assessment, episodes.Where(e => ActivityGroup(e) == "hammer"),
    heat.TryGetValue("hammer", out var h) ? h : 0f);
person.SetActionValuation((keys, action) => action == hammerId
    ? new KLEPActionValue(forecast.Total, "remembered activity enjoyment")
    : null);
```

Refresh quotes at relevant decisions. Combine all intended host estimates in the single valuation callback, accounting for any existing native contribution to avoid pricing enjoyment twice. Register the same definitions, ethical appraisal, callbacks, routine vocabulary and world readers in the creation and load factory. Use fresh personal episode references after reload. The standalone consumer in `Checks/Program.cs` exercises actual completion, semantic grouping, cooling, pending and settled outcomes, negative appraisal, save/load and rental isolation.

The game decides what constitutes elapsed lived experience, which actions can be offered, how to appraise true outcomes, how social encounters take place, when a program is admitted or withdrawn, and how to value restoration, investigation and work. Existing `KLEPInquiryPortfolio`, `RegisterDelayedConsequence`, `TryResolveConsequence`, `SetActionValuation`, routine composition and recall APIs can support those policies. A cooler activity does not thereby regain lost competence. The same private learning bytes support the query without an additional persisted field.

## Context and personal reply history in 4.2.0

This is a local engineering preview. Existing characters keep their 4.0.0 behavior and save layout unless the host explicitly configures the new archive. Neither feature below needs adaptive C11 (`KLEPReplyEvidence`). Use one version of the runtime per host.

### Learning when an action is useful

A delayed outcome can change a later choice when the individual can recognize a relevant observation. The 4.0.0 runtime already supports this. The developer kits now include a runnable `Checks/ContextChecks.cs` example.

1. Give each activity a stable ID and a factual outcome that the individual can actually observe. Register delayed consequences for comparable options. Define what the outcome means to this actor through a preference. The host owns this design decision.
2. Enable `person.Memory.PartialRecallEnabled`. Present visible readings through Keys. Use Locks for ability and permission. A missing reading differs from a negative reading.
3. After the choice, resolve the selected activity's pending consequence with the later observed result. Close an unknown result without assigning failure. Never feed an unchosen outcome to the person.
4. Inspect `person.Forecasts`, including the source, predictors and observed outcomes. A changed forecast can leave the winner unchanged. The example varies an incidental light, the informative meter, the worker's history and the competing wage separately.

The example supplies group completion as a motive and a common action identity across opportunities. It tests an association. Inferring a physical cause or assigning blame would require additional evidence.

### Reusing a displaced explanation

Use a reply archive for one series of comparable observed paths and subsequent emotional positions. The character factory opts in once. Include a version in the stream name and change it if the readings or response semantics change.

```csharp
var archive = person.ConfigureReplyArchive("crossing.v1", 1, 8, "signal", "lamp");
// path contains one visible KLEPKeySnapshot here. Context is a KLEPKeyPayload.
// Quoting before choice is read-only. The host defines the valuation scale.
var quote = archive.Quote(path, context);
person.SetActionValuation((keys, id) =>
    id == "cross" && !quote.Abstained
        ? new KLEPActionValue(quote.Position.X, "Personal crossing forecast")
        : null);
var decision = person.Tick().Decision;
// After the chosen action commits, before observing its reply:
if (decision.SelectedExecutableId == "cross" &&
    decision.Executions.Any(e => e.ExecutableStableId == "cross" &&
                                 e.State == KLEPExecutableState.Succeeded))
{
    var ticket = archive.Begin(path, context);
    // At actual receipt use archive.Settle(ticket, measuredPosition).
    // If no observation will arrive, use archive.Cancel(ticket).
}
```

The fragment assumes an already registered one-tick action with a later reply, a fresh quote each decision and a host that retains the ticket until settlement. For multi-tick work, wait for the corresponding execution to commit. Include `System.Linq` for `Any`. `SetActionValuation` replaces the host callback. Combine any existing host estimates there. A quote never changes a Lock, installs a motive or executes an action. The archive trusts the caller to supply this individual's own observations. `Checks/ArchiveChecks.cs` is the complete in-memory consumer. `ContextChecks.Together` restores both kinds of learning to the same worker after another worker has used its Neuron slot.

- Supply a complete path of 1 to 8 snapshots. During initial fitting the archive abstains. It attempts a fit on a rolling window of 4 to 32 observed replies, as configured. A unique supported model becomes current.
- To start from earlier character learning, use the stable action ID as the stream ID. After the character has evaluated that action, call `TryStartFromMemory()` on its empty archive. This uses the character's own recalled completed reply intervals, up to 32. It returns false if there is no matching forecast or the evidence lacks the required length, sample count or unique support. Otherwise it initializes the current fit. A later displacement is still required before the archive can retrieve anything.
- Ordinary fixed review requires two examples of each answer to previously variable readings, plus independent validation of a replacement. An adopted replacement displaces the current explanation into one previous slot. Each displacement clears the evidence about the old pair. Model IDs are local to this character and stream. Zero means absent.
- Supply one to eight distinct named Boolean readings in a separate context payload. The archive compares both forecasts on measured replies. It retains up to 64 recent comparisons with a complete context, two usable predictions and an error difference greater than 0.00001.
- A single field and polarity must separate the winners perfectly with at least two observations of each value. Missing or ill-typed context, tied fields, conflicting evidence and an unavailable older forecast leave the current model in use. If the current forecast is also unavailable, check `Abstained` and omit its contribution. A conflicting comparison can disable retrieval until the bounded window supports a unique rule again.
- Quoting the older explanation leaves the current review intact. Settlement always reviews the current explanation against the measured reply. The optional adaptive coverage diagnostic, fading and automatic search for evidence are outside this module. This is bounded personal retention. Earlier displaced models can be evicted.

### Saves and leases

Use the same factory with the same character ID, stream, path length, initial window and field names on load. Settle or cancel the one outstanding ticket before saving. Foreign, stale and duplicate tickets are rejected. Save between decisions before returning the lease. Disposal discards unsaved state, including any pending ticket. An old handle cannot make new predictions after release.

Unconfigured saves retain their original layout. A configured character writes learning format 8, including training observations, both fits when available, unresolved review evidence and the ordered comparison window. The fit is reconstructed deterministically from its saved observations without live feedback. A 4.0.0 learning record can initialize a fresh empty archive. **4.0.0 cannot read format 8.** Evaluate the preview with isolated data before enabling it in any persistent host.

Keep observation paths small. Each frame has a 4,096-unit budget using UTF-8 byte counts for Key and field names and text, plus eight per Key and ten per field. The existing 64 MiB whole-save limit also applies. Stored records contain observed scoped payloads and measured positions. They carry no executable code, live Key authority or permission to read another actor's experience.

Design by Roll4d4. Implementation, examples and verification assisted by OpenAI Codex.

# Combining acquired routines

A character can try several personally held routines alongside unsigned primitive controls. The host specifies the candidate IDs, target observation, controls and budgets. Search decides which routines to use, in what order and how often. A primitive alone may solve the task.

```csharp
// Each call to fresh returns a new, isolated device at the same starting state.
var proposal = KLEPRoutineComposition.Compose(person, new[] { firstId, secondId },
    fresh, target, controls, maxSteps: 8, probeBudget: 512, instructionBudget: 4096);

if (proposal.Program != null &&
    person.Routines.TryRemember(proposal.Program, out var id))
{
    Console.WriteLine(id + " used " + string.Join(", ", proposal.UsedRoutineIds));
}
```

Use `Roll4d4.Klep.Community` for the composition API. Configure routine memory on each character. A missing ID blocks the entire request before trials. The host must expose all relevant state, enforce authority on every primitive invocation and keep observations repeatable. Listing a routine grants no new device permissions.

For a selectable action, call `KLEPRoutineOption.InstallMultiComposition(person, actionId, ids, attraction, fresh, target, controls, maxSteps)` once. Call `Stage()` before a decision when the opportunity exists. Staging checks possession. Selection rechecks possession, searches and attempts admission under the personal catalogue’s capacity and acceptance rules. Inspect `Succeeded`, `CreatedId` and `Composition` after the decision. Existing single-routine APIs remain available.

## What to check

- Check `Program` for a verified proposal and `Reason` on failure. An outer route can solve the task yet fail expansion. Search stops at the first route, so a failed expansion leaves other routes unresolved.
- `Search.Calls` lists the outer sequence including repeated uses. `UsedRoutineIds` records distinct contributors in first-use order after replay. It establishes use only. To test necessity, withhold each parent in turn.
- A probe tries a route on a fresh device. `Search.Checks` counts primitive attempts during exploration, including repeated prefixes. The instruction budget limits construction. Independent replay is additional work. Search considers up to 12 outer calls. The portable result permits at most 36 instructions, 256 protected fields and the smaller of `maxSteps` or 32 primitive calls.
- The child contains primitive instructions and inherits the combined protection of the routines it used. Replay checks the start, every primitive call, arguments and intermediate observations against a fresh run. Protection applies across the entire child. Save and share it like any other routine. Parent IDs belong to the search report and are absent from the saved program.

`CompositionChecks.Run()` gives two teachers different two-step routines. Their recipient needs both to solve a four-step task with no extra controls. A later recipient can execute the saved child alone. The test also checks missing parents, budget exhaustion, unused parents and transient protection violations.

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

# Community books and catalogues

KLEP 4.2.0 adds an optional data object, `KLEPRoutineBook`, and a bounded per-community store, `KLEPCommunityCatalogue`. Both live in `Roll4d4.Klep.Community`. Personal learning, scoring, exploration, teaching and saving a character work as before. Existing characters require no migration.

A book holds one portable interpreted routine with its versioned vocabulary, content ID, community, topic, first depositor and personal tick, time of first deposit and time of most recent recorded success. A person who reads a book obtains a separate program. They get no personal trial, success, preference, rest of the author's memory or permission to bypass their own Locks.

## Example

Configure routines on both characters as usual. The host supplies authoritative membership, topic, time and content compatibility. One shelf may serve several related jobs. Keep a separate shelf for each community, including overlapping ones. The actor's presence in one never grants access to another.

```csharp
using Roll4d4.Klep;
using Roll4d4.Klep.Community;
using System;
using System.Linq;

// The host owns and saves this object. Here time is in game days.
var shelf = new KLEPCommunityCatalogue("mill", worker.Routines.Vocabulary, 16, 64);
bool Access(string actor, string site, string topic) =>
    site == "mill" && topic == "repair" && IsPresentMember(actor, site);

// After an actual successful job, while the program is still held.
if (committedSuccess)
    shelf.TryRecord(worker, "repair", routineId, day, Access);

var offer = shelf.Available(reader, "repair", day, includeStored: true, permits: Access)
    .FirstOrDefault(b => !reader.Routines.TryGet(b.Id, out _));
// Let the reader choose whether to consult. Recheck at the time of reading.
if (offer != null && choseConsult)
    shelf.TryRead(offer, reader, day, true, Access);

byte[] saved = shelf.Save();
var restored = KLEPCommunityCatalogue.Load(saved);
```

The active view includes an entry while `0 <= now - LastUsed < ActiveFor`. The combined view also includes older records. Both sort most recent first, then ordinal content ID. Querying and reading do not extend the active interval. A further host-confirmed success with that topic and ID refreshes the same entry while preserving the first deposit. A community can issue its own recording decision through an ordinary chooser, or the host can record automatically. Keep these attributions distinct.

For a physical book independent of a shelf, save the authorized book with `offer.Save()`, restore with `KLEPRoutineBook.Load(bytes)` and use `book.TryRead(reader, possessionCheck)`. That callback must verify possession or other current object access. Use the shelf's own `TryRead` for a shelf offer. An offer from another shelf, a refreshed entry or a previous load will fail this identity check. Re-query after loading. Both reads enforce vocabulary, acceptance, capacity and duplicate checks. The host can additionally call `book.Compatible(validate)` to check the program on a detached device. Never validate on live resources.

## Host responsibilities

- Use one monotonically advancing clock per catalogue. Simultaneous successes can share a timestamp. Do not use personal ticks as a shared clock. Policy callbacks receive the actor ID, community ID and topic. Keep them pure, and limit all changes to the host's transaction. Import into a staged reader and publish it only on commit.
- Treat the object, its serialized bytes and the administrative `Records` list as private host data. Only expose authorized options. The interpreter validates structure and a checksum detects damaged storage. Authenticate untrusted inputs separately. Revalidate host topics, membership, capacity and device-specific program rules after loading.
- Store 1 to 4,096 entries, 64 by default. A separate 8 MiB serialization ceiling applies. A full shelf refuses new entries without evicting old ones. Existing entries can still refresh. A rejection never undoes the completed job. Rebind host rules after restore. The catalogue is saved separately from any character.
- Changing availability can leave the winning action unchanged. Keep records of offers, consulted books, actual transfers, trials, outcomes and repeats separately.

Roll4d4 originated KLEP and proposed object-carried executable knowledge and active and stored community catalogues. Codex assisted with implementation and validation.

# Learning and attention in KLEP 4.2.0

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

## Comparing contexts

`Roll4d4.Klep.Memory.KLEPContextComparison` compares constant, single-field and paired-field explanations of an individual's recent observations. Use it for exact relationships such as a repeatable binary result or run length. The host names the local input Key and candidate fields and supplies the current visible payload. A fit uses typed equality, so integer 1 and text "1" remain distinct.

```csharp
var result = KLEPContextComparison.Read(person.Memory, board.Id, current,
    new[] { "surface", "material", "colour" },
    e => e.Action == "repair"
        ? (e.State == KLEPExecutableState.Succeeded ? 1d : 0d)
        : (double?)null,
    minimumSupport: 2, window: KLEPContextWindow.ConsistentRecent);
```

Use a pure decoder of settled work. Return null to omit unrelated actions. Each selected episode must carry exactly one local occurrence of the requested Key. `All` requires consistency across all selected observations. `ConsistentRecent` keeps every explanation tied for the longest consistent suffix in settlement order. Earlier contradictions stay in personal memory.

Inspect `Fits` for the fields, matching support and prediction of each explanation. `Estimate` is null unless all surviving explanations have enough matching observations and agree. `Status` distinguishes missing evidence, invalid evidence, capacity, conflict, thin support and disagreement. `Observations`, `Retained` and `OldestRetainedTick` show how much of the record the comparison used.

### How many uses remain?

When a local marker changes at each new run, use completed runs to estimate total length in decisions. Here the host has tracked how many decisions have already elapsed in the current run.

```csharp
var duration = KLEPContextComparison.Duration(person.Memory, board.Id, current,
    new[] { "surface", "material" }, "batch", minimumSupport: 2,
    window: KLEPContextWindow.All);
if (duration.Estimate is double length)
{
    double uses = Math.Max(0, length - elapsed - 1);
    var quote = KLEPOpportunityValue.Inspection(p, q, gain, cost, futureUses: uses);
    // Compare quote.Gross to the alternative when cost is the forgone return.
}
```

Pass the next visible input before acting. A changed marker closes the preceding run. The helper assumes tick one starts a run, omits a truncated oldest run and excludes the open run. It requires a continuous settled record, immediate observations and stable cues within each marker. Missing decisions and delayed results invalidate this duration estimate.

Both methods accept one to ten distinct cues, names and text values up to 256 characters, and a recent ring containing at most 2,048 episodes. They use no archive, change no scores and require no additional save data. The host chooses support, evidence scope, time convention and response to abstention. A consistent explanation can still fail when conditions change.

## Pricing an opportunity

`Roll4d4.Klep.KLEPOpportunityValue` reads retained work or calculates a price from explicit estimates. Each call is optional and leaves the individual unchanged. Use the same units as the candidate scores.

### Does seeing an output make a later choice more valuable?

For C21, compare the best observed response for each distinct output with the best single response across all outputs. Both averages use the individual's observed output frequencies. Here the host values a success at one unit and a failure at minus one.

```csharp
var quote = KLEPOpportunityValue.FromMemory(person.Memory, "inspect",
    e => e.State == KLEPExecutableState.Succeeded ? 1d : -1d,
    minimumBestSupport: 3);
person.SetActionValuation((keys, id) =>
    id == "inspect" ? quote.AsActionValue() : null);
```

Compute a fresh quote between decisions. The callback adds only the premium to an eligible candidate. Clear it with `SetActionValuation(null)` or combine it with other estimates in one callback. Rebind callbacks after loading.

Inspect `Evidence` for the producer, actual next response and its assigned value. The recent ring must contain adjacent, settled episodes. A successful producer's single local output must be the next decision's sole Key, matching source, issue tick and full payload. The estimate abstains for missing pairs, no contrast, untried combinations, conflicting returns or insufficient observations of a best response per output. A supported zero premium is possible. This historical comparison assumes the responses remain available. A host should withhold it when the context no longer fits.

For separate earlier and later receipts as in C19, use the existing `SetAssociationValuation` and `AssociationForecast` for lagged evidence. Avoid paying twice for the same consequence.

### Is another attempt worth its cost?

`Inspection(p, q, gain, cost, futureUses)` assumes success opens later attempts. Use an estimate of current success for `p` and success **after success** for `q`. A retained trial summary exposes `ExpectedSuccess` and `RepeatProbability` for this purpose. Check support before relying on either estimate.

* `Immediate` is `p * gain`. `Future` is `p * futureUses * max(0, q * gain - cost)`.
* `Gross` adds these two terms. Compare it to the forgone wage or use `Net` if that cost has yet to be charged. Charge today's cost once.
* The default assumes one later use. Pass zero for a final opportunity. For C23 the host can use `Math.Max(0, estimatedLength - elapsed - 1)` from prior experience. The helper supplies no duration forecast.

### How much should the last result matter?

For C28 and C29, `Repeatability(memory, action, elapsed, interval, minimumSupport)` counts agreement after both successes and failures. The host maps adjacent, completed trials of the same action to the observed interval, returning null for unrelated pairs. Use only past evidence from comparable work. The fit compares one pooled rate with a split after each distinct interval, requiring support on both sides. A smaller squared error wins. Ties favor pooling, then the earliest cut. Inspect `SplitAfter`, `Pairs`, `Support` and `Matches`. A null `Probability` means too little evidence.

By default the comparison uses execution success. For delayed pay, supply the optional `outcome` decoder. A delivered request can succeed while the eventual payment is zero. Decode the payment itself, returning null for missing evidence. Both episodes must be adjacent in the ring and in personal ticks, with the first outcome known before the second choice.

`Receipt(p, match, gain, laterAlternative)` prices one subsequent choice. Its symmetric model estimates `gain * match` after success and `gain * (1 - match)` after failure. The fixed policy compares the later alternative with the weighted mean of those same two branches. This generalizes the balanced case in the study where the mean is half the gain. `Premium` is zero when the same action is best either way. Use the corresponding `AfterSuccess` or `AfterFailure` only after the actual outcome arrives. The calculation changes no stored receipt and issues no payment.

All projections, support requirements, prices and offered alternatives are host policy. These helpers require no new save format and do not infer hidden outcomes, search for contextual fields or schedule future work.

## Keep a relationship after its receipts leave recent memory

`Roll4d4.Klep.Memory.KLEPRetainedAssociation` retains one individual's learned grouping for one task. Keep one instance per owner and scope. The host supplies the trial flag, interprets observed outcomes and chooses whether the estimate should influence a bid.

After a decision with `SetAssociationValuation`, use the current `AssociationForecast`. Each observation and consequence needs a unique event ID, the owner's stable ID as `source` and no intermediary. The smallest supported fits must agree on the fields and the same pairs of receipts, including a lag-one fit. The selected fields must include the Boolean trial flag. The remaining fields are the context. Two otherwise interchangeable cues cause retention to abstain even when today's predictions agree.

### Seed from settled observations

This example uses a receipt channel where a positive result means success on an attempted trial. Use the host's actual outcome mapping. For each pair use the original opportunity tick. Keep only a completely seeded fit.

```csharp
var forecast = worker.AssociationForecast;
if (KLEPRetainedAssociation.TryCreate(worker, "task.v1", forecast, "trial", out var fit))
{
    var rule = forecast.Rules.First(r => r.Lag == 1);
    foreach (var e in rule.Evidence)
    {
        e.EarlierFields.TryGetBoolean("trial", out bool tried);
        bool? success = tried ? e.Result > 0 : (bool?)null;
        if (!fit.TryObserve(worker, e.EarlierTick, e.EarlierFields, success))
            throw new InvalidOperationException("Cannot seed this task.");
    }
}
```

`TryCreate` starts empty. To include earlier settled work omitted by the search window, replay one complete chronological stream instead. Submit each later opportunity once, between decisions. The tick is the deduplication key. Keep pending attempts outside the fit until settled. A passed opportunity requires a false trial flag and a null result. An attempted failure requires a true trial flag and a false result.

### Read before bidding

Call `fit.TryRead(worker, fields, out var summary)` with the learned cues, preserving their types. The trial flag may be omitted. A new context starts at 0.5 with zero trials. Each attempt averages the previous estimate with 1 for success or 0 for failure. A pass leaves `ExpectedSuccess` unchanged and increments `Skipped`. A trial resets that count. `RepeatProbability` is `(1 + RepeatWins) / (2 + RepeatPairs)` for attempts immediately following a success in this context. A pass breaks that sequence. Check support before acting. No bid, drift, timer or Planner intervention is automatic.

### Boundaries

Contexts default to 32 with a maximum of 256. Text values and names are limited to 256 UTF-16 code units. A full fit rejects new contexts and keeps existing ones. Invalid observations and duplicate, out-of-order or future ticks return false. The host is responsible for accurate receipts and for keeping tasks separate.

Store `fit.Save()` beside the same `worker.SaveLearning()` checkpoint. Restore learning first, then call `KLEPRetainedAssociation.Load(worker, "task.v1", bytes)`. The separate data checks owner, scope, learning digest, bounds and checksum. It stores grouping, support count, earning tick and summaries. Keep any required raw evidence separately. Never accept externally supplied saves on the strength of a checksum.

C30 tested changing outcomes under a fixed grouping. C22 and RetainedAssociation also found that old relationships could mislead. When the grouping itself becomes obsolete, call `Deactivate()` between decisions and earn a fresh fit. Retirement persists across reload. The host decides when to retire a fit.

# Recent practice and advice

`KLEPPracticeEvidence.Read` summarizes receipts in one chooser's recent memory. A successful execution can still earn a negative result. A partner's observed technique is a separate count. Seeing it grants no executable or permission.

## Record only what reached the chooser

Reserve a scoped Key exclusively for delayed receipts. Register it for the relevant actions with `RegisterDelayedConsequence`, including in the restore factory. After the chosen action, resolve its ticket with `TryResolveConsequence` when a result arrives. Use `TryCloseConsequence` for an unanswered ticket. Include a partner's practice only when the chooser actually witnessed it.

The reader checks the final added output, source action, Key ID and scope. The save format has no independent receipt tag. An ordinary action emitting that same Key can impersonate a receipt. Keep the Key out of ordinary outputs.

## Value an offer

This example uses an integer payment flag and an optional observation of a partner turning a workpiece. Read once before scoring. The example owns the character's action valuation callback.

```csharp
var evidence = KLEPPracticeEvidence.Read(worker.Memory, receipt.Id,
    result: p => p.TryGetInteger("paid", out long paid)
        ? (paid == 1 ? 1f : -1f) : (float?)null,
    observed: p => p.TryGetInteger("sawTurn", out long seen) && seen == 1 ? "turn" : null,
    recentLimit: 2, observedLimit: 24, scope: receipt.Scope);

worker.SetActionValuation((_, id) =>
{
    float own = evidence.WeightedTotal(id, 3, 1) / 10f;
    float partner = evidence.ObservedCount == 0 ? 0f
        : .2f * evidence.Observed(id) / evidence.ObservedCount;
    return new KLEPActionValue(own + partner, $"Practice {own}, observed {partner}");
});
try { worker.Tick(); }
finally { worker.SetActionValuation(null); }
```

The newest paid-work result has weight three. The preceding result has weight one, even when it belongs to a different action. Use pure decoders. Returning `null` excludes a record from that stream. Zero records a neutral result. Filter by topic or place in each decoder as needed.

## Let silence compete

Offer silence, mild advice and strong advice as ordinary actions. Set their costs in the menu. Give each a receipt for the outcome the issuer could observe, including after silence. Restrict `SetCommunityGuidanceIssuer` to speaking actions. For a matching context, use `perActionLimit: 8` and value each option with `evidence.Estimate(id, priorValue: 0, priorWeight: 1)`. This gives `Total(id) / (Count(id) + 1)`. A positive prior would be an explicit host assumption.

Only after a speaking action succeeds can the issuer send an adjustment through an open community guidance window. The recipient's Locks and choice still apply. A favorable subsequent report does not establish that the message caused the result.

All limits default to the available ring. Personal results use settlement order across actions before the per-action cap. Observations have their own limit. Rebuild the snapshot after new receipts or a restore. No snapshot or callback is serialized.

The implementation draws on C42Crossing for paid work, C37OpenTowns for personal observation and C35TwoWay for advice. The sample combines these ideas with illustrative host weights. The frozen studies retain their original scoring rules.

## Give the Planner its own evidence

`KLEPPlannerAttention` budgets the optional passive Planner callback on a single character. The Agent keeps its own confidence, known here as the Janitor's confidence. Requested guidance keeps priority and can bypass passive planning entirely. No new Planner is installed by constructing this object.

### One policy per decision

Create a gate between decisions, for example `var gate = new KLEPPlannerAttention(worker, "yard.v1", threshold: .1);`. The initial expected loss defaults to .5. Retain the gate across opportunities in that scope. These settings reproduce the attention calculation used in the Planner watch study. Adjust the scale to the game.

When a settled outcome can judge the **pre-advice proposal**, supply its normalized loss in [0, 1]. The gate updates its estimate to `(2 * old + loss) / 3`. The full callback runs only when that estimate exceeds the threshold and the Agent considers passive advice. At or below the threshold, the gate calls the optional cheaper callback or stays silent. These callbacks are read-only. They return an eligible Solo ID to suggest or null to abstain. KLEP applies its existing one-turn polish and eligibility checks. A suggestion can lose.

For example, given a retained `fit` in the same scope and the current visible `fields`, bind the following between decisions. `project` is the host's existing read-only planning function of type `Func<KLEPAgentTickTrace, string>`. The cheaper option makes a fresh estimate only when needed.

```csharp
gate.SetPassiveGuidance("yard", "1", .30f, project, proposal =>
{
    if (proposal.Decision.SelectedExecutableId != "pass") return null;
    if (!gate.TryPriceRetry(fit, fields, retentionPerPass: .95,
            gainOnSuccess: 1, attemptCost: .4, retry: out var retry)) return null;
    return retry.WorthRetrying ? "inspect" : null;
});
```

`TryPriceRetry` uses `.5 + (ExpectedSuccess - .5) * retentionPerPass ^ Skipped`, where ^ denotes exponentiation. Skips count comparable opportunities since the last attempt. The stored estimate stays intact. The call abstains on unseen or retired contexts. `WorthRetrying` requires strictly positive net value. The retry helper defaults to zero future uses. Pass `futureUses: 1` for a single possible repeat priced using the retained estimate of success after success. The C30 comparison also worked with zero future uses. This calculation cannot reveal a hidden recovery.

### Settle after observation

Suppose a paid inspection reveals whether freight was there. The fee is .4 and a load earns one extra unit. Keep the original tick and `trace.ProvisionalExecutableId` until the receipt settles. In this two-action menu a correct proposal costs zero. An unnecessary inspection costs .4. Passing when a load could have been collected costs .6. If the board remained hidden, there is no label.

```csharp
double? loss = null;
if (freightSeen.HasValue && (original == "inspect" || original == "pass"))
{
    bool proposedCheck = original == "inspect";
    loss = proposedCheck == freightSeen.Value ? 0 : proposedCheck ? .4 : .6;
}
if (!gate.TryObserve(opportunityTick, loss))
    throw new InvalidOperationException("Invalid opportunity order.");
```

Here `freightSeen` is a nullable Boolean. Record one observation per opportunity in increasing personal tick order. A null observation closes that tick without changing loss or sample count. Wait for unresolved payments. Never score an unavailable alternative as an error. Update the retained association separately with the actual attempt or pass. The gate tracks the quality of original proposals. The retained summary tracks the yield of actual trials.

Use `worker.Agent.ClearPassiveGuidance()` when leaving the menu. Installing a new passive policy replaces the previous one. Save `gate.Save()` beside the matching character learning record. Restore with `KLEPPlannerAttention.Load(worker, "yard.v1", bytes)`, then rebind callbacks. See `Checks/PlannerAttentionChecks.cs` in the developer kits for a complete, compiled example with an unaided replay and a locked action.

# Key History

A private world record follows the physical Key. One observer can recognize an old spare, another can mistake a copy for it, and the current holder can know nothing about either. Use `KLEPKeyHistory` in `Roll4d4.Klep.Core` on the trusted host. The companion is optional. Ordinary Keys and existing learning saves need no conversion.

## Start and settle

Create one history per world. Give each independent world a stable ID. Choose a subject budget and the number of recent events to retain per subject. The following example assumes two new spare Keys and an otherwise empty character. Use the host's own tick and settlement sequence in a running game.

```csharp
using System.Linq;
using Roll4d4.Klep;
using Roll4d4.Klep.Core;

var world = new KLEPKeyHistory("valley", capacity: 512, window: 16);
var person = new KLEPCharacter("caretaker");
var spare = new KLEPKeyDefinition(new KLEPKeyId("front"), "Spare",
    defaultLifetime: KLEPKeyLifetime.Persistent);
world.SetTime(100);
person.Neuron.AddKey(spare);
var issued = person.Neuron.AddKey(spare);
var keys = person.Tick().Decision.KeySnapshot.FindAll(spare.Id);
var second = keys.Single(f => f.OccurrenceId == issued.OccurrenceId);
var other = keys.Single(f => f.OccurrenceId != issued.OccurrenceId);
long firstId = world.Start(person.Neuron, other);
long secondId = world.Start(person.Neuron, second, knownOrigin: "east forge");

// A host latch confirmed the second spare was turned and did not fit.
world.SetTime(105);
if (!world.ConfirmUse(person.Neuron, second, 1, "front latch", false))
    throw new System.InvalidOperationException("Unsettled use");
var privateRecord = world.Inspect(secondId);
```

- Start once on the **activated** persistent fact after creation. Passing a known origin dates creation and first acquisition at the current world time. Omitting it marks an unknown past, suitable for legacy inventory. A transient sensory Key stays outside this ledger.
- Keep the world and subject number in the host inventory slot. `SubjectOf` looks up the current exact fact. It rejects historical snapshots reconstructed from learning, other stores and stale references. Looking again adds nothing.
- Record a use only after physical settlement and before the next replacement or removal commits, or before staging a transfer. Supply a positive strictly increasing receipt per subject, a short action or result description and the actual success flag. A failed attempt counts. Check the returned Boolean. Use `LastUseReceipt` to resume numbering after reload. A Key carried in a pocket, an eligible candidate and a selected intent supply no such evidence.
- Update `SetTime` before each relevant boundary. Use a shared nondecreasing world clock in units of your choice. Use `null` for an unknown date. An undated event preserves the last known clock bound. `Age` is available only with dated creation and a current date.

## Follow the object

| Host operation | Committed history |
|---|---|
| `ReplaceKey` or an Executable's `Replace` | Keep the subject. Capture exact `Before` and `After` occurrences on publication, even for several identical replacements in reverse order. A series of staged edits to one item produces one committed change. Cancelled or rejected output yields no rewrite. |
| `GiveKey`, `TakeKey` or `TradeKeys` | Move each tracked subject. The receipt holds the two occurrence IDs and the receiving holder. The original acquisition and retained tail stay with the item. |
| `CopyKey` | Reserve a new subject on successful staging. At destination activation, begin a separate record with `CopiedFrom` and an empty recent history. |
| Remove, or replace with a one-cycle fact | Retire the physical record. `Holder` becomes null. Keep it for later discovery or explicitly release it with `ForgetRemoved`. A newly created duplicate starts independently. |

Use the normal `KLEPKeyExchange` result to check staging. Finish **both** Local boundaries before attempting further use, movement or saving. Delivery and departure can commit in either order. Until both are published the host view retains the old custody. A recipient-first handoff cannot be used through this ledger while pending. The host still coordinates physical availability and any between-store interactions during that interval. Copy requires only recipient activation. Retain each participating Neuron through settlement. Global persistent Keys can be tracked through a Neuron sharing that store. The global store holds the Key and the acting Neuron supplies the use. Ordinary exchanges remain Local only.

No history hooks infer participation from an action name or a snapshot. Replacement receipts track continuity. Store any game-specific inscription details needed for reconstruction in host inventory. Neither transferring a subject nor displaying its past teaches an Executable or opens a Lock. Always check current access and the actual object again at settlement.

## Decide what can be learned

`Inspect` is private. Give `Discover` a trusted designer projection for **one observer and one purpose**. Capture current permissions, proximity, time and available witnesses in the policy. Return only approved fields. A missing policy, missing subject or empty result returns null. The following policy reveals only a retained latch result during inspection.

```csharp
var report = world.Discover(secondId, "caretaker", "inspect", (who, purpose, record) =>
{
    if (who != "caretaker" || purpose != "inspect") return null;
    var attempt = record.Recent.LastOrDefault(e =>
        e.Kind == KLEPKeyEventKind.Use && e.Detail == "front latch");
    if (attempt == null) return null;
    return new KLEPKeyPayload(new System.Collections.Generic.Dictionary<string, KLEPKeyValue>
    {
        ["opened"] = attempt.Success.Value
    });
});
if (report != null)
{
    person.Neuron.KeyManager.RegisterModule("inspection",
        new KLEPProperty("reading", "opened", "result", KLEPKeyValueKind.Boolean));
    person.Neuron.KeyManager.Record("inspection", "spare in hand", null, null, report, true);
}
```

Register each module once per character. Supply a local subject label based on permitted observations. Personal recognition and recall can use visible marks. Reapply disclosure policy independently for memory, decision inputs, teaching, a shared summary and any World or Runtime Designer request. Retelling can remain forbidden after inspection. Missing history leaves the observer without evidence. Never encode private IDs, gap counts, timestamps or hidden dates in payloads, source IDs, action names, option order, deduplication keys or prompt text. Ordinary transfers carry public payloads and source IDs unchanged. Keep private details out of those fields from creation. The host controls in-process access to the ledger and the projections.

## Save, load and limits

1. At a settled boundary save `world.Save()`, inventory with world and subject per slot, and each person's own `SaveLearning()` as one consistent checkpoint. Save before releasing any Neuron lease. Keep unrelated personal companion data with its owner. Do not serialize a history into a person's learning.
2. Create a fresh world with `KLEPKeyHistory.Load("valley", bytes)`. Restore personal learning separately. Reissue inventory via normal host operations, and associate each saved slot with its own activated fact using the returned staged occurrence. Call `world.Rebind(slotSubject, holder.Neuron, activated)` for every live slot. Keep the same holder, scope, type and typed payload. Occurrence numbers may change. Retired records need no binding.
3. Reject the checkpoint on any false return, mismatch or damaged required record. Two indistinguishable slots require the host's confirmed subject mapping. A payload checksum alone cannot distinguish twins. A host may verify a fully rebound snapshot by calling `Save()` again before play resumes. The checksum detects accidental damage. Protect private saves and authenticate untrusted inputs in the host.

Capacity and window are positive. Their product including each pinned origin, `capacity * (window + 1)`, is capped at 32,768 event slots. The bounded tail reports `Omitted` after eviction. IDs and event descriptions accept up to 256 UTF-8 bytes. Save size is limited to 64 MiB. Capacity includes retired records and pending copies. Starting over capacity fails, and a tracked copy without room or a transfer between different attached histories fails preparation before mutation. Use unique stable holder IDs and one ledger per world for a store's lifetime. Explicitly settle and release retired subjects to recover space. Subject numbers are never reissued in a world.

See `Checks/KeyHistoryChecks.cs` for runnable examples of handoffs, an indistinguishable copy, saved private and personal state, and decisions after a door is removed. With the test designer's training examples, the authorized reading changes the value of keeping a spare. No universal attachment value is assigned.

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

# Bounded local procedure construction

A person with the right controls may still need to find a working order. `KLEPProcedureSearch` tries unsigned sequences on isolated devices and returns a portable `KLEPAssembledProgram` through an owner-bound record. Search creates no live action, memory, authority or success receipt. Existing discovery and composition entry points keep their behavior.

[ProcedureChecks.cs](Checks/ProcedureChecks.cs) is a complete offline consumer. One case discovers seven calls for a bench with five different useful controls. A second uses all 18 available sequence positions on two different inputs. A third validates a comparison loop on 32 inputs.

## Search before asking for inspiration

Use `Roll4d4.Klep.Discovery` and `Roll4d4.Klep.Core`. In the bench example, `Bench` implements `IKLEPFragmentWorld`. `State(step, size)` builds the entire expected payload, including a Boolean `intact`. A rejected operation returns false. Each invocation must enforce its own current permissions. The example sizes below belong to this fixture.

```csharp
var grants = new Dictionary<string, string> {
    ["turn"] = "turn.1", ["fold"] = "fold.1", ["seal"] = "seal.1",
    ["open"] = "open.1", ["push"] = "push.1"
};
var test = new KLEPProcedureTest(() => new Bench(), State(7, 7), "intact", "size");
var domain = new KLEPProcedureDomain("Sia", "seal.1", "rev.1", grants, new[] { test });
var search = new KLEPProcedureSearch(domain, maxSteps: 12, maxStates: 64,
    maxTransitions: 200, maxCalls: 2000, mergeEquivalentStates: true);
```

Supply a fresh isolated device on **every** factory call. It must start from the same input for that case and expose only permitted facts. Keep reads pure. Keep trials deterministic, small and synchronous. A host callback that throws propagates a host failure. A device returning false declares a rejected edge. If permission or evidence is unknown, withhold the trial or report a missing device. Never translate an interrupted trial into evidence of impossibility.

The search expands shorter prefixes first and compares control names in ordinal order. Each edge replays its prefix and compares every observation. The finished sequence must work on every test. The interpreter then repeats it on fresh devices and verifies the complete traces. By default, distinct prefixes remain distinct. Opt into state merging only when equal typed observations in all cases guarantee identical future permissions and effects. A hidden latch that later changes behavior breaks this condition.

| Stop | Interpretation |
|---|---|
| `Found` | A replayed local candidate exists. Its cost, low score or refusal cannot justify a World lookup. |
| `AlreadySatisfied` | Every starting observation already matches the target. |
| `Exhausted` | All reachable prefixes or equivalent states closed under **these** controls and tests. Other ordinary routes and the reason for the gap still need review. |
| `NoControls` | No controls were supplied. Check the grant and any progression or Lock restrictions locally. |
| `InvalidTrial` or any `*Limit` | Inconclusive. No candidate and no evidence of exhaustion. |

A finite sequence search covers only its own grammar. A loop, alternative composition, available book, tool or permitted teacher may still solve the need. Successful local search needs no World access. A closed Lock, missing resources or deliberate prohibition stays local even after a complete search.

`States` counts admitted nodes including the root. `Transitions` counts attempted extensions. `DeviceCalls` counts individual attempted invocations, including prefix replays and `ValidationCalls`. A depth frontier with unexamined extensions yields `DepthLimit`. The caller sets all four budgets. Hard ceilings are 18 sequence calls, 65,536 stored case observations across nodes, one million transitions and one million device calls. Keep device cost, payload sizes and any work inside a composite control bounded separately.

## Keep, reload and use

The host chooses whether to keep a successful result. `search.Result.Save()` produces a separate checksummed record for the local composer. Retain it privately, with a host limit on the number of records. Store stable owner IDs unique in the save's world. A grant maps an operation to a versioned implementation or dependency ID. Change the ID when the underlying operation or dependency changes. Before offering it again, reconstruct the current domain from trusted local inputs.

```csharp
var record = KLEPProcedureRecord.Load(bytes, currentDomain);
if (record.TryOpen(currentDomain, out var code))
{
    // Offer the verified option to this owner under the usual Locks and valuation.
}
```

The record keeps the owner, contract, design revision, ordered calls, protected fields and actual dependencies. A changed unrelated grant is harmless. A foreign owner, incompatible version, missing dependency, changed guard set or failed replay rejects the load with `InvalidDataException`. `TryOpen` checks again and returns false on a stale scope or failed replay. The checksum detects corruption. Keep the save under host control.

For a shareable local procedure the consumer demonstrates admission to ordinary routine memory followed by `KLEPRoutineOption.InstallUse`, staging and a real character decision. Keep restricted records and descendants in the applicable private capability store. Generic routine memory and books do not carry these sharing limits. Every live invocation still needs current authority and a host transaction that can reject or roll back failure. Record only settled physical outcomes.

## Validate an outside proposal

`KLEPProcedure.FromCalls` accepts a sequence of port names. `FromInstructions` checks the existing portable grammar for a typed instruction list. Neither accepts arbitrary host code. A comparison loop can adapt to the observed input.

```csharp
var count = KLEPProcedure.FromInstructions(
    (KLEPChunk.Bind, "advance", 0), (KLEPChunk.Invoke, null, 0),
    (KLEPChunk.Observe, null, 0), (KLEPChunk.Read, "step", 0),
    (KLEPChunk.Read, "size", 1), (KLEPChunk.Compare, null, 0),
    (KLEPChunk.Repeat, "lt", 0));
bool passed = KLEPProcedure.Validate(count, new[] { "advance" }, cases);
```

The interpreter permits at most 36 encoded instructions, 512 executed instructions and 32 device calls. The procedure validator accepts 1–256 distinct unsigned controls and 1–256 trusted test cases. A test gives a fresh factory, the exact typed target and optional field names that must keep their expected values at entry and after **each** operation. Search cases share the same guard names. A final repair cannot conceal intermediate damage. Check the actual input and any additional effect restrictions on the device itself, including at use time. Validation covers supplied cases only. For a finite contract, exercise every allowed input where feasible and refuse out-of-domain inputs at the point of use.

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

# Consumer regressions for preview.8

These are finite engineering checks against the package's public API. They exercise the five regression families requested for the Community and World consolidation. The C35 case uses the known JointLocks calendar and the original resident choice process. The remaining checks use small consumer fixtures derived from the named studies. Earlier protocols, reported failures, event records and grades are preserved.

Run `dotnet run --project Checks/Checks.csproj -c Release` from the C# kit. Companion sources in the Unity kit use the same runtime API. The release build also compiles the consumers with the installed Unity compiler and runs them on the installed Mono runtime. See the release verification record for the final assembled-kit results.

## C8. Acquisition, retention and later use

[LearningRegressionChecks.cs](Checks/LearningRegressionChecks.cs) runs a small host with a learned loom procedure. A teacher uses the procedure and chooses whether to give a lesson. The recipient can decline, be denied a copy, accept one, and choose stock work while retaining the copied method. The recipient reloads and subsequently uses the procedure on two distinct encounters, separated by an intervening stock choice. After local loss the recipient reconstructs the same content and uses it on a third encounter. The test checks native choice, actual dispatch, physical execution, settlement, chronology, independent routine storage and separate host lineage.

Observed check result: one denied lesson, a retained but declined use, two later successful uses after reload, exact local rediscovery and a third successful use. The host chose the menus, bids, work orders, contact policy and loss event. The native runtime selects, synthesizes, copies, retains, reloads and executes the routine. The earlier integrated C8 study (`Tools/C8V4Integrated`, closeout in `Release/V4.0.0/C8-closeout-2026-12-18.md`) established bounded composition and local recovery. Its stronger ordered later-encounter criterion failed in 0/24 worlds in each naming direction. This smaller controlled API example leaves that historical criterion and verdict unchanged.

## C23. Recovery can lose money

[EconomicRegressionChecks.cs](Checks/EconomicRegressionChecks.cs) charges the 4-cent pressing fee on every physical attempt. Sorting yields 36 cents. Pressing pays 100 cents on success and zero on failure. Host-supplied probabilities and one expected future use enter `KLEPOpportunityValue.Inspection`. This makes the selected retry attractive despite a negative single-attempt expected margin. The native chooser encounters four failures, four safe shifts, a paid recovery and a subsequent paid reuse. The closure twin shares the same choices and receipts through all pre-recovery shifts. Later work is selected using the actual preceding press state; the closed twin sorts.

The actual account is 320 cents on the repaired path versus 360 from always sorting, for a loss of 40. Continued closure earns 160, for a loss of 200. Recovered work and net lifetime earnings are separate results. The study `Tools/C23Recovery` found positive margins for a particular independently weighted recovery mix and negative margins for other orders and assumptions, including 30 returning workers losing money in New Quiet, plus earlier spending-limit failures. Those results depend on the supplied risk, duration, price and repetition rules. The consumer does not estimate repair time or rerun those markets.

## C30. Withdrawal and a hidden change

The freight fixture in [EconomicRegressionChecks.cs](Checks/EconomicRegressionChecks.cs) starts with a paid delivery and two failed paid checks. After withdrawal there are three identical local-work choices and receipts while one route silently recovers. The host's paid recheck schedule brings both twins to the same new inspection choice. The native command executes in both; the actual receipts are +16 and -2. The later work decisions diverge on the strength of these receipts. The two versions without a paid check remain byte-identical across five local shifts despite the hidden recovery. All branching uses fresh restored learner state.

The host supplies the timing, bids, fees, available routes and physical effects. Native storage preserves the completed receipts; the runtime evaluates the choices and records their results. Knowledge about a closed route cannot be refreshed by observing unrelated work. The original unannounced change work (`Reference/C30 unannounced changes.md`) had 191/192 unchanged paid histories on hidden recoveries for the order-sensitive worker. The later `Tools/C30LateFreight` tests paid discovery, including unseen changes, completely missed opportunities and closure losses. That full acquisition and career-pay comparison is outside this check.

## C35. Independent member inference on the known crossing

[CrossingRegressionChecks.cs](Checks/CrossingRegressionChecks.cs) reconstructs the fixed 24 starts (49901–49924), six primary probes per start, plus the two Late probes. The two registration orders, maintenance blocks, clear and hidden jam histories, current connector and tool constraints and arrival times match the known conditions of `Tools/C35MemberObserver`. Each resident uses a fresh native `KLEPCharacter`, its own material preference, eligible actions and settled material receipts. The original study's resident tie order is supplied only to the resident. The wider Community uses the fixed alphabetical order. The aggregate observer receives only the aggregated matching attempt, mean return and board, with the original group tie convention. Its restricted model has its own memory.

The host exports public observations after actual independent actions and settlement on days 1–7. The public observer calls on day eight use the current public board and their own prior evidence. Member histories include the public contribution category and independently attributed net pay. The empty Community receives no training reports. The simple member means control uses the same public histories and applies the same current constraints. None of these forecasts enters the resident menus. A matched feature-off run performs all resident work without observation, compares each chosen contribution, actual attempt and deposit, net settlement and the saved personal learning bytes. The forecasters' calls are also checked against both actors' unchanged day-seven learning before day-eight choice.

| Primary known panel | Correct / 144 |
| --- | ---: |
| Independent member Community | 144 |
| Aggregate-only observer | 68 |
| Empty member memories | 84 |
| Two simple member means | 118 |
| Matching expected attempt treated as physical delivery | 130 |

There are 288/288 correct constituent forecasts, 74 actual matching attempts and 60 physical deposits (36 R, 24 S). Fourteen matching attempts are blocked by the connector. Eighty-four primary outcomes have no deposit. Across the 288 resident actions there are 118 stock acts and 170 parts, gross receipts of 478, costs of 170 and net 308. Late is measured separately. There are 48/48 member calls, 40/48 aggregate calls, 48/48 empty calls, 96/96 constituent forecasts, 28 matching attempts and zero physical deposits.

These are fresh executions of a compatibility fixture with previously known inputs and expected outputs. No study output, private state, archived forecast or fitted actor ranking is fed into the new Community. The native runtime supplies recall and action selection within the separately owned models and evaluates host-supplied Locks. The host supplies the roster, observation and settlement rules, public board, material appraisal, physical dependencies and deadline. The aggregate results (68/144 here), earlier original result (72/144) and other historical failures stand. The comparison changes available detail and the number of internal memories together. This check concerns the known two-member panel and does not provide independent evidence on unseen communities. See the historical boundary in `Tools/C35MemberObserver/Protocol.md` and the conclusion in `Papers/C1-C42 review and C35 closure - 2026-12-20.md`.

## C38. Missing and incorrect learned contributions

The second check in [LearningRegressionChecks.cs](Checks/LearningRegressionChecks.cs) derives the two methods from independent local curricula, allows or refuses lesson copies, composes on a neutral piece and forks the maker's exact pre-composition learning for deletion and substitution controls. Both sources independently practice their own method. Four physical calibrations and two presentation orders give eight cases. The intact assembly uses both actual retained source routines. All controls solve the practice piece, which cannot resolve which readings matter. Every program is executed against all 256 fresh pieces of its case without publishing the diagnostic feedback to the maker.

| Consumer result per case | All 256 | Both pairs disagree (144) |
| --- | ---: | ---: |
| Intact both methods | 256 | 144 |
| Either deletion | 64 | 36 |
| Both deleted | 16 | 9 |
| Either wrong-method substitution | 64 | 0 |

An onward recipient gets only the child and uses it after reload on a fresh piece. A denied recipient remains without the child. The maker's personal experience does not change when the pupil works or forgets. The host saves source, immediate sender and parent content IDs alongside each owner's native learning and rebinds that companion record on reload. Native composition reports the actual used routine IDs. Native transfer keeps separate procedure objects and supplies no teacher's personal receipts. A rediscovered C8 routine with the same content ID has new local provenance. Source and recipient success depend on their own physical work. These checks cover experience separation and lineages across the learning, teaching and later-use concerns of C31–38 and C41. Civic continuity, spontaneous membership formation and extra community-wide earnings were not measured. The full C38 curriculum, social environment and production trials are in `Tools/C38Loom` and remain historical evidence.

## Limits on further claims

C42 involved several study-specific observers. `Tools/C42HiddenLearning` used a custom adaptive statistical observer over offers, public histories and choices. `Tools/C42Sequences` and its `Recall` episode observer modeled earlier job sequences. The final blind sequence comparison named 482 additional exact switches overall against pooled, while naming 248 fewer switches between paid jobs. `Tools/C42LastQuote` projected last posted prices in a separate staged supply network, passing when quotes persisted and failing when they were drawn independently. These results are conditional on each observer's own information and host rules. This release does not run a fresh C42 campaign or install those study-specific models as universal forecasters.

KLEP and the constituent Community design are by Roll4d4. The original studies and prototype implementation were assisted by Codex and other model collaborators as credited in their study records. Codex implemented these consumer regression fixtures and their offline verification.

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

# Community observer performance in KLEP 4.2.0

The preview.8 observer ran an independent native KLEP replay for every requested member on every forecast. A 16-member diagnostic in that release allocated about 14.25 MB in 62 ms on .NET and 11.21 MB in 51 ms on Mono. The fresh comparison below uses both the pinned preview.8 distribution and the candidate observer sources with identical public inputs.

## Implementation and lifetime

A forecast now remembers one result per existing account's history. The entry retains the ordered references to admitted facts, the last immutable public cue snapshot and the native result of that replay. On each forecast the observer applies its current report policy, checks the clock and current Observe grant, and scopes evidence to the owner's current role. A structurally identical cue and identical sequences of allowed records can reuse the projection. The returned result has the requested tick and fresh public candidate objects. Each joint Attempt and Physical Lock is evaluated against the current shared Keys and current expected contributions. Native action and outcome replay remains the source of member scores.

An admitted report, policy removal, membership tenure or grant change, forgetting, or changed public cue invalidates the relevant entry. Each history is checked on observer interaction, including retained departed histories. The aggregate observer independently compares its currently allowed records on every read. Its policy can temporarily withhold a subset of records according to the existing aggregate contract. Member archives continue to remove records that the host policy no longer permits. A restored observer starts with empty memo entries and uses the supplied current roster, policy and Locks. The archive formats and contents retain their preview.8 layout.

Every entry is bounded by one history of at most 128 records, one public cue snapshot (up to 32 fields and 64 Keys), and one result of at most 64 candidates. Its fact references point to the existing admitted records. A forgotten or removed history releases its entry, and affected histories clear their entries when reports or permissions change. Native learners remain temporary on replay misses. Independent observer and owner histories own their own entries. Joint forecasts, resident memory and private choices have their existing separate lifetimes.

The cold path also reuses immutable executable definitions for the observer's neutral and forced-category actions, while still constructing each native executable instance and tenure in the same order. Internal replay decisions produce their normal native traces and consequences, with public candidate projection performed only for the forecast itself.

## Allocation profile of the predecessor

An instrumented scratch compilation of the pinned preview.8 runtime measured the actual inference method using thread allocation counters. The same 16-member forecast was issued twice on independent observers. The second call supplied the numbers below after initial JIT warm-up.

| Phase | .NET bytes | Mono bytes |
| --- | ---: | ---: |
| Filter learnable records | 65,792 | 51,968 |
| Set up independent native learners | 117,512 | 83,088 |
| Replay the retained settled records | 12,337,504 | 9,812,608 |
| Current native decision and public result | 2,049,480 | 1,577,472 |
| Total across member inference | 14,570,288 | 11,525,136 |

Around 85% of allocations arose in historical replay. Reusing immutable final results removes that work for members whose permitted inputs have stayed the same. When only one member's evidence changes, only that affected member needs native replay. A rolling history replacement, a changed cue or eligibility, and restore require a replay for the affected account.

## Fresh matched comparison

The offline harness verifies the predecessor C# ZIP hash and compiles the public consumer against each runtime independently with .NET 10 and the installed Unity Roslyn and Mono toolchain (C# 9, optimized benchmark compilation). It uses the existing checkout, new release scratch paths and synthetic reports. .NET tiered compilation is disabled in both benchmark processes to give the native path the same optimization conditions even though cache hits greatly reduce the candidate's repeated native work.

The workload has 16 independent members, 32 admission ticks, 8 retained settled reports per member and 3 public alternatives. Both versions save 20,508 bytes before the first forecast in this fixture. Cue payload and fixed identity details differ from the earlier preview.8 diagnostic. Each fresh fixture runs the phases below, after one unrecorded execution of the same sequence. There are seven recorded fixtures per version and runtime. The warm phase makes 12 forecasts per fixture after reconstructing structurally identical public cue objects, and the next phase advances the clock with no new evidence. The evidence phases admit a changed receipt for one owner and then a receipt for every owner, evicting an older report where the history is full. The public cue phase changes the board and removes the sealer Key for every member. The restored phase independently reloads the observer archive and forecasts once.

Thread-local allocated bytes include the public forecast, member and policy traversal, native replay when needed, and joint evaluation. Receipt admission, fixture creation and cue construction happen outside these measurements. The following elapsed values are medians with observed min/max in brackets. Allocated bytes were constant within each seven-sample group.

### .NET 10

| Forecast phase | Preview.8 ms [range] | rc.1 ms [range] | Preview.8 bytes | rc.1 bytes |
| --- | ---: | ---: | ---: | ---: |
| Cold | 19.754 [19.216–21.804] | 19.186 [18.859–19.326] | 14,586,304 | 14,167,328 |
| Warm same/equivalent cues | 19.474 [19.077–20.382] | 0.044 [0.043–0.071] | 14,584,936 | 21,200 |
| Warm later tick | 19.600 [19.133–20.116] | 0.069 [0.057–0.106] | 14,586,256 | 21,200 |
| One owner new evidence | 19.257 [19.125–21.458] | 1.522 [1.308–1.816] | 14,587,048 | 907,696 |
| All owners new evidence | 19.398 [19.072–20.154] | 20.142 [20.048–21.015] | 14,589,400 | 14,169,784 |
| All public cues changed | 18.561 [17.871–19.579] | 18.170 [17.600–20.095] | 13,476,160 | 13,055,856 |
| Restored cold | 18.266 [17.924–19.989] | 18.441 [17.868–21.434] | 13,476,184 | 13,056,520 |

### Unity Mono

| Forecast phase | Preview.8 ms [range] | rc.1 ms [range] | Preview.8 bytes | rc.1 bytes |
| --- | ---: | ---: | ---: | ---: |
| Cold | 51.115 [50.035–84.431] | 46.911 [46.022–49.784] | 11,537,440 | 11,231,624 |
| Warm same/equivalent cues | 58.125 [51.290–95.372] | 0.080 [0.076–0.099] | 11,537,408 | 16,104 |
| Warm later tick | 52.376 [49.105–77.163] | 0.118 [0.094–0.140] | 11,537,408 | 16,104 |
| One owner new evidence | 52.691 [49.481–73.116] | 3.030 [2.916–3.684] | 11,537,720 | 717,360 |
| All owners new evidence | 57.849 [49.747–73.939] | 48.287 [47.020–54.393] | 11,539,192 | 11,232,992 |
| All public cues changed | 55.525 [45.805–71.352] | 43.184 [42.116–45.967] | 10,749,416 | 10,443,216 |
| Restored cold | 50.416 [46.892–65.887] | 43.977 [43.797–49.418] | 10,749,432 | 10,443,616 |

Warm allocations fell by about 99.85% on both toolchains. Changing one owner's evidence reduced allocations by about 94%. Cold and full-history changes saved roughly 3% of allocations and still incur native replay. The .NET all-owner update and restore medians were slightly higher in this round. Elapsed values varied across fresh rounds and concurrent host processes. Cold and all-changed work remains substantial when all members publish new cues and reports at once.

### Retained heap diagnostic

The consumer forced managed collections before and after each phase and sampled total managed heap with the observer kept alive. Forecast objects returned to the host were released first. Values below are the observed net heap changes in bytes (median [range]). The warm entry is the delta for all 12 reads in that phase. Heap accounting also includes runtime collection behavior and unrelated managed transients. The memo structure and unchanged archive sizes give separate, deterministic storage bounds.

| Phase | .NET preview.8 | .NET rc.1 | Mono preview.8 | Mono rc.1 |
| --- | ---: | ---: | ---: | ---: |
| Cold | −16 [−16,−16] | 5,872 [5,872,5,872] | −88,176 [−117,720,−74,400] | −69,512 [−104,248,13,480] |
| Warm same/equivalent | 344 [344,344] | 344 [344,344] | 552,472 [309,560,557,968] | 5,224 [−1,552,10,664] |
| Warm later tick | −40 [−40,−40] | −40 [−40,−40] | 71,848 [50,312,90,936] | 32 [−10,256,17,736] |
| One owner new evidence | −40 [−40,−16] | 288 [288,312] | 89,184 [−2,944,100,056] | −1,992 [−8,072,10,272] |
| All owners new evidence | −64 [−64,−64] | 5,184 [5,184,5,184] | 82,360 [75,592,95,232] | 81,496 [70,008,92,480] |
| All public cues changed | 344 [344,344] | 344 [344,344] | 85,616 [66,888,94,560] | 87,440 [61,384,93,536] |
| Restored cold | −64 [−64,−64] | 5,824 [5,824,5,824] | 25,368 [5,352,38,152] | 32,360 [−1,888,52,016] |

The .NET cold delta shows approximately 5.9 KB of additional retained state for 16 histories with this shared cue. Unique or larger host snapshots and menus can increase retained memo size within the stated bounds. Mono heap deltas are noisy and include negative values even for the predecessor. These samples do not identify precise per-object retention on Mono.

## Exact public behavior and invalidation

The same public test runs against independently compiled preview.8 and rc.1. It compares the forecast from a live observer with an independent restored one at the same clock, and checks nullable selected IDs, evidence counts, eligibility, exact IEEE Single score bits, candidate ordering, joint outcomes and actual archive bytes. A sequence including new evidence, identical and changed cues, missing Keys, shared physical closure, permission changes, delayed clocks, narrower report policy, regrant, departed ownership, changed roles and forgetting produced matching trace hashes on each respective toolchain.

- .NET both versions: `B08572A636AFCF77DEEBC76310E3EC86E15466F995AEAA08892D53BF3296991E`
- Unity Mono both versions: `D54835C0BC3A840AD626C617E1D03279DFF36C407B8041BE816AD0AC4615CF88`

The consumer also checks that a repeated identical forecast calls the current policy, returns independently allocated public result objects, leaves same-tick archival bytes unchanged, and updates its public tick on a later valid read. It rejects stale calls after settlement and before a new permission grant, and checks the aggregate observer under temporary policy filtering and reload. The inherited Community and World suite exercises additional report identity, stale live handles, continuous grants, physical Locks and feature-off behavior. These are engineering parity and cost measurements of the existing observer. The original aggregate C35 forecast retains its separate unresolved verdict.

The runtime supports hosts that forecast on repeated reads or staggered evidence updates at much lower cost. If Wagon Crawl changes all inputs at once, the measured cold-class costs remain relevant at its game decision frequency. The experiment uses a synthetic public report panel and the local standalone compiler and Mono. Unity frame timing and actual Wagon Crawl performance remain unmeasured.

## Reproduce

From the existing project root, run `python -B Release/V4.2.0-rc.1/performance.py --profile`. The script verifies the pinned C# predecessor, builds fresh copies of release-distribution source inputs in the new release's scratch directory, and compares the exact public test signature on the two independent executables. Use `--packaged` to exercise the assembled rc.1 C# distribution. The performance check also runs in the inherited package consumer suite without numerical timing thresholds.

The raw fresh source-overlay benchmark is recorded in `scratch/performance/observer-final-comparison.txt`. Local elapsed timings may differ in later runs.

# Migrating from preview.8 to KLEP 4.2.0

This release is an additive Community extension, with a performance change to the existing observer. The standalone package version and Unity UPM version are 4.2.0. The .NET library retains the existing public assembly identity, Roll4d4.Klep version 4.1.0.0, for compiled consumer compatibility.

## Existing consumers

- In standalone C#, reference the extracted Klep.csproj or its built .NET Standard 2.1 library. Rebuild your own consumer if you want to use the new API.
- For Unity, the local tarball is the package installation input. The Unity ZIP includes the same tarball and source consumer examples. Existing runtime asset GUIDs are preserved.
- A consumer using the preview.8 member observer, aggregate observer, World or individual learning APIs can continue that workflow. Their checkpoint formats remain compatible. Rebind the same stable host identities, live Neurons, roster tokens, current rights and policies after restoring.
- Keep a consistent host checkpoint across the physical simulation, resources, personal learning, World and any Community companion files. Use separate save locations for testing the release.

## Opt-in features

The existing observer remains passive. To enable new features, choose the host's authority, evidence boundaries and physical settlement vocabulary first.

- [Activity and participation](Activity.md) uses the Community's own public activities and receipts. Supply the real public resource operation, eligible alternatives, independently chosen member actions and actual timely outcome. Keep the member accounts independent. A public booking and a completed activity are separate events.
- [Anonymous observations](Anonymous.md) retain admitted, grouped public Executable families and consequences. Supply canonical nonpersonal event IDs and permit disclosure only after the host can determine what was actually observed.
- Each account has its own checkpoint. Existing member and aggregate records remain available with their original meanings. Start new evidence when historical records lack the required admission or outcome information.
- The World API retains its existing roster-based gates. Explicit permission and canonical physical event identity are necessary before forwarding an actual result. A group investment, forecast, individual contribution or anonymous observation grants no further authority.

The new checkpoints are 4.2-specific. Preserve their companion data when returning to a prior package so it can be read again by 4.2. Older packages can continue their own supported learning and companion formats.

The read-only participation estimate should be called from the host's decision phase, before current member decisions. Keep observed zeroes distinct from missing fields and treat unavailable estimates as unknown. Refer to [Observer performance](ObserverPerformance.md) for the measured existing-member workload and residual cold reconstruction cost.

# KLEP 4.2.0

KLEP 4.2.0 preserves the runtime and consumer sources of 4.2.0-rc.1. This edition updates package versioning and clarifies the C35 turnout comparison.

## Changes

- Optional Community-owned activity selection, real resource commitments and separate once-only settlements through native KLEP decisions.
- Optional learning of prior public participation and physical completion for Community activities, with field-specific evidence counts and unknown results.
- Optional anonymous grouped records of observable Executable attempts and consequences, independent of the Community's own investment history.
- Reduced repeat-forecast work in the existing member observer. Existing aggregate and member observation, individual choice and World disclosure contracts carry forward.

See [Activity](Activity.md), [Anonymous](Anonymous.md), [Community](Community.md), [Observer performance](ObserverPerformance.md) and [Migration](Migration.md) for APIs, examples, current limits and save guidance. Executable consumer examples are in Checks/.

## C35 research status

The frozen December 21, 2026 consolidation incorporates two controlled findings. Package checks exercise the reusable interfaces under authored conditions. The historical grades and their evidence boundaries remain intact.

- C35A is demonstrated in the controlled activity-choice study. The Community funded the previously profitable activity in 96/96 probes. With public material receipts withheld, it chose maintenance in 96/96 matched controls. A simple historical mean tied the retained result. Investments produced 32 deliveries, 32 split efforts and 32 compatible efforts on an unfunded route. Public net was 0 against 96 for maintenance and private net was 0 against -192. The study supplied no joint economic measure.
- C35B is conditionally demonstrated in the Participation Recall study. Visible-context sufficient-participation calls were correct in 32/32 probes and tied a public association. Across all 112 retained probes, including hidden changes and masked readings, participation was correct 48 times and physical completion 32 times, with 32 abstentions for each field. The 32 visible cases are a subset of the 112. Hidden private experience and concealed physical jams changed actual results.
- Original aggregate C35 delivery forecast remains unresolved. The original question concerns the physically completed course before either resident acts with the original public ledger. The original experiment scored 72/144 against majority at 136/144. Its six rivals, 96/144 minimum, margins of eight nominal and four distinct hits and four favorable settings against each rival, calibration, pairing, Late separation and other original controls still govern that question.
- The expanded anonymous study scored 130/144 against original encoding at 32/144, attribution-removed at 22/144 and strongest simple rival at 126/144. All 22 deliveries survived, with 14 false calls remaining. Four nominal and two distinct gains missed the required margins of eight and four. Eight lone and six incompatible attempts caused the remaining errors. In the separate turnout follow-up, adding the participation estimate reduced the original group observer's correct delivery forecasts from 20/144 to 12/144. Masking the estimate gave 16/144. The expanded anonymous observer stayed at 112/144 with identical calls. These counts exclude the 48 Late controls. The member observer's known-condition panel and its distinct information requirements also retain their historical scope.

Research source records in the KLEP project include Tools/C35ActivityChoice, Tools/C35BParticipationRecall, Tools/C35Collective, Tools/C35AnonymousExecutables, Tools/C35TurnoutForecast, Tools/C35MemberObserver and the frozen Release/4.2-consolidation.md.

The original learning, economic and capability regressions remain documented in the included Regression.md. The local compatibility tests preserve the known-condition engineering scope and do not confer a new historical grade.

KLEP design, anonymous Community memory, and the distinction between choice and participation by Roll4d4. Codex (GPT-6 and collaborating model agents) assisted with controlled studies, runtime implementation, examples, verification and local release packaging. The independent reviewing model evaluated the saved research record. See the individual studies for their specific credits.

# Wagon Crawl handoff for KLEP 4.2.0

Integration notes. The game remains outside this release's implementation.

When upgrading Wagon Crawl from its pinned 4.2.0-rc.1 runtime, retain the existing pinned deployment until the game-specific tests have passed. Install the 4.2 local tarball in the authorized game environment and follow [Migration](Migration.md).

The host can explicitly enable a Community chooser with its public budget, real resource operations and eligible activity menu. Run that choice before members independently choose. Record the actual public commitment, whether it was physically executed, and observed settlement. The participation estimate concerns the Community's own experience of comparable activity outcomes and should be read before member actions. Track arrivals, timely work and physical completion individually, including hidden withdrawals or physical obstruction. Keep all resident costs and earned outcomes with their own learners.

If optional anonymous evidence is useful, send only permitted settled public Executable families and public consequences using one canonical nonpersonal event identity. Withhold observations where the public content could expose a participant. Keep one host physical event identity across multiple Community or World records. Members can decline independently and all propagation and World rights remain explicit.

On load, restore the game state and public resources alongside personal learning, roster membership/permissions, Community companions and World. Resume pending activity settlement against the same physical commitment. Inspect the real game's cold, warm and changed-evidence observer costs at its actual scheduling frequency before enabling frequent forecasts. See [Observer performance](ObserverPerformance.md) and [Activity](Activity.md).

The original aggregate delivery forecast remains unresolved. The package provides separate activity selection, participation estimates and permitted observation APIs. It contains no Wagon Crawl-specific choices, economy, policies, gameplay or post-integration scenario.
