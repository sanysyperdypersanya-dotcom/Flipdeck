# Compact panel styles — design

## Intent
Give the upper FlipDock panel and lower dock a compact visual footprint around their content, with independently selectable styles for each. The native AppBar/work-area reservation and the existing panel positions remain unchanged.

## Goals
- Add independent style choices for the upper panel and lower dock.
- Style A: place app icons and widgets together in one compact rounded capsule.
- Style C: give each app icon its own rounded tile, without a shared app-row background.
- Keep icons, widgets, hover badges, running indicators, drag-and-drop, and launch/close behavior working.
- Adapt colors to the active light/dark theme.

## Non-goals
- Changing panel height, position, auto-hide, taskbar replacement, or window assignment.
- Adding per-icon shape, color, or size customization.

## Constraints and calls
- The current WPF panel window spans the screen to reserve work area. Keep that geometry; make the area around visible content transparent so the visual surface is compact.
- A groups app icons and widgets together near the centered app row.
- C changes the app tiles only; widgets retain their current arrangement and appearance.
- Use A as the default for both panels. Users can choose A or C independently for each panel.
- Store choices in `PanelSettings` so settings persist and are editable in the existing Panel settings section.

## Approaches
- One shared style selector for both panels: consistent, but does not permit the user’s requested independent styling.
- **Independent upper/lower selectors (chosen):** supports different looks on each panel, with modest settings and view complexity.
- Implement one style only: simpler, but discards a style the user explicitly likes.

## Implementation outline
Add a style enum and upper/lower properties to panel settings, normalize and persist them, expose two selectors in Settings, and apply the chosen layout/visual treatment in the panel view. Verify both styles on both edges, the mixed-style case, themes, and existing interaction behaviors.
