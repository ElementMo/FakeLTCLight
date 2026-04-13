# 移除 Emission Textures Spec

## Why
当前 LTC 面光的 Emission Textures 需要分块多次采样与循环累积，带来明显的像素着色开销，整体性价比不高。

## What Changes
- 移除 LTC 面光对 Emission Textures（发光贴图/分块采样）的支持与相关运行时/Shader 路径。**BREAKING**
- 移除所有与 Emission Textures 相关的材质属性、关键字、常量（例如最大采样数）与 Inspector 字段（如有）。
- 保留/明确面光的非贴图发光能力：使用现有的基础颜色/强度（或等价参数）继续产生光照贡献。
- 示例场景与预制体迁移：去除/清理 Emission Textures 相关配置，确保默认效果与编译通过。

## Impact
- Affected specs: LTC 面光渲染、面光参数配置、Shader 变体/编译时间、示例场景资产
- Affected code: `LTCAreaLight.shader`、`LTCLightMinimal_LTC.cginc`、`LTCAreaLight.cs`、相关 Editor/Inspector（如存在）、示例场景/预制体（如存在）

## ADDED Requirements
（无）

## MODIFIED Requirements
### Requirement: LTC 面光渲染（不含 Emission Textures）
系统 SHALL 在不启用 Emission Textures 的情况下，仍能正确渲染 LTC 面光的光照贡献，并保持运行时稳定（不崩溃、不产生致命异常）。

#### Scenario: 正常渲染（无贴图）
- **WHEN** 场景中存在启用的 LTC 面光，并使用默认参数（不引用 Emission Textures）
- **THEN** 面光在 Deferred 路径下可见且无 Console 报错

#### Scenario: 旧资产迁移后渲染
- **WHEN** 打开包含旧 Emission Textures 配置的场景/预制体并完成迁移
- **THEN** 项目可编译与运行，且不再存在 Emission Textures 的采样与相关 Shader 变体依赖

## REMOVED Requirements
### Requirement: Emission Textures（发光贴图/分块多次采样）
**Reason**: 性能成本较高，收益有限；维护成本随采样策略与平台差异提升。
**Migration**:
- 删除/清空旧的 Emission Textures 资源引用与参数设置（如有）。
- 使用面光的基础颜色/强度（或等价字段）替代贴图驱动的发光分布。
