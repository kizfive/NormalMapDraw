# Export documentation

`Blender_Setup_zh-CN.txt` and `Blender_Setup_en.txt` are reference copies of
the Simplified-Chinese and English Blender setup instructions that
`MultiMaterialMapExporter` writes next to exported maps.

The runtime source of truth is `BlenderGuideText` in
`Runtime/Export/Maps/BlenderGuideText.cs`; the exporter never depends on asset
loading. If the embedded text changes, update these reference copies to match.
