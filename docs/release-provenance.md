# Release provenance

The release job runs only in the canonical repository (ID `1486960816`).
A `v*` tag push must match the version in `App/Info.plist` and resolve to the
checked-out event commit on `origin/main`. The job rebuilds from that checkout,
then signs, notarizes, and publishes the ZIP and checksum. There is no
fork-artifact handoff or Actions artifact download in the release path.

Logs and uploaded Actions artifacts in the public repository are public.
Mistakenly approving a fork workflow can let contributor-controlled code run
and produce public logs or artifacts. The release guard limits the release
path. It cannot undo an approved run or protect against malicious source
merged into `main` and subsequently tagged for release.
