# 从 Unity 到 L3D Engine：从源码构建到第一帧

在 Unity 里，你打开 Scene，给 GameObject 挂上脚本和组件，按下 Play 就能验证玩法。本文以 L3D 的 `sample.scene.json` 为例，沿源码跟踪这条路径。你会看到 Windows 如何启动引擎，场景怎样进入内存，谁调用 C#，物理和渲染怎样接力，以及 Stop 如何恢复场景。

## 1. 先把项目构建起来

完整示例需要 Windows x64、支持 OpenGL 4.1 Core 的显卡驱动、CMake 3.25 或更高版本、Visual Studio 2022 的 C++ 桌面开发工具链，以及 .NET 10 SDK。首次配置会用 Git 下载 CMake 中固定版本的第三方依赖。

在仓库根目录运行以下 PowerShell 命令。第一条生成 Visual Studio 工程，第二条编译 Debug 产物，第三条运行测试。

```powershell
cmake -S . -B build -G "Visual Studio 17 2022" -A x64 -DBUILD_TESTING=ON
cmake --build build --config Debug --parallel 6 
ctest --test-dir build -C Debug --output-on-failure
```

| 阶段 | CMake 做了什么 | 产物或入口 |
|---|---|---|
| 配置 | 读取顶层 `CMakeLists.txt`，获取 GLFW、glm、JSON、ImGui 和 Catch2。GLAD 源码已在仓库内。 | [顶层构建](../CMakeLists.txt) |
| 编译与链接 | `l3d_engine_library()` 把八个 `engine_*` 模块建成静态库。`engine_app` 链接这些库，形成一个可执行程序。各模块的 `target_link_libraries()` 表达它需要哪些其他模块。 | [应用构建](../app/CMakeLists.txt) |
| 发布玩法插件 | 默认开启 `L3D_BUILD_GAME_SCRIPTS`。找到 `dotnet` 时，`game_scripts` 目标执行 `dotnet publish`，把 `net10.0` 项目发布成 `win-x64` NativeAOT DLL。C++ 选 Debug 时，DLL 仍按 Release 编译，输出到同一个 Debug 目录。 | [脚本构建](../scripts/CMakeLists.txt) · [C# 工程](../scripts/GameScripts/GameScripts.csproj) |
| 准备运行文件 | `engine_app` 构建完成后，把 `assets/` 复制到程序旁边。配置了测试时，Catch2 会向 CTest 登记测试用例。 | `build/bin/Debug/engine_app.exe`、`GameScripts.dll`、`assets/`、`engine_tests.exe` |

同一个程序提供编辑器和独立运行模式。直接运行进入编辑器，加 `--runtime` 就会加载场景并启动模拟。

```powershell
.\build\bin\Debug\engine_app.exe
.\build\bin\Debug\engine_app.exe --runtime
.\build\bin\Debug\engine_app.exe --runtime --hidden --no-vsync --frames 120
```

在独立运行模式下，用 `W/A/S/D` 移动，按 `Space` 跳跃，靠近 `Energy Cell` 拾取能量球，走进 `Door Sensor` 触发开门。第三条命令仍会创建 OpenGL 上下文，只隐藏窗口，在渲染 120 帧后自行退出。完整样例的运行日志会显示 `Loaded scene`、`Started 4 C# script instances`，然后是渲染帧数。

## 2. Unity 里的概念，在源码中落在哪里

| 你熟悉的 Unity 概念 | L3D 中的对应位置 |
|---|---|
| Scene / Hierarchy | 磁盘上的 `.scene.json` 负责持久化。内存中的 `World` 管理实体和组件，Hierarchy 面板从中读取父子关系。 |
| GameObject / Component | `Entity` 是 `{index, generation}` 句柄。`Transform`、`MeshRenderer` 和 `CharacterController` 分别存放在各自的组件池中。一个实体能做什么，取决于有哪些组件以及哪些系统读取它们。 |
| `.meta` / 资产引用 | `.meta.json` 给资源提供稳定 GUID。`MeshRenderer` 保存网格和材质的 GUID，`AssetDatabase` 负责找到文件并加载数据。 |
| `MonoBehaviour` / `FixedUpdate` | 场景里的 `ScriptComponent` 保存类型名和 JSON 参数。`ScriptHost` 创建实例，在固定步中调用 C# 的 `IScript.Update`，并派发触发、碰撞事件。这个 `Update` 的调度位置接近 Unity 的 `FixedUpdate`。 |
| Scene 视图 / Game 画面 | 编辑器视口使用自己的飞行相机，即使进入 Play 也是如此。独立运行模式使用场景里的主相机，可以看到 `ThirdPersonCamera` 的跟随效果。 |

`Application` 是这些系统接到一起的位置。它持有窗口、资产库、渲染器、物理世界、脚本宿主和当前 `World`，也决定何时调用它们。理解一个自制引擎时，可以先找这个负责装配系统和驱动主循环的类，再深入各模块内部。 [应用成员](../app/src/application.h#L61) · [组件定义](../engine/scene/include/l3d/scene/components.h)

## 3. 从 `main()` 到可运行的场景

| 顺序 | 工作 | 源码入口 |
|---|---|---|
| 1. 进入 C++ | `main()` 解析命令行，构造 `ApplicationConfig` 和 `Application`，调用 `run()`。`run()` 先调用 `initialize()`。 | [`main()`](../app/src/main.cpp#L19) |
| 2. 找到资产目录 | 依次检查显式 `--assets`、构建时记录的源码资产目录、可执行文件旁的 `assets/`、工作目录下的 `assets/`。开发构建通常直接读源码树里的文件。 | [`resolveAssetRoot()`](../app/src/application.cpp#L67) |
| 3. 创建窗口与图形上下文 | GLFW 创建窗口和 OpenGL 4.1 Core 上下文，将其设为当前线程的上下文。GLAD 在此之后解析 OpenGL 函数地址，渲染器随后才能创建 GPU 资源。 | [`Window::initialize()`](../engine/platform/src/window.cpp#L21) |
| 4. 建立资产索引并初始化渲染器 | 资产库扫描支持的文件，读取或生成 `.meta.json`，建立 GUID 到文件的索引。渲染器初始化着色器和基础资源，具体场景网格和贴图可在绘制时按需加载。 | [`AssetDatabase::scan()`](../engine/assets/src/asset_database.cpp#L50) · [`OpenGLRenderer::initialize()`](../engine/renderer/src/renderer.cpp#L577) |
| 5. 加载脚本插件 | 从 exe 旁打开 `GameScripts.dll`，查找导出函数、校验 ABI 版本、把引擎函数表交给 DLL，再查询可用脚本类型。插件不可用时，场景仍可加载和渲染。 | [`ScriptHost::load()`](../engine/scripting/src/script_host.cpp#L73) |
| 6. 打开场景 | 使用 `--scene` 指定的文件或默认样例。序列化器先创建实体并建立文件 ID 到实体句柄的映射，再填充组件和父子引用。加载成功后才替换当前 `World`，随后计算世界变换。启动场景打开失败时会创建内置场景。 | [`loadScene()`](../app/src/application.cpp#L221) · [`SceneSerializer::load()`](../engine/scene/src/scene_serializer.cpp#L122) |
| 7. 进入编辑或运行 | 编辑器分支初始化 ImGui 和各面板，等待用户点击 Play。独立运行分支直接创建场景脚本实例。初始化末尾记录时间，准备计算第一帧的时间差。 | [`Application::initialize()`](../app/src/application.cpp#L101) |

### 场景里真正保存了什么

样例里的 `Player` 有一个文件内 ID 和一组组件。`Transform` 给出初始姿态，`MeshRenderer` 指定网格和材质，`CharacterController` 提供碰撞尺寸和重力，`ScriptComponent` 指定 `PlayerController` 及其移动、跳跃参数。打开同一个文件时，序列化器重新分配运行时句柄，文件 ID 用于重连场景内部引用。

运行时，`World` 通过槽位表判断句柄是否仍有效。删除实体会递增槽位的 `generation`，即便后续实体复用了同一个 `index`，旧句柄也无法指向它。每个组件池的稀疏索引用于定位实体对应的组件，紧凑数组存放组件数据。层级变换系统沿父子链计算世界矩阵，基本关系是 `world = parentWorld * local`，局部矩阵由平移、旋转和缩放组成。 [Player 数据](../assets/scenes/sample.scene.json#L43) · [实体实现](../engine/scene/src/world.cpp#L37) · [组件存储](../engine/scene/include/l3d/scene/world.h#L36) · [层级变换](../engine/scene/src/transform_system.cpp#L27)

### C# 在哪里接入

可以把 ABI 看成两边约定好的函数签名、数据布局和句柄编码。C++ 通过 DLL 导出函数调用脚本的创建、更新、事件和销毁。C# 通过 `L3D_EngineApiV1` 函数表调用 C++，例如读取按键、设置速度、按标签找实体。两边用 `uint64` 传递实体句柄，高 32 位是 generation，低 32 位是 index。DLL 加载时注册脚本类型，`ScriptHost::start()` 才根据场景里的类型名和参数建立具体实例。NativeAOT 导出入口将异常转换为边界可处理的结果。 [C ABI 声明](../engine/scripting/include/l3d/scripting/script_abi.h) · [实例创建](../engine/scripting/src/script_host.cpp#L148) · [C ABI 导出实现](../scripts/GameScripts/Engine/NativeExports.cs) · [C# 接口镜像](../scripts/GameScripts/Engine/NativeAbi.cs) · [玩法脚本注册](../scripts/GameScripts/Scripts/ScriptRegistration.cs)

## 4. 从一次按键到屏幕上的像素

下面是独立运行模式一帧的主干。编辑器会在输入之后先生成 UI、处理 Play/Stop 请求，只有处于 Play 时才走固定步模拟。111111111111111111111111111111111111111111111111111111111111111111111111111111

```text
Window::pollEvents()
  → 刷新 InputSnapshot
  → 累加本帧耗时，得到要执行的固定步数
      每个固定步：ScriptHost::update() → SimplePhysicsWorld::step()
  → 派发这批固定步产生的碰撞和触发事件
  → updateWorldTransforms()
  → 提取 RenderFrame
  → OpenGLRenderer::render() 写入离屏帧缓冲
  → 呈现到窗口帧缓冲 → swapBuffers()
```

**模拟有自己的时钟。** 渲染帧间隔随窗口和 GPU 状态变化。固定步累加器把时间换算成 `1/60` 秒的逻辑步，一帧可以推进零步或多步。假设上一帧没有余量，本帧耗时约 25 ms，就会推进一次并保留约 8.3 ms。默认每渲染帧最多推进五步，超额积压会丢弃。当前主循环直接渲染更新后的状态，累加器计算的 `alpha` 尚未接入画面插值。 [主循环](../app/src/application.cpp#L405) · [固定步实现](../engine/core/src/fixed_timestep.cpp#L18)

**脚本提供意图，物理更新位置。** `PlayerController.Update()` 读 WASD，通过函数表写入角色速度。紧接着，物理用固定步积分速度，施加重力，按轴尝试移动并处理碰撞阻挡。玩家进入 `Door Sensor` 后，物理先记录进入事件。该渲染帧的所有固定步走完以后，`ScriptHost` 才调用 `DoorTrigger.OnTrigger()` 更新开门状态，之后的脚本更新会抬高门体。同样的触发路径允许 `Pickup` 销毁能量球，实体删除发生在物理遍历结束之后。 [模拟调度](../app/src/application.cpp#L363) · [物理步进](../engine/physics/src/physics_world.cpp#L213) · [开门脚本](../scripts/GameScripts/Scripts/DoorTrigger.cs)

**画面分成提取、绘制、呈现三步。** 提取器从 `World` 收集视图和投影矩阵、相机位置、灯光，以及每个可见物体的世界矩阵和资产 GUID，打包为 `RenderFrame`。绘制阶段通过 GUID 获得网格和材质，按需上传 GPU 资源，写入 uniform，提交 `glDrawElements`，把结果画进带颜色和深度附件的 FBO。独立运行模式把颜色结果复制到窗口默认帧缓冲。编辑器则把离屏颜色纹理交给 ImGui 的 Viewport 面板，再绘制整套 UI。编辑器首轮生成 UI 时若纹理尚未创建，视口先显示占位。 [渲染提取](../engine/renderer/src/render_extraction.cpp#L20) · [OpenGL 绘制](../engine/renderer/src/renderer.cpp#L590) · [编辑器视口](../engine/editor/src/editor.cpp#L642)

## 5. Play、Stop 和进程退出

| 动作 | 场景与子系统如何变化 |
|---|---|
| 编辑 | Hierarchy 和 Inspector 直接编辑当前 `World`。编辑器每帧刷新世界变换，让改动立即体现在视口里。保存、加载和播放按钮交给 `Application` 处理。 |
| Play | `EditorSession` 深拷贝整个 `World` 留作备份。当前 `World` 继续作为运行中的场景，脚本宿主为它创建实例，物理状态和时间累加器重置。 |
| Stop | 先停止脚本，再用备份替换当前 `World`。运行中删除的能量球、移动的玩家和被抬起的门都恢复到 Play 之前。编辑器收到世界已替换的通知，物理和计时状态再次重置。 |
| 关闭程序 | 主循环退出后，`Application` 的析构函数进入 `shutdown()`。它先停脚本，再关闭 ImGui 后端和渲染器，最后关闭 GLFW 窗口。渲染资源在 OpenGL 上下文仍可用时释放。 |

[编辑器请求](../app/src/application.cpp#L318) · [Play/Stop](../app/src/application.cpp#L283) · [快照实现](../engine/scene/src/editor_session.cpp#L10) · [退出清理](../app/src/application.cpp#L205)

## 6. 用四个断点串起第一次源码阅读

| 断点 | 观察什么 |
|---|---|
| [`Application::initialize`](../app/src/application.cpp#L101) | 单步走到 `loadScene()`，查看窗口、资产库和 DLL 已经准备到哪一步。再查看 `World` 中的实体数量。 |
| [`Application::stepSimulation`](../app/src/application.cpp#L363) | 先用 `--runtime` 命中一次。观察本帧的 `step.steps`，再在物理 `step()` 中看 `CharacterController` 的速度和 `Transform`。 |
| [`OpenGLRenderer::render`](../engine/renderer/src/renderer.cpp#L590) | 检查 `frame.items`，再跟到一次 `glDrawElements`，把一个可见实体对应到它的世界矩阵、网格和材质。 |
| [`Application::stopPlay`](../app/src/application.cpp#L299) | 用编辑器启动，进入 Play 后移动角色，再点击 Stop。观察 `session_.endPlay()` 如何交回备份，以及 `world_` 如何被替换。 |

跟完这四处后，如果想继续深入，固定步、稀疏集合、C ABI 和渲染提取都有独立章节与练习。 [源码学习指南](07-learning-guide.md) · [分模块教学手册](08-module-teaching.md)
