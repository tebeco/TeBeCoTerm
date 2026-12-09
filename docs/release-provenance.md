# Release provenance

Only a `v*` tag push in the canonical repository (ID `1486960816`) can start
a release build. The tag must match the version in `App/Info.plist` and resolve
to the checked-out event commit in the history of `origin/main`.

The read-only macOS build runs `make ci` and uses `ditto` to archive the app
bundle and preserve executable modes. A clean macOS runner restores that
bundle and runs the existing signing, notarization, and packaging script.
Only the signing step receives Apple secrets from the release environment.
The Ubuntu publication job verifies the signed ZIP against its checksum and
is the only job with permission to create the GitHub release.

Both handoffs use one-day artifacts named for the current run attempt.
Before downloading, each consumer compares the producing job's exact artifact
ID and SHA-256 digest with REST metadata and checks the expected name,
expiration, run ID, head SHA, and canonical run and source repository IDs.
The download action selects the same-run artifact by ID and treats a digest
mismatch as an error. Rerun all jobs after a failure so each handoff is produced
in the current attempt.

Logs and uploaded Actions artifacts in the public repository are public.
The handoffs contain only the app archive and the final ZIP and checksum,
respectively. These checks do not protect against malicious source merged
into `main` and subsequently tagged for release.
