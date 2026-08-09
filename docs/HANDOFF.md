# NormalMapDraw 项目交接说明

最后更新：2026-08-09

交接基线：`b2300c5 feat(painting): wire projected GPU strokes end to end`

目标引擎：Unity `6000.3.9f1`（国际版，不是团结引擎）

## 1. 先读结论

当前仓库是一个已经建立核心模块、Android SAF 桥接、UI 壳层和 GPU 高度绘制链路的工程原型，但**尚未达到可发布 MVP**。

交接前的开发环境没有安装 Unity Editor，因此没有执行过真实的 Unity 脚本编译、资源导入、Shader 编译、Android IL2CPP 构建或真机测试。仓库当前也没有 Unity 生成的 `.meta` 文件和 `Packages/packages-lock.json`。接手后的第一目标不是继续增加功能，而是完成一次干净的 Unity 导入并修复所有编译、资源和构建问题。

不得把现有代码状态描述为“已有可用 APK”或“已经完成验收”。

## 2. 产品目标与固定约束

- 面向 MMD 作者，在 Android 平板或 Android 设备上为 PMX 模型绘制切线空间法线细节。
- 同一工程可为多个材质分别建立独立的高度图层、底法线、撤销和预览设置。
- 绘画数据以有符号 R16F 高度为主，实时生成 OpenGL `+Y` 切线空间法线。
- Android 最低 API 29，仅构建 `arm64-v8a`，IL2CPP，Vulkan 优先、OpenGL ES 3 回退。
- 应用离线运行，不申请网络权限，不包含账户、广告、遥测或云同步。
- 工程和代码采用 MIT。Ucupaint 与 Blender `mmd_tools` 只能作为行为与数学参考，禁止复制其 GPL 源码、Shader、节点组或资源。

## 3. 本地环境与首次打开

使用 Unity Hub 安装国际版 Unity `6000.3.9f1`，同时安装：

- Android Build Support
- Android SDK & NDK Tools
- OpenJDK

不要用其他 Unity 补丁版本直接升级工程，也不要用团结引擎打开。

首次接手流程：

1. 从 Unity Hub 打开仓库根目录。
2. 等待 Package Manager 和首次 Asset Import 完成。
3. 检查 Console，先解决全部编译与资源导入错误。
4. 提交 Unity 生成的 `.meta` 文件和 `Packages/packages-lock.json`，同时审查 Unity 自动生成或改写的 ProjectSettings；不要盲目提交 `Library/`、`Temp/`、`Logs/` 或用户级设置。
5. 执行菜单 `NormalMapDraw > Configure Project`，它会生成 URP 资源、PanelSettings 和主场景。
6. 在 Test Runner 中运行全部 EditMode 和 PlayMode 测试。
7. 执行 `NormalMapDraw > Build Android APK`。
8. 预期 APK 路径为 `Builds/Android/NormalMapDraw.apk`。
9. 安装到至少一台 API 29+ 的 arm64 Android 设备，完成导入、切换材质、落笔、保存和导出冒烟测试。

构建入口位于 `Assets/NormalMapDraw/Editor/Build/AndroidBuild.cs`。它会配置包名 `com.normalmapdraw.app`、横屏、IL2CPP、ARM64、API 29、Linear Color Space、Vulkan/GLES3，并创建运行所需场景。

## 4. 模块地图

UI 只应通过 `Assets/NormalMapDraw/Runtime/Core/ServiceContracts.cs` 中的公共接口访问业务：

- `IPmxAssetLoader`：流式 PMX 读取。
- `IPoseSolver`：骨骼姿态与 PMX 文件内定义的 IK。
- `IMaterialWorkspaceManager`：多材质工作区创建、切换与驻留。
- `IProjectionPainter`：投影笔划状态机和批处理。
- `IHeightLayerCompositor`：高度合成与法线生成。
- `IProjectRepository`：`.nmdproj` ZIP 工程读写。
- `IMultiMaterialMapExporter`：多材质法线、高度和 manifest 导出。

主要目录：

| 目录 | 职责 |
| --- | --- |
| `Runtime/Core` | 领域模型、公共接口、`PaintProjectV1` 和兼容性校验 |
| `Runtime/Pmx/Parsing` | PMX 2.0/2.1 二进制解析和安全边界 |
| `Runtime/Pmx/Pose` | 姿态、IK 和 CPU BDEF/SDEF/QDEF 变形 |
| `Runtime/Pmx/Textures` | 文件头识别、路径处理和纹理解码 |
| `Runtime/Painting` | 多材质驻留、图层操作、投影绘制、合成和撤销预算 |
| `Runtime/Projects` | 原子 ZIP 工程保存、读取和恢复文件 |
| `Runtime/Rendering` | PMX Mesh、MikkTSpace 兼容切线和材质预览 |
| `Runtime/Export` | 8 位法线、16 位高度、manifest 和 Blender 说明 |
| `Runtime/Platform/Android` | Storage Access Framework C#/JNI 层 |
| `Plugins/Android` | SAF Java Activity 和 Android library manifest |
| `Runtime/UI`、`UI` | UI Toolkit 展示、响应式布局和绑定 |
| `Runtime/Composition` | 当前应用组合根；负责把导入、绘画、保存和导出串接起来 |
| `Tests` | EditMode、PlayMode 和视觉验收矩阵 |

