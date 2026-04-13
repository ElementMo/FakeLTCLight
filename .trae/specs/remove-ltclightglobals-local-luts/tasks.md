# Tasks
- [x] Task 1: 盘点现有 LUT 绑定与 shader 采样路径
  - [x] 确认当前 LUT 资源位置、属性名、采样点（cginc / shader）
  - [x] 确认 LUT 注入代码路径（`LTCLightGlobals`、场景引用）

- [x] Task 2: 以组件序列化字段替代全局 LUT 注入
  - [x] 在 `LTCAreaLight`（或等价运行时入口）新增两个 `Texture2D` 序列化字段（mat/mag）
  - [x] 在渲染提交处（材质/Renderer/PropertyBlock/CommandBuffer）把 LUT 作为普通属性传入 shader
  - [x] 删除对 `Shader.SetGlobalTexture` 的依赖与调用

- [x] Task 3: Editor 自动搜索并填充 LUT（仅 Editor）
  - [x] 实现“添加组件/Reset/OnValidate 时自动赋值”的逻辑：在 `Assets/LTCLight/Shaders/` 下按文件名搜索 EXR
  - [x] 处理边界情况：找不到、找到多个同名、资源被移动；在 Editor 给出可读的提示但不影响构建运行时

- [x] Task 4: 移除 LTCLightGlobals 并迁移示例场景
  - [x] 删除 `Assets/LTCLight/Runtime/LTCLightGlobals.cs`（以及不再需要的引用）
  - [x] 更新 `SampleScene.unity`：移除 `LTCLightGlobals` 组件，确保面光组件自带 LUT 后可正常运行

- [x] Task 5: 验证与回归
  - [x] 在 Editor PlayMode 验证：无全局纹理依赖、无报错、面光效果正常
  - [x] 验证构建运行时路径不触发 Editor API：无 `AssetDatabase` 调用
  - [x] 如项目有自动化测试/验证脚本，补充最小回归覆盖（例如：检查材质属性是否被写入）

# Task Dependencies
- Task 2 depends on Task 1
- Task 3 depends on Task 2
- Task 4 depends on Task 2
- Task 5 depends on Task 2, Task 4
