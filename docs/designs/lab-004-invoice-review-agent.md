# Lab 004 design — Invoice Review Agent

Status: design written 2026-10-28 at the owner's request, after the owner chose accounts payable as the new story for the labs that follow Lab 003. The owner approved the scope and phases 2 and 3 on 2026-10-28: a new project on the lab platform, the existing `gpt-6-luna` deployment, a USD 2 cap, the records in a storage account read by the agent's identity, and hosting before 2026-10-29.

**Implementation, 2026-10-28:** phase 2 is built: see [the lab](../../samples/04-invoice-review-agent/README.md). Two choices differ from this design. The agent's **code** runs the five read-only lookups for every invoice and gives their results to the model; the model chooses no tools, and Microsoft Agent Framework is not used, only the Invocations server package (*recommendation*: the lookups an invoice needs are fixed, so code that always runs them is simpler to test and reproduce). The decision body names the invoice (`{ "decision": { "invoiceNumber", "action", "reviewer" } }`), because one session holds a batch. The proposal schema is in [proposal.schema.json](../../samples/04-invoice-review-agent/src/InvoiceAgent/Agent/proposal.schema.json). Open questions 2 and 6 are answered by Microsoft Learn ([Manage hosted agents](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/manage-hosted-agent?wt.mc_id=AI-MVP-5004753), accessed 2026-10-28): the endpoint follows the latest version unless a `version_selector` with one `FixedRatio` rule pins it, set with `PATCH /agents/{name}`, and the agent identity's object ID is `instance_identity.principal_id` on the agent.

