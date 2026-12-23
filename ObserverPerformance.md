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
