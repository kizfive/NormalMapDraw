# NormalMapDraw

NormalMapDraw is an offline, open-source Android normal-map painting tool for
PMX models. It is designed for MMD artists who author normal detail on a tablet
and use the exported maps in Blender.

The repository targets **Unity 6.3 LTS (6000.3.9f1)**, Universal Render
Pipeline, Android API 29+, and arm64-v8a.

## MVP contract

- Runtime PMX 2.0/2.1 core loading from an Android document tree.
- Independent height/normal workspaces for multiple materials in one project.
- Pressure-aware projected height painting with layers, blur, undo, UV seam
  handling, and optional local-X symmetry.
- PMX material, toon, SPH/SPA and normal-aware PBR preview.
- Versioned `.nmdproj` projects and batch Blender-compatible map export.
- Simplified Chinese and English tablet-first UI.

## Development

1. Install Unity `6000.3.9f1` with Android Build Support.
2. Open the repository root in Unity Hub.
3. Run EditMode and PlayMode tests from Test Runner.
4. Build the `NormalMapDraw` Android profile using IL2CPP and ARM64.

Before taking over development, read [`docs/HANDOFF.md`](docs/HANDOFF.md). It
records the implemented boundaries, unverified areas, first-editor-open steps,
CI secrets, and the recommended order for completing the MVP.

No Unity Editor is installed in the current bootstrap environment, so the CI
workflow is the authoritative clean-room build and test path.

## Licensing boundary

Project code is MIT licensed. Ucupaint and Blender `mmd_tools` are behavioral
references only; their GPL source, shaders, node groups, and assets must not be
copied into this repository. Every vendored dependency must be recorded in
`THIRD_PARTY_NOTICES.md` and use a compatible permissive license.
