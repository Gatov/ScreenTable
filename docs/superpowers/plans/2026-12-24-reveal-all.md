# Reveal all Implementation Plan

> **For agentic workers:** Executed inline with superpowers:test-driven-development.

**Goal:** One toolbar button clears all fog, saved in the map JSON.

**Architecture:** A new history operation, sent to the player view as a message, following the existing brush-reveal path.

**Tech Stack:** C# / .NET 8 WinForms, DevExpress 24.1, NUnit.

**Spec:** `docs/superpowers/specs/2026-12-24-reveal-all-design.md`

## Global Constraints
- `OperationType.RevealAll` is appended last (the enum is stored as a number).
- No fog tint may remain after revealing.

## Review Focus
- No map loaded: `RevealAll()` does nothing.
- Hide after reveal all survives save and reopen, in that order.
- JSON files without `RevealAll` keep their fog.

### Task 1: Model and player view
**Files:** `ScreenMap/Logic/{MapInfo,GMMap,PlayersMap,PlayerController}.cs`, `ScreenMap/Logic/Messages/IMessage.cs`; test `ScreenMap.Tests/RevealAllTests.cs`

**Produces:** `GmMap.RevealAll()`, `PlayersMap.RevealAll()`, `RevealAllMessage`

- [ ] Write `RevealAllTests` (render the player snapshot and GM drawing, check pixels); see them fail
- [ ] Implement; see them pass

### Task 2: Button
**Files:** `ScreenMap/GMMainForm.cs`, `ScreenMap/GMMainForm.Designer.cs`, `ScreenMap/Controls/GMMapView.cs`

**Consumes:** `GmMap.RevealAll()`

- [ ] Add `GmMapView.RevealAll()` and `barButtonItemRevealAll` (Id 16) after the brush list, with a confirmation prompt; skip the prompt when no map is loaded
- [ ] Build and run the full test suite
