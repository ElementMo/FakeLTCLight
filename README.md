# FakeLTCLight

## 面光（Area Light）

基于 LTC（Linearly Transformed Cosines）的实时矩形面光，运行在内置渲染
管线的 Deferred 路径。

- 颜色由 `Color * Intensity` 决定，输出 diffuse / specular。
- **不支持发光贴图**：当前只有纯色面光，无法用 `Texture2D` 调制面光图案
  （`UseEmissionTexture` / `EmissionTexture` 等字段不存在，相关文档为旧版遗留）。
- `LutMat` / `LutMag` 是 LTC BRDF 查找表（新建组件时 Editor 自动搜索填充），
  不是发光贴图。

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

- `SdfShadowSteps`：每根射线的基准采样数，越多越完整、越贵；开启自适应步数后
  它是空旷区域跳过与近表面加密的基准。
- `SdfShadowSoftness`：软阴影系数 k，越大阴影越硬、半影越窄。
- `SdfShadowBias`：采样起点沿法线偏移量，用于避免自阴影。
- `SdfShadowCornerMode`：阴影射线角采样模式——Center（只向面光中心采样，
  最快）、TwoCorners（向两个对角采样并平均，折中）、FourCorners（向四个角
  采样并平均，最柔和、最贵）。
- `SdfShadowAdaptive`：自适应步数。空旷区域（SDF 净空大）每步最大放大到
  `SdfAdaptiveStepMaxFactor` 倍直接跳过；接近遮挡物表面时收窄到
  `SdfAdaptiveStepMinFactor` 倍加密采样，改善低 Step 下的边缘锯齿和薄遮挡物
  漏采。最坏步数 = `SdfShadowSteps / SdfAdaptiveStepMinFactor`；关闭后行为与
  均匀固定步长完全一致。
- `SdfAdaptiveStepScale`：每步相对当前 SDF 距离的安全系数（默认 0.5），
  越小越保守，越不容易跳过薄遮挡物。
- `SdfBakeIncludeIntersecting`：true = Renderer 包围盒与烘焙框相交即纳入；
  false = 必须完全位于框内。

### 注意事项

- 烘焙框建议覆盖“遮挡物 + 遮挡物到受光区域之间的空间”；射线一旦离开网格，
  剩余路径会被视为无遮挡。
- SDF 烘焙为单通道半精度（RHalf）纹理，每体素 2 字节；运行时只采样 R 通道，
  三线性采样的缓存占用比 RGBAHalf 小 4 倍，烘焙体积也更小。
- 移动/变形遮挡物后需要重新烘焙。
- `SkinnedMeshRenderer` 按绑定姿势（bind pose）网格参与烘焙，动画变形不会
  反映在 SDF 中。

### 已知限制

- 不支持发光贴图（贴图面光仅存在于旧文档中，代码未实现）。
- 仅支持内置渲染管线 Deferred 路径，不覆盖 URP、HDRP 或前向渲染路径。
