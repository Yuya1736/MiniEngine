# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 项目概览

L3D Engine 是面向 Windows x64 的轻量 3D 引擎课程项目，重点在模块边界、单向依赖、接口隔离和可验证性。技术栈为 C++20、OpenGL 4.1 Core、GLFW、glad、glm、Dear ImGui、CMake + MSVC。玩法脚本是可选组件：C# / .NET 10 NativeAOT DLL，通过固定 C ABI 接入。所有运行时逻辑都在主线程。

源码注释、文档和日志以中文为主，新增注释保持相同风格。命名空间统一为 `l3d`。

## 构建与测试

前提：Visual Studio 2022（含“使用 C++ 的桌面开发”）、CMake >= 3.25；可选 .NET 10 SDK。首次配置需要网络，CMake FetchContent 会下载 GLFW、glm、nlohmann/json、Dear ImGui、Catch2。

```bash
# 配置（生成器为 Visual Studio 2022 x64，产物在 build/bin/<Config>）
cmake -S . -B build -G "Visual Studio 17 2022" -A x64 -DBUILD_TESTING=ON

# 构建 / 跑全部测试
cmake --build build --config Debug --parallel
ctest --test-dir build -C Debug --output-on-failure

# Release
cmake --build build --config Release --parallel
ctest --test-dir build -C Release --output-on-failure
```

也可使用 `CMakePresets.json`：`cmake --preset vs2022`、`cmake --build --preset debug`、`ctest --preset debug`。

### 单测与过滤

Catch2 通过 `catch_discover_tests` 注册为逐条 CTest，可用 `-R` 正则过滤：

```bash
ctest --test-dir build -C Debug -N                       # 列出全部测试名
ctest --test-dir build -C Debug -R "Fixed timestep" --output-on-failure
```

也可以直接运行 Catch2 可执行文件。涉及脚本 DLL 的用例必须在 `bin/<Config>` 下运行，因为 `GameScripts.dll` / `fake_script_plugin.dll` 从可执行文件旁加载：

```bash
cd build/bin/Debug
./engine_tests.exe "Fixed timestep*"
./engine_tests.exe --list-tests
```

测试资产根目录由编译定义 `L3D_TEST_ASSET_ROOT` 注入；CTest 的工作目录是 `build/bin/<Config>`。渲染冒烟用例需要可用的 OpenGL 上下文；脚本集成用例依赖构建出的 C# 插件。

### 运行与冒烟

```bash
./build/bin/Debug/engine_app.exe                     # 编辑器模式
./build/bin/Debug/engine_app.exe --runtime           # 直接运行场景
./build/bin/Debug/engine_app.exe --runtime --hidden --no-vsync --frames 300
./build/bin/Debug/engine_app.exe --runtime --frames 60 --screenshot shot.png
```

常用参数：`--scene <file>`、`--assets <dir>`、`--frames <N>`、`--hidden`、`--no-vsync`、`--screenshot <file>`。资产根目录查找顺序为：显式 `--assets` → 源码树 `assets/`（`L3D_SOURCE_ASSET_ROOT`）→ 可执行文件旁 `assets/` → 当前目录 `assets/`。构建后 CMake 会把 `assets/` 复制到 exe 旁。

### C# 脚本

`scripts/GameScripts/GameScripts.csproj` 使用 NativeAOT 发布为 `GameScripts.dll`。若找到 `dotnet`，CMake 的 `game_scripts` 目标会自动发布到 `build/bin/<Config>`；找不到时只警告，引擎仍可在无脚本状态下运行。修改 C# 后必须重新构建并重启，无热重载。手动重建：

```bash
dotnet publish scripts/GameScripts/GameScripts.csproj -c Release -r win-x64 \
  --self-contained true -o build/bin/Debug
```

## 架构大图

### 模块与依赖方向

8 个引擎静态库子模块 + 1 个应用可执行文件（另有本地 glad/imgui 静态库）。依赖只能向下，`engine_app` 是唯一的组合根，也是唯一链接全部模块的目标：

