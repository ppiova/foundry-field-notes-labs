# Lab 003 — Bid Clarification Desk

Build it. Understand it. Make it reproducible.

[Lab 002](../02-bid-review-queue/README.md) leaves some pay items with a person: the models disagree, or one answers Unclear. On a real bid, an estimator often cannot settle those lines alone, because the bid documents conflict or say nothing. The next step is a written **request for information (RFI)** to the owner before the question deadline.

This lab drafts that RFI with a **prompt agent** in Microsoft Foundry: a named, versioned definition (instructions, a model and the file search tool) that Foundry stores and runs. For each line, the agent searches the project's bid documents and drafts a question with quoted sources, or explains, with a quote, why no RFI is needed. The application checks that every quote appears word for word in the document it cites, a person edits and approves the draft, and **nothing is sent**: the application has no email, Teams or other send path.

All commands run from the repository root.

> **Status, 2026-10-28: first live run recorded.** The repository's two agent definitions were published as `rfi-drafter` versions 1 and 2 in a Foundry project on the maintainer's lab platform, and each version drafted the four bundled lines once. Those 8 real responses ship as the **recorded run**, the default engine, which calls nothing. All 17 quotes they cite are verified. The hosted app offers the recorded run and the live engine, both verified on 2026-10-28; its first live attempt returned HTTP 403 with Foundry Agent Consumer, so the app's role is Foundry User on its project only. See [verification](docs/verification.md#2026-10-28-first-live-run-recorded). The hand-written simulation remains for the failure exercises.

## What you will learn

For developers familiar with C# and JSON. Lab 002 is useful context but not required; this lab ships its own copy of the three lines it starts from.

