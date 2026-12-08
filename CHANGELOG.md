# Changelog

## Labs 003 and 004 - 2026-12-06

- Lab 003, Bid Clarification Desk: a versioned Foundry prompt agent with file search drafts a request for information for each line Lab 002 leaves with a person. The application checks every quote word for word against the bundled bid documents; approval sends nothing. Offline paths replay agent responses recorded on 2026-10-28 or use hand-written simulation for the failure paths.
- Lab 004, Invoice Review Agent: the first lab in the accounts payable story. A C# hosted agent, deployed to Foundry from source with its own Microsoft Entra identity, reviews invoices against purchase orders and receipts. The application recomputes the three-way match, catches a changed bank account, and lets a person decide; nothing is paid. Offline paths replay hosted agent responses recorded on 2026-10-28, use hand-written simulation, or run the agent's own code locally with scripted proposals.
- .NET 11 SDK 11.0.100 (released 2026-11-10) replaces the release candidate; lockfiles were regenerated for it.
- Root and lab READMEs show each lab's offline first success; Labs 002 to 004 have code walkthroughs checked against their sources.
- The field guide portal lists Labs 003 and 004 with links to their READMEs and the accounts payable sequence for Labs 005 to 008.
- Review fixes for Labs 003 and 004: scripts and the Lab 004 agent send a bearer token only to a Foundry resource host over HTTPS; Lab 003 compares a published schema structurally; the Lab 004 agent validates a proposal against its whole schema and reports malformed model responses as errors; the Lab 004 application allows a pay decision only after a review whose checks all passed, bounds the amounts it checks, and reports truncated agent responses as invalid. Each fix has a check that fails without it.
- Historical live observations for Labs 003 and 004 are preserved in their verification records; no live inference was performed to prepare this update.

## Initial snapshot - 2026-10-15

- Lab 001, Support Signal: synthetic support triage, exact evidence validation, editable proposals, approval invalidation, and export. Deterministic simulation is separate from live Foundry inference through Microsoft Agent Framework.
- Lab 002, Bid Review Queue: Microsoft-Decision-1 over REST, bounded choices and probabilities, a review policy shared by the UI, API, and evaluation command, and optional gpt-6-luna second opinions.
- Bundled responses recorded on 2026-10-14 support no-Azure replay and synthetic evaluation. Replay is not a new model run or a general model-quality benchmark.
- Reader-facing quickstarts, generated browser guides, code walkthroughs, troubleshooting, cost and cleanup guidance, and dated verification records.
- Optional Azure hosting through `infra/Deploy-Labs.ps1`, with an explicitly selected subscription, preview, managed identity, and Microsoft Entra sign-in.
- Locked dependencies, offline contract and HTTP checks, fake-CLI deployment regressions, and GitHub Actions validation.
- MIT licensing for original code and documentation, with separate third-party and model-response terms.

See [release readiness](docs/release-readiness.md) for this snapshot's publication status and remaining verification limits. Historical live observations are preserved in each lab's verification record; no live inference was performed as part of preparing the public copy.