```text
engine_app
├─ engine_editor      (可依赖所有 runtime 模块)
├─ engine_renderer    -> platform, scene, assets, core
├─ engine_scripting   -> physics, scene, core
├─ engine_physics     -> scene, core
├─ engine_scene       -> assets, core
├─ engine_assets      -> core
├─ engine_platform    -> core
└─ engine_core        (最底层，不依赖其他 engine 模块)
```

硬性约束：运行时模块不得包含 `l3d/editor/*`；场景层不得包含 OpenGL/GLFW；渲染器不访问 ECS；具体实现只在组合根 `Application` 中构造。新增模块用顶层 `l3d_engine_library()` 创建静态库，并按依赖顺序加入 `add_subdirectory`。

公开头文件路径固定为 `engine/<模块>/include/l3d/<模块>/<文件>.h`，代码中以 `#include "l3d/<模块>/<文件>.h"` 引用。

### 主循环与组合根

`Application` 负责创建并装配窗口、资产库、渲染器、物理、脚本宿主、World 和编辑器。生命周期为 `initialize()` → 逐帧循环 → `shutdown()`，析构函数也会调用可重入的 `shutdown()`。

每帧顺序：输入 → 固定 60 Hz 步长（每步先脚本 `update`、后物理 `step`）→ 固定步结束后统一派发碰撞/触发事件 → `updateWorldTransforms` → 构建 `RenderFrame` → 渲染 → 交换缓冲。应用层把帧间隔限制在 0.1 秒以内；`FixedTimestep` 默认最多补 5 步。Runtime 模式跳过 ImGui；Editor 模式先构建 UI、处理编辑器请求，再模拟和渲染。

### ECS 与场景

`Entity` 只是 `{index, generation}` 句柄；`World` 用槽位数组管理存活状态，用 `type_index` 到类型擦除池的映射保存每类组件的 `SparseSet<Component>`。删除组件使用 swap-and-pop；销毁实体递增 generation，使旧句柄失效。`World` 的拷贝是深拷贝，Play 模式靠它保存/恢复快照。

组件定义在 `engine/scene/include/l3d/scene/components.h`，是纯数据；不要在其中保存运行时裸指针。层级变换由 `updateWorldTransforms` 从根向子传播，序列化时用临时场景 id 映射父子关系。

### 渲染解耦

场景/编辑器只生成纯数据 `RenderFrame`（相机矩阵、方向光、最多 8 个点光源、`RenderItem` 列表）；`RenderItem` 用资产 GUID 引用网格和材质，不含任何 GPU 句柄。`engine/renderer` 的 `OpenGLRenderer` 消费 `RenderFrame`，不直接遍历 ECS。`IRenderer` 是替换点；编辑器的离屏渲染结果以 FBO 纹理交给 ImGui 视口显示。内置资产用 `builtin:*` GUID。

### 物理与事件

`SimplePhysicsWorld` 只实现世界轴 AABB、球体、运动学角色、触发器和射线；不支持旋转 OBB、关节或连续碰撞。碰撞/触发事件在固定步批次结束后统一派发，避免脚本在物理迭代中途修改世界。事件总线是同步的（`EntityDestroyedEvent`、`SceneLoadedEvent`、`PlayModeChangedEvent`）。

### C ABI 脚本边界

`engine/scripting/include/l3d/scripting/script_abi.h` 是引擎与 C# 的唯一契约：固定 POD 布局、`L3D_EngineApiV1` 函数表、导出符号顺序（AbiVersion → Initialize → Catalog → Create/Update/Collision/Trigger/Destroy → Shutdown）。实体跨语言编码为 `generation << 32 | index`，无效句柄为 `UINT64_MAX`。C# 侧镜像在 `scripts/GameScripts/Engine/NativeAbi.cs`（导出入口 `Engine/NativeExports.cs`、调用封装 `Engine/EngineApi.cs`、生命周期接口 `Engine/IScript.cs`、注册表 `Engine/ScriptRegistry.cs`），不引用任何 C++ 头文件；用户玩法脚本在 `scripts/GameScripts/Scripts/`，新脚本登记在 `Scripts/ScriptRegistration.cs`。C# 异常必须在导出函数内部捕获；C ABI 只返回状态码，异常不得跨越 DLL 边界。

