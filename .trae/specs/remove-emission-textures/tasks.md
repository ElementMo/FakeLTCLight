# Tasks
- [x] Task 1: 盘点 Emission Textures 的代码与资产引用点
  - [x] 在运行时代码中定位 Emission Textures 的字段、默认值、上传路径（Material/PropertyBlock/CommandBuffer）
  - [x] 在 shader/cginc 中定位发光贴图采样入口、采样循环、相关宏/常量/属性名
  - [x] 在 Editor/示例资产中定位对应的 Inspector UI、预制体/场景引用

- [x] Task 2: 移除运行时 Emission Textures 配置与上传
  - [x] 删除或下线相关序列化字段与渲染提交逻辑（确保脚本可编译）
  - [x] 如存在公开 API，做最小破坏性处理：移除 API 并同步更新调用点（或保留但明确无效并最终移除）

- [x] Task 3: 移除 shader/cginc 的 Emission Textures 路径
  - [x] 删除相关属性/宏/关键字/常量与采样循环
  - [x] 清理变体：确保不再编译/依赖 Emission Textures 相关 keyword
  - [x] 保证默认面光路径不受影响（仍有可见贡献）

- [x] Task 4: 迁移示例场景与资产
  - [x] 更新示例场景/预制体：清空或移除旧的 Emission Textures 配置
  - [x] 确保导入与播放时无报错/警告洪泛

- [x] Task 5: 验证与回归
  - [x] Editor 下进入 PlayMode：面光可见、无 Console 报错
  - [x] Shader 编译通过：无缺失属性、无未使用/未定义宏导致的编译错误
  - [x] 性能验证（最小）：对比移除前后在同场景下的 GPU 时间或至少确认像素着色器采样次数显著下降（以工具/Frame Debugger/RenderDoc 任一方式）

# Task Dependencies
- Task 2 depends on Task 1
- Task 3 depends on Task 1
- Task 4 depends on Task 2, Task 3
- Task 5 depends on Task 4
