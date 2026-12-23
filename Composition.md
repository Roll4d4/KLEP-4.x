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
