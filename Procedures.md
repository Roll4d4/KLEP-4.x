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
