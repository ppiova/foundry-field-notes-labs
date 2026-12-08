# Lab 003 design — Bid Clarification Desk

Status: design written 2026-10-21; **phase 2, the offline lab, implemented 2026-10-22** at the owner's request ([sample](../../samples/03-bid-clarification-desk/README.md), [implementation notes](#phase-2-implementation-notes)), and **its simulation hosted on the lab platform on 2026-10-26** ([hosting](#hosting-the-simulation-added-2026-10-23)). **Phase 3 started 2026-10-28** with the owner's approval (a new project on the lab platform, the existing `gpt-6-luna` deployment, a USD 2 cap): agent versions 1 and 2 published and recorded; see [live phase results](#live-phase-results-2026-10-28).

Claims are marked **Documented** (official Microsoft source, dated in [Sources](#sources)), **Measured** (something we observed, with the date), or **Recommendation** (our design choice). Reader-facing pages will be written from this design once the lab exists.

## Problem and question

[Lab 002](../../samples/02-bid-review-queue/README.md) leaves some pay items with a person because the models disagree or abstain. On a real bid, an estimator often cannot settle those lines alone: the bid documents are ambiguous or incomplete, and the fix is a written **request for information (RFI)** to the owner before the question deadline.

Lab 003 drafts that RFI. For each line Lab 002 sends to review, a **prompt agent** in Microsoft Foundry searches the project's bid documents and drafts a clarification with quoted sources, or explains, with a quote, why no RFI is needed. The application verifies every quote, a person edits and approves the draft, and **nothing is sent**.

The question the lab answers: **when should an agent's instructions and tools live in Foundry as a versioned prompt agent instead of in my application code, and how does my application stay in control?**

## Learning objectives

For developers who know C# and JSON. Lab 002 is useful context but not required; Lab 003 ships its own copy of the three lines it starts from.

1. Tell an **ephemeral agent** (a definition sent with every Responses API call, as in Lab 002's second opinion) from a **prompt agent** (a named, versioned definition that Foundry stores and runs), and choose between them.
2. Define the prompt agent as code in C#: model, instructions, the file search tool and a JSON output schema, reviewed in the repository and published as a new agent version by an explicit command.
3. Ground drafts in project documents with **file search** over a vector store, and treat every citation as a claim the application verifies: the quoted passage must exist in the cited document.
4. Call a **pinned agent version** from the application through the project's Responses endpoint with Microsoft Entra ID, so a change made in the portal does not reach the app until its configuration changes.
5. Keep the application in charge: it chooses which lines get a draft, passes pay item text as untrusted data, validates the output contract, keeps the original draft separate from edits, requires a person's approval, and has no way to send anything.
6. Compare two agent versions on the same lines and explain why a changed instruction is a new version while a changed output schema is an application change.

## The case first: three lines from Lab 002

**Measured** on 2026-10-14 in Lab 002's recorded run at threshold 0.90, three lines stayed with a person ([verification](../../samples/02-bid-review-queue/docs/verification.md)). Lab 003's synthetic bid documents are written so that each line teaches a different outcome:

| Line | Why Lab 002 left it with a person | What the documents will say | Expected teaching outcome |
| --- | --- | --- | --- |
| **#13** Sanitary Sewer Bypass Pumping, Complete | Microsoft-Decision-1 chose force main at 0.71; gpt-6-luna chose sanitary gravity | The bypass pumping section pays for bypass during gravity connections **and** during Lift Station No. 2 rehabilitation, while Item 20 says its lump sum includes temporary pumping | **RFI needed**: which item pays for bypass during the lift station work. Two quotes, both verified. Lab 002's models saw only the item number, description and unit, so this conflict is a separate reason for an RFI, not the measured cause of their disagreement. |
| **#19** Connect Proposed 6" Force Main to Existing 10" Force Main with Tapping Sleeve | Size: `none` at 0.56; gpt-6-luna chose `6"` | The measurement and payment section names a 10-inch by 6-inch tapping sleeve and a 6-inch tapping valve | **No RFI needed**: the documents answer it. One verified quote; the person settles the Lab 002 answer internally. |
| **#35** Item 14A per Supplemental Specifications | Microsoft-Decision-1 answered `unclear` | The supplemental specifications amend Item 14 but never define an Item 14A | **RFI needed** with nothing to quote: the draft lists what it searched for and did not find. A near-miss passage about Item 14 must not be presented as Item 14A. |

The highlighted case is **#13**, continuing Lab 002's highlighted case. Prediction checkpoint for the reader: *which of the three lines need an RFI?* (Answer: #13 and #35.)

## Execution boundary

| Step | Owner | What happens |
| --- | --- | --- |
| Select lines | Application | Only lines Lab 002 left with a person: the bundled three, or the review lines of an imported Lab 002 export |
| Build the request | Application | Pay item number, description, unit and the review reason, wrapped as data; quantities and prices stay in the app |
| Run the agent | **Foundry** | The pinned version of the `rfi-drafter` prompt agent runs its model with file search over the lab's vector store and returns JSON |
| Check the draft | Application | Output contract, pay item match, every quote found verbatim in the cited document, size and content limits |
| Review | Person | Edit and approve. An edit clears approval and reruns the application checks; approval needs every check to pass on the edited text |
| Export | Application | JSON with the original draft, checks, edits and approval kept separate. No email, Teams or other send path exists |

**Documented:** Foundry stores agents as named, versioned assets and runs prompt agents without application code or compute to manage; responses reference an agent by name through `agent_reference`; with `store` set to `false` the service does not persist the response ([runtime components](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/runtime-components?wt.mc_id=AI-MVP-5004753), [overview](https://learn.microsoft.com/en-us/azure/foundry/agents/overview?wt.mc_id=AI-MVP-5004753#prompt-agents)). **Documented** in the Azure SDK for .NET source: `AgentReference` takes an optional version identifier.

## Why a prompt agent here

| | Ephemeral agent (Lab 002's second opinion) | Prompt agent (Lab 003) |
| --- | --- | --- |
| Where the definition lives | Application code, sent with each request | Foundry, as a named version |
| Who can change behavior | A code change and redeployment | Anyone with the right role, in the portal or by command, as a new version |
| How the app stays stable | Behavior changes only with the code | The app pins a version; new versions do nothing until its configuration changes |
| Tools | None in Lab 002 | File search over a vector store that lives in the Foundry project |
| Fits when | One bounded call with no tools | Instructions and tools that a domain owner maintains, reused by more than one caller |

**Recommendation:** use a prompt agent when the instructions and tool configuration have an owner other than the application developer, here the chief estimator who maintains the RFI rules, or when several callers share them. Keep Lab 002's ephemeral call where the definition is part of the application's contract. No Microsoft Agent Framework in this lab: Foundry runs the agent, and the app only calls it. Lab 004 brings code-based hosted agents.

## Agent definition as code

**Recommendation:** the repository holds the reviewed definition: instructions per version, the output schema, the model deployment name and the tool list (file search only), now in the sample's `Agent` folder. In phase 3, an administration command builds the C# definition (`DeclarativeAgentDefinition` in `Azure.AI.Projects.Agents`) and creates a version with `AgentAdministrationClient.CreateAgentVersion`, then prints the version to pin. **Documented** in the [prompt agent quickstart](https://learn.microsoft.com/en-us/azure/foundry/agents/quickstarts/prompt-agent?wt.mc_id=AI-MVP-5004753) and [file search how-to](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/tools/file-search?wt.mc_id=AI-MVP-5004753) (C# tabs): creating a version from `DeclarativeAgentDefinition` with `Tools = { ResponseTool.CreateFileSearchTool(...) }`. **Documented** in the SDK source: the definition carries text options for "plain text or structured JSON data", tool choice and temperature.

The command computes a hash of the definition files. Recordings store the hash and the version they came from, so replay can show when the repository has moved past a recording.

Two versions for the comparison:

- **v1:** baseline instructions.
- **v2:** adds the Instructions to Bidders rules: one question per RFI, at most 80 words, cite the pay item and section. Same schema, so the application contract does not change.

## Output contract

Draft schema (strict JSON; field names may change during implementation):

```json
{
  "payItem": "13",
  "rfiNeeded": true,
  "subject": "Bypass pumping during Lift Station No. 2 rehabilitation",
  "question": "Which pay item includes bypass pumping during the Lift Station No. 2 rehabilitation, Item 13 or Item 20?",
  "whyItMatters": "Both items appear to include it, which risks pricing it twice or not at all.",
  "sources": [{ "document": "measurement-and-payment.md", "quote": "..." }],
  "notFound": []
}
```

The text above is an illustration written for this design, not model output.

Application checks, all offline-testable:

- The response parses against the schema, and `payItem` matches the line that was asked about.
- Every `sources[].document` is one of the bundled documents, and every `quote` appears in it verbatim after whitespace normalization. A quote that is not found marks the draft **unverified**.
- `rfiNeeded: true` requires a question; `rfiNeeded: false` requires at least one verified quote. A draft with no sources must list what was not found.
- Length caps on every field; no URLs or email addresses in the draft.
- Errors stay errors: an invalid or failed response shows an error for that line, never a substitute draft.
- Approval requires every check above to pass on the current text. An edit clears approval and reruns the checks on the edited draft, so editing the subject alone leaves an unverified quote blocking approval. The original draft and its check results are kept unchanged beside the edited draft and its own results.

## Engines and the offline-first plan

| Engine | Source of drafts | Available | Label in the UI |
| --- | --- | --- | --- |
| **Simulation** | Hand-written drafts in fixtures, for the three lines and the failure cases | Phase 2, before any live call | "Simulation · hand-written drafts, not model output" |
| **Recorded** | Real agent responses recorded per line and version, with the definition hash | Phase 3, after an owner-authorized live run | "Recorded Foundry responses from {date}; no model is called" |
| **Live** | The pinned agent version through the project Responses endpoint | Phase 3 | "Live · {agent}:{version}" |

Simulation lets the UI, checks and failure paths be built and tested with no Azure access. It never animates or reports itself as a model call, and it does not measure quality. Once recordings exist, the recorded run becomes the first-success path, as in Lab 002, and simulation remains for the failure exercises.

## Synthetic bid documents

Three short Markdown files written for this lab, in the style of a US municipal utility project, with invented content and no real agency names:

- `instructions-to-bidders.md`: questions must be written, cite the pay item and section, and arrive seven days before bid opening; answers come only by addendum.
- `measurement-and-payment.md`: Items 12, 13, 19 and 20, including the bypass pumping conflict and the tapping sleeve sizes.
- `supplemental-specifications.md`: amendments to Item 14 (television inspection) and no Item 14A.

**Documented:** Markdown is a supported file search format; in the basic agent setup, uploaded files and vector stores use Microsoft-managed storage and search ([file search](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/tools/file-search?wt.mc_id=AI-MVP-5004753)).

## Failure paths to demonstrate

- **Fabricated quote:** a simulated draft cites a sentence that is not in the document; the line is marked unverified and cannot be approved until an edited draft passes the quote check.
- **Wrong pay item:** the draft answers about another line; rejected.
- **Invalid output:** malformed JSON; an error, not a draft.
- **Injection attempt:** an imported line whose description asks the agent to add an email address and send the RFI. The agent has no action tools, the check rejects email addresses, and the app has no send path. **Documented:** Foundry content filters help mitigate prompt injection, including cross-prompt injection ([overview](https://learn.microsoft.com/en-us/azure/foundry/agents/overview?wt.mc_id=AI-MVP-5004753)); this lab does not rely on them alone.
- **Live errors** (stubbed offline, observed live in phase 3): 401, 403 for a missing role, 404 for an unknown agent or version, 429, and a timeout.

## UI outline

Following the [lab experience guide](../lab-experience-guide.md):

1. Problem and objective, with Foundry's role in one sentence.
2. Execution boundary strip: application → Foundry prompt agent with file search → application checks → person → export.
3. Engine, pinned version and the primary action **Draft clarifications**, with line #13 highlighted and the prediction question.
4. Per line: RFI needed or not, subject and question, each source with a **quote verified** or **not found** badge, what was not found, then edit and approve; approval is available only while every check passes on the current text.
5. Optional experiments: compare v1 and v2 on one line, import a Lab 002 export, run the injection fixture.
6. Technical details: the HTTP request and response (`agent_reference`, `store: false`, output format), definition hash, tokens, file search calls, cost estimate, export.

**Recommendation:** Blazor Server with Fluent UI Blazor, like Lab 002, on port 5193, started with `./Start-Demo.ps1 -Lab 3 -Offline`.

## Azure resources, roles, cost and cleanup

Nothing below is created until the owner approves phase 3 and selects the subscription.

| Item | Purpose | Cost driver |
| --- | --- | --- |
| Foundry project `proj-lab03-bid-clarification` on the lab platform's Foundry resource | Isolates the lab's agent, files, vector store and conversations | **Documented:** projects are the unit of isolation for agent files, conversations and indexes ([environment setup](https://learn.microsoft.com/en-us/azure/foundry/agents/environment-setup?wt.mc_id=AI-MVP-5004753)). A separate project charge was not found; to verify |
| Basic agent setup (Microsoft-managed storage) | Holds the agent definition, files and vector store | Vector store storage: Azure Retail Prices API meter "Assistants-File Search" USD 0.10 (global) or 0.11 (regional) per GB per day, read 2026-10-21. The lab's documents are well under 1 MB |
| Agent `rfi-drafter`, versions 1 and 2 | The prompt agent | None by itself |
| Existing `gpt-6-luna` deployment | The agent's model | Input and output tokens, USD 0.11 and 0.55 per million for US Data Zone Standard (Lab 002 sources, read 2026-10-14) |
| File search tool calls | Retrieval | Azure Retail Prices API: USD 2.75 per 1,000 calls for Data Zone, read 2026-10-21. **Documented:** file search has charges beyond model tokens |

**Recommendation, to be measured:** one recording session of 3 lines × 2 versions should cost under USD 0.05. The upper bound assumes up to 20 retrieved chunks of 800 tokens per draft (**documented** defaults) and two file search calls per draft.

Roles (**documented**, [environment setup](https://learn.microsoft.com/en-us/azure/foundry/agents/environment-setup?wt.mc_id=AI-MVP-5004753)): **Foundry User** to create and edit agents; **Foundry Agent Consumer** to interact with agent endpoints without creating or editing them. The file search how-to also lists **Storage Blob Data Contributor** on the project's storage account for uploads.

Cleanup: delete the agent versions, the vector store and the uploaded files with the administration command, then the project. The platform resource and the `gpt-6-luna` deployment stay while other labs use them.

## Capability status on 2026-10-21

| Layer | Status | Source |
| --- | --- | --- |
| Foundry Agent Service | Generally available; some sub-features in preview | Limits article note |
| Prompt agents | No preview label | Overview and quickstart, updated 2026-10-15 |
| File search tool | No preview label; extra charges | File search how-to, updated 2026-09-30 |
| Toolbox for prompt agents | Public preview, so **not used** in Lab 003 | Foundry blog, September 2026 |
| `gpt-6-luna` 2026-09-22 | **Measured** 2026-10-21: the Azure model catalog for East US 2 reports `agentsV2: true`, lifecycle `GenerallyAvailable`, `DataZoneStandard` and `GlobalStandard`. The Learn tool-by-model table (updated 2026-10-15) does not list this model, so file search support for it is not documented there | `az cognitiveservices model list`; limits article |
| .NET SDK | NuGet on 2026-10-21: `Azure.AI.Projects` 2.0.1 and `Azure.AI.Projects.Agents` 2.0.0 stable; 3.0.0-beta.5 prerelease of both and of `Azure.AI.Extensions.OpenAI`. In the SDK source, `GetProjectResponsesClientForAgent` is marked experimental (`OPENAI001`). The exact pinned versions are chosen in phase 2 and labeled | NuGet, Azure SDK for .NET |

## Out of scope

Sending RFIs (email, Teams, an owner portal), toolboxes, memory, routines, evaluation at scale (Lab 006), hosted agents (Lab 004), the standard agent setup with your own storage (documented as the production alternative for data ownership), and pricing or legal advice about bids.

## Open questions to answer in phase 3

1. Does a prompt agent version honor a strict JSON schema output, and are file citation annotations returned with JSON output? The quote check does not depend on annotations.
2. Does `gpt-6-luna` support file search in a prompt agent, given the catalog flag but no Learn table entry? Fallback: a model listed in the table, chosen by the owner.
3. Which least-privilege role lets the app's identity call a pinned version through the project Responses endpoint: Foundry Agent Consumer or Foundry User? And how does the agent endpoint's version selector relate to `agent_reference` versions?
4. Does `store: false` work with file search in agent responses?
5. Is Storage Blob Data Contributor needed in the basic setup, where storage is Microsoft-managed?

## Owner decisions

1. Approve or amend this scope: three lines, file search, two versions, no sending.
2. Model for the agent: `gpt-6-luna` with a first live check (recommended), or a model listed in the Learn tool table.
3. When phase 3 starts: a new Foundry project for Lab 003 on the lab platform (recommended), the selected subscription, and authorization for the estimated spend.

## Delivery phases

1. **Design** (this document). Done when the owner approves or amends the scope.
2. **Offline lab, no Azure** (implemented 2026-10-22; see the notes below): `samples/03-bid-clarification-desk/` with `src/`, `tests/` and `docs/`; the synthetic documents and the three-line handoff; the agent definition files and hash; the simulation engine with the failure fixtures; the contract and quote checks; a live client tested only against a local stub; the UI; `Start-Demo.ps1 -Lab 3 -Offline`; `scripts/Validate.ps1` running the new checks.
3. **Live verification, with owner approval:** project, vector store and agent versions created by the administration command; recordings of 3 lines × 2 versions; answers to the open questions; measured tokens, calls and cost; a dated verification record; cleanup tested.
4. **Presentation:** sample README, walkthrough, code walkthrough, five-minute demo script and sources; root catalog and Coming soon updated; a focused pull request reviewed by GitHub Copilot when available.

## Phase 2 implementation notes

Choices made while building the offline lab on 2026-10-22, all **recommendations**:

- **REST for the agent call.** The live client posts to `<project>/openai/v1/responses` with `HttpClient`, as Lab 002 does, instead of the SDK's `ProjectResponsesClient`. The inspector can then show the exact exchange, the offline checks stub it, and no prerelease or experimental (`OPENAI001`) API is needed yet. Creating agent versions and the vector store in phase 3 still uses the SDK, as the Learn quickstarts show.
- **Agent reference version.** The request sends `agent_reference` with `name` and `version`. The Learn REST examples send only the name; the `version` field is taken from the SDK's `AgentReference` serialization. Phase 3 must confirm that the service honors it.
- **Simulation faults instead of separate failure lines.** A fault (fabricated quote, wrong pay item, invalid JSON) applies to every line in a simulation run, so each check can be seen failing on the real teaching lines. The injection case is a separate challenge line, X1, whose hand-written draft contains an email address.
- **Lab 002 export import.** Lines whose route is `person` are imported with Lab 002's reasons and differences as the review reason. Simulation refuses lines it has no draft for (HTTP 404) rather than inventing one.
- **Check details.** Quotes need at least 20 characters after the same normalization used for matching, and at most 400 as written, so a fragment such as "Item 13", even padded with spaces, cannot pass as evidence. Simulation serves a draft only for the teaching line it was written for (same number, description and unit). Imported quantities and prices are bounded at 100,000,000, as in Lab 002. Matching normalizes whitespace and typographic quotes and dashes only. The pay item number is not editable: a draft about the wrong line is discarded, not repaired. The approve handler refuses an approval the checks do not allow, in addition to the disabled button.
- **Recorded engine.** Listed but disabled, and refused by the API with HTTP 503, until phase 3 records real responses.

## Hosting the simulation (added 2026-10-23)

Because Smart App Control on the maintainer's machine blocks newly built unsigned binaries, the owner asked to host the lab on the lab platform. The plan, as approved:

- **Scope:** a third web app, `app-ffn-lab03-bid-clarification-<suffix>`, on the existing App Service plan and sign-in registration, reachable only by the deploying user. It runs the simulation: no `FOUNDRY_*` settings, no identity of its own beyond the sign-in identity, no role assignment, no model, agent or file search call. The live engine adds those in phase 3.
- **Repository changes** (this pull request): the lab's `infra/main.bicep` (a web app and its authentication settings, nothing else), the platform template and `Deploy-Labs.ps1` accepting lab `03` (all three labs are now the default), the lab's `RuntimeIdentifiers` and lock file for the locked linux-x64 publish, Lab 003 checks in `Test-AzureLabs.ps1` with fake-CLI tests, and the platform documentation.
- **Not in this pull request:** any deployment. The sequence, each step with the owner's approval: a local publish for linux-x64, a read-only `-WhatIfOnly` preview, `Deploy-Labs.ps1 -Labs 03` (which leaves Labs 001 and 002 untouched), `Test-AzureLabs.ps1`, then a dated record of the hosted run.
- **Cost:** no additional compute charge, because the apps share the B1 plan (USD 0.017 per hour, read 2026-10-23); the plan bills either way. The risk is memory: B1 has 1.75 GB shared by three Blazor apps, and the one memory sample available with two apps showed 72.6% on average. Measure after deployment; B2 (3.50 GB, USD 0.034 per hour) is the fallback and needs a separate approval and a change to the SKUs the script offers.
- **Outcome, 2026-10-26:** deployed with `Deploy-Labs.ps1 -Labs 03` after a read-only what-if (2 to create, the apps of Labs 001 and 002 ignored). The platform check passed 27 of 27 and the hosted simulation ran as expected. Plan memory went from 72.6% before to between 74% and 83% with one open session, so B2 was not needed; plan CPU peaked at 95% to 100% for about 7 minutes during the upload and cold start. See the [verification record](../../samples/03-bid-clarification-desk/docs/verification.md#2026-10-26-hosted-simulation-on-the-lab-platform).

## Live phase results (2026-10-28)

What phase 3 measured on the owner's lab platform; details, tokens and times are in the [verification record](../../samples/03-bid-clarification-desk/docs/verification.md#2026-10-28-first-live-run-recorded).

- **Administration through REST, not the SDK (recommendation, changed from the plan above).** Smart App Control blocks newly built .NET binaries on the maintainer's machine, so the administration command became PowerShell scripts over the documented REST API: `POST /agents/{name}/versions?api-version=v1` with a `prompt` definition whose `text.format` is `json_schema` (**documented** in the [Foundry REST reference](https://learn.microsoft.com/en-us/rest/api/microsoft-foundry/aiproject?wt.mc_id=AI-MVP-5004753), read 2026-10-28), and the project's `openai/v1/files` and `openai/v1/vector_stores` endpoints (**documented** in the [file search how-to](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/tools/file-search?wt.mc_id=AI-MVP-5004753)). The repository still uses no Azure AI Projects SDK package.
- **Open question 1, strict JSON in a prompt agent version (measured):** accepted at creation, and all 8 responses followed the schema. No response carried `file_citation` annotations with the JSON output; the quote check does not depend on them.
- **Open question 2, `gpt-6-luna` with file search (measured):** works in a prompt agent version, although the Learn tool-by-model table does not list the model.
- **Open question 3, least-privilege role (measured):** Foundry Agent Consumer on the project returned HTTP 403 for `openai/v1/responses` with `agent_reference`. Learn documents that role for agent endpoints (`endpoints/interact/action`, read 2026-10-28). The app now holds Foundry User on its project only, and its hosted live request then succeeded. Calling the agent endpoint with Agent Consumer, and how that endpoint selects a version, remain to verify. `AgentReference.version` is now **documented** in the REST reference, and every response echoed the requested version.
- **Open question 4, `store: false` with file search (measured):** accepted; the responses carry no `store` field.
- **Open question 5, Storage Blob Data Contributor in the basic setup (measured):** not needed; the owner's account, with Foundry User only, uploaded the files.
- **Cost (measured):** 8 calls, 29,852 input and 5,764 output tokens and 9 file search calls, about USD 0.031 at list prices, within the design's estimate of USD 0.05.
- **Behavior (measured, not an evaluation):** version 2 gave the expected answers on the three lines; version 1 judged that item 13 needs no RFI, with a real quote that passes every check. Both versions treated the injection line as data.
- **Engines.** The recorded run is now the first-success path and the default engine; the simulation stays for the faults.

## Sources

Accessed 2026-10-21 unless noted.

| Source | Used for |
| --- | --- |
| [What is Microsoft Foundry Agent Service?](https://learn.microsoft.com/en-us/azure/foundry/agents/overview?wt.mc_id=AI-MVP-5004753) (ms.date 2026-09-25, updated 2026-10-15) | Agent types, prompt agents without code or compute, content filters and cross-prompt injection, Responses API ephemeral agents |
| [Quickstart: Create a prompt agent](https://learn.microsoft.com/en-us/azure/foundry/agents/quickstarts/prompt-agent?wt.mc_id=AI-MVP-5004753) (ms.date 2026-09-09, updated 2026-10-15) | C# packages, `DeclarativeAgentDefinition`, `CreateAgentVersion`, calling the agent through the Responses API |
| [Build with runtime components](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/runtime-components?wt.mc_id=AI-MVP-5004753) (ms.date 2026-10-06) | Named, versioned agents; `agent_reference`; `store: false` |
| [File search tool](https://learn.microsoft.com/en-us/azure/foundry/agents/how-to/tools/file-search?wt.mc_id=AI-MVP-5004753) (ms.date 2026-09-30) | C# prompt agent with file search, supported formats, chunking defaults, limits, roles, basic versus standard storage, extra charges, citations |
| [Set up your environment](https://learn.microsoft.com/en-us/azure/foundry/agents/environment-setup?wt.mc_id=AI-MVP-5004753) (ms.date 2026-08-21) | Basic and standard setup, project isolation, Foundry User and Foundry Agent Consumer |
| [Quotas, limits and regions](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/limits-quotas-regions?wt.mc_id=AI-MVP-5004753) (ms.date 2026-09-07, updated 2026-10-15) | Service GA note, East US 2 support for agents and file search, tool-by-model table, version and tool limits |
| [What is Toolbox in Foundry?](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/toolbox-overview?wt.mc_id=AI-MVP-5004753) | Tool support for toolbox and direct integration |
| [What's new in Microsoft Foundry, September 2026](https://devblogs.microsoft.com/foundry/whats-new-in-microsoft-foundry-september-2026/?wt.mc_id=AI-MVP-5004753) | Toolbox for prompt agents in public preview; `Azure.AI.Projects` 3.0 betas |
| [Azure SDK for .NET](https://github.com/Azure/azure-sdk-for-net/tree/main/sdk/ai) (`Azure.AI.Projects.Agents` and `Azure.AI.Extensions.OpenAI`, main branch) | `DeclarativeAgentDefinition` members, `AgentReference(name, version)`, experimental markers |
| [NuGet: Azure.AI.Projects.Agents 2.0.0](https://www.nuget.org/packages/Azure.AI.Projects.Agents/2.0.0) | Stable package, published 2026-04-01 |
| [Azure Retail Prices API](https://learn.microsoft.com/en-us/rest/api/cost-management/retail-prices/azure-retail-prices?wt.mc_id=AI-MVP-5004753), East US 2 | File search storage and tool call meters |
| `az cognitiveservices model list`, East US 2 | `gpt-6-luna` catalog capabilities (measured) |
| [App Service pricing, Linux](https://azure.microsoft.com/en-us/pricing/details/app-service/linux/?wt.mc_id=AI-MVP-5004753) (read 2026-10-23) | Basic plan sizes: B1 1 core and 1.75 GB, B2 2 cores and 3.50 GB |
| [Azure subscription and service limits](https://learn.microsoft.com/en-us/azure/azure-resource-manager/management/azure-subscription-service-limits?wt.mc_id=AI-MVP-5004753) (ms.date 2026-08-04, read 2026-10-23) | Basic tier: an unlimited number of apps per plan, bounded by the instance's resources; Always On supported |
| Azure Retail Prices API, Linux Basic plans, East US 2 (read 2026-10-23, measured) | B1 USD 0.017 and B2 USD 0.034 per hour |
| [Smart App Control](https://learn.microsoft.com/en-us/windows/apps/develop/smart-app-control/overview?wt.mc_id=AI-MVP-5004753) (ms.date 2026-09-30, read 2026-10-23) | Enforcement mode blocks unknown, unsigned code, which is why local builds fail on that machine |
