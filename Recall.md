# Recall a routine from personal experience

Suppose a character has travelled from A to B and from B to C on separate occasions. Can those observations supply a route from A to C now? `KLEPRoutineRecall` looks for one candidate and checks it on an isolated device. The host decides when to ask and what to do with the result.

Use the assembled V4 runtime. The helper lives in `Roll4d4.Klep.Community`. The [consumer check](Checks/RecallChecks.cs) includes a complete example that records real episodes with `KLEPCharacter.Tick()`.

## Call the helper

In this example the host's `move` Executable emits a `travel` Key after attempting a primitive. The game's receipt records the observed destination, even if it differs from the expected one. `openTrial` creates an isolated `IKLEPFragmentWorld` at the current entry state. The trial must enforce the same access rules and state transitions as the game.

```csharp
using Roll4d4.Klep.Community;
using Roll4d4.Klep.Memory;

KLEPTransitionReceipt? ReadMove(MemoryEpisode episode)
{
    if (episode.Action != "move") return null;
    foreach (var output in episode.Outputs)
    {
        var p = output.Payload;
        if (output.KeyId.Value == "travel" && p != null &&
            p.TryGetText("origin", out var origin) && p.TryGetText("port", out var control) &&
            p.TryGetText("arrived", out var actual) && p.TryGetBoolean("ok", out var ok))
            return new KLEPTransitionReceipt(origin, control, actual, ok);
    }
    return null;
}

var result = new KLEPRoutineRecall(person, "A", "C", new[] { "up", "right" },
    ReadMove, openTrial, p => p.TryGetText("place", out var place) ? place : null,
    maxSteps: 4, visitBudget: 32, memoryBudget: 256);
```

The host supplies its own identifiers and pure decoders. Each episode should describe at most one primitive. Include every state property that changes the meaning of a move or must be preserved. The helper compares the IDs you supply. It cannot detect a change that your state reader omits. Use unsigned, portable control names from the local vocabulary. Each call uses argument zero.

## What the result means

- `Program` is a candidate only after the trial matches the entry and every recorded destination. A missing observation, denied call or divergence stops verification. If `Program` is null, inspect `Reason`. A failed replay ends the query without trying alternatives.
- `Route` and `EvidenceTicks` identify the proposed steps and the character's corresponding action ticks, including when replay fails. The newest retained result for each origin and control wins by action tick. A later failure, stationary result or changed destination supersedes the old edge.
- `Reviewed` counts ring and archive sample slots, including overlap. Each completed decision is decoded once. A short memory budget stops the query to avoid drawing conclusions from a partial scan. Forgotten episodes cannot participate.
- `Visits` counts breadth-first search steps, including the start and destination. Equal-length routes use ordinal control order. `maxSteps` is 1 through 18 because each move takes two instructions. `Checks` counts calls on the single trial device. Both work budgets must be positive.

Return null from the receipt reader only for unrelated or unidentifiable episodes. A completed command can report a failed move. Return a receipt with `succeeded: false` for that case. A failed native Executable can have no completion output. If its action and inputs identify the attempted origin and control, decode that failure too. An omitted failure cannot invalidate an older receipt.

Never return a live device from the trial factory. The helper cannot detect an alias to live state. Keep action selection, eligibility checks and real execution in the host's ordinary decision loop. A replay proves only what that trial observed. If the character should keep a successful routine, configure its catalogue and explicitly call `person.Routines.TryRemember(result.Program, out var id)` under your admission policy. Recall performs no retention, sharing or live action.
