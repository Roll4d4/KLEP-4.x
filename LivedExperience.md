## Lived experience (optional)

`Roll4d4.Klep.KLEPLivedExperience` provides read-only queries over the individual's retained completed outcomes. `Completed(memory, actionId)` returns the native episodes, excluding unsettled consequences. `Heat(memory, clock, group)` replays the selected clock in observation order, cooling all groups at each included episode and warming the selected group using native memory math. Return null from the grouping function to cool without warming. Use a stable semantic group across executable renamings. The clock contains distinct retained personal episodes and can include delayed settlements at their actual observation time. Menu exposures and internal deliberations should be excluded. The clock is bounded by native memory retention.

`OutcomeImpulse(episode)` reads the recorded outcome appraisal. Supply completed outcomes containing that appraisal (including a neutral appraisal). `Enjoyment(person, preference, assessment, episodes, heat)` uses native forecast, recall and benefit math. Supply an emotional-only preference (with no `SatisfactionAfter` callback), its assessment, personal completed samples with recorded outcome appraisal, and heat between 0 and 10. Its result exposes `Benefit`, `Baseline`, `Impulses`, `Positions`, `Heat`, `Satiation` and `Total`. Heat diminishes positive contribution by H/10. Negative contribution is preserved. These queries do not change learning bytes or create an automatic motive.

For a host that has recorded several real activity outcomes, prepare a quote before the next decision.

```csharp
using System.Linq;
using Roll4d4.Klep;

// person, activityIds, ActivityGroup, emotionalPreference and assessment
// are supplied by your character factory and current game context.
var episodes = activityIds.Distinct().SelectMany(id =>
    KLEPLivedExperience.Completed(person.Memory, id)).ToArray();
var heat = KLEPLivedExperience.Heat(person.Memory, episodes, ActivityGroup);
var forecast = KLEPLivedExperience.Enjoyment(person, emotionalPreference,
    assessment, episodes.Where(e => ActivityGroup(e) == "hammer"),
    heat.TryGetValue("hammer", out var h) ? h : 0f);
person.SetActionValuation((keys, action) => action == hammerId
    ? new KLEPActionValue(forecast.Total, "remembered activity enjoyment")
    : null);
```

Refresh quotes at relevant decisions. Combine all intended host estimates in the single valuation callback, accounting for any existing native contribution to avoid pricing enjoyment twice. Register the same definitions, ethical appraisal, callbacks, routine vocabulary and world readers in the creation and load factory. Use fresh personal episode references after reload. The standalone consumer in `Checks/Program.cs` exercises actual completion, semantic grouping, cooling, pending and settled outcomes, negative appraisal, save/load and rental isolation.

The game decides what constitutes elapsed lived experience, which actions can be offered, how to appraise true outcomes, how social encounters take place, when a program is admitted or withdrawn, and how to value restoration, investigation and work. Existing `KLEPInquiryPortfolio`, `RegisterDelayedConsequence`, `TryResolveConsequence`, `SetActionValuation`, routine composition and recall APIs can support those policies. A cooler activity does not thereby regain lost competence. The same private learning bytes support the query without an additional persisted field.
