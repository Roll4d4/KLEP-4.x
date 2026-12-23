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
