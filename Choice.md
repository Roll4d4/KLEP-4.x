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
