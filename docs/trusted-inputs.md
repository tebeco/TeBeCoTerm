# Trusted Actions inputs

A trusted maintainer must review the exact candidate commit out of band before
it is pushed upstream or allowed to run upstream. Review the proposed workflow,
dependency and lockfile diffs, plus changes to build and signing inputs,
including scripts and configuration those jobs consume. Record the approved
commit ID in the trusted review channel and repeat review if the candidate
changes. Merge review occurs too late to authorize a push-triggered run.
Never approve fork-origin runs. A shared login or bot identity is no evidence
of independent review.

The repository Actions allowlist technically restricts which action references
may run. The maintainer's pre-run review is a separate, documented control
covering what the candidate does. The sole GitHub writer cannot approve their
own PR, so CODEOWNERS cannot enforce independent review in this setup. Keep the
strict, up-to-date **macOS build and test** required check and existing merge
protection in force throughout.

## Applying and verifying the policy

Only the coordinator applies or changes GitHub policy. The
[selected-actions payload](../.github/trusted-actions.json) lists checkout
v7.0.1 and the upload-artifact v7.0.2 and download-artifact v8.0.1 pins needed
for separately reviewed #45. It disables blanket GitHub-owned and verified
Marketplace allowances. Every approved reference is an exact full commit ID.

Treat application and verification as one coordinated change:

1. Validate the payload and compare the pins with the reviewed workflow
   references locally using inert tests. Rehearse any settings changes only
   in a disposable repository.
2. Before changing the upstream settings, pause upstream pushes and run
   approvals, confirm there are no queued or active runs, and record the
   current Actions settings and required-check protection.
3. Set repository Actions permissions to `allowed_actions: selected` with
   `sha_pinning_required: true`, and apply the manifest as the PUT
   selected-actions payload. Keep upstream intake paused across both writes.
4. Read back repository Actions permissions and selected-actions. Verify
   selected mode, SHA pinning, both blanket allowances disabled, and an exact
   match of the three references. Verify the strict required check still
   applies. Resume intake only after verification. If a write or verification
   fails, keep intake paused while the coordinator restores and verifies the
   prior settings or completes and verifies the intended change.
