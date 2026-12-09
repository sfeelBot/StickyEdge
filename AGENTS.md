# AGENTS.md - StickyEdge (instructions for Codex)

StickyEdge is a WPF (net9.0-windows, C#) always-on-top sticky-notes app for Windows. Notes and widgets are
separate windows that dock to a screen edge as a 12px strip and slide out on hover.

## Division of work

- **Codex owns the remaining work end to end** (user decision, see `history/requests.md` #13): planning where no
  plan exists yet, implementation, verification, and the history record. Claude does not implement or verify anymore.
- Plans and specs live in `docs/superpowers/plans/` and `docs/superpowers/specs/`. Work one task at a time, in
  order. Where a plan exists, follow it; if it is wrong or ambiguous, fix it in a new dated plan file and record why.
- v0.3 (bold, font size, pin only by button, Apple-like motion, free position with snap, left+right edges) has no plan
  file yet: write `docs/superpowers/plans/<date>-v0.3-features.md` first (use the ECC `plan` approach: requirements,
  risks, phases, validation). The open question about hiding a free-position note is recorded in
  `history/decisions.md` D-14: use option (1) as a stated assumption.
- Run Codex with the profile `stickyedge` (`codex exec -p stickyedge ...`): it turns off unrelated skill plugins so
  the ECC skills below stay visible.

## Skills (same ones Claude uses)

The skill list shown to you may be truncated by Codex's skills budget. Do not rely on it: read the file directly
before starting the matching kind of work. `ECC` = `~/.codex/plugins/cache/ecc/ecc/<version>/skills/<name>/SKILL.md`
(currently 2.2.3). Other plugins live beside it under `~/.codex/plugins/cache/<marketplace>/<plugin>/<version>/skills/`.

| When | Skill file |
|------|-----------|
| Writing any code (tests first) | ECC `tdd-workflow`; superpowers `test-driven-development` |
| C# / .NET structure and tests | ECC `dotnet-patterns`, `csharp-testing` |
| Animation, easing, springs | ECC `motion-foundations`, `motion-patterns` |
| Visual design, tokens, restyling | ECC `design-system`, `frontend-design-direction`; `ui-ux-pro-max` |
| Driving the running Windows app (mouse, UIA, screenshots) | ECC `windows-desktop-e2e` |
| Before saying anything is done | ECC `verification-loop`; superpowers `verification-before-completion` |
| Keeping changes small | `ponytail` |

Say which skill files you actually read in your report.

## Build, test, run

```powershell
dotnet build StickyEdge -warnaserror     # must be 0 warnings
dotnet test StickyEdge.Tests             # all pass, pristine output
dotnet run --project StickyEdge
```

## Constraints

- No new NuGet packages (xunit in the test project only). `ImplicitUsings` is disabled; fully qualify WinForms types.
- Old `state.json` files must keep loading: only add fields, always with defaults.
- `%AppData%\StickyEdge\` may hold test files. Never delete anything there: back up before testing, restore
  byte-identical afterwards (compare hashes).
- Kill every process you launch. Say plainly what you did and did not verify; never claim visual verification you did not do.
- Do not push, tag, release, or change GitHub settings. Do not change `git config` (the author email is already the
  GitHub noreply address). Commit locally in Conventional Commits style, one commit per task.
- Do not commit `.superpowers/`, `publish/`, `screenshots/` (git-ignored).

## Definition of done (every task)

1. Build and tests pass as above.
2. The behavior was exercised in the running app (or the report says exactly what was not).
3. `README.md` is updated for user-visible changes.
4. **`docs/features.html` is updated** (see below).
5. A short report: what changed, commands and output, what was not verified, concerns.
6. For user-visible changes, update the Korean release guide in `scripts/guide/generate.cjs`. Build release assets together with `scripts/Build-Release.ps1` so the executable and the standalone and bundled guide use the same version.

## History (local, git-ignored): `history/`

Read `history/README.md` first. After every run: append one line to `history/INDEX.md`, write
`history/runs/<NNN>-<topic>.md` (goal, commits, commands and results, what was NOT verified, concerns, skill files
read), append new decisions to `history/decisions.md` (what, why, cost if wrong) and any new user request verbatim to
`history/requests.md`. Append only; never rewrite old entries. Never commit `history/`.

## `docs/features.html` - one-page feature description

Keep exactly one self-contained HTML file, `docs/features.html`, that explains the app's features on **one page**
for a non-technical reader, in Korean.

- Single file: inline CSS and inline SVG only. No external fonts, scripts, images, or network requests. Works when opened from disk.
- One page: a single scrolling page, no tabs or sub-pages. Sections: what it is, how a window hides/shows/pins, the
  note types and widgets, tray menu, what is saved and where, known limits.
- Include a small inline-SVG diagram of the strip sliding out.
- Reuse the app's look (colors, radii, fonts from `StickyEdge/Theme.xaml` and `NoteColors`), AA contrast, responsive, `prefers-reduced-motion` respected.
- Describe only what exists in committed code. Mark released vs. unreleased features. Update it whenever a feature changes.
