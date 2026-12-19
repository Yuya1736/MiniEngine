# GameScripts：C# 玩法插件

本工程通过固定 C ABI（`engine/scripting/include/l3d/scripting/script_abi.h`）接入 L3D 引擎。
源码按"引擎底层 / 用户玩法"分成两个目录，边界如下：

## `Engine/` —— 引擎提供的底层（玩法开发不改）

| 文件 | 内容 |
|---|---|
| `NativeAbi.cs` | C ABI 镜像：`EngineApiV1` 函数表、`Vec2/Vec3`、`ScriptInfo`、键码/日志/鼠标枚举与常量 |
| `EngineApi.cs` | 脚本调用引擎的静态封装（就绪检查、错误码转换、UTF-8 编码） |
| `IScript.cs` | 用户脚本要实现的生命周期接口：`Update` / `OnTrigger` / `OnCollision` |
| `ScriptRegistry.cs` | 脚本类型注册表与调度（名字目录 + 工厂查找）；通过 partial `RegisterAll()` 接用户登记 |
| `NativeExports.cs` | C++ 侧按名字查找的 9 个导出入口；托管异常在内部捕获，绝不跨 DLL 边界 |

`Engine/` 的字段布局、导出名和函数签名必须与 C++ 侧 `script_abi.h` / `script_host.cpp` 保持一致；
修改前先阅读 ABI 约束并递增 `L3D_SCRIPT_ABI_VERSION`。

## `Scripts/` —— 用户自己写的玩法脚本

| 文件 | 内容 |
|---|---|
| `PlayerController.cs` | 玩家移动 + 跳跃 |
| `ThirdPersonCamera.cs` | 第三人称跟随相机 |
| `DoorTrigger.cs` | 开门触发器 |
| `Pickup.cs` | 拾取物 |
| `AbiProbe.cs` / `CollisionProbe.cs` / `ThrowingScript.cs` | ABI 与异常隔离的自检脚本 |
| `ScriptRegistration.cs` | 把上面的脚本登记到 `ScriptRegistry`（唯一注册点） |
| `ScriptJsonContext.cs` | 属性 JSON 的源生成上下文（NativeAOT 必须登记每个属性类型） |

### 新增一个脚本

1. 在 `Scripts/` 新建文件：写实现 `IScript` 的类，以及对应的 `XxxProperties` 属性类（可带 `Parse` 方法）；
2. 在 `ScriptJsonContext.cs` 添加 `[JsonSerializable(typeof(XxxProperties))]`；
3. 在 `ScriptRegistration.cs` 的 `RegisterAll()` 里 `Register("Xxx", ...)`——名字必须与场景 JSON
   `script.name` 完全一致（区分大小写）；
4. 重新 `dotnet publish`（或直接重新构建 `game_scripts` 目标）并重启引擎，没有热重载。

`Engine/` 目录不需要为此改动：这正是目录拆分的意义。