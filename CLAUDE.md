## GitHub account

This repo is only ever used as `darleyfs`. gh's active account is `dougarley`, which can't write here.

- git push/fetch already use `darleyfs`: a repo-local credential helper asks gh for that account's token. Don't change it.
- Run every `gh` command here with `darleyfs`'s token, e.g. PowerShell: `$env:GH_TOKEN = gh auth token --user darleyfs; gh pr create ...`, bash: `GH_TOKEN=$(gh auth token --user darleyfs) gh pr create ...`.
- Never `gh auth switch` or log out an account to get around this.

## Agent skills

### Issue tracker

Issues are tracked in GitHub Issues for `darleyfs/Lab-Feedback-WPF` (via the `gh` CLI). See `docs/agents/issue-tracker.md`.

### Triage labels

Default vocabulary: `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: one `GLOSSARY.md` and `docs/adr/` at the repo root. See `docs/agents/domain.md`.
