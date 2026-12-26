# Compact Panel Styles Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal:** Add independently selectable compact visual styles A (one capsule) and C (individual rounded app tiles) for FlipDock’s upper panel and lower dock.

**Architecture:** Persist independent top and bottom style enums in `PanelSettings`, expose two selectors in the Panel settings section, and let each `PanelViewModel` expose its edge-specific style to the WPF view. Keep the screen-wide window/AppBar reservation, but render transparent outside compact content. A groups apps and widgets; C styles app buttons individually while preserving current widget placement and appearance.

**Tech Stack:** .NET 10, WPF/XAML, C#, xUnit, `System.Text.Json`.

**Spec:** `docs/superpowers/specs/2026-12-26-compact-panel-styles-design.md`

## Global Constraints

- The native AppBar/work-area reservation and existing panel positions remain unchanged.
- Style A places app icons and widgets together in one compact rounded capsule.
- Style C gives each app icon its own rounded tile without a shared app-row background.
- Both styles preserve icons, widgets, hover badges, running indicators, drag-and-drop, and launch/close behavior.
- Colors adapt to the active light/dark theme.
- The upper panel and lower dock have independent style choices; both default to A.

## Review Focus

- Old or missing settings fields must load as A for both edges — test in `SettingsStoreTests`.
- Undefined enum values must normalize to A rather than break view rendering — test settings normalization.
- Mixed styles (A top/C bottom and C top/A bottom) must select the correct view treatment — verify through the view-model edge-to-setting mapping.
- Empty app lists and long app lists must remain usable in both styles — exercise empty and scrolling content in manual UI verification.
- Hover badges, drag/drop, widget interaction and clicks near rounded/transparent edges must remain functional — cover with manual UI verification.

---

### Task 1: Persist per-edge style settings

**Files:**
- Modify: `src/FlipDock.Core/Settings/Settings.cs`
- Test: `tests/FlipDock.Tests/SettingsStoreTests.cs`

**Interfaces:**
- Produces `PanelVisualStyle` with values `Capsule` and `IconTiles`.
- Produces `PanelSettings.TopVisualStyle` and `PanelSettings.BottomVisualStyle`, both defaulting to `Capsule`.
- `SettingsNormalizer.Normalize` repairs invalid enum values to `Capsule`.

- [x] **Step 1: Add failing settings tests**

Add tests that assert both defaults are `Capsule`, JSON save/load round-trips independently selected values, and invalid enum values normalize to `Capsule`.

- [x] **Step 2: Run the focused tests and verify failure**

Run: `dotnet test tests/FlipDock.Tests/FlipDock.Tests.csproj --filter FullyQualifiedName~SettingsStoreTests`
Expected: FAIL because the enum and settings properties do not yet exist.

- [x] **Step 3: Implement the enum and settings properties**

Add `PanelVisualStyle { Capsule, IconTiles }`, add `TopVisualStyle` and `BottomVisualStyle` to `PanelSettings`, and normalize both properties with `Enum.IsDefined`, falling back to `Capsule`.

- [x] **Step 4: Run focused tests**

Run: `dotnet test tests/FlipDock.Tests/FlipDock.Tests.csproj --filter FullyQualifiedName~SettingsStoreTests`
Expected: PASS.

### Task 2: Expose selected style and add settings controls

**Files:**
- Modify: `src/FlipDock.App/ViewModels/PanelViewModel.cs`
- Modify: `src/FlipDock.App/SettingsWindow.xaml`
- Modify: `src/FlipDock.App/SettingsWindow.xaml.cs`
- Test: `tests/FlipDock.Tests/SettingsStoreTests.cs` (only if an existing settings test seam can cover selector mapping without UI automation)

**Interfaces:**
- Consumes Task 1’s `PanelVisualStyle`, `TopVisualStyle`, and `BottomVisualStyle`.
- `PanelViewModel.VisualStyle` returns `TopVisualStyle` for `DockEdge.Top` and `BottomVisualStyle` for `DockEdge.Bottom`; refreshes its binding when `ApplySettings` receives updated settings.

- [x] **Step 1: Add a failing test for edge-to-style mapping if the view-model has a practical existing test seam**

Assert a top view model reads the top style, a bottom view model reads the bottom style, and applying updated settings changes the exposed style.

- [x] **Step 2: Run the focused test and verify failure**

Run the relevant `dotnet test ... --filter ...` test.
Expected: FAIL because `VisualStyle` is not exposed yet. If the project has no practical view-model test seam, record this as XAML/manual verification and proceed without introducing a test-only abstraction.

- [x] **Step 3: Expose `VisualStyle` from `PanelViewModel`**

Use the existing `_side` and `_settings` fields; raise `PropertyChanged(nameof(VisualStyle))` from `ApplySettings`.

- [x] **Step 4: Add independent style selectors in the Panel settings section**

Add one ComboBox for the upper panel and one for the lower dock, each offering “Капсула” (`Capsule`) and “Окремі плитки” (`IconTiles`). Load both values from the draft and save both back.

- [x] **Step 5: Run settings tests and build**

Run: `dotnet test FlipDock.slnx --no-restore`
Run: `dotnet build FlipDock.slnx --no-restore`
Expected: all tests pass and build succeeds.

### Task 3: Render compact capsule and individual tiles

**Files:**
- Modify: `src/FlipDock.App/PanelWindow.xaml`
- Modify: `src/FlipDock.App/Views/FaceView.xaml`
- Modify: `src/FlipDock.App/Views/FaceView.xaml.cs` only if interaction/layout code requires it

**Interfaces:**
- Consumes `PanelViewModel.VisualStyle` from Task 2 via the ancestor `PanelWindow` DataContext.
- `Capsule` groups the app row and widget group in one content-sized rounded surface centered as a unit.
- `IconTiles` removes the shared app-row background and applies a rounded theme-aware background to each app button; current widget arrangement and appearance stay intact.

- [x] **Step 1: Implement the compact A layout**

Make the panel/window background transparent outside the visual surface. In `FaceView.xaml`, lay out the app row and widgets adjacent inside a rounded, theme-aware, content-sized capsule for `Capsule`; keep the group centered and preserve scrolling for long app lists.

- [x] **Step 2: Implement the C app-tile treatment**

Use the `VisualStyle` binding to apply a rounded theme-aware hover/pressed tile background to each app button for `IconTiles`; do not render a shared background behind the app row. Keep widget layout unchanged.

- [x] **Step 3: Preserve and run interaction checks**

Manually verify both styles on both edges, including mixed styles, theme changes, empty and long app lists, hover/pin/close badges, launch, drag/drop, widget interaction, and transparent margins. Confirm AppBar/work-area reservation remains as before.

- [x] **Step 4: Run full verification**

Run: `dotnet build FlipDock.slnx`
Run: `dotnet test FlipDock.slnx`
Expected: build succeeds and all tests pass.

### Task 4: Document the new settings

**Files:**
- Modify: `README.md`

- [x] **Step 1: Document the two independent style selectors**

Explain A (shared capsule) and C (individual app tiles), note the per-edge selection and A defaults, and clarify that window/work-area reservation is unchanged.

- [x] **Step 2: Review final diff**

Run: `git diff --check`
Expected: no whitespace errors; verify only intended settings, view, test, and README changes are present.

