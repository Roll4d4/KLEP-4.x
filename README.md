# KLEP 4.3.0 for C#

[Choice memory](Choice.md) covers the optional 4.3 API. See the [release notes](ReleaseNotes.md) for upgrade details.

Unzip the standalone kit to a stable local directory. Install the .NET 10 SDK and .NET Standard 2.1 targeting pack locally to use the bundled projects. The NuGet configuration clears package feeds; there are no third-party dependencies.

```powershell
dotnet build Klep.csproj -c Release
dotnet run --project Examples/Examples.csproj -c Release
dotnet run --project Checks/Checks.csproj -c Release
```

Reference `Klep.csproj` or the built `bin/Release/netstandard2.1/Roll4d4.Klep.dll` (assembly version 4.1.0.0) from a compatible host. The runtime uses C# 9 and .NET Standard 2.1. Use one assembly per host. From preview, RC or development, update that existing reference to the new runtime and rebuild consuming code. Keep existing learning bytes and stable definitions, rebind all callbacks on load and restore game world state independently. Initially exercise restored characters in an isolated save.

[Two Brams](TwoBrams.md) shows matched current observations and distinct personal histories. [Dyer Workshop](Workshop.md) shows a retained routine, reload, contact and live use. Both examples use only memory. The separate consumer checks exercise signed value, recall, pooled isolation and opt-in lived experience, including save/load and delayed outcomes. Read [RuntimeGuide](RuntimeGuide.md), [Pooling](Pooling.md), [Recall](Recall.md), [LivedExperience](LivedExperience.md) and [ReleaseNotes](ReleaseNotes.md).

Design by Roll4d4. Implementation and verification assistance by OpenAI Codex. [MIT license](LICENSE.md).

See [Context](Context.md) before enabling the new features.

See [Memory transparencies](Transparencies.md) and [Routine composition](Composition.md) for the new APIs and their limits.

See [Witness learning](WitnessLearning.md) for the opt-in API and its limits.

See [Association learning and community guidance](AssociationCommunity.md) for the opt-in API and its limits.

See [Community books and catalogues](CommunityCatalogue.md) for the opt-in API and its limits.

See [Learning and attention](Consolidation.md) for the six opt-in features, the save contract and the integrated example.

See [Key History](KeyHistory.md), [personal learning](PersonalLearning.md), [procedures](Procedures.md) and [World](World.md) for opt-in APIs and worked checks.

See [Community](Community.md), [World](World.md) and [consumer regressions](Regression.md) for the opt-in observer, purpose-specific rights and checked scope.

See [Community](Community.md), [activity and participation](Activity.md), [anonymous observation](Anonymous.md), [observer performance](ObserverPerformance.md), [migration](Migration.md) and [release notes](ReleaseNotes42.md).
