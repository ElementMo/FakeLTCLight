# LTCLight：地面插入时扭曲（Plan）

## Summary
- 目标：调查并修复 LTCLight 的 LTC 面光源在“面光插进地面/与地面相交”时出现的异常扭曲（看起来像某个角点对 diffuse 贡献缺失、扭曲形状脱离面光平面）。
- 约束：保持当前方案（Deferred 光体积叠加 + GBuffer + LTC 查表），不引入接收 Shader，不改整体管线。

## Current State Analysis (Repo Facts)
- 当前实现路径已从 `Assets/LTCLightMinimal` 迁移到 `Assets/LTCLight`：
  - 组件：[LTCAreaLight.cs](file:///d:/SideJobs/JYTech/LTC_BIRP/Assets/LTCLight/Runtime/LTCAreaLight.cs)
  - 光体积 shader：[LTCAreaLightVolume.shader](file:///d:/SideJobs/JYTech/LTC_BIRP/Assets/LTCLight/Shaders/LTCAreaLightVolume.shader)
  - LTC 最小实现（包含 ClipQuadToHorizon + EvaluateIntensity）：[LTCLightMinimal_LTC.cginc](file:///d:/SideJobs/JYTech/LTC_BIRP/Assets/LTCLight/Shaders/LTCLightMinimal_LTC.cginc)
- 为支持“发光贴图”，shader 会把矩形面光按 (SampleCountX, SampleCountY) 切分子矩形，并对每个子矩形调用 `LTCLight_EvaluateIntensity`（见 [LTCAreaLightVolume.shader](file:///d:/SideJobs/JYTech/LTC_BIRP/Assets/LTCLight/Shaders/LTCAreaLightVolume.shader#L194-L246) 与 [LTCLightMinimal_LTC.cginc](file:///d:/SideJobs/JYTech/LTC_BIRP/Assets/LTCLight/Shaders/LTCLightMinimal_LTC.cginc#L176-L192)）。
- `LTCLight_ClipQuadToHorizon` 来自原版 LTCGI 的同名函数（在 [LTCGI_functions.cginc](file:///d:/SideJobs/JYTech/LTC_BIRP/Assets/Shaders/LTCGI_functions.cginc) 中），但当前最小实现里 **缺少 switch 的 case 5 与 case 10**（原文件标注为“impossible”但仍然保留分支）。

## Working Hypothesis (Why It Twists)
- 当面光与地面相交、并且某些像素的 LTC 变换后 quad 顶点恰好处在地平面附近时，`config` 的 4-bit 组合可能落入 case 5 / case 10（“对角点在地平线上方、另两点在下方”）。  
- 当前 `switch` 未覆盖这些 case，会落入“未处理路径”：`n` 保持为 0，直接把该像素/子矩形的 LTC 强度当作 0。  
- 由于这是像素级发生且与视角/位置相关，最终在屏幕上表现为“某个角/某些子矩形突然不贡献”，形成你看到的非平面扭曲/断裂样式。

## Proposed Fix

### 1) 让 ClipQuadToHorizon 与原版覆盖面一致（最小风险修复）
修改文件：`Assets/LTCLight/Shaders/LTCLightMinimal_LTC.cginc`
- 在 `LTCLight_ClipQuadToHorizon` 的 `switch(config)` 中补齐：
  - `case 5:` 与 `case 10:`（维持原版行为：不做修改、`n` 保持 0 / 或明确 `n = 0`）
  - 增加 `default:` 分支（同样保持 `n = 0`），避免未来因为数值误差进入未覆盖 case 时出现不可预期缺失贡献。

### 2)（可选）加入微小 horizon epsilon，减少抖动与边界翻转
修改文件同上：
- 将 `if (L[i].z > 0.0)` 改为 `if (L[i].z > 1e-6)`（或类似小阈值），降低“z 极近 0 时 config 翻转”造成的像素级断裂。  
  仅在步骤 1 不足以消除扭曲时启用。

### 3) 验证与回归
- 复现用例：
  - 面光平面与地面相交（中心略低于地面）
  - 俯视视角截图复核“扭曲是否消失”
  - 分别测试：
    - `UseEmissionTexture=false`（单矩形）
    - `UseEmissionTexture=true`，(SampleCountX,Y) = 1/2（子矩形切分）
- 对比确认：
  - 扭曲/断裂消失或显著减弱
  - 面光整体形态仍正确（不引入新的“叶脉”伪影）

## Assumptions & Non-goals
- 不做真正的几何遮挡/阴影（那需要 shadowmap 或 ray query），这里只修复“错误的角点/子块缺失贡献导致的非物理扭曲”。
- 不改变现有 Deferred 光体积叠加的整体结构。

