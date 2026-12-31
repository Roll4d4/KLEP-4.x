# KLEP 4.3.0

Choice memory adds optional per-individual learning in `Roll4d4.Klep.Discovery`. It compares compatible readings, estimates returns for available actions and lets the individual reconsider a proposed check using earlier decisions. See [Choice memory](Choice.md) for the data contract and limits.

Upgrade the existing reference or local package and rebuild callers for the new API. The standalone assembly keeps version 4.1.0.0. The 127 existing runtime files and their save formats carry forward unchanged. The host supplies the new records and controls their persistence. The migration, measurements and release notes for 4.2.0 describe that earlier edition.

Run the developer kit's Checks consumer for examples with unfamiliar values, reversed outcomes, skipped checks and changing fees. These checks cover API behavior. Host outcomes and economic return depend on the evidence and choices the host makes available.

KLEP design by Roll4d4. OpenAI Codex assisted with implementation, tests, documentation and packaging. Distributed under MIT.
