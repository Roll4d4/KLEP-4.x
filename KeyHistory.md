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
