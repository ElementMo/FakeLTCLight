# FakeLTCLight

## 贴图面光支持

当前 `LTCLightMinimal.LTCAreaLight` 支持用一张 `Texture2D` 作为发光贴图来调制矩形面光的实际输出。

### 工作方式

- 仅支持当前项目使用的内置渲染管线 Deferred 路径。
- 贴图颜色会与 `Color * Intensity` 相乘，直接影响 diffuse / specular 面光结果。
- 实现采用近似采样，不是严格的纹理化 LTC 解析积分。
- 未指定贴图，或关闭 `UseEmissionTexture` 时，会回退到原先的纯色矩形面光行为。

### LTCAreaLight 新增参数

- `UseEmissionTexture`
  - 是否启用发光贴图路径。
- `EmissionTexture`
  - 用于调制面光输出的贴图。
- `TextureScale`
  - 控制贴图平铺缩放，默认 `(1, 1)`。
- `TextureOffset`
  - 控制贴图偏移，默认 `(0, 0)`。
- `SampleCountX` / `SampleCountY`
  - 控制贴图近似积分的网格采样数。
  - 默认 `2 x 2`。
  - 当前版本最大限制为 `2 x 2`，用于控制片元着色器开销。

### 使用步骤

1. 选中带有 `LTCAreaLight` 的对象。
2. 确认 `LutMat` / `LutMag` 已被正确赋值（新建组件时会在 Editor 自动搜索并填充；也可手动指定）。
3. 给 `EmissionTexture` 指定一张高对比度或彩色贴图。
4. 视需要调整 `TextureScale` 和 `TextureOffset`，控制图案分布。
5. 调整 `SampleCountX` 和 `SampleCountY`，在质量与性能之间取平衡。

## Scene 视图可视化

- `LTCAreaLight` 现在会在 Scene 视图中始终显示基础 Gizmo。
- 默认可看到：
  - 矩形发光面轮廓
  - 面光正面的法线方向
  - 基于 `Range` 的范围线框球
- 选中 `LTCAreaLight` 后，可以直接在 Scene 视图中拖拽 Handles：
  - 沿本地右方向调整宽度 `Size.x`
  - 沿本地上方向调整高度 `Size.y`
  - 通过半径手柄调整 `Range`
- 这些 Gizmo 和 Handles 仅用于编辑器辅助，不改变 LTC 光照逻辑本身。

## SDF 阴影（Shadow SDF）

勾选 `UseSdfShadow` 后，把遮挡物烘焙成**无符号距离场**（每个体素到最近
遮挡表面的距离），运行时在面光体积 Pass 里对每个受光像素向面光做**均匀
固定步长采样**，每步按 `k * h / t` 累积最小净空，得到实时软阴影。

### 烘焙流程

1. 勾选 `UseSdfShadow`。
2. 在 Scene 视图中拖动青色线框调整烘焙范围（或选中遮挡物后点击
   “从选中对象更新烘焙框”）。
3. 建议勾选 `Sdf Bake Selected Only`，只烘焙当前选中的遮挡物；
   其余辅助物（探针、地面等）也可拖入 `Sdf Bake Excluded` 列表。
4. 遮挡物是封闭（watertight）网格时，勾选 `Sdf Bake Solid` 把内部烘焙为
   实心——内部体素标记为遮挡，避免射线从实心物体内部穿过时漏光；
   开放网格（如开口容器）不要开启。
5. `SdfResolution` 建议 96–128，然后点击 `Bake Shadow SDF`。

### 参数

- `SdfShadowSteps`：每根射线的采样数，越多越完整、越贵。
- `SdfShadowSoftness`：软阴影系数 k，越大阴影越硬、半影越窄。
- `SdfShadowBias`：采样起点沿法线偏移量，用于避免自阴影。
- `SdfShadowTraceCorners`：向面光四个角各采样一次并平均（更软、更贵）；
  关闭时只向面光中心采样。
- `SdfBakeIncludeIntersecting`：true = Renderer 包围盒与烘焙框相交即纳入；
  false = 必须完全位于框内。

### 注意事项

- 烘焙框建议覆盖“遮挡物 + 遮挡物到受光区域之间的空间”；射线一旦离开网格，
  剩余路径会被视为无遮挡。
- 移动/变形遮挡物后需要重新烘焙。
- `SkinnedMeshRenderer` 按绑定姿势（bind pose）网格参与烘焙，动画变形不会
  反映在 SDF 中。

### 已知限制

- 当前版本只规划并实现发光贴图对实际打光的影响，不包含单独的可见发光面板渲染。
- 当前版本不单独使用贴图 alpha 通道。
- 当前版本不覆盖 URP、HDRP 或前向渲染路径。
