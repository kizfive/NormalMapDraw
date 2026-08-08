# NormalMapDraw visual acceptance matrix

The visual harness should load `Assets/NormalMapDraw/UI/NormalMapDrawShell.uxml` and add one root class per capture. No fixture injects PMX or business data; the hidden `*-template` rows are the binding contract for runtime clones.

| Capture | Root classes | Expected visual state |
| --- | --- | --- |
| Tablet default | `nmd-layout-tablet` | Three-column dense layout, all touch actions at least 44 px, empty material/layer states, six check modes visible. |
| Tablet populated | `nmd-layout-tablet nmd-visual-fixture` | Cloneable material and layer rows visible, selected material/layer treatment, UV warning tray visible. |
| Material loading | `nmd-layout-tablet` + `nmd-load-overlay` visible | Progress overlay is centered in the viewport; painting controls remain visually present but the canvas is blocked. |
| Material switch blocked | `nmd-layout-tablet` + `nmd-paint-block-overlay` visible | “Painting paused” reason is readable and does not look like a destructive error. |
| Phone landscape | `nmd-layout-phone-landscape` | Side panels collapse into the three bottom panel tabs; viewport remains dominant. |
| Phone material drawer | `nmd-layout-phone-landscape nmd-mobile-materials-open` | Material drawer covers the viewport while the viewport remains dimly visible behind it. |
| Phone inspector drawer | `nmd-layout-phone-landscape nmd-mobile-inspector-open` | Inspector drawer covers the viewport and keeps brush/layer controls touchable. |
| Portrait guard | `nmd-layout-portrait` | Rotation prompt is the only high-contrast foreground message; the underlying app is visibly paused. |

## Stable binding names

The runtime binder should query the names below rather than relying on child order:

- Model flow: `nmd-import-pmx`, `nmd-load-overlay`, `nmd-load-progress`, `nmd-paint-block-overlay`, `nmd-paint-block-reason`.
- Materials: `nmd-material-list`, `nmd-material-row-template`, `nmd-material-count`, `nmd-material-footer-warning`.
- Active workspace: `nmd-active-material-title`, `nmd-active-material-meta`, `nmd-layer-list`, `nmd-layer-row-template`.
- Brush input: `nmd-pressure-size`, `nmd-pressure-strength`, `nmd-tail-erase-toggle`, `nmd-side-invert-toggle`, `nmd-finger-paint-toggle`, `nmd-x-mirror-toggle`.
- Preview and export: `nmd-preview-mode-*`, `nmd-check-*`, `nmd-export-maps`, `nmd-save-state`.
- Responsive navigation: `nmd-shell`, `nmd-mobile-materials`, `nmd-mobile-viewport`, `nmd-mobile-inspector`.

## Manual checks

1. Capture tablet at 1280×800 and 1024×600. Confirm no title, chip, slider readout, or bottom status overlaps.
2. Capture phone landscape at 1280×720 and 960×540. Confirm side panels are hidden until a drawer class is added.
3. Capture portrait at 800×1280. Confirm the rotation prompt is centered and remains readable without scrolling.
4. Inspect all buttons, toggles, text fields, material rows, layer rows, and preset buttons. The minimum target is 44×44 px; compact labels may be shorter only inside a larger control.
5. Verify dark contrast for active cyan, warning amber, paused violet, and destructive red states without relying on color alone; each state has text or a glyph.

## Known test boundary

This repository currently has no Unity Editor on the authoring machine, so screenshot capture and UI Toolkit import validation must run in Unity 6.3.9f1 CI or on a device. This matrix intentionally remains data-free and does not create a C# visual test runner.
