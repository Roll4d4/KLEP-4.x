# A dyer's recipe

Two workers share a bench with pumps that dispense 3 ml or 5 ml at a time. The order calls for exactly 11 ml. The dyer knows the pump controls. The apprentice starts with an empty recipe catalogue.

## Run the example

Compile [Workshop.cs](Examples/Workshop.cs) in a C# 9 assembly that references the KLEP runtime. It uses the public API and .NET Standard 2.1. Call it once from a console application with

```csharp
Roll4d4.Klep.Examples.Workshop.Run(System.Console.WriteLine);
```

In Unity, the same method accepts `line => UnityEngine.Debug.Log(line)`. The example has no scene dependencies. All devices and the learning save live in memory. A broken invariant throws `InvalidOperationException`.

## Read the trace

```text
Trial found large + small + small. Live vial still empty.
Dyer filled 11 ml and recovered the recipe in a fresh character.
Apart, the dyer rested. At the bench, the apprentice received a private copy.
10 ml vial. Mixing locked. Apprentice rested.
12 ml vial, low value. Mixing eligible. Apprentice rested.
12 ml vial, high value. Apprentice mixed 11 ml in 3 live calls.
```

The two decisions to rest look identical from outside. Inspecting `Decision.Candidates` tells you why they differ.

| Apprentice's situation | Mixing Lock | Mixing value | Selected action | Live pump calls |
| --- | --- | ---: | --- | ---: |
| 10 ml vial, high value | Closed after overflow in preview | Unscored | Rest | 0 |
| 12 ml vial, low value | Open | 1 / 3 | Rest | 0 |
| 12 ml vial, high value | Open | 6 / 3 | Mix | 3 |

Rest has a fixed attraction of 1. The host sets the order value and divides it by the preview's pump count. The apprentice's Agent selects among eligible actions. The last check compares the actual vial contents with the output Key.

## What the host supplies

1. **Search and retention.** The host requests a three-call search from an empty vial and provides a target reading, two controls and disposable devices. KLEP searches for a sequence and replays it. Several orders of the pumps work. The host tries the result on a live vial and calls `Remember` after success. A fresh character configured with the same vocabulary reloads the saved learning.
2. **Contact.** The host supplies a contact check for this pair. `Stage()` grants a one-cycle opportunity. The dyer's `Tick()` selects teaching at the bench, and the runtime checks contact again before copying the recipe. Each worker owns a separate program.
3. **Local use.** The apprentice's host installs the use option with its own acceptance rule, appraisal and device. A preview runs on a disposable vial. Only a selected option runs on the apprentice's live vial. In a game, reproduce the current starting state in each preview and handle partial changes if a live operation can fail.

This example demonstrates transferring an executable sequence. Both workers already understand the pump vocabulary. The order, contact rules, alternatives and changing prices are authored inputs. Neither worker learns those rules in this example.
