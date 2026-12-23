# Two Brams
## How a remembered reply changes a game character’s next invitation

**KLEP V4 · Technical note 01 · 4.0.0-preview.14**

*Design by Roll4d4. Codex assisted with implementation, testing and preparation of this note.*

An innkeeper invites a traveler to talk. The invitation arrives. The traveler declines. Did the action succeed?

For delivery, yes. For an innkeeper who wants a pleasant exchange, the answer can be different. The example separates these two judgments and lets you change how much the second one matters.

### The comparison

Imagine two versions of the same innkeeper. Call them A and B. Both send ten invitations. All ten arrive. Each hears a welcome, then a decline, five times. Even the most recent reply is identical.

| History | Rowan's replies | Kit's replies |
| --- | --- | --- |
| A | Five welcomes | Five declines |
| B | Five declines | Five welcomes |

The host swaps the identity associated with each reply. Each reply arrives after two travel decisions. The runtime links it to the earlier invitation. The host then advances time until the eight most recent action memories all concern travel. It saves each character's learning to bytes and restores it in a fresh character with the same available actions.

Now both see Rowan. Both can invite or wait. Their current emotional positions and velocities match. Their invitation practice counts, execution confidence and prediction confidence match. Which action will each select?

### What the code does

1. A Key records the opportunity and the listener's identity. Both the invite Lock and the wait Lock accept it.
2. For inviting, the runtime retrieves the five replies that exactly match this listener. The example supplies no table of preferred people.
3. Authored evaluation rules map welcomes and declines to opposite changes in a two-dimensional emotional state. A preference favors a pleasant, calm exchange. KLEP estimates how the remembered consequences would affect that preference.
4. The Agent scores eligible actions. The invitation score here combines its base attraction, a small exploration term and the weighted forecast. The trace shows both totals and the chosen action.

### Results

Each row starts from a freshly restored checkpoint. The second pair uses the same histories with the pressure to satisfy the preference set to zero. Values are rounded to two decimals. Scores are in the example's own units.

| Pressure | Bram | Welcomes recalled | Forecast contribution to invite | Invite | Wait | Chosen |
| --- | --- | ---: | ---: | ---: | ---: | --- |
| On | A | 5 of 5 | +17.48 | 47.59 | 28.09 | Invite |
| On | B | 0 of 5 | −17.52 | 12.60 | 28.09 | Wait |
| Off | A | 5 of 5 | 0.00 | 30.11 | 28.09 | Invite |
| Off | B | 0 of 5 | 0.00 | 30.11 | 28.09 | Invite |

For B, inviting starts ahead by about 2.02 points with the pressure off. With pressure on, the forecast lowers its score by 17.52 points. Waiting wins. The remembered replies are still there in the control. What changes is their influence on this decision.

### What the developer supplied

The host chose the menu, the successful delivery of every invitation, the alternating replies, the person field, the timing, the memory settings, the emotional effects, the preference and when to turn its pressure on. Base attractions are 30 for inviting and 24 for waiting. The host holds pressure at zero during practice. The Agent selects the actions. The runtime records, retrieves and scores the consequences. All four rows use the same selection code.

### What this establishes

In this example, swapping the listener associated with earlier replies changes the choice after a save and reload. Setting preference pressure to zero removes the difference. The sample checks matched conditions and reports the exact memories as reply counts.

This is one controlled demonstration. Exact matching suffices. A much simpler per-listener counter could also produce these four choices. The comparison leaves open which approach works better in a game, whether a character can discover the relevant property and whether this account predicts human choices.

### Reproduce it

Follow the included README and inspect [TwoBrams.cs](Examples/TwoBrams.cs). In `Run()`, change only the final listener from Rowan to Kit. The prediction is that the choices with pressure on will swap and that both versions will still invite with pressure off.