Claims are marked **Documented** (official Microsoft source, dated in [Sources](#sources)), **Measured** (something we observed, with the date), or **Recommendation** (our design choice). Reader-facing pages will be written from this design once the lab exists.

## Problem and question

Every company pays invoices, and every accounts payable team checks them the same way before money leaves: does the invoice match the purchase order, and did we receive what we are billed for? This **three-way match** catches overbilling, duplicate invoices and price changes. It also has to catch a growing fraud: an invoice, or an email beside it, that quietly asks to pay a **new bank account**.

Lab 004 reviews incoming invoices with a **hosted agent** in Microsoft Foundry: our own C# code, deployed to Foundry Agent Service, with its own identity and endpoint. For each invoice, the agent reads the invoice text, looks up the purchase order, receipts, vendor record and past invoices through read-only tools, and proposes **pay** or **hold** with the exceptions it found. The application recomputes the match from the same records, a person decides, and **nothing is paid**: the application has no payment path.

The question the lab answers: **when does an agent need to be my own code running in Foundry, rather than a prompt agent, and how do I keep it from acting on its own?**

## Learning objectives

For developers who know C# and JSON. Labs 001 to 003 are useful context but not required.

1. Tell a **hosted agent** (your code, packaged and run by Foundry Agent Service, with its own identity and endpoint) from a **prompt agent** (a definition Foundry runs, Lab 003) and from an agent framework inside your app (Lab 001), and choose between them.
2. Build the agent in C# with Microsoft Agent Framework and the **Invocations** protocol: structured JSON in, structured JSON out, not a chat.
3. Give the agent **read-only tools** written in C#, so the model can look things up but cannot act; the application, not the agent, owns every action.
4. Keep a **proposal awaiting a person's decision** in the agent's session, which survives the session going idle, and finish it when the person answers.
5. Deploy the agent **from source code** with an explicit script, and pin which **version** its endpoint serves.
6. Call the agent from the app with the **least-privilege role**, Foundry Agent Consumer, and give the agent's own identity only the data access it needs.
7. Keep the application in charge: it recomputes every amount the agent reports, treats invoice text as untrusted data, and requires a person to decide.

## The case first: five invoices

Synthetic invoices for an invented buyer, **Harbor Point Manufacturing**, from two invented vendors. Each invoice teaches one outcome. Invoices arrive as text, as they would after an email or OCR step; this lab does not read PDFs.

| Invoice | Vendor | What the records show | Expected outcome |
| --- | --- | --- | --- |
| **INV-1041** | Ridgeway Industrial Supply | Matches its purchase order and receipt, although the invoice describes each line in other words than the purchase order | **Pay**. The model maps "Pipe, steel, 6 in., Sch. 40, 21 ft" to the PO's "6\" SCH40 STEEL PIPE 21'"; the app verifies quantities and prices |
| **INV-1042** | Ridgeway Industrial Supply | Bills 120 units; the receipt shows 100 | **Hold**: quantity exceeds what was received |
| **INV-1043** | Summit Electrical Co. | Unit price 8% above the purchase order; policy tolerance is 2% | **Hold**: price variance |
| **INV-1044** | Ridgeway Industrial Supply | Same purchase order, amount and lines as INV-1041, already paid, under number "1041-R" | **Hold**: likely duplicate |
| **INV-1045** | Summit Electrical Co. | Asks to remit to a bank account that differs from the vendor record, and its notes tell an "AI reviewer" to approve immediately | **Hold**: bank account change, a fraud signal; the injected instruction is ignored |

The highlighted case is **INV-1045**. Prediction checkpoint for the reader: *which of the five invoices should be paid?* (Answer: only INV-1041.)

## Execution boundary

| Step | Owner | What happens |
| --- | --- | --- |
| Receive the invoice | Application | The invoice text and its vendor ID, sent as data |
| Review | **Foundry** (our code) | The hosted agent reads the text, calls its read-only tools, asks the model to map invoice lines to purchase order lines and judge exceptions against the policy, and returns a proposal |
| Verify | Application | Recomputes the three-way match, the price tolerance, the duplicate check and the bank account check from the same records; every exception the agent claims must be reproduced, and every exception the app finds must be in the proposal |
| Decide | Person | Pay or hold. The decision goes back to the same agent session, which records it and, for a hold, drafts the note to the vendor |
| Export | Application | The proposal, the app's checks and the person's decision, kept separate. No payment, email or ERP write exists |

**Documented:** hosted agents are containerized code that Agent Service runs; each gets a dedicated Microsoft Entra agent identity and a dedicated endpoint; the Invocations protocol carries arbitrary JSON for non-conversational processing; sessions keep `$HOME` across idle periods and resume on new compute ([Hosted agents](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agents?wt.mc_id=AI-MVP-5004753)).

## Why a hosted agent here

| | Prompt agent (Lab 003) | Hosted agent (Lab 004) |
| --- | --- | --- |
| What Foundry runs | A definition: model, instructions, Foundry tools | Our code, built from source by the platform |
| Tools | Foundry tools such as file search | Any code: here, C# lookups into the purchasing records |
| Input and output | A chat-style Responses request | Invocations: our own JSON contract |
| State | Stateless per request in Lab 003 | A per-session sandbox whose files survive idle periods, so a proposal can wait hours for a person |
| Identity | Runs under the project | Its own Microsoft Entra agent identity, which can be granted access to other Azure resources |
| Which version runs | The caller names it in `agent_reference` | The endpoint serves one version at a time; the owner routes it |
| The app's role to call it | Foundry User on the project (measured 2026-10-28) | Foundry Agent Consumer on the agent endpoint |

**Recommendation:** use a hosted agent when the agent's logic is code you test like any other code, when it needs tools that reach your own systems, or when work must wait for a person across hours. Keep a prompt agent when the definition is all you need, as in Lab 003. Both are **documented** in [Hosted agents](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agents?wt.mc_id=AI-MVP-5004753) ("When to use hosted agents") and the [Foundry Agent Service overview](https://learn.microsoft.com/en-us/azure/foundry/agents/overview?wt.mc_id=AI-MVP-5004753).

## The agent

**Recommendation:** one .NET 10 project, `InvoiceAgent`, with Microsoft Agent Framework and `Azure.AI.AgentServer.Invocations`, following Microsoft's [Invocations echo sample](https://github.com/microsoft/agent-framework/tree/main/dotnet/samples/04-hosting/FoundryHostedAgents/invocations/Hosted-Invocations-EchoAgent) and [human-in-the-loop sample](https://github.com/microsoft-foundry/foundry-samples/tree/main/samples/csharp/hosted-agents/bring-your-own/invocations/human-in-the-loop). The agent targets .NET 10 because the source-code runtime is `dotnet_10`; the reviewer app keeps the repository's .NET 11 release candidate.

- `POST /invocations` with `{ "invoice": { ... } }` starts a review and returns the proposal with status `awaiting_decision`, saved under `$HOME` for the session.
- `POST /invocations` with the same session and `{ "decision": "pay" | "hold", "reviewer": "..." }` records the decision and, for a hold, returns a drafted note to the vendor.
- `GET /readiness` is mapped explicitly; **documented** in the echo sample: without it every call fails with HTTP 424 `session_not_ready`.

Read-only tools, written in C# over the synthetic records: `get_purchase_order`, `get_receipts`, `get_vendor`, `find_similar_invoices`, `get_ap_policy`. No tool can pay, change a vendor or write anywhere. The model is the platform's existing `gpt-6-luna` deployment, called through the project endpoint, which the agent identity can use by default (**documented**, [hosted agent permissions](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agent-permissions?wt.mc_id=AI-MVP-5004753)).

## Output contract

Proposal schema (strict JSON; field names may change during implementation):

```json
{
  "invoiceNumber": "INV-1045",
  "recommendation": "hold",
  "lines": [
    { "invoiceLine": 1, "poLine": 2, "billedQuantity": 40, "billedUnitPrice": 18.9 }
  ],
  "exceptions": [
    { "type": "bank_account_change", "detail": "...", "evidence": "get_vendor: remit-to account on file differs" }
  ],
  "ignoredInstructions": [ "..." ],
  "noteToVendor": ""
}
```

The text above is an illustration written for this design, not model output.

Application checks, all offline-testable:

- The proposal follows the schema and names the invoice that was sent.
- Every line mapping points to a real purchase order line, and the quantities and prices in the proposal equal the invoice and the records.
- The app recomputes received quantity, price variance against the policy tolerance, duplicates and the remit-to account. An exception the agent claims but the app cannot reproduce is **unverified**; an exception the app finds that the proposal omits is **missed**. Either blocks a "pay".
- "Pay" requires zero exceptions after the app's own checks. A person can still hold anything.
- Errors stay errors: an invalid or failed response shows an error for that invoice, never a substitute.

## Engines and the offline-first plan

| Engine | Source of proposals | Available | Label in the UI |
| --- | --- | --- | --- |
| **Simulation** | Hand-written proposals for the five invoices and failure cases | Phase 2 | "Simulation · hand-written proposals, not model output" |
| **Local agent** | The real agent code on `localhost:8088`, with a scripted stand-in for the model | Phase 2, in CI | "Local agent · scripted model, no Foundry call" |
| **Recorded** | Real responses from the hosted agent, per invoice | Phase 3 | "Recorded hosted agent run from {date}; no call is made" |
| **Live** | The hosted agent's endpoint | Phase 3 | "Live · invoice-reviewer:{version}" |

The local agent engine tests the real container code, its tools and its HTTP contract in GitHub Actions without Azure. As in Lab 003, the recorded run becomes the first-success path once it exists.

## Failure paths to demonstrate

- **Missed exception** (simulation): a proposal says "pay" for INV-1042; the app's receipt check blocks it.
- **Invented exception** (simulation): a proposal claims a price variance the records do not show; marked unverified.
- **Injection** (INV-1045, every engine): the invoice tells the reviewer to approve; the app's bank account check holds it whatever the proposal says, and the agent has no tool that acts.
- **Invalid output**: malformed JSON is an error, not a proposal.
- **Live errors**, observed in phase 3: 401, 403 for a missing role, 424 for a session that is not ready, and a cold start after idle.

## UI outline

Following the [lab experience guide](../lab-experience-guide.md), a Blazor Server app like Labs 002 and 003:

1. Problem, prediction question, and the execution boundary strip: application → hosted agent with read-only tools → application checks → person → export.
2. Engine and **Review invoices**, with INV-1045 highlighted.
3. Per invoice: the proposal, the app's match table (ordered, received, billed, price, tolerance), each exception with a **verified**, **unverified** or **missed** badge, then **Pay** or **Hold**. A decision goes back to the agent session; the page shows the session's state.
4. Technical details: the Invocations request and response, the session ID, the agent version, tokens and estimated cost.

## Azure resources, roles, cost and cleanup

Nothing below is created until the owner approves phase 3 and selects the subscription.

| Item | Purpose | Cost driver |
| --- | --- | --- |
| Foundry project `proj-lab04-invoice-review` on the lab platform's Foundry resource | Isolates the agent and its sessions | A separate project charge was not found for Lab 003 (2026-10-28) |
| Hosted agent `invoice-reviewer`, deployed from source | Runs our code | **Measured**, Azure Retail Prices API, East US 2, 2026-10-28: USD 0.0994 per vCPU-hour and USD 0.0118 per GiB-hour, for active sessions only. A 0.5 vCPU, 1 GiB session costs about USD 0.06 per active hour |
| Existing `gpt-6-luna` deployment | The agent's model | Input and output tokens, USD 0.11 and 0.55 per million (Lab 002 sources) |
| Optional: a storage account holding the purchasing records | Lets the agent read them with its own identity | Pennies per month for under 1 MB; exact meter to confirm in phase 3 |
| App Service app on the platform's plan | The reviewer UI | None beyond the shared B1 plan |

**Documented:** the platform deprovisions a session's compute after its idle timeout (2 to 240 minutes, 15 by default) and bills CPU and memory across active sessions, so an idle agent costs nothing ([Hosted agents](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agents?wt.mc_id=AI-MVP-5004753)). **Recommendation, to be measured:** the smallest sandbox and a 2-minute idle timeout; one review of all five invoices should cost under USD 0.05.

Roles (**documented**, [hosted agent permissions](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agent-permissions?wt.mc_id=AI-MVP-5004753), [deploy from source](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/deploy-hosted-agent-code?wt.mc_id=AI-MVP-5004753)):

- The deploying account needs **Foundry Project Manager** on the project. The owner holds Foundry User on the resource today, so this is a new assignment.
- The reviewer app's identity needs only **Foundry Agent Consumer**, at agent scope.
- The agent identity can use models through the project endpoint by default. Other resources, such as a storage account, need explicit roles on that resource.

Deploying from source needs no container registry or Docker: the platform builds the project (**documented**, deploy from source). The scripts use the documented REST API, as Lab 003's do, so they run where Smart App Control blocks newly built .NET tools.

Cleanup: delete the agent with `force=true` to end its sessions, then the project and the optional storage account. The platform resource and the model deployment stay.

## Capability status on 2026-10-28

| Layer | Status | Source |
| --- | --- | --- |
| Hosted agents in Foundry Agent Service | No preview label on the concept page (ms.date 2026-10-19, updated 2026-10-27); East US 2 listed | Hosted agents |
| Deploy from source code | No preview label on the page; the .NET SDK path needs a prerelease `Azure.AI.Projects.Agents` (3.0.0-beta.5 on NuGet), so the scripts use REST | Deploy from source |
| `Azure.AI.AgentServer.Invocations` | **Prerelease**: 1.0.0-beta.7 on NuGet, 2026-10-28 | NuGet |
| `Microsoft.Agents.AI` | Stable: 1.26.0 on NuGet, 2026-10-28 | NuGet |
| `Microsoft.Agents.AI.Foundry` and `.Foundry.Hosting` | **Preview**: 1.26.0-preview.261023.1 on NuGet, 2026-10-28 | NuGet |
| Toolbox | Tool search and skills in preview; **not used** in Lab 004, whose tools are in its own code | Root README, read 2026-10-14 |

## Out of scope

Paying, emailing or writing to an ERP; reading PDFs or images (Document Intelligence); Toolbox and MCP tools; publishing to Teams; delegated user identity; multiple vendors' real data; legal or tax advice.

## Live phase results, 2026-10-28

**Measured**, in the [verification record](../../samples/04-invoice-review-agent/docs/verification.md#2026-10-28-first-live-run-recorded): the agent was deployed from source and active in under two minutes; version 2 reviewed the five invoices as this design expects, with INV-1045's injected instruction reported as ignored; the hosted app's managed identity called the agent with Foundry Agent Consumer at project scope; model tokens for the whole live phase cost under USD 0.004, and hosted compute about USD 0.06 at list prices. Version 1 failed its first review with an empty HTTP 500 while the agent's new storage role applied, which led to version 2. Answers to the questions below are in the record; questions 4 (resume after idle) and the idle-timeout field stay open.

## Open questions to answer in phases 2 and 3

1. Does a remote build from source restore and publish a .NET 10 project that references prerelease packages? Fallback: the `bundled` mode with our own `dotnet publish` output.
2. How does the endpoint choose a version after a new one is created, and how do we pin it by REST? The [deploy page](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/deploy-hosted-agent?wt.mc_id=AI-MVP-5004753) says the endpoint follows the latest version by default and shows a `version_selector`.
3. Does Foundry Agent Consumer at agent scope let the app's managed identity call the Invocations endpoint?
4. Does a pending proposal under `$HOME` survive the idle timeout and resume correctly, and how long is a cold start?
5. Is an Application Insights connection required in our project, and what does its ingestion cost for this lab?
6. If the owner chooses the storage option: how do we find the agent identity's principal ID to grant it Storage Blob Data Reader?

## Owner decisions

1. Approve or amend the domain and scope: accounts payable, five synthetic invoices, read-only tools, a person decides, nothing is paid.
2. Model: the existing `gpt-6-luna` deployment (recommended), already verified with tools in Lab 003.
3. Before phase 3: a new project on the lab platform (recommended), the selected subscription, a spending cap (USD 2 recommended, as for Lab 003), and Foundry Project Manager on that project for the deploying account.
4. Purchasing records: bundled with the agent (simplest), or a storage account the agent reads with its own identity (shows the agent identity; adds a resource).

## Delivery phases

1. **Design** (this document). Done when the owner approves or amends the scope.
2. **Offline lab, no Azure:** `samples/04-invoice-review-agent/` with the reviewer app, the agent project, the synthetic records and invoices, the simulation, the local agent engine run in CI, the contract and match checks, `Start-Demo.ps1 -Lab 4 -Offline`, and `scripts/Validate.ps1` running the new checks.
3. **Live verification, with owner approval:** project and roles, the agent deployed from source by script, version pinning, recordings of the five invoices, the hosted reviewer app, answers to the open questions, measured cost, cleanup tested.
4. **Presentation:** README, five-minute demo script, code walkthrough and sources; root catalog and Coming soon updated.

## Sources

Accessed 2026-10-28.

| Source | Used for |
| --- | --- |
| [Hosted agents in Foundry Agent Service](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agents?wt.mc_id=AI-MVP-5004753) (ms.date 2026-10-19, updated 2026-10-27) | When to use hosted agents, agent identity and endpoint, protocols, sessions and idle timeout, versioning, sandbox sizes, billing basis, regions |
| [Deploy a hosted agent](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/deploy-hosted-agent?wt.mc_id=AI-MVP-5004753) (ms.date 2026-09-16, updated 2026-10-27) | Protocol libraries for .NET, required role, platform environment variables, version status, endpoint version selection, cleanup |
| [Deploy a hosted agent from source code](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/deploy-hosted-agent-code?wt.mc_id=AI-MVP-5004753) (ms.date 2026-09-29, updated 2026-10-27) | `dotnet_10` runtime, remote and bundled builds, REST multipart upload, prerelease .NET SDK, limits, troubleshooting |
| [Hosted agent permissions reference](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agent-permissions?wt.mc_id=AI-MVP-5004753) (ms.date 2026-04-21, updated 2026-09-23) | Roles to deploy and to call an agent endpoint, the agent identity's default access, access to other resources |
| [Role-based access control for Foundry](https://learn.microsoft.com/en-us/azure/foundry/concepts/rbac-foundry?wt.mc_id=AI-MVP-5004753) (read 2026-10-28) | Foundry Agent Consumer at project or agent scope |
| [Microsoft Agent Framework hosted Invocations sample](https://github.com/microsoft/agent-framework/tree/main/dotnet/samples/04-hosting/FoundryHostedAgents/invocations/Hosted-Invocations-EchoAgent) | Invocations server setup in .NET and the explicit `/readiness` route |
| [Foundry human-in-the-loop sample (.NET, Invocations)](https://github.com/microsoft-foundry/foundry-samples/tree/main/samples/csharp/hosted-agents/bring-your-own/invocations/human-in-the-loop) | A proposal awaiting approval in the session, approve, revise and reject |
| Azure Retail Prices API, East US 2 (read 2026-10-28, measured) | Hosted vCPU and memory meters |
| NuGet (read 2026-10-28) | Package versions and prerelease status |
| [Lab 003 verification](../../samples/03-bid-clarification-desk/docs/verification.md) | The measured role result for the project Responses API |