依赖方向由 Assembly Definition 约束。修改公共接口、schema、共享 Shader include、包版本或 asmdef 边界时必须进行跨模块审查。

## 5. 已落地的代码能力

以下表示“仓库中存在实现及部分测试”，不表示已经在 Unity 或设备上验收：

- PMX 2.0/2.1 核心二进制读取、字符串编码、材质分段、附加 UV、BDEF1/2/4、SDEF、QDEF、骨骼继承和文件声明 IK 的数据/求解代码。
- 纹理文件头识别以及 PNG/JPG/BMP/TGA/DDS 和 `.sph/.spa` 路径处理框架。
- PMX 材质分段 Mesh 创建、切线生成、PBR/SPH/SPA Shader 参数框架。
- 每材质最多 8 层的工作区模型、切换状态机、活动材质 GPU 驻留和非活动 R16F deflate 缓存。
- 投影笔划状态机、间距采样、压力 gamma 映射、笔尾擦除、侧键反转、单次盖章、X 镜像批次和正面/活动材质命中限制。
- R16F 高度组合、法线生成、RNM 辅助数学和 GPU dirty-region 接口。
- `.nmdproj` 版本化 ZIP、路径安全、原子保存和恢复文件接口。
- 多材质 PNG/manifest/中英文 Blender 说明导出模块。
- Android SAF 目录/文件选择、持久权限、相对路径解析和流式读写桥接。
- 横屏平板/手机布局、材质列表、基础图层列表和画笔开关 UI。
- EditMode 测试覆盖部分 PMX、姿态、纹理路径、工程 ZIP、schema、导出编码、工作区和投影状态机；PlayMode 只有设备能力冒烟测试。

## 6. 当前已知缺口与高风险项

### P0：必须先解决

- **从未经过 Unity 编译。** C# API、asmdef、Package 版本、UXML/USS、Shader/Compute Shader 都可能存在首次导入错误。
- **没有 `.meta` 文件。** 首次打开后必须生成、审查并提交，否则资源 GUID 和 CI 可复现性不可靠。
- **没有 `packages-lock.json`。** 当前只固定了 `Packages/manifest.json`，还没有锁定完整传递依赖。
- **CI 尚未实际运行。** `game-ci` 是否存在对应 `6000.3.9f1` 镜像、许可证激活和 Android 构建均未验证。
- **没有远端仓库。** 交接时本地 Git 未配置 `origin`，GitHub Actions 当然也还没有运行。

### P1：运行链路尚未完成

- 应用组合根只实现“新建并导入 PMX”，没有打开既有 `.nmdproj`、重新定位移动模型或模型/UV 哈希变更的完整 UI 流程。
- 首次进入材质固定创建 `2048 x 2048` 工作区；1K/2K/4K/跟随底色、8/16 位选择、底法线与导入高度的初始化对话框尚未接入。
- 图层业务接口包含重命名、显隐、透明度、排序、复制、合并和删除，但 UI 目前只接入“新增图层”，其他操作尚未接线。
- 当前投影命中使用 CPU `Physics.Raycast`，还不是计划中的相机深度/变形表面/材质标识 GPU 投影方案。
- 姿态求解和蒙皮代码未接入可操作骨骼 UI，也没有在姿态稳定后刷新碰撞体、深度与投影数据。
- `PmxSceneView` 当前创建空的 `PmxMaterialTextures`；底色、toon、SPH/SPA 的实际异步加载与绑定没有接入应用组合根。
- 六种检查模式、HDR/EXR 导入、IBL 预过滤和可旋转主光尚未完成运行时绑定。
- 压力目前使用单个 gamma 指数，并非可编辑的独立大小/强度曲线；笔刷硬度、纹理笔尖导入、旋转和方向的完整 UI/采样尚未验收。
- 撤销预算类存在，但未接入真实 GPU 瓦片快照、UI 和跨材质 512MB 淘汰流程。
- 导出 UI 当前自动导出所有存在数据的材质，没有“默认全选、允许取消部分材质”的选择面板。
- 工程自动保存协调器存在，但“每 30 秒、后台、切换材质、显式保存”的全部生命周期路径需要逐项验证。
- 本地化包已声明，但当前界面主要使用中英文直写和简单语言枚举，尚未全部迁移到 Localization Key。

### P2：验收与性能未开始