### 编辑器与 Play 快照

`Editor` 绘制 ImGui 面板，但只写 `EditorRequests`（play/stop/save/load/new/exit），由 `Application::processEditorRequests` 统一执行副作用。选中实体可能已失效，使用前必须用 `World::alive` 校验。`EditorSession` 在进入 Play 前深拷贝 World，停止 Play 时整体恢复，放弃运行期修改。

### 资产与数据格式

磁盘资产以 GUID 为稳定身份，每个资产旁有 `.meta.json`（`guid`、`type`、`importerVersion`）；扫描按扩展名推断类型。场景为 `.scene.json`（当前 `version == 1`），材质为 `.mat.json`，网格只支持 OBJ 的位置/法线/UV/索引，贴图用 PNG + stb_image。运行时坐标约定：Y-up、右手系；旋转运行时是 `glm::quat`，序列化和脚本使用欧拉角（度）；时间为秒。

### 错误处理

C++ 模块边界用 `Result<T>` 返回错误，不使用异常传播失败；成功才可调用 `value()`。场景加载先构造新 `World`，成功后才替换，失败时保留旧场景。资产导入失败记录警告并跳过；脚本 DLL 缺失/ABI 不匹配时降级运行；C# 异常被捕获并禁用实例。

## 修改时必须同步的地方

- 修改 `script_abi.h` 的字段、函数表顺序、字符串或句柄约定：递增 `L3D_SCRIPT_ABI_VERSION`，同步更新 `scripts/GameScripts/Engine/NativeAbi.cs` 的镜像结构和 `docs/04-interfaces.md`。否则新旧 DLL 会静默读写错位。
- 修改组件字段或场景 JSON 结构：同步 `scene_serializer.cpp`、`docs/04-interfaces.md` 和往返测试；不兼容变更需要提升场景版本。
- 修改 `MeshVertex` 字段顺序：同步渲染器的顶点属性布局（`engine/renderer/src/renderer.cpp`）。
- 新增引擎模块：用 `l3d_engine_library` 建库，按依赖顺序加入根 `CMakeLists.txt` 的 `add_subdirectory`；运行时模块不能反向依赖 editor。
- 新增/重命名 C# 脚本类型或属性：同步 `scripts/GameScripts/Scripts/ScriptRegistration.cs` 的登记目录与工厂、`Scripts/ScriptJsonContext.cs` 的属性登记、`assets/scenes/*.scene.json` 中的 `script.name`/`properties`。
- 修改资产类型或扩展名：同步 `AssetDatabase::inferType`、`.meta.json` 写入和资产测试。

## 边界与限制

仅承诺 Windows x64 和 OpenGL 4.1 Core。无脚本热重载。物理、渲染（无阴影/PBR/后处理）和编辑器（无撤销重做/Gizmo）均是有意收敛的功能子集。单线程模型，不要引入后台任务或跨线程访问 World/渲染资源。自动化测试覆盖状态转换和渲染路径，完整可见窗口的点击路径仍需按 `docs/05-test-report.md` 的人工清单确认。

## 文档索引

- `docs/02-architecture.md`：模块职责、依赖图、主循环、ECS、渲染和错误边界。
- `docs/03-adr.md`：架构决策及其理由（模块化单体、稀疏 ECS、C ABI、Play 快照等）。
- `docs/04-interfaces.md`：模块接口、场景/材质/元数据格式和坐标约定。
- `docs/05-test-report.md`：测试矩阵、ABI 验证、性能与手工验收清单。
- `docs/07-learning-guide.md`：按调用链组织的源码阅读路线，适合第一次接触该代码库时按顺序阅读。