# 增加 Gizmo 方便可视化操作计划

## Summary

- 目标：为现有 `LTCLightMinimal.LTCAreaLight` 增加场景视图可视化与交互操作能力，方便直接观察面光尺寸、朝向与影响范围，并在 Scene 视图中拖拽编辑关键参数。
- 交付形态：始终显示基础 Gizmo；选中光源对象时显示可交互 Handles。
- 作用对象：仅围绕当前已有的 `Assets/LTCLight/Runtime/LTCAreaLight.cs` 这一组件扩展，不改动 LTC Shader 行为。

## Current State Analysis

- 当前仓库没有任何 `OnDrawGizmos`、`OnDrawGizmosSelected`、`Handles`、`CustomEditor` 或 `Editor` 目录下的场景编辑扩展代码。
- `Assets/LTCLight/Runtime/LTCAreaLight.cs`
  - 当前组件负责运行时体积对象创建、范围球缩放、材质参数传递。
  - 已有可视化相关基础数据：`Size`、`Range`、`transform.right/up` 可直接推导矩形面片四角与法线方向。
  - 当前没有任何编辑器内可见的轮廓线、范围线框或交互手柄。
- `Assets/Scenes/SampleScene.unity`
  - 场景里已有一个 `LTCAreaLight` 实例，当前参数为 `Size: {x: 5, y: 5}`、`Range: 30`，适合作为 Gizmo/Handles 的手工验证目标。
- 当前 README 只描述贴图面光参数，没有任何关于场景可视化或 Scene 视图操作的说明。

## Assumptions & Decisions

- 用户意图已明确为：
  - 在 Scene 视图中“始终显示”基础可视化。
  - 选中对象时支持可交互 Handles。
  - 优先展示矩形面片、法线/朝向与范围信息，不需要单独做贴图预览。
- 设计分工：
  - 运行时组件负责基础 Gizmo 绘制，因为 `OnDrawGizmos` 适合做始终显示的场景可视化。
  - 新增 Editor 脚本负责交互 Handles，因为 `Handles` 和 `CustomEditor` 只能放在编辑器代码中。
- 交互范围：
  - 首版支持拖拽修改 `Size.x`、`Size.y`、`Range`。
  - 不在本次范围内提供 `Color`、`Intensity`、贴图 UV 或采样数的 Scene 手柄交互。
- 显示策略：
  - 未选中时：显示矩形面片轮廓、法线方向、范围轮廓。
  - 选中时：叠加 Handles 与更明确的控制点/线段。
- 兼容性：
  - Editor 交互代码放入 `Assets/LTCLight/Editor/`，避免进入运行时程序集或玩家构建。
  - 运行时 Gizmo 不影响打包逻辑，且不依赖 Shader 修改。

## Proposed Changes

### 1. 在运行时组件中增加基础 Gizmo 绘制

- 文件：`Assets/LTCLight/Runtime/LTCAreaLight.cs`
- 变更内容：
  - 新增一个内部辅助方法，用于统一计算当前面光四角点、中心点、法线方向与范围数据，避免 Gizmo 和运行时材质参数逻辑重复推导。
  - 在 `OnDrawGizmos()` 中绘制始终可见的基础可视化：
    - 矩形发光面轮廓
    - 从中心点出发的法线方向指示线
    - 基于 `Range` 的线框球或等价范围轮廓
  - Gizmo 颜色优先复用 `Color`，但应降低透明度或混入白色，保证在暗色场景下可读。
  - 必要时将 `UpdateMaterialProperties()` 中的四角点推导提取到共享方法，避免一套数据在两处重复维护。
- 目的：
  - 保证即使对象未被选中，也能从 Scene 视图直观看到面光位置、朝向和覆盖范围。

### 2. 新增 Editor 脚本实现交互 Handles

- 文件：`Assets/LTCLight/Editor/LTCAreaLightEditor.cs`
- 变更内容：
  - 新建自定义编辑器 `[CustomEditor(typeof(LTCAreaLight))]`。
  - 在 `OnSceneGUI()` 中提供交互控制：
    - 沿本地 `right` 方向的两侧手柄，用于编辑 `Size.x`
    - 沿本地 `up` 方向的两侧手柄，用于编辑 `Size.y`
    - 从中心向外的半径手柄，用于编辑 `Range`
  - 使用 `Undo.RecordObject()`、`EditorGUI.BeginChangeCheck()` / `EndChangeCheck()` 保证拖拽支持撤销。
  - 修改值后通过 `EditorUtility.SetDirty()` 标记对象，确保场景保存。
  - 句柄绘制与拾取应基于对象本地坐标轴，避免旋转对象后交互方向错误。
