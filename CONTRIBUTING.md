# Contributing

Changes should make a lab easier to understand, reproduce, or evaluate. Documentation corrections, focused bug fixes, and meaningful behavioral checks are more useful than additional frameworks without a teaching purpose.

The project is owner-maintained. Before substantial implementation, discuss the developer problem and proposed scope with the maintainer. Contributions to original code and documentation use the project's [MIT License](LICENSE). Only submit work you have the right to contribute, and retain applicable third-party notices. Use [Security](SECURITY.md) for private vulnerability reporting and [release readiness](docs/release-readiness.md) for verification limits.

## Before proposing a change

Read the [quality standard](docs/repository-standards.md) and affected sample guide. For UI or walkthrough changes, apply the five teaching rules in the [lab experience guide](docs/lab-experience-guide.md), without introducing a shared framework solely for visual consistency. Keep changes focused on a developer problem. Update expected output and setup instructions when behavior changes.

Use US English and synthetic fixtures. For a reproducible bug report, include the sample, commit, operating system, pinned SDK version, engine mode, steps, expected behavior, and actual result. Remove endpoints, identifiers, credentials, and customer content from logs and screenshots. Use the [security reporting guidance](SECURITY.md) rather than public issues for vulnerability details.

## Verification and review

Run `pwsh ./scripts/Validate.ps1` with the pinned SDK and Node.js 24.15.0 for the static presentation checks (no npm packages). Check UI changes in a browser, including narrow layouts and keyboard access. Record commands and actual results in the PR template; state what was not exercised. Record live validation separately from simulation and replay. Live checks require your explicitly selected deployment and authorized consumption; no live call is required for the offline suite.

When a change alters a lab's first-success page, refresh the README screenshots in `docs/images`: start each lab with `./Start-Demo.ps1 -Lab <n> -Offline`, then run `node scripts/capture-screenshots.mjs` (Node.js 22 or later, with Microsoft Edge or a browser named in `BROWSER`). It replays each lab's first-success path in a headless browser and crops the same region every time. Screenshots show offline runs only, never a signed-in page, an endpoint or an identifier.

When changing a browser guide, edit its Markdown source and regenerate it with `./scripts/Build-SupportGuide.ps1` or `./scripts/Build-BidReviewGuide.ps1`. Do not edit the generated HTML independently. Cite official Microsoft sources and access dates for product claims, and preserve accurate preview labels.

The separate [static field guide portal](docs/presentation-site.md) under `docs/site` is authored as HTML/CSS/JavaScript, with shared styles and navigation for both lab guides. Only `labs/002/case-data.js` is generated, using `./scripts/Build-BidPresentation.ps1`. Its manual Pages workflow requires explicit publication approval and is not part of ordinary validation. Update the publication allowlist and catalog checks when adding an approved guide; planned labs must remain labeled as planned.

## New labs and project boundaries

New examples belong under numbered `samples/` directories with `src/`, `tests/`, and sample documentation. Update the root catalog. Start from the [lab experience guide](docs/lab-experience-guide.md); add a second language or service only when it teaches a meaningful difference. Explain costs and cleanup before adding infrastructure.

Maintain Foundry Field Notes branding and required third-party notices. No Microsoft CLA or Microsoft support policy applies to this independent project. Release approval, repository visibility, license selection, and new integrations are maintainer decisions, not side effects of a contribution.
