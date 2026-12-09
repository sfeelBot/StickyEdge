# GitHub issue #1: resize rendering and slide motion

Date: 2026-12-10

## Requirements

- Prevent the desktop/background from showing through while a transparent note is resized into a monitor boundary or another constrained area.
- Make docked and free-position slide-in/out motion visibly smooth without changing pin, hover, snap, persistence, or reduced-motion behavior.
- Diagnose and report each of the four supplied leads; treat resize and motion as separate root causes and separate commits.

## Risks

- `AllowsTransparency` windows are layered HWNDs: changing size and position in separate layout/render passes can expose stale transparent pixels.
- Resize, monitor clamping, docking, and animation share geometry state; a broad refactor could regress multi-monitor placement or old saved state.
- Visual timing defects cannot be proven by unit tests alone, and desktop automation may not expose frame pacing.

## Phases

1. Reproduce or gather code/runtime evidence, trace resize and animation call paths, compare docked and free-position behavior, and confirm or reject leads 1-4.
2. For resize geometry that can be isolated as pure logic, add a failing regression test, make the smallest atomic-placement fix, verify, and commit only fix A.
3. For motion logic that can be isolated, add a failing regression test, remove the confirmed per-frame/layout/render bottleneck with the smallest change, verify, and commit only fix B.
4. Update README, the Korean one-page feature document, and the Korean release guide; build matching release assets; exercise the running app with AppData backed up and restored byte-identically.

## Validation

- Focused RED/GREEN tests for each testable root cause, then `dotnet test StickyEdge.Tests`.
- `dotnet build StickyEdge -warnaserror` with zero warnings.
- Run the app and manually resize notes against each work-area edge and neighboring windows; repeatedly hover-hide/show docked-left, docked-right, and free-position notes while watching for gaps, jumps, and stutter.
- Confirm reduced-motion behavior, kill every launched process, and compare AppData backup/restore hashes.
