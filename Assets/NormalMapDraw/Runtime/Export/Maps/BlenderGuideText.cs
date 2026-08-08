namespace NormalMapDraw.Export.Maps
{
    /// <summary>
    /// Simplified-Chinese and English Blender setup instructions written by the
    /// exporter. The text is embedded so runtime export never depends on asset
    /// loading; mirror copies live under Export/Documentation for review.
    /// </summary>
    public static class BlenderGuideText
    {
        public const string FileNameZhCn = "blender_setup_zh-CN.txt";
        public const string FileNameEn = "blender_setup_en.txt";

        public static string Chinese { get; } =
@"NormalMapDraw 多材质法线/高度导出 — Blender 接入说明
--------------------------------------------------------------------

1) 导入模型
   在 Blender 中导入你的模型（例如 FBX 或转换后的网格）。

2) 法线贴图（normal_gl.png / normal_dx.png）
   - 添加“图像纹理 (Image Texture)”节点，选择导出的法线 PNG。
   - 色彩空间 (Color Space) 必须设为 “Non-Color”。
   - 添加“法线贴图 (Normal Map)”节点，Space 保持 Tangent Space。
   - 将 Normal Map 输出连接到 Principled BSDF 的 Normal 输入。
   - 默认导出为 OpenGL +Y，这是 Blender 的原生解释，直接使用即可。
   - 若选择了 DirectX -Y（文件名为 *_normal_dx.png），请在 Normal Map
     节点之前把绿色通道取反（1 - G，可用 RGB Curves 或 MixRGB 实现），
     或在你的引擎/材质中做同样的补偿。

3) 高度贴图（height16.png）
   - 16 位灰度 PNG，色彩空间设为 “Non-Color”。
   - 0.5 表示中性高度（平整）；高于 0.5 为凸起，低于 0.5 为凹陷。
   - 可连接 Bump 节点的 Height 输入，或作为 Displacement/置换贴图。
   - 幅度由 Bump 的 Strength 或 Displacement 的 Scale 控制。
   - 若导出时高度超出 [-1, 1]，已自动钳制并在导出警告中提示。

4) 边缘扩张
   - 每个 UV 岛导出前已做边缘扩张：1K 画布至少 4px、2K 至少 8px、
     4K 至少 16px（每个材质的实际数值记录在 manifest.json 中）。
   - 建议开启各向异性过滤，并在接缝处使用扩展/钳制采样避免黑缝。

5) 材质参数建议
   - PMX shininess 转粗糙度：roughness = 1 / max(shininess, 1)^0.37，
     metallic 默认 0。
   - manifest.json 记录每个材质的文件名、尺寸、方向、是否合成底法线
     以及扩张像素。
   - 若材质包含底法线，normal 输出已包含 RNM 合成结果；height 输出
     只包含高度图层，无法还原底法线信息。

6) 注意事项
   - 首版不写回 PMX，也不生成 Blender Python 脚本；请在 Blender 中
     手动连接上述节点。";

        public static string English { get; } =
@"NormalMapDraw multi-material normal/height export — Blender setup guide
--------------------------------------------------------------------

1) Import your model
   Import your model into Blender (for example an FBX or a converted mesh).

2) Normal map (normal_gl.png / normal_dx.png)
   - Add an Image Texture node and load the exported normal PNG.
   - Set Color Space to ""Non-Color"".
   - Add a Normal Map node and keep Space at Tangent Space.
   - Connect the Normal Map output to the Principled BSDF Normal input.
   - The default export is OpenGL +Y, which Blender interprets natively.
   - If you exported DirectX -Y (file suffix *_normal_dx.png), invert the
     green channel before the Normal Map node (1 - G via RGB Curves or
     MixRGB), or apply the same compensation in your engine/material.

3) Height map (height16.png)
   - 16-bit grayscale PNG; set Color Space to ""Non-Color"".
   - 0.5 is neutral height; above 0.5 raises, below 0.5 recesses.
   - Feed it into a Bump node's Height input, or use it as displacement.
   - Amplitude is controlled by Bump Strength / Displacement Scale.
   - Height values outside [-1, 1] are clamped during export and a warning is added.

4) Edge dilation
   - UV islands are dilated before export: at least 4 px at 1K, 8 px at 2K
     and 16 px at 4K (exact per-material values are in manifest.json).
   - Enable anisotropic filtering and extended/clamped sampling at seams
     to avoid dark seams.

5) Material parameter hints
   - PMX shininess to roughness: roughness = 1 / max(shininess, 1)^0.37;
     metallic defaults to 0.
   - manifest.json records file names, dimensions, direction, base-normal
     composition and dilation for every material.
   - If a material has a base normal, the normal PNG includes the RNM
     composition; the height PNG contains height layers only and cannot
     reproduce the base normal.

6) Notes
   - This version does not write back to PMX and does not generate Blender
     Python scripts; wire the nodes manually.";
    }
}
