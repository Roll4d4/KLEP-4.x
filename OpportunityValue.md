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
