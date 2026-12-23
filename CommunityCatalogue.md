# Community books and catalogues

KLEP 4.1.0-preview.5 adds an optional data object, `KLEPRoutineBook`, and a bounded per-community store, `KLEPCommunityCatalogue`. Both live in `Roll4d4.Klep.Community`. Personal learning, scoring, exploration, teaching and saving a character work as before. Existing characters require no migration.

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