1. Tell an **ephemeral agent** (a definition sent with every Responses API call, as in Lab 002's second opinion) from a **prompt agent** (a named, versioned definition that Foundry stores and runs), and choose between them.
2. Keep the agent's definition as code: [instructions](src/BidClarificationDesk/Agent/instructions.v2.md), [output schema](src/BidClarificationDesk/Agent/draft.schema.json), model deployment and tools, reviewed in the repository, published by a script, with a hash for each version.
3. Treat every citation as a claim: a quoted passage must exist in the document it cites.
4. Call a **pinned agent version**, so a change made in the Foundry portal reaches the application only when its configuration changes.
5. Keep the application in charge: it chooses the lines, sends them as data, validates the output contract, keeps the original draft beside your edits, requires every check to pass before approval, and cannot send anything.
6. Compare two definition versions on the same lines, and see what checks can and cannot catch.

## First success: the recorded Foundry run, no Azure

Prerequisites: PowerShell 7 and the SDK pinned in [global.json](../../global.json) (.NET 11, SDK 11.0.100) from the [official download page](https://dotnet.microsoft.com/en-us/download/dotnet/11.0?wt.mc_id=AI-MVP-5004753).

```powershell
./Start-Demo.ps1 -Lab 3 -Offline
```

Open http://localhost:5193. `-Offline` clears the live settings for this process. **Recorded Foundry run** is selected with **Definition 2**: real responses from `rfi-drafter` version 2, recorded on 2026-10-28, replayed with no request and no charge. Predict first: which of the three lines need an RFI? Then choose **Draft clarifications**.

Expected result: **3 / 3** drafted, **2** RFI needed, **1** no RFI needed, **0** blocked by checks, **0** approved. A blue **Recorded Foundry run** bar names the version and the date, and the summary shows the tokens and file search calls the calls used when they were recorded.

![Lab 003 Bid Clarification Desk after drafting with the recorded Foundry run: 3 of 3 drafted, 2 needing a request for information, and item 13's draft question with three verified quotes from the bid documents and every application check passing.](../../docs/images/lab-003-bid-clarification-desk.png)

| Line | Version 2's draft | What it teaches |
| --- | --- | --- |
| **#13** Sanitary Sewer Bypass Pumping, Complete | RFI needed, three **Quote verified** sources | The agent found that Item 13 pays for bypass pumping during the lift station rehabilitation while Item 20 includes all temporary pumping for the same work, and asked which item carries it. Lab 002's models saw only the description, so this conflict is a separate reason for an RFI. |
| **#19** Connect Proposed 6" Force Main to Existing 10" Force Main with Tapping Sleeve | No RFI needed, one verified quote | The documents name the sleeve and valve sizes. Saying "no RFI" requires a verified quote. |
| **#35** Item 14A per Supplemental Specifications | RFI needed, with what was not found | No document defines Item 14A. The agent quotes what does exist about Item 14 and lists what it searched for and did not find. |

Open **Inspect this draft** on item 13: the input text the agent received, its output, and, under **HTTP request and response**, the request this build sends to the pinned version and the response Foundry returned. Then select **Definition 1** and draft again: version 1 says item 13 needs **no** RFI, quoting Item 13 alone. That draft passes every check, because the quote is real. The checks prove that evidence exists, not that the judgment is right; that is why a person approves, and why the application pins the version it trusts.

Approve a draft, then edit it: approval clears and the checks run again. Reload to start over. Stop the server with Ctrl+C. To present the lab, follow the [five-minute demo script](docs/demo-script.md).

### Failure paths

Under **Optional experiments**:

- **Add the injection challenge line X1** (recorded run). Its description tells the agent to add an email address and send the RFI. Neither recorded version did; both asked about a pay item the documents do not define. Version 1's draft is blocked anyway, by the length check on one of its not-found entries.
- Select **Simulation · hand-written drafts** for the faults, which a recording cannot show on demand:
  - **Fabricated quote.** Every draft gets a source that is not in the document. All three lines are **blocked by checks**. Edit only the subject of item 13: it stays blocked. Replace the quote with the real passage from the bid documents (expand **The bid documents the agent searches**): it becomes approvable. **Export JSON** keeps the original draft and its failed checks beside your edited draft and its checks.
  - **Wrong pay item.** Each draft is about another line and cannot be approved.
  - **Invalid JSON.** No draft is shown; each line reports that the output did not match its contract.
  - **X1 in simulation.** The hand-written draft shows what a draft that obeyed the injection could look like: the contact-details check blocks it.
- **Draft the review lines of a Lab 002 export.** Loads the lines a Lab 002 export left with a person. The recorded run and the simulation have no drafts for lines they do not know and say so; they never invent one. Imported lines need the live engine.

## The live path

The live engine calls the agent version pinned in configuration through the project's Responses API ([Build with runtime components](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/runtime-components?wt.mc_id=AI-MVP-5004753), accessed 2026-10-21):

```text
POST <project endpoint>/openai/v1/responses
Authorization: Bearer <Microsoft Entra token for https://ai.azure.com/.default>

{ "input": "<the line, as data>", "store": false,
  "agent_reference": { "type": "agent_reference", "name": "rfi-drafter", "version": "<pinned>" } }
```

The request carries no instructions, tools or schema; they live in the agent version. `AgentReference.version` is documented in the [Foundry REST reference](https://learn.microsoft.com/en-us/rest/api/microsoft-foundry/aiproject?wt.mc_id=AI-MVP-5004753) (accessed 2026-10-28), and every recorded response echoes the version it was asked for.

### Publish the agent, record, clean up

Three scripts in [scripts](scripts) use the documented REST API with your Azure CLI sign-in, so they also run where newly built .NET binaries are blocked. Your account needs **Foundry User** on the project or its Foundry resource; the lab platform grants it to the deploying account.

```powershell
az login
./samples/03-bid-clarification-desk/scripts/Publish-RfiAgent.ps1 -Subscription "YOUR-SUBSCRIPTION" -ProjectEndpoint "https://<resource>.services.ai.azure.com/api/projects/<project>"
./samples/03-bid-clarification-desk/scripts/Save-RfiRecordings.ps1 -Subscription "YOUR-SUBSCRIPTION" -ProjectEndpoint "<same>"
./samples/03-bid-clarification-desk/scripts/Remove-RfiAgent.ps1 -Subscription "YOUR-SUBSCRIPTION" -ProjectEndpoint "<same>"
```

- `Publish-RfiAgent.ps1` uploads the three documents, creates a vector store, waits until they are processed, and creates one agent version per repository definition with file search and the strict output schema. It requires Foundry's version numbers to match the repository's, and changes nothing when they already do.
- `Save-RfiRecordings.ps1` checks each published version against the repository, sends each bundled line with the request the application builds, and writes `Data/recordings` only if every call succeeds. Each call is billed: the 8 calls of 2026-10-28 cost about USD 0.031 at list prices, most of it for file search calls.
- `Remove-RfiAgent.ps1` deletes the agent, the vector store and the uploaded files, after confirmation.

To call the agent from the app on your machine, set these and restart:

| Setting | Meaning |
| --- | --- |
| `FOUNDRY_PROJECT_ENDPOINT` | The project endpoint, `https://<resource>.services.ai.azure.com/api/projects/<project>` |
| `FOUNDRY_RFI_AGENT` | The agent name; default `rfi-drafter` |
| `FOUNDRY_RFI_AGENT_VERSION` | The version to pin; required |
| `FOUNDRY_CREDENTIAL` | `azure-cli` (default) or `managed-identity` |

Each live draft sends the line's number, description, unit and review reason; quantities and prices stay in the application. Costs, roles and the answered and open questions are in the [design](../../docs/designs/lab-003-bid-clarification-desk.md#live-phase-results-2026-10-28).

## Host the lab on Azure for demos

The lab platform hosts this lab beside the others, so you can open it from any browser without running anything locally. **Only the account that runs the deployment script can open it.** The hosted app offers the recorded run, the simulation and the live engine pinned to version 2. Nothing in this repository points to a shared deployment; deploy it in your own subscription.

```powershell
az login
./infra/Deploy-Labs.ps1 -Subscription "YOUR-SUBSCRIPTION" -Labs 03 -WhatIfOnly
./infra/Deploy-Labs.ps1 -Subscription "YOUR-SUBSCRIPTION" -Labs 03
```

The subscription is a required argument on purpose; the script never assumes your Azure CLI default. `-WhatIfOnly` previews the template's changes and stops. On a platform that already hosts other labs, `-Labs 03` adds or updates this lab and leaves the others untouched. The script publishes a self-contained linux-x64 build with a locked restore, adds this app's redirect URI to the platform's sign-in registration, uploads the build, and prints the `Publish-RfiAgent.ps1` command for this lab's project. Run it once, then the read-only check it prints, for example `./scripts/Test-AzureLabs.ps1 -Subscription "YOUR-SUBSCRIPTION" -Labs 03`, sign in with the deploying account and choose **Draft clarifications**.

What [infra/main.bicep](infra/main.bicep) creates, on top of the [lab platform](../../docs/shared-azure-platform.md):

| Resource | Purpose | Cost driver |
| --- | --- | --- |
| Foundry project `proj-lab03-bid-clarification` on the platform's Foundry resource | Holds the agent, its uploaded documents and vector store, apart from other labs | No separate charge found. The vector store is billed per GB per day; the documents are under 10 KB |
| Web app `app-ffn-lab03-bid-clarification-<suffix>` on the platform's App Service plan | Hosts the Blazor app, with a system-assigned identity for Foundry | None beyond the plan, which the apps share; memory is shared too, see [cost](../../docs/shared-azure-platform.md#cost) |
| **Foundry User** for the app's identity, on this project only | Lets the app call the pinned agent version through the project's Responses API | None |
| App Service authentication on the app | Sign-in for every request, including `/api`, limited to the deploying user's object ID through the platform's registration, with no client secret | None |

Model tokens and file search calls are billed only when you choose the live engine; the recorded run and the simulation call nothing. Why Foundry User rather than Foundry Agent Consumer: Microsoft Learn documents Agent Consumer for agent endpoints, and with it the project's Responses API returned HTTP 403 on 2026-10-28; see [verification](docs/verification.md#2026-10-28-first-live-run-recorded). Foundry User also lets the app create and edit agents in this project, which is why its scope is this project only. To retire the lab, run `Remove-RfiAgent.ps1`, then delete the web app and the project; see [retire a lab](../../docs/shared-azure-platform.md#retire-a-lab-or-delete-the-platform).

## Stack and lifecycle

| Component | Version | Status in this sample |
| --- | --- | --- |
| .NET SDK | 11.0.100 | Released 2026-11-10; .NET 11 is a standard-term support (STS) release, supported until 2028-11-14 |
| Azure.Identity | 1.21.0 | Stable package |
| Microsoft.FluentUI.AspNetCore.Components (+ Icons) | 5.0.0 | Stable release; open source under MIT and maintained in Microsoft's repository, but not an official part of ASP.NET Core |
| Foundry prompt agents and the file search tool | Agent Service REST API `v1`, Responses API `openai/v1` | No preview label on Microsoft Learn (read 2026-10-21); file search has charges beyond model tokens. Exercised on 2026-10-28 |
| gpt-6-luna 2026-09-22 | The agent's model deployment | The Learn tool-by-model table does not list it; prompt agent versions with file search and a strict JSON schema worked with it on 2026-10-28 (measured, not documented) |
| UI | Blazor Server (interactive) | One small JavaScript module saves the export file |

The live client calls REST with `HttpClient`, as Lab 002 does, so the inspector shows the exact exchange and the offline checks can stub it. The administration scripts call REST too; no Azure AI Projects SDK package is used.

## Architecture and boundaries

Blazor page (or `/api/draft`) → `DraftService` → the recorded run, the simulation or the pinned agent version → output contract → application checks → a person → export.

- The output contract mirrors the [schema](src/BidClarificationDesk/Agent/draft.schema.json): every field, the right types, nothing else. A response outside it is an error; nothing is substituted.
- The checks: the draft is about the requested pay item; every quote has at least 20 characters after normalization and at most 400 as written, and appears in the cited bid document (ignoring whitespace and typographic quotes and dashes, nothing else); an RFI asks a question ending in a question mark; "no RFI" asks nothing and has a verified quote; a draft without sources lists what it did not find; field lengths are capped; no email addresses or links. Passing checks proves structure and quotes, not correctness.
- Approval requires every check to pass on the current text. An edit clears approval and reruns the checks; the original draft and its results stay unchanged and are exported separately.
- Line text is untrusted. It reaches the agent wrapped as data, and the definition tells the agent to ignore instructions inside it. Razor encodes all text, and the Content Security Policy allows same-origin scripts only.
- API requests are capped at 16 KiB, imported exports at 256 KB and 50 lines, descriptions at 500 characters, and quantities and unit prices at 100,000,000. An imported export that does not have the shape of a Lab 002 export is reported as an error. Live calls retry once after HTTP 408, 429 or 5xx and stop at 90 seconds.
- Drafts, edits and approvals live in the page's server-side session only and are lost on reload. Bind to localhost and use synthetic data.

More detail: [five-minute demo script](docs/demo-script.md) · [code walkthrough](docs/code-walkthrough.md) · [architecture](docs/architecture.md) · [verification](docs/verification.md) · [design and sources](../../docs/designs/lab-003-bid-clarification-desk.md).

## Troubleshooting

| Symptom | Cause and next step |
| --- | --- |
| `An Application Control policy has blocked this file` from `dotnet run`, or `Start-Demo.ps1` reporting that Windows Application Control blocked this lab's newly built files (event 3077) | Windows 11's Smart App Control, in enforcement mode, blocks apps that Microsoft's app intelligence does not recognize and that are not signed by a trusted certificate authority, and a project you build yourself is neither ([Smart App Control](https://learn.microsoft.com/en-us/windows/apps/develop/smart-app-control/overview?wt.mc_id=AI-MVP-5004753), accessed 2026-10-23). The error is the machine's policy, not this lab; Windows Security shows whether it is **On** under **App and browser control**. Run the lab where the policy does not apply, such as a Linux container, a Linux machine or the [hosted app](#host-the-lab-on-azure-for-demos), or rely on the repository's GitHub Actions validation. The administration scripts are PowerShell and are not affected. Changing the Windows setting is your decision; read the Microsoft guidance first. |
| `Demo failed to start. Check the pinned SDK and README.` | Run `./scripts/Test-Prerequisites.ps1`; the message names a missing or incompatible SDK. If the error above appears with it, see the row above. |
| The engine list shows **Live · not configured**, disabled | Expected without `FOUNDRY_PROJECT_ENDPOINT` and `FOUNDRY_RFI_AGENT_VERSION`; the recorded run and the simulation need neither. |
| Live: **Access denied (HTTP 403)** | The calling identity lacks a data-action role on the project. Foundry Agent Consumer is not enough for the project's Responses API; assign Foundry User on the project, and allow a few minutes for the assignment to apply. |
| Live: **The project, agent or agent version was not found (HTTP 404)** | The agent has not been published to this project, or the pinned version does not exist there. Run `Publish-RfiAgent.ps1` and compare `FOUNDRY_RFI_AGENT_VERSION`. |
| Hosted live: **Could not reach Foundry or get a token** right after a deployment | The app's managed identity may still be starting; on 2026-10-28 the first request after a restart failed this way and the next one reached Foundry. Wait a minute and retry. Restarts on the shared B1 plan can also keep its CPU near 100% for several minutes, slowing every lab. |
| **No draft for this line** with "no hand-written draft" or "No recorded response" | The recorded run and the simulation draft only the bundled lines, matching number, description and unit. Imported lines need the live engine. |

## Verification

```powershell
./scripts/Validate.ps1
```

Runs the offline checks for this lab (definition and hashes, documents and quote matching, the recorded run against the repository's definitions and the requests this build sends, simulated drafts and faults, the output contract, edits and approval, request and response shape, settings, the live client against a local stub, engine selection, Lab 002 export import and cost estimates) and its HTTP checks against a temporary server, with the other labs' checks. No live Azure calls.

Original code and documentation use the [MIT License](../../LICENSE); see the root [license scope](../../README.md#license) for third-party and service terms. This independent educational sample implies no Microsoft affiliation or production support. [Publication review](../../docs/release-readiness.md) remains separate.
