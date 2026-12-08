## Publishing an agent-created pull request

When you open a ready-for-review PR from a branch in this repository (not a
fork), capture the URL printed by `gh pr create`. Request GitHub auto-merge
for **that PR only**, from the branch you just pushed:

```bash
gh pr merge "$pr_url" --auto --merge --match-head-commit "$(git rev-parse HEAD)"
```

If your branch falls behind `main`, rebase it onto the latest `origin/main`,
push your branch with `--force-with-lease`, and let CI run again. Keep `--merge`
so GitHub records the PR with a merge commit.

GitHub may merge immediately if all requirements already pass. Otherwise it waits
for branch protection; **never use `--admin`** or remove required checks. If the
request fails, leave the PR open and report the reason. Respect an explicit
request to hold for review; do not enable auto-merge on drafts or on PRs you did
not create. Agents and humans share credentials here: the author login or a
branch prefix is not proof of authorship.
