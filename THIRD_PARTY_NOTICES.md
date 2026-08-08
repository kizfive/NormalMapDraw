# Third-party notices

No third-party source is currently vendored.

## Saba

- Source: https://github.com/benikabocha/saba
- Reviewed commit: `29b8efa8b31c8e746f9a88020fb0ad9dcdcf3332`
- License: MIT
- Copyright: 2016-2017 benikabocha
- Use: The independently ported CPU SDEF and dual-quaternion skinning math in
  `Assets/NormalMapDraw/Runtime/Pmx/Pose/Skinning/CpuPmxSkinner.cs` follows the
  permissively licensed formulas in Saba's PMX model implementation. No Saba
  source file is copied verbatim.

## PMX behavior references (no incorporated source)

- `pmx_parser` 0.2.0 — MIT OR Apache-2.0 — binary-layout comparison only.
- `PMXUtil` 0.9.0 — MIT OR Apache-2.0 — binary-layout comparison only.
- Ucupaint (`https://github.com/ucupumar/ucupaint`) — GPL-3.0 — product behavior
  and painting workflow reference only; no source, shader, nodes, or assets copied.
- Blender `mmd_tools` (`https://github.com/MMD-Blender/blender_mmd_tools`) —
  GPL-3.0 — PMX material behavior and Blender interpretation reference only; no
  source, shader, node group, or asset copied.

Before adding a dependency, record its exact version or commit, copyright
holder, license, source URL, and the files incorporated here. GPL and other
strong-copyleft code must not be included in this MIT-licensed project.
