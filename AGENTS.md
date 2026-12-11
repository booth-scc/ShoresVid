## Agent skills

### Issue tracker

Issues live as GitHub issues in `booth-scc/ShoresVid`, via the `gh` CLI. See `docs/agents/issue-tracker.md`.

### Triage labels

Five canonical triage roles, each label string equal to its role name. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: one `GLOSSARY.md` plus `docs/adr/` at the repo root. See `docs/agents/domain.md`.

### Code map

Before exploring `src/`, read `docs/agents/architecture.md` — module seams and the invariants a change must not break.

## Checks and finish

- **Check**: `scripts/check.ps1` runs the four .NET suites, the packaging/uninstall script tests, the vocabulary check and the claim check; CI runs the same commands. A red check blocks `main`.
- **Finish**: work on a branch and open a PR. `main` is protected against direct and force pushes, for admins too; report the branch and PR. Put `Closes #<n>` for every resolved ticket in the PR body and let the merge close them; close directly only when no PR carries the work.
- **Rig status**: run `scripts/rig-status.ps1` before a field session; it reports every camera, the ATEM, Companion and the NDI runtime in one pass. Details in `docs/agents/rig.md`.
- **Research artifacts**: a ticket naming `docs/research/` or `spike/` means those files exist. If they are missing, `git fetch` and check the `research/*` branches before rebuilding the work.
