# Migrating from preview.8 to KLEP 4.2.0

This release is an additive Community extension, with a performance change to the existing observer. The standalone package version and Unity UPM version are 4.2.0. The .NET library retains the existing public assembly identity, Roll4d4.Klep version 4.1.0.0, for compiled consumer compatibility.

## Existing consumers

- In standalone C#, reference the extracted Klep.csproj or its built .NET Standard 2.1 library. Rebuild your own consumer if you want to use the new API.
- For Unity, the local tarball is the package installation input. The Unity ZIP includes the same tarball and source consumer examples. Existing runtime asset GUIDs are preserved.
- A consumer using the preview.8 member observer, aggregate observer, World or individual learning APIs can continue that workflow. Their checkpoint formats remain compatible. Rebind the same stable host identities, live Neurons, roster tokens, current rights and policies after restoring.
- Keep a consistent host checkpoint across the physical simulation, resources, personal learning, World and any Community companion files. Use separate save locations for testing the release.

## Opt-in features

The existing observer remains passive. To enable new features, choose the host's authority, evidence boundaries and physical settlement vocabulary first.

- [Activity and participation](Activity.md) uses the Community's own public activities and receipts. Supply the real public resource operation, eligible alternatives, independently chosen member actions and actual timely outcome. Keep the member accounts independent. A public booking and a completed activity are separate events.
- [Anonymous observations](Anonymous.md) retain admitted, grouped public Executable families and consequences. Supply canonical nonpersonal event IDs and permit disclosure only after the host can determine what was actually observed.
- Each account has its own checkpoint. Existing member and aggregate records remain available with their original meanings. Start new evidence when historical records lack the required admission or outcome information.
- The World API retains its existing roster-based gates. Explicit permission and canonical physical event identity are necessary before forwarding an actual result. A group investment, forecast, individual contribution or anonymous observation grants no further authority.

The new checkpoints are 4.2-specific. Preserve their companion data when returning to a prior package so it can be read again by 4.2. Older packages can continue their own supported learning and companion formats.

The read-only participation estimate should be called from the host's decision phase, before current member decisions. Keep observed zeroes distinct from missing fields and treat unavailable estimates as unknown. Refer to [Observer performance](ObserverPerformance.md) for the measured existing-member workload and residual cold reconstruction cost.
