## Reuse Neuron storage in a population

Use a `KLEPNeuronPool` when many individuals take short turns and only a few need to act at once. Keep one pool per world on the game thread. Capacity is the maximum number of simultaneous leases. Leave room for participants in the same exchange, active encounters and nested previews. The pool refuses a duplicate active ID or a full pool. It never evicts a character.

Each rental creates a fresh public Neuron with a permanent ID, a fresh local Key store, and a fresh Character and Agent when you call `CreateCharacter`. Seven internal collections for registrations, removals, runtimes and run counters are cleared and reused. The pool owns no persistent NPC knowledge. The host saves learning by stable ID, rebuilds compatible actions and reconnects the world.

```csharp
using System;
using System.Collections.Generic;
using Roll4d4.Klep;

var pool = new KLEPNeuronPool(capacity: 5);
var learning = new Dictionary<string, byte[]>(StringComparer.Ordinal);

void OneTurn(string id, Action<KLEPCharacter> configure, Action<KLEPCharacter> observe)
{
    using var lease = pool.Rent(id);
    KLEPCharacter NewWorker()
    {
        var worker = lease.CreateCharacter();
        configure(worker);
        return worker;
    }

    var person = learning.TryGetValue(id, out var bytes)
        ? KLEPCharacter.LoadLearning(bytes, NewWorker)
        : NewWorker();
    observe(person);
    person.Tick();
    learning[id] = person.SaveLearning();
}
```

The example assumes synchronous actions and an accepted turn. `configure` registers fresh actions and any versioned vocabulary, policies and delayed consequence handlers. `observe` supplies local Keys for this turn. Restore host facts, inventories, source records and world state independently. Keep the same lease until a running action finishes. Use an ordinary persistent character for a global Key store or for an actor whose live state should stay resident.

- **Commit only accepted changes.** For a preview, open an isolated world, discard the lease and leave the existing learning bytes untouched. For a real transaction, publish the new bytes with the matching world state. Returning a lease performs no save, rollback or settlement.
- **Keep leases exclusive.** Use `CreateCharacter` once per lease, including in a load factory. Dispose even if configuration or loading failed. If a callback or running Solo or Tandem prevents disposal, keep the lease and finish that work before retrying. Never dispose while executing a callback. Use a separate lease for each participant.
- **Keep private state private.** Supply fresh stateful callbacks and memory per owner. Release all host references to the retired character. Old IDs and traces still describe the previous individual. Attempts to tick, register, save or transfer active Keys through a returned handle are rejected. A stale handle cannot become the next occupant.
- **Measure the whole turn.** `CreatedCount` and `ReuseCount` track storage reservations, including unused rentals. `ActiveCount` tracks outstanding leases. Collection capacity can remain at its peak. Loading, rebuilding actions, deciding and saving still allocate. Compare identical restored decisions in the target host before relying on performance gains.
