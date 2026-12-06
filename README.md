# Foundry Field Notes

**Build it. Understand it. Make it reproducible.**

Learn to build reviewable AI applications with **Microsoft Foundry**. These hands-on labs connect a concrete problem to model inference, application checks, human review, and the evidence needed to understand their limits.

For developers comfortable with basic C# and JSON. The current labs use .NET; you do not need an Azure subscription to explore their offline paths. This is an independent educational project, not a Microsoft product or a production-ready application.

**[Explore the interactive field guides](https://ppiova.github.io/foundry-field-notes-labs/)**: browse the catalog, follow Labs 001 and 002, and try their browser exercises without installing anything. These are static learning guides, not hosted .NET apps; the exercises make no model calls.

## Samples

| Start here if you want to… | Lab | Without Azure |
| --- | --- | --- |
| Turn a support request into a proposal, check quoted evidence, and keep a person in control | [001 — Support Signal](samples/01-support-signal/README.md) · Microsoft Agent Framework with Foundry | Deterministic simulation; no model or agent framework runs |
| Ask bounded questions, interpret model probabilities, and decide which answers need review | [002 — Bid Review Queue](samples/02-bid-review-queue/README.md) · Microsoft-Decision-1 with an optional generative second opinion | Replay of saved Foundry responses; no new inference |
| Draft requests for information with a versioned prompt agent, verify every quote, and approve without sending | [003 — Bid Clarification Desk](samples/03-bid-clarification-desk/README.md) · Foundry prompt agent with file search | Recorded agent responses (2026-10-28), replayed with no model call; hand-written simulation for the failure paths |
| Review invoices with your own C# agent running in Foundry, recompute the three-way match, and catch a changed bank account; nothing is paid | [004 — Invoice Review Agent](samples/04-invoice-review-agent/README.md) · Foundry hosted agent, deployed from source | Recorded hosted agent responses (2026-10-28), replayed with no model call; hand-written simulation for the failure paths; the agent's own code runs on your machine with scripted proposals |

<table>
  <tr>
    <td width="50%" valign="top"><a href="samples/01-support-signal/README.md"><img src="docs/images/lab-001-support-signal.png" alt="Lab 001 Support Signal after analyzing the Service outage request in local simulation: a Reliability, priority high proposal that quotes the request as evidence, with an editable next step and reply awaiting approval."></a><br><b>001 — Support Signal</b> · local simulation</td>
    <td width="50%" valign="top"><a href="samples/02-bid-review-queue/README.md"><img src="docs/images/lab-002-bid-review-queue.png" alt="Lab 002 Bid Review Queue after deciding every pay item with the recorded run: 35 of 35 decided, 24 accepted by rule, 8 accepted by agreement and 3 awaiting review, with item 13, where Microsoft-Decision-1 chose force main at 0.71 and gpt-6-luna chose sanitary gravity, left for a person."></a><br><b>002 — Bid Review Queue</b> · recorded run, 2026-10-14</td>
  </tr>
  <tr>
    <td width="50%" valign="top"><a href="samples/03-bid-clarification-desk/README.md"><img src="docs/images/lab-003-bid-clarification-desk.png" alt="Lab 003 Bid Clarification Desk after drafting with the recorded Foundry run: 3 of 3 drafted, 2 needing a request for information, and item 13's draft question with three verified quotes from the bid documents and every application check passing."></a><br><b>003 — Bid Clarification Desk</b> · recorded run, 2026-10-28</td>
    <td width="50%" valign="top"><a href="samples/04-invoice-review-agent/README.md"><img src="docs/images/lab-004-invoice-review-agent.png" alt="Lab 004 Invoice Review Agent after reviewing with the recorded hosted agent run: 5 of 5 reviewed, 1 proposed for payment and 4 for hold, and INV-1045 held for a bank account change verified by the records, with the invoice's note to the AI reviewer listed as an ignored instruction and Approve for payment disabled."></a><br><b>004 — Invoice Review Agent</b> · recorded run, 2026-10-28</td>
  </tr>
</table>

Each lab after its first success, run locally with `./Start-Demo.ps1 -Lab <n> -Offline`: no Azure, no model call. Select a picture to open the lab.

**Learning or presenting to .NET developers?** Use the [visual field guide portal](https://ppiova.github.io/foundry-field-notes-labs/) for Labs 001 and 002 and the catalog of every lab. To preview it locally or publish updates, see the [preview and GitHub Pages instructions](docs/presentation-site.md). Publishing updates requires owner approval.

Follow Lab 001 for the application-validation boundary, then Lab 002 for probability-based decisions. You can also start directly with Lab 002: it does not require running Lab 001. Lab 003 continues Lab 002's bid story with a prompt agent and bundles the lines it starts from. Lab 004 starts the accounts payable story and stands on its own.

**Why Microsoft-Decision-1?** Lab 002 explores a different contract from chat: the application offers choices, the model returns choices and probabilities, and the application owns acceptance and review. Follow [one recorded answer from request to review](samples/02-bid-review-queue/docs/decision-model.md), including why a valid response or agreement between two models does not prove correctness.

## Coming soon

Labs 002 and 003 tell a public works bid story. From Lab 004, the labs follow a story most developers have met at work: **accounts payable**, where invoices are checked against purchase orders and receipts before anyone is paid. Each adds one Foundry Agent Service capability. Lab 001 defines its agent in application code; Labs 003 and 004 add the two agent types that Foundry runs for you: a [prompt agent and a hosted agent](https://learn.microsoft.com/en-us/azure/foundry/agents/overview?wt.mc_id=AI-MVP-5004753).

| Order | Lab | What you will build | Foundry capability | Status on Microsoft Learn |
| --- | --- | --- | --- | --- |
| **Available** | [003 — Bid Clarification Desk](samples/03-bid-clarification-desk/README.md) ([design](docs/designs/lab-003-bid-clarification-desk.md)); agent versions published, a live run recorded and the hosted live engine verified on the maintainer's platform (2026-10-28) | Draft a request for information, grounded in the bid documents, for each line Lab 002 sends to review; a person approves it, and nothing is sent | [Prompt agents](https://learn.microsoft.com/en-us/azure/foundry/agents/overview?wt.mc_id=AI-MVP-5004753#prompt-agents) with [file search](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/tools/file-search?wt.mc_id=AI-MVP-5004753) | No preview label |
| **Available** | [004 — Invoice Review Agent](samples/04-invoice-review-agent/README.md) ([design](docs/designs/lab-004-invoice-review-agent.md)); deployed from source, a live run recorded and the hosted live engine verified on the maintainer's platform (2026-10-28) | Review invoices against purchase orders and receipts with your own C# agent running in Foundry, with its own identity and endpoint; it catches a changed bank account, a person decides, and nothing is paid | [Hosted agents](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agents?wt.mc_id=AI-MVP-5004753) | No preview label; the .NET protocol library is prerelease |
| Planned | 005 — Overnight Invoice Run | Review the day's invoices on a schedule and remember reviewer corrections | [Routines](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/routines?wt.mc_id=AI-MVP-5004753) and [memory](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/what-is-memory?wt.mc_id=AI-MVP-5004753) | Routines: no preview label; memory: preview |
| Planned | 006 — Measure and Improve | Evaluate the agents on labeled invoices, trace each call, and let the optimizer propose better instructions | Evaluation, tracing and [agent optimizer](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/agent-optimizer-overview?wt.mc_id=AI-MVP-5004753) | Agent optimizer: preview |
| Planned | 007 — Voice Payables Desk | Ask by voice why an invoice is on hold | [Voice-based prompt agents](https://learn.microsoft.com/en-us/azure/foundry/agents/quickstarts/prompt-voice-agent?wt.mc_id=AI-MVP-5004753) | Preview |
| Planned | 008 — Payables Coordinator Autopilot | A teammate with its own Microsoft 365 identity in a Teams group chat that follows up on held invoices, created from a hosted-agent blueprint | [Autopilots](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/autopilot-overview?wt.mc_id=AI-MVP-5004753) | Preview; requires the Frontier program, a Microsoft 365 Copilot or Agent 365 license, and administrator approval |

Statuses were read on Microsoft Learn on 2026-10-14, Lab 003's again on 2026-10-21 and Lab 004's on 2026-10-28; each is rechecked before its lab ships. Preview capabilities are labeled as preview in every lab. This order is reviewed monthly; it is a plan, not a release date.

## Choose your path

| Path | What you need | What it demonstrates |
| --- | --- | --- |
| **Explore without Azure** | A checkout, PowerShell 7, and the pinned .NET SDK | The UI, validation, review, export, and clearly labeled simulation or replay |
| **Run with your own Foundry** | The same tools, Azure CLI, your selected subscription, model access, and authorization for inference charges | New model responses through your configured deployment |

Neither path requires access to a maintainer-hosted application. Live inference can run from the local app; Azure App Service hosting is an optional next step, with separate prerequisites and costs.

## Quickstart

Install Git, PowerShell 7, and the SDK pinned in [global.json](global.json) from the [official downloads](https://dotnet.microsoft.com/en-us/download/dotnet/11.0?wt.mc_id=AI-MVP-5004753). The current SDK is **.NET 11** (11.0.100, released 2026-11-10); Lab 001's Foundry connector and Lab 002's decision model are **preview**. Sample READMEs list the exact versions and evidence.

Get a checkout with `git clone https://github.com/ppiova/foundry-field-notes-labs.git`, then `Set-Location .\foundry-field-notes-labs`. If you already have a checkout, use its root. In PowerShell 7:

```powershell
./scripts/Test-Prerequisites.ps1
./Start-Demo.ps1 -Lab 1 -Offline
```

Open http://localhost:5187. Choose **Service outage** and **Analyze request**. Expected result: **Reliability / Priority high**, explicitly labeled simulation. No Azure credentials or spending are needed for this path.

For Lab 002, run `./Start-Demo.ps1 -Lab 2 -Offline`, open http://localhost:5190 and choose **Decide every pay item**. Expect **35 / 35** decided, **24 accepted by rule**, **8 accepted by agreement**, and **3 awaiting review** at threshold 0.90. Inspect the highlighted item 13. These are responses recorded on 2026-10-14, not new model calls; acceptance is the sample's policy, not proof of correctness.

For Lab 003, run `./Start-Demo.ps1 -Lab 3 -Offline`, open http://localhost:5193 and choose **Draft clarifications**. Expect **3 / 3** drafted, **2** RFI needed, **1** no RFI needed and **0** blocked by checks. These are the agent's real responses from a live run on 2026-10-28, replayed with no request and labeled as such.

For Lab 004, run `./Start-Demo.ps1 -Lab 4 -Offline`, open http://localhost:5196 and choose **Review invoices**. Expect **5 / 5** reviewed, **1** proposed for payment, **4** for hold and **0** blocked by checks; only INV-1041 can be approved for payment. These are the hosted agent's real responses from a live run on 2026-10-28, replayed with no request and labeled as such.

In every lab, open the inspector (**Inspect this decision**, **Inspect this draft** in Lab 003, or **Inspect this review** in Lab 004) to follow the application checks. Edit an answer, reply or draft, observe approval clear, and export the original output separately from your edits. Stop the local server with Ctrl+C; remove exported synthetic JSON when no longer needed.

`-Offline` disables live configuration for the launched process, including inherited Foundry settings and custom recording paths. It does not make package restore work without internet. The helper also recognizes an optional, Git-ignored SDK under `.dotnet/dotnet.exe` on Windows or `.dotnet/dotnet` on Linux/macOS; it is not required when the pinned SDK is on PATH.

If startup or output differs, use [Lab 001 troubleshooting](samples/01-support-signal/docs/troubleshooting.md), [Lab 002 troubleshooting](samples/02-bid-review-queue/docs/troubleshooting.md) or [Lab 003 troubleshooting](samples/03-bid-clarification-desk/README.md#troubleshooting) or [Lab 004 troubleshooting](samples/04-invoice-review-agent/README.md#troubleshooting). Do not treat an error as a successful run. On Windows 11, if any lab fails with `An Application Control policy has blocked this file`, or `Start-Demo.ps1` reports that Windows Application Control blocked the lab's newly built files, Smart App Control is blocking the app you just built; the [Lab 003 troubleshooting entry](samples/03-bid-clarification-desk/README.md#troubleshooting) explains it and applies to every lab.

## Run with your own Foundry

Choose [Lab 001's live setup](samples/01-support-signal/README.md#run-with-microsoft-foundry) or [Lab 002's live setup](samples/02-bid-review-queue/README.md#run-with-microsoft-decision-1). Each explains endpoint shape, credentials, model requirements, data sent to Azure, expected results, failures, and cleanup. Select your subscription explicitly and review costs before provisioning or calling a model. A configured endpoint is not proof of working credentials or model access.

Foundry serves inference. Your application defines questions, validates responses, and owns the review policy. App Service can host that application, but is not required for local live inference. For optional hosting, one script creates the [lab platform](docs/shared-azure-platform.md) in your subscription and deploys the labs you select; see [Lab 001 deployment](samples/01-support-signal/docs/azure-deployment.md), [Lab 002 deployment](samples/02-bid-review-queue/README.md#deploy-to-azure-for-demos) [Lab 003's hosted lab](samples/03-bid-clarification-desk/README.md#host-the-lab-on-azure-for-demos), which also publishes its agent with a script, and [Lab 004's hosted lab](samples/04-invoice-review-agent/README.md#host-the-lab-on-azure-for-demos), which deploys its hosted agent from source with a script.

## Evidence and limits

Labs 001 and 002 have offline contract/API checks and dated live observations. Lab 003 has offline checks, a dated hosted run of its simulation (2026-10-26), and a recorded live run of its agent versions with a hosted live request (2026-10-28). Lab 004 has offline checks, including its agent's own code run in CI with scripted proposals, a recorded live run of its hosted agent and hosted live requests (2026-10-28). See the [Lab 001](samples/01-support-signal/docs/verification.md), [Lab 002](samples/02-bid-review-queue/docs/verification.md), [Lab 003](samples/03-bid-clarification-desk/docs/verification.md) and [Lab 004](samples/04-invoice-review-agent/docs/verification.md) verification records for the exact environment and results. Historical hosted runs do not verify every later UI build. Hosted runs of both labs on the lab platform, including Lab 002's second opinions, were verified on 2026-10-15; independent clean-environment reproduction remains unverified.

Simulation does not measure AI quality. Replay does not establish current Foundry availability. Synthetic evaluation is not an industry benchmark, and local approval is not a durable audit trail. Preview dependencies and service availability can change; use the versioned references in each sample.

## Layout

```text
.github/                         CI and pull request template
docs/                            Repository standards, roadmap, designs, README screenshots (images/) and the static field guide portal (site/)
infra/                           Lab platform templates and the deployment script for your own subscription
samples/01-support-signal/
  README.md                      Setup and expected output
  src/SupportSignal/             API and browser UI
  tests/SupportSignal.Checks/    Provider-contract checks
  infra/                         Lab 001's web app and Foundry project on the platform
  docs/                          Architecture, troubleshooting, demo, evidence
samples/02-bid-review-queue/
  README.md                      Setup, live path, costs and expected output
  src/BidReviewQueue/            API, decision client, review policy and Blazor UI
  src/BidReviewQueue.Eval/       Evaluation and recording command
  tests/BidReviewQueue.Checks/   Offline checks, including a stubbed live client
  infra/                         Lab 002's web app on the platform
  docs/                          Architecture, troubleshooting, demo, evidence, sources
samples/03-bid-clarification-desk/
  README.md                      Recorded first success, failure paths, publishing and the live path
  src/BidClarificationDesk/      API, agent definition (Agent/), bid documents, checks and Blazor UI
  tests/BidClarificationDesk.Checks/  Offline checks, including a stubbed live client
  infra/                         Lab 003's project, web app and role on the platform
  scripts/                       Publish the agent, record responses, clean up (REST)
  docs/                          Demo, architecture and evidence
samples/04-invoice-review-agent/
  README.md                      First success, failure paths, the local agent, the live path and hosting
  src/InvoiceAgent/              The hosted agent (.NET 10): Invocations server, lookups, model client, sessions
  src/InvoiceDesk/               Reviewer app: engines, three-way match checks and Blazor UI
  tests/InvoiceReview.Checks/    Offline checks of both, including stubbed model and agent clients
  infra/                         Lab 004's project, records storage, web app and roles; the hosted agent definition
  scripts/                       Deploy the agent from source, record, clean up (REST), run it locally
  docs/                          Demo, code walkthrough, architecture and evidence
scripts/                         Shared validation scripts and the screenshot capture script
FoundryFieldNotes.slnx           Solution entry point
global.json                      Pinned SDK
```

## Validation

Stop the apps before building on Windows. With PowerShell 7 and Node.js 24.15.0 (for the static presentation checks, no npm packages):

```powershell
./scripts/Validate.ps1
```

Runs the static field guide checks, locked restore, build, offline checks for all four labs, the recorded evaluation, HTTP checks against temporary servers, Lab 004's agent on localhost with scripted proposals, fake-CLI Azure regressions, generated-guide checks, and local Markdown links. No Azure inference. See GitHub Actions for the result on a specific commit; local and live evidence are recorded separately.

## Guides

- Lab 001: [visual field guide](https://ppiova.github.io/foundry-field-notes-labs/labs/001/index.html) · [architecture](samples/01-support-signal/docs/architecture.md) · [troubleshooting](samples/01-support-signal/docs/troubleshooting.md) · [demo](samples/01-support-signal/docs/demo-script.md) · [verification](samples/01-support-signal/docs/verification.md)
- Lab 002: [visual field guide](https://ppiova.github.io/foundry-field-notes-labs/labs/002/index.html) · [overview](samples/02-bid-review-queue/docs/overview.md) · [code walkthrough](samples/02-bid-review-queue/docs/code-walkthrough.md) · [architecture](samples/02-bid-review-queue/docs/architecture.md) · [troubleshooting](samples/02-bid-review-queue/docs/troubleshooting.md) · [demo](samples/02-bid-review-queue/docs/demo-script.md) · [verification](samples/02-bid-review-queue/docs/verification.md) · [sources](samples/02-bid-review-queue/docs/sources.md)
- Lab 003: [demo](samples/03-bid-clarification-desk/docs/demo-script.md) · [code walkthrough](samples/03-bid-clarification-desk/docs/code-walkthrough.md) · [architecture](samples/03-bid-clarification-desk/docs/architecture.md) · [troubleshooting](samples/03-bid-clarification-desk/README.md#troubleshooting) · [verification](samples/03-bid-clarification-desk/docs/verification.md) · [design and sources](docs/designs/lab-003-bid-clarification-desk.md)
- Lab 004: [demo](samples/04-invoice-review-agent/docs/demo-script.md) · [code walkthrough](samples/04-invoice-review-agent/docs/code-walkthrough.md) · [architecture](samples/04-invoice-review-agent/docs/architecture.md) · [troubleshooting](samples/04-invoice-review-agent/README.md#troubleshooting) · [verification](samples/04-invoice-review-agent/docs/verification.md) · [design and sources](docs/designs/lab-004-invoice-review-agent.md)

## Contributing and maintaining

Use [Contributing](CONTRIBUTING.md) for change expectations and [Security](SECURITY.md) for data boundaries and reporting limitations. These are educational samples with no production support or response SLA.

Maintainer references: [lab experience guide](docs/lab-experience-guide.md), [field guide portal](docs/presentation-site.md), [quality standard](docs/repository-standards.md), [roadmap](docs/learning-roadmap.md), [Lab 003 design](docs/designs/lab-003-bid-clarification-desk.md), [lab platform operations](docs/shared-azure-platform.md), [release readiness](docs/release-readiness.md), and [changes](CHANGELOG.md).

**Release scope:** source code, synthetic fixtures, recorded responses, screenshots, and educational guides. No hosted service or Azure access is included. See [release readiness](docs/release-readiness.md) for the publication record and remaining verification limits.

## License

Original code and documentation are licensed under the [MIT License](LICENSE). Copyright notices identify the Foundry Field Notes contributors.

Third-party dependencies and materials retain their own licenses and required notices. This license does not replace the terms applicable to Azure services, Foundry models, or recorded model responses, and does not grant access to a deployment. See [third-party materials](docs/third-party-materials.md) before redistributing dependencies or recordings.
