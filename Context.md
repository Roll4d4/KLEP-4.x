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
