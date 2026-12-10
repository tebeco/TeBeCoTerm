# Approving a release

Only the repository owner, `tebeco` (GitHub user ID `2266487`), may create a
`v*` tag. The creation ruleset names that user, not a role, token, or bot.
The rule applies to the GitHub identity, so tokens acting as that identity
have the same tag rights. A separate ruleset denies updates and deletions
with no bypass actors. If a release needs correction, use a new reviewed
version rather than moving its tag.

Review the exact commit and confirm it is on protected `main` before creating
the version tag. The release checks verify the repository, event, version,
tag, and ancestry. GitHub pauses before the job referencing `release` can
start or receive secrets. Use **Review deployments** in the run, compare the
commit and tag with the reviewed release, then approve only the `release`
environment.

GitHub allows the designated owner to review a run they initiated: this repo
has no second eligible reviewer. This is a separate manual action, not an
independent second-person review. Administrators cannot bypass the
environment review. Do not have a worker approve a run unattended using
the owner's credentials. Rotate the named tag creator and environment
reviewer explicitly if ownership changes.

The [configuration payloads](../.github/release-policy/) record the required
settings. Confirm that the named approver agrees to the role before deploying
them. Apply the two tag rulesets separately: giving the actor a bypass on a
combined ruleset would also bypass tag immutability. Update the existing
`release` environment in place so its secrets and `v*` tag policy remain
intact. Read back the live rulesets, required reviewer, self-review setting,
admin bypass, and deployment tag policy. Do not change the protected `main`
check for a release policy rollout.

Use a disposable repository and a harmless job to rehearse policy changes;
do not create a production release tag or access signing keys to test a gate.
