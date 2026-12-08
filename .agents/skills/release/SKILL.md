---
name: release
description: Route the explicit /release plan ORG/NAME command to the release-plan skill.
---

For `/release plan ORG/NAME [FROM TO] [--list | --create-backlog]`, consume only the literal `plan` subcommand, then read and follow [release-plan](../release-plan/SKILL.md) with the remaining arguments unchanged. For example, `/release plan microsoft/terminal` starts range selection for `microsoft/terminal`. Do not add a flag or infer a repository. For a missing or unknown subcommand, show the usage above and stop; this command never publishes a software release.
