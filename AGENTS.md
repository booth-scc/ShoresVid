## Agent skills

### Issue tracker

Issues live as GitHub issues in `booth-scc/ShoresVid`, via the `gh` CLI. See `docs/agents/issue-tracker.md`.

### Triage labels

Five canonical triage roles, each label string equal to its role name. See `docs/agents/triage-labels.md`.

### Domain docs

Single-context: one `GLOSSARY.md` plus `docs/adr/` at the repo root. See `docs/agents/domain.md`.

## Checks and finish

- **Check**: `dotnet test ShoresVid.slnx`. The prototypes and the calibration tool sit outside the solution: `dotnet test prototypes/operator-screen`, `dotnet test prototypes/framing-controller`, `dotnet test tools/ShoresVid.Calibration/tests`. CI (`.github/workflows/ci.yml`) runs all four; a red check blocks `main`.
- **Finish**: work on a branch and open a PR. `main` is protected against direct and force pushes, for admins too; report the branch and PR.
- **Rig status**: run `scripts/rig-status.ps1` before a field session; it reports every camera, the ATEM, Companion and the NDI runtime in one pass. Details in `docs/agents/rig.md`.
- **Research artifacts**: a ticket naming `docs/research/` or `spike/` means those files exist. If they are missing, `git fetch` and check the `research/*` branches before rebuilding the work.