- 没有 Samsung S Pen、USI/主动笔、无压感笔和纯手指设备矩阵结果。
- 没有 50 万总三角、单材质 20 万三角、4K 八层、30/60fps、P95 小于 50ms、2.5GB 内存上限的数据。
- 没有 Blender 自动验证、法线方向对照图、UV 接缝/扩张、重叠 UV、重复 UV、非对称 X 镜像和 SPH/SPA 视觉基准。
- `Assets/NormalMapDraw/Tests/Visual/VisualAcceptanceMatrix.md` 只是验收说明，还没有截图测试运行器或基准截图。
- 没有签名 APK、SHA-256、GitHub Release 或真实故障恢复报告。

## 7. 推荐接手顺序

1. 完成国际版 Unity `6000.3.9f1` 首次导入，提交 `.meta`、锁文件及必要 ProjectSettings。
2. 修复全部 C#、Shader、UXML/USS 和 Android 插件导入错误，让 EditMode/PlayMode 测试在本地通过。
3. 构建未签名 ARM64 APK，在真机完成最短闭环：选目录 → 选 PMX → 选材质 → 落笔 → 切换材质 → 保存 → 导出。
4. 让 GitHub Actions 在普通分支上稳定通过，保留测试结果和 APK artifact。
5. 补齐“打开工程/重定位/兼容性阻断”和每材质首次设置流程。
6. 接通纹理、姿态、预览模式、图层全操作、撤销和导出选择面板。
7. 再开展 4K/八层性能优化、设备矩阵、Blender 数学验证和视觉回归。
8. 最后配置发布签名和 `v*` 标签 Release；不要在前面步骤未通过时发布。

## 8. CI、密钥和发布

工作流：`.github/workflows/unity-ci.yml`

触发条件：

- 推送 `main`
- Pull Request
- `v*` 标签

普通测试和构建需要 GitHub Actions Secrets：

- `UNITY_LICENSE`
- `UNITY_EMAIL`
- `UNITY_PASSWORD`

`v*` 正式发布还需要：

- `ANDROID_KEYSTORE_BASE64`
- `ANDROID_KEYSTORE_PASSWORD`
- `ANDROID_KEY_ALIAS`
- `ANDROID_KEY_ALIAS_PASSWORD`

严禁将 Unity 凭据、`.ulf` 内容、keystore 或密码提交到仓库。普通分支没有完整 `NMD_KEYSTORE_*` 时会使用非自定义签名；标签发布缺少签名变量会主动失败。

CI 顺序是：源码/许可证边界检查 → EditMode 和 PlayMode → Android ARM64 APK → SHA-256 → artifact；`v*` 标签额外创建 GitHub Release。

## 9. 本地可运行的非 Unity 检查

在仓库根目录运行：

```powershell
./tools/verify-source.ps1
./tools/verify-licenses.ps1
git diff --check
```

这些检查只验证源码边界、依赖声明和文本差异，不能替代 Unity 编译、测试和 Android 构建。

## 10. 工程格式与导出约定

- schema 常量和 DTO：`Assets/NormalMapDraw/Runtime/Core/ProjectSchema.cs`
- ZIP 读写：`Assets/NormalMapDraw/Runtime/Projects/Repository`
- 文件扩展名：`.nmdproj`
- 模型身份：目录 URI、PMX 相对路径和 SHA-256。
- 材质身份：材质索引、名称、面范围和 UV 签名；同名材质不能仅按名称匹配。
- 法线默认：8 位 RGB、OpenGL `+Y`、Non-Color。
- 高度默认：16 位灰度，`0.5` 为中性；底法线不会被编码回高度图。
- 默认文件名：`{model}_{materialIndex}_{materialName}_normal_gl.png` 和对应 `height16.png`。
- 整批导出应带 `manifest.json` 以及简中/英文 Blender 接入说明。

修改 `PaintProjectV1` 或正式 ZIP 内容时必须提升 schema 版本并增加迁移/拒绝测试，不能静默把旧工程当成新格式读取。

## 11. 许可证边界

- 仓库许可证：`LICENSE`（MIT）。
- 第三方与行为参考：`THIRD_PARTY_NOTICES.md`。
- 自动检查：`tools/verify-source.ps1`、`tools/verify-licenses.ps1`。
- 新增第三方代码前记录来源 URL、精确版本/commit、版权、许可证和实际纳入文件。
- 禁止引入 GPL、编辑器专用导入依赖、Bullet、lilToon、`AssetDatabase` 运行时依赖或未经审查的原生二进制。

## 12. 交接完成判定

满足以下条件后，才可以把项目从“代码原型”更新为“可运行 Alpha”：

- 干净克隆能用 Unity `6000.3.9f1` 无错误导入。
- EditMode、PlayMode、源码和许可证检查全部通过。
- GitHub Actions 能生成可下载 APK artifact。
- 至少一台 Android 10+ arm64 真机完成多材质绘制、切换、保存、恢复和批量导出闭环。
- 导出法线在 Blender 中使用 Non-Color + Normal Map 节点验证方向正确。
- 已记录已知崩溃、视觉缺陷、性能数据和暂不支持的 PMX 能力。
