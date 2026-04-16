# 计划：为 LTCAreaLightVolume 增加 GPU Instancing 支持

## Summary
目标：让多个 `LTCAreaLight` 的体积球体（`LTCLight/AreaLightVolume` pass）能够通过 Unity 的 GPU Instancing 自动合批渲染，同时保持渲染结果不变，并能在 Frame Debugger 中观察到 instanced 合批（draw call 减少/出现 instanced 标记）。

选型：采用“自动 Instancing”方案（保留当前每灯一个 `MeshRenderer` 的结构），通过 **共享材质 + Shader 开启 Instancing 变体 + per-light 参数改为 instanced properties** 实现。

## Current State Analysis（基于仓库现状）
- 渲染入口是“每灯一个 volume sphere GameObject + MeshRenderer”：
  - `LTCAreaLight` 会在 `EnsureVolume()` 创建球体 primitive，并在 `LateUpdate()` 更新 `MaterialPropertyBlock`（每灯参数写入 `_LTC_V0~V3/_LTC_LightColorIntensity/_LTC_Params` 等）。入口见 [LTCAreaLight.cs](file:///e:/GithubRepo/FakeLTCLight/Assets/LTCLight/Runtime/LTCAreaLight.cs#L117-L226)。
- Shader 已包含 instance id 的输入宏，但没有真正启用 Instancing：
  - `LTCAreaLight.shader` 的 `appdata` 使用 `UNITY_VERTEX_INPUT_INSTANCE_ID`，`vert()` 调用了 `UNITY_SETUP_INSTANCE_ID(v)`，但缺少 `#pragma multi_compile_instancing`，且 per-light 参数是普通 uniform，不是 instanced props。见 [LTCAreaLight.shader](file:///e:/GithubRepo/FakeLTCLight/Assets/LTCLight/Shaders/LTCAreaLight.shader#L51-L103)。
- C# 端当前为每盏灯创建了材质实例：
  - `EnsureVolume()` 中 `_materialInstance = new Material(VolumeShader)`，导致无法通过共享材质触发自动 instancing 合批。见 [LTCAreaLight.cs](file:///e:/GithubRepo/FakeLTCLight/Assets/LTCLight/Runtime/LTCAreaLight.cs#L140-L145)。

## Proposed Changes
### 1) Shader：启用 Instancing 变体 + 将 per-light 参数改为 instanced properties
文件：[LTCAreaLight.shader](file:///e:/GithubRepo/FakeLTCLight/Assets/LTCLight/Shaders/LTCAreaLight.shader)

- 在当前 Pass 的 `CGPROGRAM` 中增加：
  - `#pragma multi_compile_instancing`
- 新增 Instancing Buffer，声明下列 per-light 属性为 instanced：
  - `_LTC_V0`, `_LTC_V1`, `_LTC_V2`, `_LTC_V3`
  - `_LTC_LightColorIntensity`
  - `_LTC_Params`
- 将 shader 内对上述 uniform 的直接读取，替换为 `UNITY_ACCESS_INSTANCED_PROP(...)` 读取。
- 维持 LUT 纹理为非 instanced（所有灯共用）：
  - `_Udon_LTCGI_lut1`, `_Udon_LTCGI_lut2` 继续按当前方式采样即可（每灯不同 LUT 不在本次范围内）。

预期结果：
- 单个材质在同一 pass 下，多个 `MeshRenderer` 使用 `MaterialPropertyBlock` 写入 instanced props 时，Unity 能将 draw call 合并为 instanced draw（受渲染状态/关键字/渲染队列等影响）。

### 2) C#：改为共享材质（停止每灯 new Material）
文件：[LTCAreaLight.cs](file:///e:/GithubRepo/FakeLTCLight/Assets/LTCLight/Runtime/LTCAreaLight.cs)

- 调整 `EnsureVolume()` 的材质绑定策略：
  - 不再对每个灯执行 `new Material(VolumeShader)`。
  - 让所有灯使用同一个 `sharedMaterial`（来源为 `VolumeShader` 对应的一个公共 Material，或由代码创建/缓存一份全局 Material 并复用）。
- 保留 `MaterialPropertyBlock` 的 per-renderer 写入（无需更改属性名）：
  - 继续通过 `_block.SetVector(...)` / `_block.SetTexture(...)` 更新每灯参数与 LUT 纹理。

注意点（会在实现中逐项确认）：
- 共享材质后，任何“依赖材质实例化才能隔离”的状态（关键字、渲染队列、stencil state 变体等）都必须保持一致，否则会破坏合批；当前 shader 与代码看起来不依赖 per-light 材质状态，仅依赖 property block，风险较低。

### 3)（可选/如需要）确保材质启用 Instancing
视仓库现状决定是否需要新增一个 Material 资源（例如 `Assets/LTCLight/Materials/LTCAreaLightVolume.mat`）并在 Inspector 勾选 “Enable GPU Instancing”，或在代码中确保材质标记可用于 instancing（Unity 的具体行为以版本为准）。

由于本项目当前通过 Shader 引用动态创建材质，本项会在实现时根据 Unity 6 Built-in 的行为选择：
- 若共享材质来自一个 `.mat`：直接在资源中勾选 instancing。
- 若共享材质在运行时创建：确认默认 `enableInstancing` 是否为 true；必要时显式开启。

## Assumptions & Decisions
- 仅覆盖当前的 LTC 面光体积球体 pass（`LTCLight/AreaLightVolume`），不扩展到其它 shader/pass。
- 使用“自动 Instancing”方案（Renderer 合批），不引入 `Graphics.DrawMeshInstanced*` 的集中绘制路径。
- 每灯变化的数据仅包括 `_LTC_V0~V3/_LTC_LightColorIntensity/_LTC_Params`；LUT 纹理保持全灯共用，不做 instanced。

## Verification
在实现完成后进行如下验证：
- 功能一致性：
  - 在同一场景中放置多盏 `LTCAreaLight`，对比改动前后画面一致（至少在典型角度/距离/强度下无明显差异）。
- 合批验证（验收重点）：
  - 打开 Unity Frame Debugger，定位 `LTCLight/AreaLightVolume` 的绘制事件：
    - 观察 draw call 数量是否从“每灯一条”减少为“少量 instanced draw”。
    - 或在事件详情中看到 Instanced/Batching 相关标识。
- 回归检查：
  - 确认 Editor Gizmo/Handles 不受影响（仅运行时渲染改动）。
  - 确认运行时无材质泄漏/重复创建（Shared material 复用）。