- 目的：
  - 让用户在 Scene 视图中直接拖拽调节面光尺寸与作用半径，而不是只依赖 Inspector 数值输入。

### 3. 统一运行时与编辑器计算逻辑

- 文件：`Assets/LTCLight/Runtime/LTCAreaLight.cs`
- 变更内容：
  - 将当前 `UpdateMaterialProperties()` 中四角点 `v0/v1/v2/v3` 的计算抽成可复用方法，例如：
    - 返回四角点
    - 返回中心、right/up 半轴向量
  - 该方法需要对 Gizmo 和 Editor Handles 都可用，避免 Editor 脚本重复实现一套几何推导。
  - 如访问级别需要，可使用 `internal` 或添加只读辅助方法，保持对外 API 简洁。
- 目的：
  - 降低后续维护成本，确保场景可视化与实际 LTC 打光区域始终一致。

### 4. 补充使用说明

- 文件：`README.md`
- 变更内容：
  - 新增一节说明 `LTCAreaLight` 的 Scene 视图操作方式：
    - 始终显示的内容
    - 选中对象后的拖拽能力
    - 可拖拽修改哪些参数
  - 说明可视化仅用于编辑器辅助，不影响运行时效果本身。
- 目的：
  - 让使用者明确知道有哪些 Scene 交互能力，以及它们对应的参数含义。

## Detailed Implementation Notes

- Gizmo 显示内容建议：
  - 面片四边使用 `Gizmos.DrawLine`
  - 中心法线使用一条短线表示，例如长度与 `min(Size.x, Size.y, Range)` 相关
  - 范围使用 `Gizmos.DrawWireSphere(transform.position, Range)`
- Handle 交互建议：
  - `Size` 使用四个方向中的两个成对拖拽，实际写回时保持结果为非负尺寸。
  - `Range` 使用 `Handles.RadiusHandle` 或单轴滑块；若采用 `RadiusHandle`，以中心点为球形半径控制更直观。
  - 对 `Size` 变更后，建议同步调用现有约束逻辑，避免出现负值。
- 选中态视觉增强：
  - 保持基础 Gizmo 一直可见。
  - 选中时额外绘制控制线、控制点或更高亮颜色，避免和未选中状态混淆。
- 目录约束：
  - `LTCAreaLightEditor.cs` 必须位于 `Assets/LTCLight/Editor/` 下，防止编辑器 API 被打进运行时。
- 兼容约束：
  - 不修改 `LTCAreaLightVolume.shader`、`LTCLightMinimal_LTC.cginc` 等渲染逻辑文件。
  - 不调整场景资源内容；验证基于现有 `SampleScene.unity` 手工进行。

## Verification Steps

- 功能验证：
  - 在 Scene 视图未选中 `LTCAreaLight` 时，确认可以看到矩形面片轮廓、法线方向和范围轮廓。
  - 选中 `LTCAreaLight` 后，确认出现可拖拽 Handles。
  - 拖拽宽度/高度手柄时，`Size.x`、`Size.y` 正确更新且不出现负值。
  - 拖拽范围手柄时，`Range` 正确更新且保持最小值约束。
- 一致性验证：
  - Gizmo 显示的矩形边界应与运行时传给 Shader 的矩形区域一致。
  - 旋转 `LTCAreaLight` 对象后，Gizmo 和 Handles 仍沿对象本地方向工作。
- 编辑器验证：
  - 修改参数后支持 Undo/Redo。
  - 修改后场景对象被正确标脏，可保存。
- 诊断验证：
  - 检查 `LTCAreaLight.cs` 与新增的 `LTCAreaLightEditor.cs`，确保没有新增诊断错误。

## Out of Scope

- 贴图 UV 或采样网格的 Scene 视图手柄
- 运行时游戏视图中的可交互调参 UI
- 额外的自定义 Inspector 面板重构
- 对 `_volumeObject` 子物体的选择联动逻辑
