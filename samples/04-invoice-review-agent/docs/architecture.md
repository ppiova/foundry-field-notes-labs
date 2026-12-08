# Architecture

Two programs: the **agent**, which Foundry builds from source and runs, and the **reviewer application**, which calls it, checks what it returns and lets a person decide. They share nothing at run time but the HTTP contract. To follow one invoice through both, with the code, read the [code walkthrough](code-walkthrough.md).

## Flow

```text
Reviewer application (src/InvoiceDesk, .NET 11, Blazor Server)
  Home.razor / POST /api/review             one review per invoice, in one session per batch
    DeskService                              engine selection, 120-second limit, error messages
      ├─ RecordedEngine                      the hosted agent's real responses of 2026-10-28, replayed; calls nothing
      ├─ SimulationEngine                    hand-written proposals, optional fault; calls nothing
      └─ AgentClient                         POST <agent endpoint>?api-version=v1&agent_session_id=<session>
    ProposalContract.Parse                   the output schema: every field, the right types and values, nothing else
    MatchChecks                              three-way match from the application's own records → verified, unverified, missed
  InvoiceCard.razor                          match table, exceptions, ignored instructions, checks, Approve for payment or Hold
  POST /api/decide                           the decision goes back to the agent's session; nothing is paid

Hosted agent (src/InvoiceAgent, .NET 10, built and run by Foundry)
  InvocationsServer (Azure.AI.AgentServer.Invocations)   /invocations and /readiness on PORT (8088)
    ReviewHandler                            { "invoice": … } → review; { "decision": … } → record it, draft a note
      ReviewService                          five read-only lookups, traced → model input → proposal
        IRecordsSource                       BlobRecords (the agent's identity) or BundledRecords
        IReviewModel                         FoundryModel (project Responses API, strict schema) or ScriptedModel
      SessionStore                           $HOME/invoice-review-sessions/<session>.json
```

## The agent

The agent is an ASP.NET Core process that serves the **Invocations** protocol with the prerelease `Azure.AI.AgentServer.Invocations` package: `InvocationsServer.Run<ReviewHandler>` listens on `PORT` (8088 by default) and maps `/readiness`, which Foundry probes before it routes a session to the container ([Deploy a hosted agent from source code](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/deploy-hosted-agent-code?wt.mc_id=AI-MVP-5004753), accessed 2026-10-28).

For an invoice, [ReviewService](../src/InvoiceAgent/Review.cs) loads the records once per session sandbox, runs five lookups and records each one as a `Lookup` with its argument, whether it found something and its source:

| Lookup | Returns |
| --- | --- |
| `get_vendor` | The vendor record: name, phone and the last four digits of the remit-to account |
| `get_purchase_order` | The purchase order and its lines |
| `get_receipts` | The goods received against that purchase order |
| `find_paid_invoices` | The vendor's paid invoices |
| `get_ap_policy` | The accounts payable policy, rules AP-1 to AP-6 |

[PurchasingRecords](../src/InvoiceAgent/Records.cs) exposes lookups only; an offline check proves that it has no method that writes. If the container cannot be read, for example while a new role assignment applies, the agent answers HTTP 502 with the storage status and error code instead of a proposal. The model input fences the invoice text as data from the vendor, then adds the intake header, the looked-up records as JSON and the policy, with LF line endings on every OS. [FoundryModel](../src/InvoiceAgent/Model.cs) sends it to the project's Responses API with the agent's [instructions](../src/InvoiceAgent/Agent/instructions.md), the strict [proposal schema](../src/InvoiceAgent/Agent/proposal.schema.json) and `store: false`, and retries once after HTTP 408, 429 or 5xx. The proposal must be a JSON object that names the invoice sent; anything else is an error.

Credentials: in Foundry, `DefaultAzureCredential` reaches the hosted agent token service, which issues tokens for the **agent's own identity**, not the project's ([Hosted agent token service](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agent-token-service?wt.mc_id=AI-MVP-5004753), accessed 2026-10-28). That identity can call models through its project by default and reads the blob container because `Publish-InvoiceAgent.ps1` granted it Storage Blob Data Reader there ([Hosted agent permissions](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agent-permissions?wt.mc_id=AI-MVP-5004753)). On a developer machine the agent uses `AzureCliCredential`.

### Sessions and decisions

Foundry gives each session its own sandbox and keeps its `$HOME` across idle periods ([Hosted agents](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agents?wt.mc_id=AI-MVP-5004753)). [SessionStore](../src/InvoiceAgent/Sessions.cs) writes one file per session there, under a lock, and accepts only session IDs of 1 to 128 letters, digits, `-` or `_`. A review is saved as `awaiting_decision`; a decision for an invoice of that session sets `decided`, records the reviewer and the time, and, for a hold, returns a note to the vendor built from the exceptions, without calling the model again. An unknown invoice returns HTTP 404 and a second decision HTTP 409. `GET /invocations/{id}` returns a review's state by invocation ID.

## The reviewer application

[DeskService](../src/InvoiceDesk/DeskService.cs) chooses the engine, refuses a bad request (an unknown engine, a fault outside simulation) before it checks whether that engine is available, and stops a review at 120 seconds. The live engine is enabled only by valid settings: an endpoint ending in `/invocations`, HTTPS unless it is localhost, and the `none` credential for localhost only.

[MatchChecks](../src/InvoiceDesk/Checks.cs) uses the application's own copy of the records, embedded from the same files as the agent's, and never the agent's lookups:

| Check | Passes when |
| --- | --- |
| Invoice | The proposal names the invoice sent |
| Lines add up | Quantity times unit price over the proposal's lines equals the intake total |
| Purchase order lines | Every line maps to a line of the invoice's purchase order |
| Exceptions reconciled | Every exception the proposal claims is one the records show, and every exception the records show is in the proposal |
| Recommendation | Pay is proposed only when the records show no exception; holding is always allowed |

The findings are computed from the records: billed above received (AP-2), price more than 2% above the purchase order (AP-3), the same vendor, purchase order and total as a paid invoice (AP-4), and a remit-to account that differs from the vendor record (AP-5), read from the proposal and, separately, from the invoice text, so a proposal cannot hide a bank change by leaving it out. **Approve for payment** is enabled only when every check passes and no exception remains; a person can hold anything.

## Deployment

| File | Role |
| --- | --- |
| [infra/main.bicep](../infra/main.bicep) | The project, the records' storage account and container, the web app through the shared `infra/lab-site.bicep`, and the roles: Foundry Agent Consumer for the app; Foundry Project Manager and Storage Blob Data Contributor for the deploying account |
| [infra/hosted-agent.json](../infra/hosted-agent.json) | The hosted agent's definition: name, runtime, entry point, dependency resolution, protocol, CPU, memory and model deployment |
| [scripts/Publish-InvoiceAgent.ps1](../scripts/Publish-InvoiceAgent.ps1) | Uploads the records, deploys the source, waits for `active`, pins the endpoint, grants the agent identity read access to the container |
| [scripts/Save-InvoiceRecordings.ps1](../scripts/Save-InvoiceRecordings.ps1) | Records one run of the five invoices for the recorded engine |
| [scripts/Remove-InvoiceAgent.ps1](../scripts/Remove-InvoiceAgent.ps1) | Removes the agent identity's role and the agent |
| [scripts/Start-LocalAgent.ps1](../scripts/Start-LocalAgent.ps1) | Runs the agent on this machine |

The package Foundry builds is the agent's folder without `bin` and `obj`, flat at the root of the zip, with sorted entries and fixed dates: the same source gives the same SHA-256, and Foundry, which versions by content, adds no version for it.
