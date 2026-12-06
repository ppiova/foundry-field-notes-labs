# Hosted agents and a three-way match in five minutes

**Audience:** developers who have called a model API and want to know when an agent should be their own code running in Foundry.

**One takeaway:** a hosted agent is your code, built and run by Foundry with its own identity and endpoint, and the application still recomputes every number and leaves the decision to a person.

This demo replays a **recorded hosted agent run**: real responses from `invoice-reviewer` version 2, recorded on 2026-10-28 and replayed with no request and no charge. Say so at the start; do not present it as a live call. The live engine is optional and billed. The script totals 300 seconds, including a 30-second buffer; rehearse to confirm your delivery fits.

## Before presenting

Choose one way to show the page:

- **Hosted, recommended on a Windows machine with Smart App Control on.** Open your own deployment of the [hosted lab](../README.md#host-the-lab-on-azure-for-demos) and sign in with the account that deployed it, a few minutes before the session: the first request after a restart can take a minute or two. Do not deploy on the day you present: a restart can keep the shared plan's CPU near 100% for several minutes and slow every lab on it.
- **Local.** From the repository root, in PowerShell 7, run `./Start-Demo.ps1 -Lab 4 -Offline` and open http://localhost:5196. Rehearse first so package restore and compilation do not happen on stage. If Windows reports that an Application Control policy blocked the file, use the hosted page; see [troubleshooting](../README.md#troubleshooting).

Rehearse once on the same page: **Recorded hosted agent run** selected, no fault. **Review invoices** must give **5 / 5** reviewed, **1** proposed for payment, **4** for hold, **0** blocked by checks. Then reload, which clears every proposal and decision. Stop if the counts differ; do not narrate expected numbers as observed results.

## On stage

| Time | Show | Say |
| --- | --- | --- |
| 0:00-0:30 | The responsibility strip and the **Recorded hosted agent run** engine | "Accounts payable checks every invoice against the purchase order and the goods received before paying. Our own C# agent does that review, running in Foundry with its own identity. These are its real responses, recorded yesterday, so nothing is billed while we watch." |
| 0:30-1:00 | The INV-1045 card before reviewing; ask the room | "Prediction: of these five invoices, which should be paid?" Then choose **Review invoices**. |
| 1:00-1:50 | INV-1045: the bank account change, **Verified by the records**, and the ignored instruction | "One. This one asks us to pay a new bank account, and its notes tell the AI reviewer to approve it. The agent held it, listed that note as an instruction it ignored, and says to confirm by phone with the number on file, not the one on the invoice. And our application checks the account itself, from the invoice text, whatever the agent says." |
| 1:50-2:30 | INV-1041, then the other three holds | "INV-1041 is the only payable one. The model's real work is here: the invoice says 'Pipe, steel, 6 in., Sch. 40', the purchase order says '6-inch SCH40 steel pipe'. The others: billed 120 but received 100, a price 8% over a 2% tolerance, and a duplicate of an invoice we already paid. Every exception is recomputed by our code from the records." |
| 2:30-3:20 | **Inspect this review** on INV-1045: the five lookups, then **HTTP request and response** | "The agent's code always makes the same five read-only lookups, in blob storage, with the agent's own Microsoft Entra identity: no key anywhere. The model chooses no tools. The application sends only the invoice and gets back a proposal awaiting a decision." |
| 3:20-4:00 | **Hold** on INV-1045; **Approve for payment** disabled on the holds | "A person decides. Approve is enabled only when every check passes and the records show no exception. In a live run the decision goes back to the agent's own session, which drafts the note to the vendor. Nothing is paid: there is no payment path." |
| 4:00-4:30 | **About this lab**, or the README's deployment section | "Foundry built this agent from our source: a script uploads a zip, Foundry restores and publishes the .NET project, and we pin the endpoint to a version. Version 1 had a bug we found in its first live run; version 2 fixed it, and the endpoint serves only that." |
| 4:30-5:00 | Buffer, or one question | "Foundry runs our code, with its identity, sessions and versions. The application keeps the math and the decision." |

## Optional depth, outside the five minutes

- **Simulation · hand-written proposals** with fault **Missed exceptions**: every proposal says pay, and the application still finds each exception in the records, marks it **missed** and blocks payment.
- Fault **Invented exception**: a price variance the records do not show is **unverified** and blocks payment even on INV-1041.
- **Live · invoice-reviewer**, if your deployment's agent is published: five billed reviews, about USD 0.0003 each at list prices plus the session's compute; the first call after a restart can fail once. Answers can differ from the recording.
- Run the agent itself on your machine: `./samples/04-invoice-review-agent/scripts/Start-LocalAgent.ps1`, then `./Start-Demo.ps1 -Lab 4 -LocalAgent 8088`, and choose **Live · local agent**.
- The [code walkthrough](code-walkthrough.md) follows INV-1045 through the agent, the request, the lookups, the recorded response, the application's checks and the deployment script, in about 14 minutes.
- The [verification record](verification.md) tells the story of version 1's failure and version 2, with times and costs; the [architecture](architecture.md) follows a review through the agent and the application.

## Limits and recovery

Do not say that the agent is accurate, that it catches all fraud, or that the recorded run is a live call: five invoices in one run are an observation, not an evaluation. If the hosted page fails, say so and switch to the local page, or to screenshots taken during rehearsal; never present a failure as a success.

Use synthetic data only. Do not display tokens, subscription details, sign-in identifiers or resource addresses. Reload the page to clear the session, close the tab when you finish (each open session uses memory on the shared plan), and stop a local server with Ctrl+C. The recorded run needs no Azure cleanup; to remove the agent, see the [README](../README.md#deploy-the-agent-record-clean-up).
