# 移除 LTCLightGlobals 并改为组件本地 LUT 传递 Spec

## Why
当前 LTC LUT 通过 `Shader.SetGlobalTexture` 注入全局纹理，受加载/脚本执行顺序影响，可能在某些机器/构建环境里出现全局纹理为空，从而引发崩溃或渲染异常。将 LUT 作为组件的序列化引用并按实例传入 shader，可以消除全局状态依赖并提高稳定性。

## What Changes
- 移除 `LTCLightGlobals` 组件及其“全局绑定 LUT”的职责。
- 在 `LTCAreaLight`（或等价面光运行时组件）上新增两张 LUT 的序列化字段，并在组件创建时自动寻找并赋值：
  - `ltc_mat_hdr.exr`
  - `ltc_mag_hdr.exr`
- 修改相关 shader/渲染代码：LUT 通过普通材质属性（per-renderer / per-material property）传入，而不是通过 GlobalTexture 读取。
- 在 Editor 环境中提供自动修复/迁移路径：旧场景里存在 `LTCLightGlobals` 时，不会影响运行；用户移除后依然能正常渲染（组件自身持有 LUT）。

## Impact
- Affected specs: LTC 面光 LUT 绑定方式、组件创建默认行为、场景迁移方式
- Affected code:
  - `Assets/LTCLight/Runtime/LTCLightGlobals.cs`（将被移除）
  - `Assets/LTCLight/Runtime/LTCAreaLight.cs`（新增序列化字段、传参）
  - `Assets/LTCLight/Shaders/LTCLightMinimal_LTC.cginc`（LUT 属性声明与采样入口可能调整）
  - `Assets/LTCLight/Shaders/LTCAreaLightVolume.shader`（从全局纹理改为普通属性）
  - `Assets/Scenes/SampleScene.unity`（移除旧组件引用、验证新流程）

## ADDED Requirements
### Requirement: 本地 LUT 绑定
系统 SHALL 支持每个面光组件持有并使用自己的 LTC LUT 纹理引用，而不依赖任何全局纹理状态。

#### Scenario: 运行时成功渲染
- **WHEN** 场景中存在 `LTCAreaLight` 且其 LUT 引用已序列化
- **THEN** 面光高光结果与原实现一致或在可接受误差范围内
- **AND** 运行时不调用 `Shader.SetGlobalTexture` 进行 LUT 注入

### Requirement: 组件创建时自动填充 LUT（Editor）
系统 SHALL 在 Editor 中，当用户新建/添加 `LTCAreaLight` 组件时，自动在 `Assets/LTCLight/Shaders/` 下搜索两张 LUT 并赋值到序列化字段。

#### Scenario: Reset/首次添加组件
- **WHEN** 用户在 Inspector 中添加 `LTCAreaLight` 组件或触发 Reset
- **THEN** 组件的 LUT 字段自动指向 `ltc_mat_hdr.exr` 与 `ltc_mag_hdr.exr`（若存在且唯一）

### Requirement: 运行时安全退化
系统 SHALL 在构建运行时不依赖 `AssetDatabase` 等 Editor API，并在 LUT 缺失时安全退化（不崩溃）。

#### Scenario: 构建包里 LUT 丢失或未赋值
- **WHEN** 运行时 LUT 引用为空
- **THEN** 渲染路径应跳过 LTC 面光计算或使用可控的默认值
- **AND** 不发生崩溃

## MODIFIED Requirements
### Requirement: Shader 读取 LUT 的方式
原先通过 `_Udon_LTCGI_lut1/_Udon_LTCGI_lut2` 全局纹理读取的逻辑 SHALL 改为从普通材质属性读取（仍保持属性名一致或提供兼容映射），以避免全局纹理为空导致的错误。

## REMOVED Requirements
### Requirement: 通过 LTCLightGlobals 注入全局 LUT
**Reason**: 全局纹理受加载顺序影响，存在空引用风险；与“组件自洽”目标冲突。  
**Migration**: 移除场景中的 `LTCLightGlobals` 后，由 `LTCAreaLight` 的序列化 LUT 字段提供同等能力；必要时提供一键迁移/自动赋值逻辑以减少手工操作。
