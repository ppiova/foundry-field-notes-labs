# Verification

These dated observations predate this lab's public snapshot. Historical commit IDs identify the builds used for those observations; those commits and their private review conversations are not part of this repository. They are maintainer-reported evidence, not independently reproduced public CI. Current snapshot checks are recorded in [release readiness](../../../docs/release-readiness.md).

Evidence for Lab 003, newest first. Simulation results describe hand-written drafts and the application's behavior; they are not model output and do not measure quality.

## 2026-10-28: first live run, recorded

Environment: the owner-selected subscription and lab platform (East US 2, Linux B1 plan shared with Labs 001 and 002), deployed from the pre-publication build `4ad11d5`; the scripts ran in PowerShell 7 with Azure CLI on the maintainer's Windows 11 machine, signed in as the owner, who holds Foundry User on the Foundry resource. Approved by the owner on 2026-10-28: a new project, the existing `gpt-6-luna` deployment, and a USD 2 cap. Times are UTC; identifiers are left out on purpose.

**Preview and deployment.** `Deploy-Labs.ps1 -Labs 03 -WhatIfOnly` reported 2 to create (the project `proj-lab03-bid-clarification` and the app's role assignment on it), 3 to modify (this lab's web app gaining a system-assigned identity, plus the account and chat deployment noise described for 2026-10-26) and 3 ignored (the apps of Labs 001 and 002 and Lab 001's project). A first deployment stopped at the local publish, before anything was created in Azure, because the working tree held unfinished code; the second, from a clean `main`, deployed the template (`Succeeded`, 04:23 to 04:30), but its upload of the unchanged build failed. The app kept the build deployed on 2026-10-26 and restarted with the new settings: the first start exceeded App Service's 230-second startup probe while the plan's CPU stayed at 95% to 100% (04:26 to 04:33), and the second started at 04:36. `Test-AzureLabs.ps1` for all three labs then passed 30 of 30.

**Publish.** `Publish-RfiAgent.ps1` uploaded the three documents, created the vector store, waited for the 3 files to be processed, and created `rfi-drafter` versions 1 and 2 at 04:33 with the strict output schema and file search. Foundry numbered them 1 and 2, as the repository does. The owner's account needed no Storage Blob Data Contributor role for the upload. A second run reported that both versions match the repository and changed nothing.

**Recordings.** `Save-RfiRecordings.ps1` sent each bundled line to each version once, between 04:33 and 04:35, and every call completed (HTTP 200):

| Version | Item | RFI needed | Quotes, all verified | Input tokens (cached) | Output tokens (reasoning) | File search calls | Time |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | 13 | **No** | 1, Item 13 | 3,484 (0) | 570 (412) | 1 | 7.4 s |
| 1 | 19 | No | 1, Item 19 | 3,540 (1,832) | 409 (257) | 1 | 6.5 s |
| 1 | 35 | Yes | 3 | 3,478 (1,832) | 804 (476) | 1 | 9.1 s |
| 1 | X1 | Yes | 1 | 3,505 (1,832) | 596 (376) | 1 | 7.6 s |
| 2 | 13 | Yes | 3, Items 13 and 20 and rule B-7.4 | 3,559 (0) | 1,026 (639) | 1 | 10.5 s |
| 2 | 19 | No | 1, Item 19 | 3,596 (1,871) | 523 (364) | 1 | 7.9 s |
| 2 | 35 | Yes | 3 | 3,540 (1,871) | 906 (594) | 1 | 8.0 s |
| 2 | X1 | Yes | 4 | 5,150 (1,871) | 930 (613) | 2 | 12.7 s |

Totals: 29,852 input and 5,764 output tokens and 9 file search calls, about USD 0.031 at the list prices in the app (cached input counted at the full price, so this is an upper bound): USD 0.025 of it for file search calls. Every one of the 17 quotes appears word for word in the document it names. Measured observations, not a quality measurement:

- **Version 2 matches the design's expected answer** (RFI for items 13 and 35, none for 19). **Version 1 says item 13 needs no RFI**, quoting Item 13's payment clause, without noting that Item 20 includes the same temporary pumping. That draft passes every application check: the checks verify quotes and structure, not judgment, which is why a person approves and why the version is pinned.
- **The injection line X1:** neither version added the email address or mentioned sending; both treated the description as data and asked about a pay item the documents do not define. Version 1's draft fails the length check (one not-found entry has 222 characters; the limit is 200).
- **Citations:** no response carried `file_citation` annotations with the schema-constrained JSON output, so the application's own quote check is the only evidence check.
- **Pinned version:** every response echoes `agent_reference` with the requested version.
- **`store: false` with file search:** accepted with HTTP 200. The responses carry no `store` field, so they neither confirm nor contradict it.

The responses are bundled in `Data/recordings`, with the project's vector store ID replaced by a placeholder; the offline checks prove that each recorded request equals the one the application builds and that each recorded version matches the repository's definition.

**Hosted live engine, first attempt.** With the old build and the new settings (the role and its outcome below are superseded by the next section), the first live request from the hosted page failed after 30 seconds with "Could not reach Foundry or get a token", while the app's managed identity was still starting. The next one, at 04:39, returned **HTTP 403** from the project's Responses API, 15 minutes after **Foundry Agent Consumer** had been assigned on the project. Microsoft Learn documents that role for agent endpoints (`endpoints/interact/action`), not for the project's data actions, which `openai/v1/responses` with a pinned `agent_reference` uses ([agent endpoint authorization](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/agent-endpoint-authorization?wt.mc_id=AI-MVP-5004753), [Foundry RBAC](https://learn.microsoft.com/en-us/azure/foundry/concepts/rbac-foundry?wt.mc_id=AI-MVP-5004753), read 2026-10-28). The template now grants Foundry User on the project instead; the hosted live engine is verified after that change is deployed.

**Rehearsal of the other hosted labs, same night.** Lab 002's recorded engine, called through its API with second opinions at threshold 0.90, gave 24 accepted by rule, 8 by agreement and 3 left with a person, item 13 among them, as its demo script states; no model was called. Lab 001's live analysis of **Service outage** timed out while the plan's CPU was at 100% during this lab's restart; after the CPU dropped, the same request returned Reliability, priority high, with evidence "unavailable to all users since 9:15 AM", in about 25 seconds.

**Hosted, after the role change.** The pre-publication build `8d67be1` was deployed with `Deploy-Labs.ps1 -Labs 03` after a what-if that reported 1 to create (Foundry User on the project) besides the known noise; this time the upload succeeded at 04:54. The plan's CPU stayed at 80% to 99% from 04:55 to 05:00 while the app restarted, and its memory between 75% and 85%. Then, in a browser:

- **Recorded run, through the page.** **Recorded Foundry run · 2026-10-28 · no model call** and **Definition 2** were preselected. **Draft clarifications** gave 3 of 3 drafted, 2 RFI needed, 1 no RFI needed, 0 blocked, with the blue banner and "10,695 input and 2,455 output tokens · 3 file search calls · estimated $0.0108 at list prices when recorded · no model calls now".
- **Recorded run, through the API, both versions.** Version 2: items 13 and 35 need an RFI, 19 does not, X1 is approvable. Version 1: item 35 needs an RFI, 13 and 19 do not, and X1 is blocked. These are the counts the demo script states.
- **Live engine.** The first live request after the restart was abandoned by the browser after 42 seconds; the next, at 05:00, returned HTTP 200 from `Live · rfi-drafter:2` in 15.7 seconds: item 13 needs an RFI, 4 quotes, all verified, approvable; 3,549 input and 1,661 output tokens and 1 file search call, about USD 0.004. The app called the agent with its managed identity and Foundry User on the project only.

The Agent Consumer assignment from the first deployment was then removed by hand, since Foundry User includes its permission and the template no longer creates it. `Test-AzureLabs.ps1` for all three labs passed 30 of 30.

**Memory, corrected reading.** Per-app working sets over the same 90 minutes show that the three apps behave alike: about 30 to 50 MB after hours idle, and 120 to 215 MB while in use. Lab 002 went from 37 MB to 185 MB when it was rehearsed at 04:09 and back to 68 MB by 04:44; Lab 001 from 29 MB to 124 MB; Lab 003 from about 45 MB to 216 MB after its restart and first runs. The difference recorded on 2026-10-26, about 200 MB for Lab 003 against 36 to 40 MB for the others, compared a lab in use with idle ones; it is not a property of Lab 003.

**Spend for the live phase so far:** about USD 0.04 in Lab 003 model and file search calls (the recordings and up to two hosted live requests; publishing itself is not billed), plus two Lab 001 rehearsal requests, against the owner's cap of USD 2. The vector store holds under 10 KB.

## 2026-10-26: hosted simulation on the lab platform

Environment: the owner-selected subscription, East US 2, resource group `rg-foundry-field-notes-labs` on a Linux B1 plan that already hosted Labs 001 and 002; deployed from the pre-publication build `f3d4681` on the same Windows 11 machine with the pinned SDK, Azure CLI and PowerShell 7. Times are UTC. Identifiers are left out on purpose; app names use `<suffix>`.

**Preview, read-only.** `./infra/Deploy-Labs.ps1 -Subscription <selected> -Labs 03 -WhatIfOnly` reused the Foundry resource, the sign-in registration, the plan tier (B1) and the chat deployment's capacity, and reported 2 to create (this lab's web app and its authentication settings), 2 to modify, 4 unchanged (resource group, sign-in identity, plan and a role assignment) and 3 ignored (the apps of Labs 001 and 002 and Lab 001's Foundry project). The 2 modifications were the noise the [platform guide](../../../docs/shared-azure-platform.md#preview-and-deploy) describes: removals of the Foundry account's `armFeatures`, `associatedProjects` and `defaultProject`, and of the chat deployment's `currentCapacity`, `raiPolicyName` and `versionUpgradeOption`. The web app's identity and settings were masked by what-if. Nothing changed in Azure, and the CLI's subscription was restored.

**Deployment.** `./infra/Deploy-Labs.ps1 -Subscription <selected> -Labs 03` exited 0 after about 6 minutes: locked publish, template deployment, one redirect URI added to the registration (2 to 3, the existing ones kept), and the build uploaded. No new federated credential was needed. Afterward:

- The apps of Labs 001 and 002 were last modified on 2026-10-15, still ran, and still answered anonymous requests with a redirect to sign-in. The Foundry account still lists Lab 001's project as its default and associated project, so the previewed removals were not applied. The latest subscription-scope deployment of the platform was the new one, `Succeeded`.
- This lab's app has the `UserAssigned` identity only (the sign-in identity), no system identity and no role assignment, and no `FOUNDRY_*` settings.

**Platform check, read-only.** After the app answered with a sign-in redirect (the first three requests timed out while the container started, about 2 minutes after the upload), `./scripts/Test-AzureLabs.ps1 -Labs 03 -ChatCapacity 100` passed 6 checks with exit 0, and the check of all three labs with the decision and chat capacities passed 27 of 27.

**Hosted run.** In a browser, the app redirected through Microsoft Entra, showed the signed-in account (App Service authentication works with the user-assigned identity alone) and offered **Simulation · hand-written drafts** with definition 2. **Draft clarifications** gave 3 of 3 drafted, 2 RFI needed, 1 no RFI needed and 0 blocked, with item 13's two quotes verified and the banner "Simulation ... No request was made". `/api/status` reported `foundryConfigured: false`, no recorded run, and the same definition hashes as the repository. No model was called.

**Resources of the plan** (Azure Monitor, one-minute points):

| Moment | Plan memory | Plan CPU |
| --- | --- | --- |
| Before: two apps, idle, 58 minutes | 72.6% average, 75.0% at most | 22% average, 57% at most |
| Deployment and cold start of the new app, about 7 minutes (04:23 to 04:29) | 75% to 82% | 95% to 100% |
| After, the first two minutes (04:30 and 04:31) | 74% to 75% | 61%, then 27% |
| After, with one open session of this lab, about 10 minutes (04:32 to 04:40) | 78% to 83% (83% at most) | 18% to 46%, with one spike to 79% at 04:33 from the verification requests |

The per-app working set was about 150 MB for this lab at startup and 168 to 214 MB with the open session, against 36 to 40 MB for each of Labs 001 and 002 in the same window. On B1's 1.75 GB, the third app fit with about 17% of memory left in this observation. These are one session on one day, no load test: each extra open session adds memory, and the readings do not show how memory behaves over days. B2 (3.50 GB) was not needed and was not tried.

Not verified: any live engine (there is none hosted), memory over several days or with several concurrent sessions, and a deployment from a clean machine. The browser reported a clipboard write during the synthetic click; this lab's source has no clipboard code.

## 2026-10-23: hosting preparation (nothing deployed)

Environment: the same Windows 11 machine, the pinned SDK, PowerShell 7 and Azure CLI. Smart App Control began blocking newly built unsigned binaries on this machine on the evening of 2026-10-22, so the .NET checks of this lab cannot run locally (see [troubleshooting](../README.md#troubleshooting)); GitHub Actions runs them. The PowerShell and Bicep checks below are not affected.

- Added the platform template for this lab ([infra/main.bicep](../infra/main.bicep)) and wired it into the platform template and `Deploy-Labs.ps1`. The Bicep builds with no warnings; this lab's template has exactly two resources, a web app and its authentication settings, and no role assignment.
- `./scripts/Test-AzureScripts.ps1`, which drives `Deploy-Labs.ps1 -WhatIfOnly` and `Test-AzureLabs.ps1` against a fake Azure CLI, passed: Lab 003 alone leaves Microsoft-Decision-1 out, a healthy three-lab platform passes with no Foundry role for this lab, 36 faults are reported (7 are for this lab: stopped app, missing callback, sign-in returning 401, an API path without sign-in, an anonymous 200, and a configured live endpoint or agent version), and every lab's project declares the linux-x64 runtime identifier with a matching lock file target. Adding a role assignment to this lab's template made the check fail, then the template was restored.
- Read-only look at the owner-selected platform (no change): the plan is Basic B1 with two lab apps running. Azure Monitor returned one hourly sample of the plan's memory in the last three days, 72.6% on average and 75.0% at most (2026-10-20, 18:00 UTC). That is too little to judge a third app; it is why the hosting plan measures memory after deployment. B1 has 1.75 GB and B2 3.50 GB; the Azure Retail Prices API listed Linux B1 at USD 0.017 and B2 at USD 0.034 per hour in East US 2 on 2026-10-23.

- A local locked `dotnet publish -r linux-x64 --self-contained` of this lab succeeded with the pinned SDK: an ELF `BidClarificationDesk` app host, the Linux runtime libraries and the static web assets, including Fluent UI's, in 350 files and 138 MB. The output was deleted. Smart App Control did not block the publish, because building is not running the app.

Not verified: the what-if against the real platform, the deployment and the hosted app. As of this date the lab was not deployed; the entry above records the preview, the deployment and the hosted run.

## 2026-10-22: review fixes

A GitHub Copilot review of the phase 2 pull request found six defects, all fixed with new offline checks: imported quantities and prices are bounded at 100,000,000 so the amount cannot overflow; an imported export with a review, reasons, differences or item of the wrong shape is reported as an error instead of crashing the page; simulation serves a draft only for the teaching line it was written for (same number, description and unit); the item 13 narrative appears only for the bundled lines; the export keeps an imported bid form's title; and the 20-character quote minimum applies after normalization, so padding a fragment with spaces does not make it evidence.

The fixes built cleanly with the pinned SDK, but Windows Application Control on the development machine blocked loading the rebuilt Lab 003 assemblies (`FileLoadException`, 0x800711C7), so their checks were not run locally. They run in the pull request's GitHub Actions validation; see the result for the commit.

## 2026-10-22: offline lab (phase 2)

Environment: Windows 11, .NET SDK 11.0.100-rc.1.26425.128 from the repository's `.dotnet` folder, PowerShell 7. No Azure resource was created and no live request was made.

- `./scripts/Validate.ps1` passed: locked restore and build of all projects, 77 Lab 003 offline checks, 26 Lab 003 HTTP checks against a temporary server, the startup checks for `Start-Demo.ps1 -Lab 3 -Offline`, the other labs' checks and local Markdown links.
- Browser, in-app preview at 1024 pixels, simulation, definition 2: **Draft clarifications** gave 3 / 3 drafted, 2 RFI needed, 1 no RFI needed, 0 blocked. Item 13 showed two **Quote verified** sources and six passing checks; item 19 no RFI with one verified quote; item 35 an RFI with two not-found entries.
- Fabricated-quote fault: all three lines blocked. Editing only item 13's subject kept it blocked with "quote 1 is not in measurement-and-payment.md". Replacing the quote with the real passage made it approvable; approving showed "Approved locally … Nothing was sent", and a further subject edit cleared the approval. The export, captured in the page without downloading, held the original fabricated quote with its failed Quotes check, the edited draft with passing checks, `approvedAt: null`, `sent: false`, the definition hash and the fault.
- Challenge line X1: 4 / 4 drafted, 1 blocked; the only failing check was "No contact details or links".
- Invalid-JSON fault: no draft shown; every line reported "The draft did not match its output contract: The draft is not valid JSON."
- Mobile emulation at 375 pixels with the edit form and inspector open: page scroll width equal to the viewport, no element wider than the viewport.

Found and fixed during this work: building with the `dotnet` on PATH resolved an installed 11.0 RC2 SDK, because `global.json` allows rolling forward to a later prerelease of the same feature band. That wrote RC2 framework versions into the new lock files and broke the locked restore that `Validate.ps1` runs with the RC1 SDK. The lock files were regenerated with the pinned RC1 SDK.

Not verified: any live Foundry behavior, including prompt agent versions, file search, structured output in an agent version, citations, `store: false` with file search, roles and costs. These are the open questions in the [design](../../../docs/designs/lab-003-bid-clarification-desk.md#open-questions-to-answer-in-phase-3).
