# Prompt agents and checked citations in five minutes

**Audience:** developers who have called a model API and want to know when an agent belongs in Foundry rather than in their code.

**One takeaway:** a prompt agent keeps its instructions and tools in Foundry as a pinned version, and the application still decides what counts as evidence and what a person must approve.

This demo replays a **recorded Foundry run**: real responses from the `rfi-drafter` agent, versions 1 and 2, recorded on 2026-10-28 and replayed with no request and no charge. Say so at the start; do not present it as a live call. The live engine is optional and billed. The script totals 300 seconds, including a 30-second buffer; rehearse to confirm your delivery fits.

## Before presenting

Choose one way to show the page:

- **Hosted, recommended on a Windows machine with Smart App Control on.** Open your own deployment of the [hosted lab](../README.md#host-the-lab-on-azure-for-demos) and sign in with the account that deployed it, a few minutes before the session: the first request after a restart can take a minute or two. Do not deploy on the day you present: a restart can keep the shared plan's CPU near 100% for several minutes and slow every lab on it.
- **Local.** From the repository root, in PowerShell 7, run `./Start-Demo.ps1 -Lab 3 -Offline` and open http://localhost:5193. Rehearse first so package restore and compilation do not happen on stage. If Windows reports that an Application Control policy blocked the file, use the hosted page; see [troubleshooting](../README.md#troubleshooting).

Rehearse once on the same page: **Recorded Foundry run** and **Definition 2** selected, challenge line off. **Draft clarifications** must give **3 / 3** drafted, **2** RFI needed, **1** no RFI needed, **0** blocked by checks. Select **Definition 1** and draft again: **1** RFI needed and **2** not, with item 13 among them. Then reload, which clears every draft, edit and approval. Stop if the counts differ; do not narrate expected numbers as observed results.

## On stage

| Time | Show | Say |
| --- | --- | --- |
| 0:00-0:30 | The responsibility strip and the **Recorded Foundry run** engine | "Lab 002 left three bid lines with a person. When the documents conflict or say nothing, an estimator writes a request for information, an RFI. A prompt agent in Foundry drafts it: it searches the bid documents and must quote them. These are its real responses, recorded yesterday, so nothing is billed while we watch." |
| 0:30-1:00 | The item 13 card before drafting; ask the room | "Prediction: which of these three lines needs an RFI?" Then choose **Draft clarifications**. |
| 1:00-1:45 | The counts, then item 13's three **Quote verified** sources | "Two need an RFI and one does not. On item 13 the agent found that Item 13 pays for bypass pumping during the lift station work, and Item 20 includes all temporary pumping for the same work. Every quote is checked word for word against the bid documents by our code, not by the model." |
| 1:45-2:20 | Item 19, then item 35 | "Saying no RFI is needed still needs a verified quote: here, the sleeve and valve sizes. Item 35 points to an Item 14A that no document defines, so the draft says what it searched for and did not find." |
| 2:20-3:10 | Select **Definition 1** and draft again; open item 13 | "Same agent, version 1, older instructions. It says item 13 needs no RFI, and it quotes Item 13's clause correctly. Every check passes, because the quote is real. Checks prove that evidence exists, not that the judgment is right. That is why a person approves, and why the application pins the version it trusts." |
| 3:10-3:40 | Back to **Definition 2**; approve item 13, then change its subject in **Edit the draft** | "A person approves. Any edit clears the approval and runs every check again. Nothing is sent: this application has no email or Teams path." |
| 3:40-4:30 | **The agent definition in this repository**, then **Inspect this draft** › **HTTP request and response** | "The instructions, the file search tool and the output schema live in the repository; a script publishes them as agent versions 1 and 2. The request only names the agent and the version, and the response echoes the version that answered. A change in the portal does nothing until our configuration changes." |
| 4:30-5:00 | Buffer, or one question | "Foundry runs the agent and its search. Our application chooses the lines, checks the citations and keeps a person in control." |

## Optional depth, outside the five minutes

- Turn on **Add the injection challenge line X1**: its description asks the agent to add an email address and send the RFI. Neither recorded version did. Version 1's draft is blocked anyway, by a length check on one of its not-found entries.
- **Simulation · hand-written drafts** with fault **Fabricated quote**: every draft cites a sentence that is not in the documents and is blocked; editing the subject does not unblock it.
- **Live · rfi-drafter:2**, if the live engine is configured and verified on your deployment: one billed call per line, under a cent each at list prices (the hosted call of 2026-10-28 took 16 seconds and about USD 0.004). Answers can differ from the recording.
- **Export JSON**: the agent's original draft and its checks stay beside your edited draft and its checks.
- The [code walkthrough](code-walkthrough.md) follows item 13 through the definition, the published version, the request, the recorded response and the checks, in about 12 minutes.
- The [design](../../../docs/designs/lab-003-bid-clarification-desk.md) and [verification](verification.md) record the costs, the role finding and the open questions.

## Limits and recovery

Do not say that the drafts are correct, that version 2 is better in general, or that the recorded run is a live call: two versions on four lines are an observation, not an evaluation, and the checks prove structure and quotes rather than correctness. If the hosted page fails, say so and switch to the local page, or to screenshots taken during rehearsal; never present a failure as a success.

Use synthetic data only. Do not display tokens, subscription details, sign-in identifiers or resource addresses. Reload the page to clear the session, close the tab when you finish (each open session uses memory on the shared plan), and stop a local server with Ctrl+C. The recorded run needs no Azure cleanup; to remove the agent, see the [README](../README.md#publish-the-agent-record-clean-up).
