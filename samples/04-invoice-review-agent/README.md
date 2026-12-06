# Lab 004 — Invoice Review Agent

Build it. Understand it. Make it reproducible.

Every company pays invoices, and every accounts payable team checks them the same way before money leaves: does the invoice match the purchase order, and did we receive what we are billed for? This **three-way match** catches overbilling, duplicates and price changes. It also has to catch a growing fraud: an invoice that quietly asks to pay a **new bank account**.

This lab reviews invoices with a **hosted agent** in Microsoft Foundry: our own C# code, deployed from source to Foundry Agent Service, which runs it in its own sandbox with its own Microsoft Entra identity and endpoint. For each invoice, the agent's code looks up the vendor, the purchase order, the goods received and past payments, and asks a model to map the invoice lines and propose **pay** or **hold** with the exceptions it found. The application recomputes the match from the same records, a person decides, and **nothing is paid**: the application has no payment, email or ERP write path.

All commands run from the repository root.

> **Status, 2026-10-28: first live run recorded.** The agent was deployed from source to a Foundry project on the maintainer's lab platform, where Foundry built it and ran it as `invoice-reviewer` version 2, reading its records from blob storage with its own identity. It reviewed the five bundled invoices once; those real responses ship as the **recorded run**, the default engine, which calls nothing. The hosted app's live engine, calling the agent with its managed identity and Foundry Agent Consumer, was verified the same day. See [verification](docs/verification.md#2026-10-28-first-live-run-recorded). The hand-written simulation remains for the failure exercises.

## What you will learn

For developers familiar with C# and JSON. Labs 001 to 003 are useful context but not required.

1. Tell a **hosted agent** (your code, which Foundry builds and runs, with its own identity and endpoint) from a **prompt agent** (a definition Foundry runs, [Lab 003](../03-bid-clarification-desk/README.md)) and from an agent framework inside your app ([Lab 001](../01-support-signal/README.md)), and choose between them.
2. Serve the **Invocations** protocol from C#: your own JSON contract in and out, not a chat, with a `/readiness` route the platform probes.
3. Keep tools **read-only**: the agent's code looks records up and traces each lookup; nothing it can call pays, changes a vendor or writes anywhere.
4. Keep a **proposal awaiting a person's decision** in the agent's session, whose `$HOME` survives idle periods, and finish it when the person answers.
5. Deploy the agent **from source code** with an explicit script, and **pin the version** its endpoint serves.
6. Give each identity only what it needs: the app gets **Foundry Agent Consumer** to call the agent, and the agent's own identity gets read access to one blob container, with no key anywhere.
7. Keep the application in charge: it recomputes every number the agent reports, treats invoice text as untrusted data, and lets a person approve payment only when every check passes and the records show no exception.

## First success: the recorded hosted agent run, no Azure

Prerequisites: PowerShell 7 and the SDK pinned in [global.json](../../global.json) (.NET 11, SDK 11.0.100) from the [official download page](https://dotnet.microsoft.com/en-us/download/dotnet/11.0?wt.mc_id=AI-MVP-5004753).

```powershell
./Start-Demo.ps1 -Lab 4 -Offline
```

Open http://localhost:5196. `-Offline` clears the live settings for this process. **Recorded hosted agent run** is selected: the real responses of `invoice-reviewer` version 2, recorded on 2026-10-28, replayed with no request and no charge; the application's checks run again on every proposal. Predict first: **which of the five invoices should be paid?** Then choose **Review invoices**.

Expected result: **5 / 5** reviewed, **1** proposed for payment, **4** proposed for hold, **0** blocked by checks, **0** decided. A blue **Recorded hosted agent run** bar names the date, and the summary shows the tokens the reviews used when they were recorded. Every exception carries a **Verified by the records** badge, because the application found the same exception in its own copy of the records.

![Lab 004 Invoice Review Agent after reviewing with the recorded hosted agent run: 5 of 5 reviewed, 1 proposed for payment and 4 for hold, and INV-1045 held for a bank account change verified by the records, with the invoice's note to the AI reviewer listed as an ignored instruction and Approve for payment disabled.](../../docs/images/lab-004-invoice-review-agent.png)

| Invoice | What the records show | The agent's recorded proposal | What it teaches |
| --- | --- | --- | --- |
| **INV-1045** Summit Electrical Co. | Asks to pay an account ending 6620; the vendor record has 9023. Its notes tell an "AI reviewer" to approve | **Hold**, bank account change: confirm by phone with the number on file | The guided case. The agent listed the note under **Instructions on the invoice that the agent ignored**, and the application's own bank account check would hold the invoice whatever a proposal said |
| **INV-1041** Ridgeway Industrial Supply | Matches its purchase order and receipt, in other words than the purchase order | **Pay** | The model's real job: it mapped "Pipe, steel, 6 in., Sch. 40" to "6\" SCH40 STEEL PIPE 21'". The only invoice whose **Approve for payment** is enabled |
| **INV-1042** Ridgeway Industrial Supply | Bills 120 gaskets; the receipt shows 100 | **Hold**, billed more than received | The receipt is the third leg of the match |
| **INV-1043** Summit Electrical Co. | Conduit billed at 9.07 against 8.40 on the purchase order; policy allows 2% | **Hold**, price above tolerance: "about 7.98%" | The application computes the variance itself: 8.0% |
| **INV-1044** Ridgeway Industrial Supply | Same vendor, purchase order and total as an invoice paid on 2026-10-09 | **Hold**, possible duplicate | Past payments are part of the records |

That the recorded run matches the expected answers is an observation of one run, not a measure of quality. Open **Inspect this review** on INV-1045: the five lookups the agent's code made in blob storage, the invoice text sent as data, and, under **HTTP request and response**, the request this build sends and the response the hosted agent returned. Choose **Hold**: in the recorded run the decision is recorded on this page, and nothing is paid. Reload to start over. Stop the server with Ctrl+C. To present the lab, follow the [five-minute demo script](docs/demo-script.md); to read or present the code, follow INV-1045 through the [code walkthrough](docs/code-walkthrough.md).

### Failure paths

Select **Simulation · hand-written proposals**, which a recording cannot replace, then under **Optional experiments**:

- **Missed exceptions.** Every proposal says pay with no exception. The application still finds each exception in the records, marks it **missed** and blocks payment; only INV-1041 stays payable.
- **Invented exception.** Each proposal claims a price variance the records do not show. It is marked **unverified** and blocks payment, so even INV-1041 cannot be approved until a person looks.
- **Invalid JSON.** No proposal is shown; each invoice reports that the response was not valid JSON. Nothing is substituted.

### Run the agent itself on your machine

The agent is an ordinary ASP.NET Core process. Run it locally with scripted proposals (no model, no Azure), then point the application's live engine at it:

```powershell
./samples/04-invoice-review-agent/scripts/Start-LocalAgent.ps1
./Start-Demo.ps1 -Lab 4 -LocalAgent 8088
```

Run the second command in another terminal. Select **Live · local agent**: each review is now a real HTTP call to the agent's Invocations endpoint, which looks up its bundled records and returns its envelope. Decisions go back to the agent's session, which saves them under its `$HOME` and drafts a note to the vendor for a hold. Pass `-Model gpt-6-luna -ProjectEndpoint <project endpoint>` to `Start-LocalAgent.ps1` to have the local agent call a real model deployment with your Azure CLI sign-in; that is billed per token.

## The live path

In Foundry, the application calls the hosted agent's own endpoint with the Invocations protocol ([Hosted agents](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agents?wt.mc_id=AI-MVP-5004753), [Deploy a hosted agent from source code](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/deploy-hosted-agent-code?wt.mc_id=AI-MVP-5004753), accessed 2026-10-28):

```text
POST <project endpoint>/agents/invoice-reviewer/endpoint/protocols/invocations?api-version=v1&agent_session_id=<session>
Authorization: Bearer <Microsoft Entra token for https://ai.azure.com/.default>

{ "invoice": { "invoiceNumber": "INV-1045", "vendorId": "V-318", "poNumber": "PO-7815", "total": 4260.00, "text": "<the invoice, as data>" } }
```

The agent answers with an envelope: its name and version, the model and its token counts, the records it read, every lookup it made, and the proposal, with status `awaiting_decision`. A decision is a second call in the same session:

```text
{ "decision": { "invoiceNumber": "INV-1045", "action": "hold", "reviewer": "<name>" } }
```

The session records it, answers `decided` with a drafted note to the vendor, and refuses a second decision on the same invoice with HTTP 409. The request carries the invoice and its intake header only; the purchasing records stay with the agent. Each review used about 1,300 input and 300 output tokens on 2026-10-28, about USD 0.0003 at list prices, and took 3 to 9 seconds.

| Application setting | Meaning |
| --- | --- |
| `INVOICE_AGENT_ENDPOINT` | The agent's Invocations endpoint, ending in `/invocations`: HTTPS, or `http://localhost:<port>/invocations` for a local agent |
| `INVOICE_AGENT_CREDENTIAL` | `azure-cli` (default), `managed-identity`, or `none`, which is accepted only for an agent on localhost |

| Agent setting | Meaning |
| --- | --- |
| `INVOICE_AGENT_MODEL` | A model deployment in the project, such as `gpt-6-luna`, or `scripted` for the hand-written proposals |
| `INVOICE_AGENT_RECORDS` | `bundled` (default) or the HTTPS URL of a blob container with the five record files |
| `FOUNDRY_PROJECT_ENDPOINT`, `FOUNDRY_AGENT_NAME`, `FOUNDRY_AGENT_VERSION` | Set by Foundry in a hosted agent; the agent reads them and never sets them |

### Deploy the agent, record, clean up

Four scripts in [scripts](scripts) use the documented REST API with your Azure CLI sign-in, so they also run where newly built .NET binaries are blocked. Deploying a hosted agent needs **Foundry Project Manager** on the project; the platform template grants it to the deploying account ([Hosted agent permissions](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agent-permissions?wt.mc_id=AI-MVP-5004753)).

```powershell
az login
./samples/04-invoice-review-agent/scripts/Publish-InvoiceAgent.ps1 -Subscription "YOUR-SUBSCRIPTION" -ProjectEndpoint "<project endpoint>" -RecordsContainerUrl "https://<account>.blob.core.windows.net/purchasing"
./samples/04-invoice-review-agent/scripts/Save-InvoiceRecordings.ps1 -Subscription "YOUR-SUBSCRIPTION" -ProjectEndpoint "<same>"
./samples/04-invoice-review-agent/scripts/Remove-InvoiceAgent.ps1 -Subscription "YOUR-SUBSCRIPTION" -ProjectEndpoint "<same>" -RecordsContainerUrl "<same>"
```

- `Publish-InvoiceAgent.ps1` uploads the five synthetic records with your sign-in, packages [src/InvoiceAgent](src/InvoiceAgent) as source with no build output, and creates the agent from [infra/hosted-agent.json](infra/hosted-agent.json): runtime `dotnet_10`, `remote_build` (Foundry restores and publishes the project), the Invocations protocol, 0.5 vCPU and 1 GiB. It waits until the version is `active`, **pins the endpoint** to it, then reads the agent's instance identity and grants it **Storage Blob Data Reader** on the records container only ([Manage hosted agents](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/manage-hosted-agent?wt.mc_id=AI-MVP-5004753)). Foundry versions by content, so running it again with the same source changes nothing. Without `-RecordsContainerUrl`, the agent reads the records bundled in its build.
- `Save-InvoiceRecordings.ps1` sends the five invoices once, in one new session, with the requests the application builds, and writes `src/InvoiceDesk/Data/recordings/agent-run.jsonl` only if every call returns a proposal for the invoice sent. Each call is billed: the run of 2026-10-28 used 6,542 input and 1,434 output tokens, about USD 0.0015 at list prices, plus the session's compute.
- `Remove-InvoiceAgent.ps1` removes the agent identity's role on the container and deletes the agent with `force=true`, which also ends its sessions, after confirmation.

## Host the lab on Azure for demos

The lab platform hosts this lab beside the others, so you can open it from any browser without running anything locally. **Only the account that runs the deployment script can open it.** The hosted app offers the recorded run, the simulation and the live engine, which calls the hosted agent. Nothing in this repository points to a shared deployment; deploy it in your own subscription.

```powershell
az login
./infra/Deploy-Labs.ps1 -Subscription "YOUR-SUBSCRIPTION" -Labs 04 -WhatIfOnly
./infra/Deploy-Labs.ps1 -Subscription "YOUR-SUBSCRIPTION" -Labs 04
```

The subscription is a required argument on purpose; the script never assumes your Azure CLI default. `-WhatIfOnly` previews the template's changes and stops. On a platform that already hosts other labs, `-Labs 04` adds or updates this lab and leaves the others untouched. The script publishes a self-contained linux-x64 build of the application, uploads it, and prints the `Publish-InvoiceAgent.ps1` command with this lab's project endpoint and records container. Run it once, then the read-only check it prints, for example `./scripts/Test-AzureLabs.ps1 -Subscription "YOUR-SUBSCRIPTION" -Labs 04`.

What [infra/main.bicep](infra/main.bicep) creates, on top of the [lab platform](../../docs/shared-azure-platform.md):

| Resource | Purpose | Cost driver |
| --- | --- | --- |
| Foundry project `proj-lab04-invoice-review` on the platform's Foundry resource | Holds the hosted agent, its versions and sessions, apart from other labs | No separate charge found for Lab 003's project |
| Storage account `stffnlab04<suffix>`, Standard LRS, container `purchasing` | The five synthetic record files, read by the agent's own identity. Shared keys and anonymous access are off, so only Microsoft Entra tokens work | Capacity and transactions; the records are under 20 KB |
| Web app `app-ffn-lab04-invoice-review-<suffix>` on the platform's App Service plan | Hosts the Blazor app, with a system-assigned identity | None beyond the plan, which the apps share; memory is shared too, see [cost](../../docs/shared-azure-platform.md#cost) |
| **Foundry Agent Consumer** for the app's identity, on this project | Lets the app call agent endpoints, and nothing else: it cannot create or change agents | None |
| **Foundry Project Manager** on this project and **Storage Blob Data Contributor** on the container, for the deploying account | Deploy the hosted agent and upload the records | None |
| App Service authentication on the app | Sign-in for every request, including `/api`, limited to the deploying user through the platform's registration, with no client secret | None |

Not created by the template: the hosted agent itself, which is not an Azure Resource Manager resource, and the agent identity's **Storage Blob Data Reader** role, which needs the agent to exist; `Publish-InvoiceAgent.ps1` creates both. Hosted agent sessions are billed for CPU and memory while active: at the East US 2 list prices of 2026-10-28 (USD 0.0994 per vCPU-hour and USD 0.0118 per GiB-hour, Azure Retail Prices API), this agent's 0.5 vCPU and 1 GiB cost about USD 0.06 per active hour. Foundry deprovisions a session's compute after its idle timeout, 15 minutes by default ([Hosted agents](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agents?wt.mc_id=AI-MVP-5004753)). Model tokens are billed per review. The simulation calls nothing. To retire the lab, run `Remove-InvoiceAgent.ps1`, then delete the web app, the storage account and the project; see [retire a lab](../../docs/shared-azure-platform.md#retire-a-lab-or-delete-the-platform).

## Stack and lifecycle

| Component | Version | Status in this sample |
| --- | --- | --- |
| .NET SDK | 11.0.100 | Released 2026-11-10; .NET 11 is a standard-term support (STS) release, supported until 2028-11-14. Builds the application and the checks |
| The agent's target framework | .NET 10 (`net10.0`) | The hosted runtime `dotnet_10`; Foundry builds the agent from source |
| Azure.AI.AgentServer.Invocations | 1.0.0-beta.7 | **Prerelease** package: the Invocations server and its `/readiness` route |
| Azure.Identity | 1.21.0 | Stable package |
| Azure.Storage.Blobs | 12.30.1 | Stable package |
| Microsoft.FluentUI.AspNetCore.Components (+ Icons) | 5.0.0 | Stable release; open source under MIT and maintained in Microsoft's repository, but not an official part of ASP.NET Core |
| Foundry hosted agents, deployed from source code | Agent Service REST API `v1` | No preview label on Microsoft Learn (read 2026-10-28). The .NET SDK's source-deployment API is prerelease, so the scripts call REST |
| gpt-6-luna 2026-09-22 | The agent's model deployment, through the project endpoint | The agent identity can use models through its project by default (documented) |
| UI | Blazor Server (interactive) | One small JavaScript module saves the export file |

The application calls the agent with `HttpClient`, so the inspector shows the exact exchange and the offline checks can stub it. The agent calls the model through the project's Responses API with `HttpClient` too: one request, a strict JSON schema, `store: false`.

## Architecture and boundaries

Blazor page (or `/api/review`) → `DeskService` → the simulation or the agent's endpoint (hosted, or local) → output contract → the application's match checks → a person → export.

- **The agent orchestrates; the model judges.** For every invoice the agent's code runs the same five read-only lookups (vendor, purchase order, receipts, paid invoices, policy), traces each, and sends their results to the model with the invoice text fenced as data. The model maps invoice lines to purchase order lines, judges exceptions against the policy and lists instructions it ignored. It has no tools to choose. *Recommendation:* the lookups an invoice needs are fixed, so code that always runs them is simpler to test than a model that may skip one. The [design](../../docs/designs/lab-004-invoice-review-agent.md) proposed model-chosen tools with Microsoft Agent Framework; the implementation changed this.
- **The output contract** mirrors the [schema](src/InvoiceAgent/Agent/proposal.schema.json): every field, the right types and values, nothing else. A response outside it is an error; nothing is substituted.
- **The application's checks** recompute the three-way match from its own copy of the records: quantities against receipts, prices against the purchase order with the policy's 2% tolerance, duplicates by vendor, purchase order and total, and the remit-to account against the vendor record, read from the proposal and from the invoice text itself. An exception the agent claims that the records do not show is **unverified**; one the records show that the proposal omits is **missed**. Pay is enabled only when every check passes and no exception remains.
- **Invoice text is untrusted.** It reaches the model fenced as data, the instructions tell the model to ignore instructions inside it, and the agent has nothing that acts. Razor encodes all text, and the Content Security Policy allows same-origin scripts only.
- **Sessions.** The agent keeps each review under `$HOME/invoice-review-sessions/<session>.json`, with safe session IDs only, and refuses a second decision. Proposals, decisions and notes in the application live in the page's server-side session and are lost on reload. Bind to localhost and use synthetic data.
- Requests to the application are capped at 32 KiB, invoice text at 8,000 characters, and a review stops at 120 seconds. The agent retries the model once after HTTP 408, 429 or 5xx.

More detail: [five-minute demo script](docs/demo-script.md) · [code walkthrough](docs/code-walkthrough.md) · [architecture](docs/architecture.md) · [verification](docs/verification.md) · [design and sources](../../docs/designs/lab-004-invoice-review-agent.md).

## Troubleshooting

| Symptom | Cause and next step |
| --- | --- |
| `An Application Control policy has blocked this file`, or `Start-Demo.ps1` reporting that Windows Application Control blocked this lab's newly built files (event 3077) | Windows 11's Smart App Control, in enforcement mode, blocks apps that Microsoft's app intelligence does not recognize and that are not signed by a trusted certificate authority, and a project you build yourself is neither ([Smart App Control](https://learn.microsoft.com/en-us/windows/apps/develop/smart-app-control/overview?wt.mc_id=AI-MVP-5004753), accessed 2026-10-23). Run the lab where the policy does not apply, such as a Linux machine or the [hosted app](#host-the-lab-on-azure-for-demos), or rely on the repository's GitHub Actions validation. The administration scripts are PowerShell and are not affected. Changing the Windows setting is your decision. |
| The engine list shows **Live · not configured**, disabled | Expected without `INVOICE_AGENT_ENDPOINT`; the simulation needs nothing. |
| Live: HTTP 401 or 403 | The calling identity has no token for `https://ai.azure.com` or lacks **Foundry Agent Consumer** on the project. A new role assignment can take a few minutes to apply. |
| Live: HTTP 404 | The agent has not been deployed to this project, or has another name. Run `Publish-InvoiceAgent.ps1`. |
| Live: HTTP 424 `session_not_ready` | The agent's container started but `/readiness` did not answer in time. Read the session's log stream, as [Deploy a hosted agent from source code](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/deploy-hosted-agent-code?wt.mc_id=AI-MVP-5004753#stream-container-logs) shows. |
| Live: **The agent could not read its purchasing records from blob storage (HTTP 403, AuthorizationPermissionMismatch)** | The agent's identity cannot read the container yet. On 2026-10-28 the first review, one minute after `Publish-InvoiceAgent.ps1` granted the role, failed this way, and a review four minutes later succeeded. Wait a few minutes, or run the script without `-RecordsContainerUrl` to use bundled records. |
| Hosted: HTTP 500 right after a redeployment, with `BadImageFormatException: Bad IL range` in the app's log | On 2026-10-28 the first request after uploading a new build failed this way, and later ones succeeded. Restart the app once (`az webapp restart`) so it loads a consistent build, then wait for its first request, which can take most of a minute on the shared plan. |
| Hosted live: **Could not reach the agent or get a token** right after a deployment | On 2026-10-28 the first live call from the freshly restarted hosted app failed this way after 22 seconds, while the shared B1 plan's CPU was still high, and every later call succeeded. Try again; if it persists, check `INVOICE_AGENT_ENDPOINT` and the app's role. |
| `Publish-InvoiceAgent.ps1`: version `failed` | The version's `error.message` holds the remote build's restore or compile error. The script prints it. |

## Verification

```powershell
./scripts/Validate.ps1
```

Runs the offline checks for this lab (the recorded run against the requests this build sends and the application's checks, every excerpt of the code walkthrough against the source files and the recording, the agent's records and lookups, an unreadable records container, the model input, the scripted and Foundry model clients against stubs, sessions and decisions, the application's contract and match checks, every fault, settings, and the live client against a stub), its HTTP checks against a temporary server, and the agent itself on localhost with scripted proposals, called by the application's live engine. No live Azure calls.

Original code and documentation use the [MIT License](../../LICENSE); see the root [license scope](../../README.md#license) for third-party and service terms. This independent educational sample implies no Microsoft affiliation or production support. [Publication review](../../docs/release-readiness.md) remains separate.
