# L3D Engine 分模块教学手册

> 面向第一次系统阅读游戏引擎源码的读者。默认你掌握基本 C++ 语法、类、模板和 `std::vector`，不要求有 OpenGL、ECS 或商业引擎经验。
>
> 本文按**模块**组织，与 `docs/07-learning-guide.md` 的**调用链**路线互补：07 回答“一帧按什么顺序发生”，本文回答“每个模块各自负责什么、边界在哪里”。
>
> 基于 2026-11-18 的源码快照。行号只用于快速定位，源码变化后请优先按符号名搜索。

---

## 0. 使用说明

### 0.1 每一讲的结构

| 部分 | 作用 |
|---|---|
| 定位 | 这个模块解决什么问题、不解决什么问题 |
| 数据与代码 | 关键结构、关键函数、真实代码片段 |
| 调用链 | 数据从哪来、谁修改、谁消费 |
| 小结 | 一句话记忆 |
| 检查点（习题） | 先自己回答，再对照参考答案 |
| 动手练习 | 必须实际运行或调试，不能只读 |

建议每讲控制在 1～2 小时：先读对应源码，再做练习，最后用参考答案校验理解。**不要先看答案再读代码**，答案的价值在于暴露你的理解偏差，而不是替你理解。

### 0.2 课程地图

| 讲次 | 模块 | 本讲回答的问题 | 状态 |
|---:|---|---|---|
| 1 | `engine_core` | 错误、事件、时间、输入这些“公共语言”怎么定义？ | 已完成 |
| 2 | `engine_platform` | 操作系统的窗口和键鼠怎么变成引擎里的数据和事件？ | 已完成 |
| 3 | `engine_assets` | 磁盘文件怎么变成有稳定身份的资产？ | 已完成 |
| 4 | `engine_scene` | Entity、组件、World、场景 JSON、Play 快照是什么关系？ | 已完成 |
| 5 | `engine_physics` | 速度怎么变成位移？碰撞和触发器事件怎么产生？ | 已完成 |
| 6 | `engine_renderer` | 场景数据怎么变成画面？为什么中间要隔一层 `RenderFrame`？ | 已完成 |
| 7 | `engine_scripting` | C# 怎么在不知道 C++ 类型的情况下操作引擎？ | 待续 |
| 8 | `engine_editor` | 面板为什么只“提请求”，不直接改引擎？ | 待续 |
| 9 | `engine_app` | 谁创建谁？一帧的完整顺序？Play/Stop 怎么恢复？ | 待续 |

第 7～9 讲的大纲见附录 C。本文当前收录第 1～6 讲的完整内容、习题与答案。

### 0.3 依赖方向

```text
engine_app（组合根）
├─▶ engine_editor
├─▶ engine_renderer ──▶ engine_platform
├─▶ engine_scripting ──▶ engine_physics
├─▶ engine_physics ──▶ engine_scene
├─▶ engine_scene ──▶ engine_assets
├─▶ engine_assets ──▶ engine_core
└─▶ engine_platform ──▶ engine_core
```

两条硬规则：

1. 箭头只能向下，运行时模块不能反向依赖 `engine_editor`。
2. 只有 `engine_app` 知道所有具体实现，并负责装配。

### 0.4 一帧全景

```text
窗口与输入（platform）
    ↓
固定 60 Hz 步长
    ├─ 脚本 update 写组件（scripting）
    ├─ 物理 step 读速度、写位置（physics）
    └─ 所有步结束后统一派发碰撞/触发事件
    ↓
updateWorldTransforms 计算世界矩阵（scene）
    ↓
extractRenderFrame 生成绘制清单（renderer）
    ↓
OpenGLRenderer 执行绘制（renderer）
    ↓
离屏 FBO ──▶ 窗口（Runtime） / ImGui 视口（Editor）
```

一句话记忆：

> **World 保存状态，System 修改状态，RenderFrame 描述画面，Renderer 只负责执行绘制。**

### 0.5 全局约定

| 项目 | 约定 |
|---|---|
| 坐标系 | Y 轴向上、右手系；相机看向 -Z |
| 旋转 | 运行时用 `glm::quat`；场景 JSON 与脚本用欧拉角（度） |
| 时间 | 秒；逻辑步长固定 `1/60` 秒 |
| 命名空间 | `l3d` |
| 错误 | C++ 模块边界用 `Result<T>`；C ABI 用状态码；不跨边界抛异常 |
| 线程 | 输入、模拟、脚本、渲染、ImGui 全部在主线程 |
| 资产身份 | GUID，而不是文件路径 |

---

# 第 1 讲：engine_core —— 模块之间的公共语言

## 1.1 定位

看到 `core`，容易以为它是“工具函数大杂烩”。更准确的理解是：**一栋楼的地基 + 物业给每层统一发的表格**。

| core 里的东西 | 类比 | 解决的问题 |
|---|---|---|
| `Result<T>` | 快递单：要么有货，要么有异常说明 | 失败怎么跨模块传递 |
| `EventBus` | 公司广播站，按频道订阅 | 模块之间怎么通知而不互相认识 |
| `FixedTimestep` | 地铁时刻表 | 帧率不稳，逻辑怎么稳 |
| `InputSnapshot` | 门禁记录：当前开门状态 + 刚刷卡的那一下 | 输入怎么变成游戏可读的数据 |
| `Uuid` | 身份证号 | 资产怎么被稳定引用 |
| `Logger` | 公告栏 | 出问题怎么留下证据 |

它的硬规则写在 `engine/core/CMakeLists.txt`：**不依赖任何其他 engine 模块**。所以这些文件里看不到 `World`、`RenderFrame`、`GLFW`——core 不知道游戏是什么，只提供约定。

## 1.2 `Result<T>`：把失败变成普通返回值

`engine/core/include/l3d/core/result.h`：

```cpp
template <typename T>
class Result {
public:
    static Result success(T value);
    static Result failure(std::string error);

    [[nodiscard]] bool ok() const noexcept;
    explicit operator bool() const noexcept;
    [[nodiscard]] const T& value() const;
    [[nodiscard]] const std::string& error() const noexcept;

private:
    std::optional<T> value_;
    std::string error_;
};
```

使用方式：

```cpp
if (auto r = load(); r) {
    use(r.value());
} else {
    log(r.error());
}
```

**为什么不用异常？** 异常会越过模块边界，让调用方难以知道哪一层会抛、资源是否已清理。`Result<T>` 把“失败”变成显式的普通值，调用点必须处理。

**为什么失败时调用 `value()` 算编程错误？** 它会抛 `std::bad_optional_access`。这表示调用方违反了接口契约；真正的业务失败已经放在 `error()` 里，不需要异常。

**不变量**：成功与失败互斥；失败时 `error()` 非空；成功时 `error()` 为空。`Result` 没有默认构造函数，只能由两个工厂造出来，从类型层面排除了“第三种状态”。

真实用途：`AssetDatabase::scan` 返回 `Result<int>`，`SceneSerializer::load` 返回 `Result<std::unique_ptr<World>>`，失败不会交出半成品。

## 1.3 `EventBus`：发布者不认识订阅者

问题：`World::destroy` 执行完，需要有人知道“实体没了”，但 `World` 在 `engine_scene`，不能反向依赖编辑器、脚本宿主或应用层。

实现（`engine/core/include/l3d/core/event_bus.h`）：

```cpp
std::unordered_map<std::type_index, std::vector<std::shared_ptr<HandlerBase>>> handlers_;
```

订阅与发布：

```cpp
eventBus_.subscribe<EntityDestroyedEvent>([](const EntityDestroyedEvent& e) {
    L3D_TRACE("EntityDestroyed: index={}", e.entity.index);
});

eventBus_.publish(EntityDestroyedEvent{entity});
```

类型擦除：`HandlerBase` 是空基类；`Handler<Event>` 继承它并保存真正的回调。这样不同事件类型的回调能放进同一个 `vector`；发布时按 `typeid` 找到频道，再安全地向下转型回 `Handler<Event>`。

三个性质：

| 性质 | 含义 |
|---|---|
| 同步 | `publish` 返回时，所有回调已经执行完。没有事件队列、没有锁 |
| 单线程假设 | 引擎所有系统都在主线程，所以不需要线程安全 |
| 不能取消订阅 | 回调里不要增删订阅，否则遍历容器会失效 |

调用链：

```text
World::destroy(entity)
  → eventBus_->publish(EntityDestroyedEvent{...})    world.cpp
  → Application 构造函数里注册的 lambda             application.cpp
  → L3D_TRACE(...)
```

`World` 只持有一个 `EventBus*`，完全不知道订阅者是谁。**谁订阅、订阅来干什么，是应用层的事。**

## 1.4 `FixedTimestep`：本讲重点

### 问题

显示器每帧耗时不稳定。如果 `delta` 直接喂给物理，同一段路在不同帧率下会走出不同结果；掉帧时角色可能穿墙。

**逻辑需要稳定节拍，画面需要跟得上显示器。两者必须解耦。**

### 累加器算法

`engine/core/src/fixed_timestep.cpp` 的 `advance` 只有四步：

```cpp
accumulator_ += std::min(frameDelta, maxFrameDelta_);        // 1. 攒时间
const auto availableSteps = (int)floor(accumulator_ / fixedDelta_); // 2. 够几个整步
result.steps = std::min(availableSteps, maxSteps_);          // 3. 最多走几步
accumulator_ -= result.steps * fixedDelta_;                  // 4. 零头留着
```

**类比**：地铁每 `1/60` 秒发一班车，乘客（真实时间）到站时间不固定。`accumulator_` 是站台上攒着的人：够一车就发一车，剩下的人继续等。`steps` 是“这帧发了几班车”，`alpha` 是“站台上还剩多少比例的人”。

调用方（`Application::stepSimulation`）：

```cpp
const auto step = timestep_.advance(frameDelta);
for (int i = 0; i < step.steps; ++i) {
    scripts_.update(...);
    physics_.step(...);
}
```

### 两道保险丝

1. **`maxFrameDelta`（默认 0.25 秒）**：单帧最多只计入 0.25 秒。打断点停 10 秒后继续，不会补 600 步。
2. **`maxSteps`（默认 5）+ `clamped`**：单帧最多追 5 步；超出的积压直接清零并标记 `clamped`。

为什么必须清零？假设不清零：一次卡顿积压 3 秒，之后每帧最多追 5 步，而真实时间每帧还在涨——**永远追不上，而且每帧满负荷补步**。这就是“死亡螺旋”。宁可让游戏时间变慢（丢时间），也不能让帧时间无限增长。

### 一个诚实的现状

`StepResult.alpha` 设计上用于渲染插值，但当前渲染**没有使用它**，显示的是最新逻辑状态。这是明确的演进点。读代码时要注意“设计了的字段”和“实际用上的字段”可能不一致，先看调用点。

### 验证

`tests/engine_tests.cpp` 的 `Fixed timestep accumulates, clamps and rejects invalid deltas`：

```cpp
timestep.advance(1.0 / 60.0 * 3.0 + 1.0 / 600.0);  // → 3 步，未 clamped
timestep.advance(1.0);                              // → 5 步，clamped，累加器清零
timestep.advance(NaN);                              // → 0 步，不污染累加器
```

## 1.5 `InputSnapshot`：持续状态与边沿状态

`engine/core/include/l3d/core/input.h`：

| 字段 | 语义 | 典型用法 |
|---|---|---|
| `keysDown` | 这一帧是否按住 | 持续移动（WASD） |
| `keysPressed` | **只在按下的那一帧**为 true | 跳跃、按一次触发一次 |
| `keysReleased` | 只在抬起的那一帧为 true | 松开蓄力 |
| `mouseDelta` | 本帧位移增量，不是累计值 | 旋转相机 |

**类比**：`Down` 是“门现在开着”；`Pressed` 是“门铃刚刚响了一下”。

每帧开头 `beginFrame()` 清掉边沿事件和增量，但**保留** `Down`。写入由平台层回调完成，core 只负责状态机，玩法层解释键位含义。

## 1.6 Logger、Uuid、FileUtils

| 文件 | 要点 |
|---|---|
| `logging.h` | Meyers 单例；`std::mutex` 保护；最多保留 2048 条；`snapshot()` 返回副本；`std::format` 格式串编译期检查 |
| `uuid.h` | 生成 RFC 4122 v4 随机 UUID；`isValidUuid` 只校验格式 |
| `file_utils.h` | `pathToUtf8`、`executableDirectory`、读文件、原子写文件 |

日志明明引擎是单线程，为什么还加锁？因为接口承诺“可从任意线程调用”——**接口约束比当前实现更宽**，将来加工作线程时不必推翻约定。

## 1.7 小结与调用链

```text
                 ┌──────────── engine_core ────────────┐
                 │ Result<T>       失败即值             │
                 │ EventBus        同步广播              │
                 │ FixedTimestep   帧时间 → 固定逻辑步   │
                 │ InputSnapshot   平台写入，玩法读取     │
                 │ Logger / Uuid / FileUtils            │
                 └──────────────────┬──────────────────┘
                                    │ 被所有模块依赖（单向）
        assets / scene / physics / renderer / scripting / editor / app
```

> **core 不实现任何玩法，它只规定“错误怎么说、事件怎么传、时间怎么切、输入怎么读”。**

## 1.8 检查点（习题）

1. `Result<T>` 内部用 `std::optional` 存值。如果调用方在失败时调用 `value()` 会发生什么？为什么注释说这算“编程错误”而不是“业务错误”？
2. `EventBus::publish` 是同步的。这对“回调里再发布另一个事件”意味着什么？为什么项目要把碰撞事件留到所有固定步结束后再统一派发？
3. 某帧 `frameDelta = 0.05s`，`fixedDelta = 1/60s`，累加器初值为 0。这一帧走几步？累加器剩多少？下一帧再喂 0.05s 呢？
4. 如果删掉 `availableSteps > maxSteps` 时的清零逻辑，卡顿之后会发生什么？
5. 为什么 `World` 只持有一个 `EventBus*`，而不是直接调用 `ScriptHost` 或 `Editor`？

## 1.9 参考答案

**1.** `value()` 转发给 `std::optional::value()`，抛出 `std::bad_optional_access`。这是编程错误，因为失败原因已经在 `error()` 里，调用方应当先判断 `ok()`；没判断就取值说明违反了接口约定。业务错误永远走 `failure(...)` 的正常返回值路径。

**2.** 会形成重入：外层回调还没返回，内层 `publish` 已经跑完另一批回调。顺序变成嵌套的，时序难以推理；更危险的是回调可能在物理迭代中途修改世界。所以碰撞事件被攒起来，等所有固定步结束后统一派发一次，让“事件处理”成为确定的时序点。

**3.** `0.05 / (1/60) = 3`，所以每次 `steps = 3`，累加器扣掉 `3/60 = 0.05` 后归零，`alpha = 0`。第二帧重复同样结果。浮点表示下可能是 `2.9999...`，比较时要用容差。

**4.** 积压永远追不回来。每帧最多走 5 步（约 0.083 秒），但每帧最多新进 0.25 秒；累加器单调增长，之后每帧满负荷，游戏时间永久落后。这就是死亡螺旋。

**5.** `World` 属于 `engine_scene`，订阅者都在上层。直接调用会让 scene 反向依赖上层，破坏单向依赖。`EventBus` 让 `World` 只说“发生了什么”，不关心“谁听、听了做什么”；新增订阅者不需要重新编译 scene。

## 1.10 动手练习

在 `tests/engine_tests.cpp` 的固定时间步测试附近，用纸笔或调试器推一遍两次 `advance(0.05)` 的 `steps`、`accumulator`、`alpha`，再运行：

```powershell
ctest --test-dir build -C Debug --output-on-failure -R "Fixed timestep"
```

**预期结果**：测试通过；两次 `advance(0.05)` 都是 3 步、累加器 0、`alpha` 0。如果 `steps` 是 2，检查浮点除法与 `floor`，不要用 `==` 直接比较浮点时间。

---

# 第 2 讲：engine_platform —— 把操作系统翻译成引擎语言

## 2.1 定位

一句话：**它是引擎和操作系统 / GLFW / 驱动之间唯一的翻译层。**

```text
Windows / GPU 驱动 / GLFW / GLAD
        ↓ 被封装
   engine_platform
        ↓ 只暴露 Window + InputSnapshot
renderer / app / editor / scripting
```

依赖清单：

```cmake
l3d_engine_library(engine_platform src/window.cpp)
target_link_libraries(engine_platform PUBLIC engine_core glfw glad)
```

它只依赖 `core`、GLFW 和 GLAD，不认识场景、资产、渲染器。反过来，渲染器依赖平台拿 GL 上下文，应用层通过平台拿窗口和输入。

平台层只做三件事：

| 职责 | 接口 |
|---|---|
| 窗口与 OpenGL 上下文生命周期 | `initialize` / `shutdown` / `shouldClose` |
| 把 OS 事件翻译成输入快照 | `pollEvents` + 六个静态回调 |
| 提供帧循环需要的度量与资源句柄 | `elapsedSeconds` / 帧缓冲尺寸 / `nativeHandle` |

## 2.2 头文件里看不到 GLFW

`window.h` 只做前向声明：

```cpp
struct GLFWwindow;
```

好处：

- 包含 `window.h` 的模块不需要 GLFW 的 include 路径和类型；
- 替换窗口库时，上层接口不变；
- 编译依赖更小。

代价是只能按指针使用。`nativeHandle()` 返回不完整类型的指针，只有真正要调 GLFW 的那一层（这里是初始化 ImGui 后端）才包含 GLFW 头。

**类比**：平台层是公司的前台。访客只需要知道“找前台能拿访客证”，不需要知道证件由哪个系统打印。

## 2.3 初始化顺序

`Window::initialize`（`engine/platform/src/window.cpp`）：

| 步骤 | 代码 | 为什么必须这个顺序 |
|---:|---|---|
| 1 | `glfwInit()` | GLFW 是进程级全局库 |
| 2 | 设置 window hints | 必须在创建窗口前，创建后再改不影响 |
| 3 | `glfwCreateWindow(...)` | 向系统申请窗口和 GL 上下文 |
| 4 | `glfwMakeContextCurrent(window_)` | 把上下文绑定到**当前线程** |
| 5 | `glfwSetWindowUserPointer(window_, this)` | 给回调留“找回对象”的号码牌 |
| 6 | `glfwSwapInterval(...)` | VSync：1 开、0 关 |
| 7 | 注册六个回调 | 回调在 `pollEvents()` 内同步调用 |
| 8 | `gladLoadGL(...)` | 加载 OpenGL 4.1 函数地址 |
| 9 | `glfwGetFramebufferSize(...)` | 查询真实像素尺寸 |

请求的是 OpenGL 4.1 Core Profile：只暴露现代着色器接口，不含旧固定管线；4.1 是 macOS 等平台能提供的较新版本，便于跨平台。

隐藏窗口仍然创建完整的 GL 上下文，供自动化冒烟测试使用，只是不显示。

## 2.4 为什么需要 GLAD

Windows 自带的 `opengl32.dll` 只导出 OpenGL **1.1** 的函数。3.x/4.x 的 `glDrawElements`、`glGenVertexArrays` 等符号链接器根本找不到。GLAD 在运行时通过 `glfwGetProcAddress` 向驱动询问地址，填进函数指针表。

**类比**：`opengl32.dll` 只给你一本 1997 年的旧电话簿；GLAD 是拨号台，帮你把新号码现场查出来。

## 2.5 回调：C 函数指针怎么找回 C++ 对象

GLFW 回调签名不接收 `this`。C++ 普通成员函数隐含 `this`，签名对不上；捕获 `this` 的 lambda 也不能转成 C 函数指针。

本项目的做法是 **静态转发 + user pointer**：

```cpp
glfwSetWindowUserPointer(window_, this);
glfwSetKeyCallback(window_, &Window::onKey);

void Window::onKey(GLFWwindow* window, int key, int, int action, int) {
    auto* self = static_cast<Window*>(glfwGetWindowUserPointer(window));
    if (!self) return;
    self->input_.setKey(translated, true);
}
```

**类比**：餐厅取餐叫号。GLFW 只喊“3 号窗口有事件”，号码牌挂在窗口上，你凭牌找回自己那一桌。

`self` 为空时直接返回，防止窗口已销毁后回调仍被触发。

## 2.6 输入翻译的三件细节

```text
GLFW 键码 GLFW_KEY_W      ──translateKey──▶  l3d::Key::W
GLFW_MOUSE_BUTTON_LEFT    ──switch────────▶  MouseButton::Left
屏幕像素 (x, y)           ──取增量、翻转 y──▶  mouseDelta
```

1. **只翻译认识的键**：`translateKey` 只映射 WASD、QE、空格、Shift、Escape、Delete、Enter、Tab、1/2/3、F、R；其他键返回 `Key::Unknown` 并丢弃。`engine_core` 的 `Key` 枚举保持很小，上层不依赖 GLFW。
2. **忽略 `GLFW_REPEAT`**：长按 W 时 GLFW 会连续发 REPEAT，如果当成“按下”，跳跃会每几十毫秒触发一次。只处理 `PRESS` / `RELEASE`。
3. **鼠标 y 轴取负**：GLFW 窗口坐标原点在左上角、y 向下；引擎习惯 y 向上。`mouseDelta += vec2(deltaX, -deltaY)`。`firstMouse_` 只记录第一帧基准位置，避免窗口出现瞬间的指针跳变被算成巨大位移。

边沿检测发生在 core，不在平台：平台说“W 现在按下/松开”，`InputSnapshot::setKey` 比较新旧状态生成 `Pressed`/`Released`。**平台知道硬件，core 知道状态机，玩法知道含义。**

## 2.7 `pollEvents` 里的顺序

```cpp
void Window::pollEvents() {
    input_.beginFrame();   // 先清掉上一帧的边沿/增量
    glfwPollEvents();      // 再处理事件，回调写入本帧状态
}
```

如果反过来，刚写进去的 `Pressed` 会被立刻清掉，**所有“按一次触发一次”的按键都失效**。`keysDown` 不清，所以按住 W 仍能持续移动——这会让问题更隐蔽。

主循环：

```cpp
while (!window_.shouldClose()) {
    window_.pollEvents();
    const double now = window_.elapsedSeconds();
    const double frameDelta = std::clamp(now - previousTime_, 0.0, 0.1);
    // ...
    window_.swapBuffers();
}
```

## 2.8 两个尺寸

| 值 | 含义 | 用在哪 |
|---|---|---|
| `width()` / `height()` | 逻辑尺寸（受 DPI 缩放影响） | UI 布局、宽高比参考 |
| `framebufferWidth()` / `framebufferHeight()` | 真正的像素数 | `glViewport`、FBO 尺寸、截图 |

150% DPI 下，逻辑 1280×720 可能对应帧缓冲 1920×1080。窗口尺寸变化时，GLFW 分别回调 `onFramebufferSize` 和 `onWindowSize`，更新不同字段。

## 2.9 RAII 与生命周期

- 构造不做事，`initialize()` 才申请资源；
- 析构自动 `shutdown()`；
- `shutdown()` 可重复调用，先销毁窗口再 `glfwTerminate()`；
- 禁止拷贝，否则会双重销毁 GL 上下文；
- 初始化中途失败走统一清理路径。

**为什么 `Application` 把 `window_` 声明成第一个成员？** C++ 成员按声明顺序构造、按逆序析构。`window_` 最先声明，因此最后析构；渲染器、ImGui 编辑器这些依赖 GL 上下文的成员先释放，最后才销毁窗口。顺序反了，清理 GL 资源就是未定义行为。

## 2.10 调用链与小结

```text
Application::initialize()
  → window_.initialize(cfg)          创建 GLFW / 上下文 / GLAD
  → renderer_.initialize(assets_)    之后才能用 GL
  → ImGui 初始化                      window_.nativeHandle() 交给 ImGui

Application::run() 每帧
  → window_.pollEvents()             清边沿 → 收集 OS 事件
  → window_.input()                  给 App / Editor / ScriptHost 共用
  → window_.elapsedSeconds()         算 frameDelta
  → renderer_.render(..., framebufferWidth() ...)
  → window_.swapBuffers()            VSync 开时会阻塞
```

> **platform 把“窗口、键鼠、GL 上下文”翻译成“Window + InputSnapshot”；它不解释输入含义，也不画任何东西。**

## 2.11 检查点（习题）

1. `window.h` 为什么不直接 `#include <GLFW/glfw3.h>`？直接包含会带来什么具体后果？
2. 如果把 `pollEvents()` 改成先 `glfwPollEvents()` 再 `input_.beginFrame()`，用户会发现什么现象？为什么 `keysDown` 不受影响？
3. 150% DPI 的笔记本上，`width()` 和 `framebufferWidth()` 哪个更大？`glViewport` 应该用哪个？用错会怎样？
4. GLFW 回调为什么不直接用捕获 `this` 的 lambda？`glfwSetWindowUserPointer` 在这里等价于什么？
5. 主循环已经把 `frameDelta` 限到 0.1 秒，而 `FixedTimestep` 的 `maxFrameDelta` 默认是 0.25 秒。既然 0.1 永远触发不了 0.25，为什么 `FixedTimestep` 还要保留这个参数？

## 2.12 参考答案

**1.** 两层原因：**依赖污染**——任何包含 `window.h` 的模块都会被迫获得 GLFW 的 include 路径、宏和类型，替换窗口库时全都要改；**接口纯净**——前向声明只允许出现指针，编译器不需要知道大小和成员。代价是不能按值使用或调用其函数，但平台层接口本来就不该让上层这么做。

**2.** 回调写入的 `Pressed`/`Released` 会在同一帧被 `beginFrame()` 立刻清空。所有边沿操作失效：跳跃、Escape 退出、编辑器快捷键都按不出来；`mouseDelta` 和滚轮恒为 0。`keysDown` 不清，所以按住 WASD 仍能持续移动，容易误判“输入没坏”。

**3.** `framebufferWidth()` 更大（逻辑 1280 → 像素约 1920）。`glViewport` 必须用帧缓冲尺寸；用逻辑尺寸会把画面画到窗口左下角一块区域，其余像素未清空，鼠标坐标与渲染像素的对应也会错位。

**4.** 捕获了变量的 lambda 不能转换成 C 函数指针；不捕获的 lambda 能转，但拿不到实例。静态成员函数 + user pointer 是给 C 回调补“上下文参数”的标准做法——号码牌就是 `this`。

**5.** `FixedTimestep` 是 core 里的独立基础件，不知道调用方会先做 clamp。测试直接调用 `advance(1.0)` 验证这个保险丝；其他调用方也可能直接喂原始时间。这是“类自身保证不变量”，而不是“依赖调用方自觉”。另外，0.1 秒仍会触发 `maxSteps=5` 的钳制（0.1 秒约 6 步），所以 `clamped` 分支在真实循环里确实会发生。

## 2.13 动手练习

运行隐藏窗口冒烟测试：

```powershell
build\bin\Debug\engine_app.exe --runtime --hidden --no-vsync --frames 300
```

**预期结果**：日志出现 `Window created: <W>x<H>, OpenGL 4.1 ...`，最后一行是 `Rendered 300 frames ...`。两条日志分别来自 `window.cpp` 的初始化和 `application.cpp` 的主循环统计。隐藏窗口仍需要完整 GL 上下文，因为渲染和截图都在离屏 FBO 上执行。

---

# 第 3 讲：engine_assets —— 磁盘文件如何变成引擎资产

## 3.1 先看一个失败的设计

假设场景 JSON 直接写路径：

```json
"meshRenderer": { "mesh": "assets/models/crate.obj" }
```

| 操作 | 后果 |
|---|---|
| 文件改名 | 所有引用失效 |
| 文件挪目录 | 同上 |
| 同一张图被 20 个实体引用 | 路径重复 20 份，换目录要改 20 处 |
| 换机器运行 | 绝对路径对不上 |

本项目的答案是：**资产用 GUID 标识身份，路径只是“此刻它在哪”。**

```json
"meshRenderer": { "mesh": "0b6c8a22-...-000000000002" }
```

GUID 存在资产旁边的 `.meta.json` 里。改名、挪目录，GUID 不变；场景、材质里的引用全都不受影响。

## 3.2 三层结构

```text
engine_assets
├─ asset_types.h         纯数据：MeshData / TextureData / MaterialAsset + 内置 GUID
├─ loaders.h/.cpp        “文件 → CPU 数据”：OBJ、PNG
└─ asset_database.h/.cpp “身份 + 索引 + 缓存”：扫描、GUID 查找、按需加载
```

依赖只有 `engine_core` 和 nlohmann/json，**不依赖渲染器、场景、平台**。它不知道 GPU 的存在；上传显存是渲染器的事。

| 层 | 知道什么 | 不知道什么 |
|---|---|---|
| `loaders` | OBJ 语法、PNG 解码 | GUID、缓存、场景 |
| `asset_types` | 数据长什么样 | 文件从哪来 |
| `AssetDatabase` | 扫描规则、GUID 索引、缓存 | GPU、实体 |

## 3.3 数据模型

| 类型 | 关键字段 | 说明 |
|---|---|---|
| `MeshVertex` | `position`、`normal`、`uv` | 字段顺序必须和渲染器顶点属性布局一致 |
| `MeshData` | `vertices`、`indices`、`boundsMin/Max` | CPU 端三角网格 |
| `TextureData` | `width`、`height`、`channels`、`pixels` | 解码后的 RGBA8 |
| `MaterialAsset` | `baseColor`、`specularColor`、`shininess`、`albedoTexGuid` | 简化 Blinn-Phong 参数 |

`MaterialAsset::albedoTexGuid` 是 **GUID 字符串**，不是纹理对象。材质引用纹理、场景引用材质，用的是同一套机制。

内置 GUID：

```cpp
inline constexpr const char* BuiltinCubeGuid = "builtin:cube";
inline constexpr const char* BuiltinPlaneGuid = "builtin:plane";
inline constexpr const char* BuiltinSphereGuid = "builtin:sphere";
inline constexpr const char* BuiltinDefaultMaterialGuid = "builtin:default-material";
```

它们不落盘、没有 `.meta.json`，渲染器看到 `builtin:` 前缀就自己生成。默认场景和测试不依赖外部文件也能出画面。

## 3.4 扫描：`AssetDatabase::scan`

```text
recursive_directory_iterator(root)
    │
    ├─ 跳过目录 / 跳过 *.meta.json          ← 它是身份证，不是资产
    │
    ├─ buildRecord(path)
    │     ├─ inferType(扩展名)
    │     ├─ .meta.json 存在？
    │     │     ├─ 读 guid → isValidUuid
    │     │     └─ 失败 → 跳过该资产（警告）
    │     └─ 不存在 → generateUuid()
    │           └─ 原子写回 <文件>.meta.json
    │
    ├─ 重复 GUID？ → 只保留第一条并警告
    └─ 加入 assets_
    │
按路径排序 → 重建 guidIndex_
```

### 关键设计点

**（1）元数据文件是旁车，不是资产。**
命名规则是 `<文件名>.meta.json`，如 `crate.png.meta.json`。扫描时跳过所有以 `.meta.json` 结尾的文件，否则数据库会出现一堆 Meta 资产。

```json
{
  "guid": "0b6c8a22-61f4-4f4e-9e5b-100000000001",
  "type": "Texture",
  "importerVersion": 1
}
```

`type` 与 `importerVersion` 供排查和未来导入器升级使用；运行时真正用的是 `guid`。

**（2）首次发现文件时自动补身份证。**
没有 `.meta.json` 就生成随机 UUID 并**原子写入**：先写临时文件再改名，进程崩溃不会留下半截 JSON。下次启动读到同一个 GUID。所以“第一次加一张图就多了一个 `.meta.json`”是正常现象。

**（3）损坏资产只跳过，不拖垮启动。**
读不出元数据、JSON 坏了、GUID 非法，`buildRecord` 返回 `failure`，`scan` 打警告后 `continue`。一个坏文件不会让整个引擎起不来——这是 `Result` 的实际用途。

**（4）先排序，再重建索引。**
排序让 `assets()` 顺序稳定，编辑器资产列表不会每次启动乱跳；但排序会打乱下标，所以必须重建 `guidIndex_`。这是“两个表示必须保持一致”的典型坑。

**（5）重复 GUID 只留第一条。**
GUID 索引必须一对一，否则 `findByGuid` 指向哪个资产不确定。这里选择保留先扫到的并警告，而不是让引用随机漂移。

### 复合扩展名

`path.extension()` 对 `crate.mat.json` 只返回 `.json`。所以 `inferType` 先用 `filename().ends_with(".mat.json")` 判断复合后缀，再退回普通扩展名：

| 扩展名 | 类型 |
|---|---|
| `.obj` | Mesh |
| `.png` | Texture |
| `.mat.json` | Material |
| `.scene.json` | Scene |
| `.vert` / `.frag` | Shader |
| 其他 | Unknown → 跳过 |

## 3.5 按 GUID 加载与缓存

```cpp
Result<std::shared_ptr<MeshData>>    loadMesh(guid);
Result<std::shared_ptr<TextureData>> loadTexture(guid);
Result<MaterialAsset>                loadMaterial(guid);
```

`loadMesh` 流程：

```text
GUID 在 meshCache_ 里？ → 直接返回 shared_ptr
    ↓ 没有
findByGuid → 记录不存在 / 类型不是 Mesh → failure
    ↓
loadObjMesh(path)   ← 真正读文件
    ↓ 成功
make_shared → 放进缓存 → 返回
```

**为什么网格/纹理用 `shared_ptr`？** 数据可能很大；多个实体引用同一资源时，缓存和调用方共享同一份数据，不需要每次拷贝几 MB。材质很小，直接按值缓存、按值返回。

**类型不符按“不存在”处理**：把材质的 GUID 传给 `loadMesh` 会得到 failure，而不是把 JSON 当 OBJ 解析。

### 两层缓存

| 层 | 在哪 | 缓存什么 | 键 |
|---|---|---|---|
| CPU 资产缓存 | `AssetDatabase::meshCache_` | 解析后的 `MeshData` | GUID |
| GPU 资源缓存 | `OpenGLRenderer::Impl::meshes` | VBO/EBO/VAO | GUID |

渲染器第一次见某个 GUID：`assets->loadMesh(guid)`（可能命中 CPU 缓存）→ `uploadMesh`（传显存）→ 存进 GPU map。之后同 GUID 直接复用显存。两层缓存各管一段。

### 加载失败的回退

| 失败 | 回退 |
|---|---|
| 网格 | 警告并跳过这个绘制项 |
| 纹理 | 1×1 白纹理 |
| 材质 | 内置默认材质 |

**“资产缺失”是可预期状态，不是崩溃条件。** 这是资源管线成熟度的标志。

## 3.6 OBJ 加载器

入口 `loadObjMesh`。OBJ 是纯文本、按行、关键字开头：

```text
v 0.0 1.0 0.0        # 顶点位置
vt 0.5 0.5           # UV
vn 0.0 1.0 0.0       # 法线
f 1/1/1 2/2/2 3/3/3  # 面：三个角点
```

加载器只认 `v`、`vt`、`vn`、`f`，**完全不处理 MTL 材质库**。网格资产只描述几何，材质由 `.mat.json` 单独描述，同一网格可被不同材质复用。

### 三个必须理解的点

**（1）OBJ 下标从 1 开始，还允许负数。**

```text
f 1 2 3     → 引用第 1、2、3 个顶点 → C++ 下标 0、1、2
f -1 -2 -3  → 从末尾往前数
f 0         → 非法
```

`resolveIndex` 处理这三种情况。

**（2）按角点展开顶点。**

OBJ 的位置、UV、法线是三张独立共享表；一个角点写 `1/3/2` 表示“第 1 个位置 + 第 3 个 UV + 第 2 个法线”。同一位置在不同面里可能配不同 UV（接缝处）。

GPU 的顶点是一个整体结构。所以加载器**为每个面角点生成一条完整的 `MeshVertex`**，而不是复用位置表。代价是顶点数变多，换来正确的 UV/法线接缝。

**（3）扇形三角化。**

```text
四边形 (0,1,2,3) → 三角形 (0,1,2) + (0,2,3)
```

固定第一个角点当扇心。前提是面为凸多边形；凹多边形会产生重叠或越界三角形。README 明确写了这个限制。

### 法线与包围盒

- 角点没写 `vn` 时，用前三个点叉积算面法线兜底；
- 写了的也重新归一化；零长度法线退回面法线，避免光照 NaN；
- 包围盒按实际输出顶点逐点扩展；
- 所有错误信息带行号，例如 `Malformed face at OBJ line N`。

## 3.7 PNG 加载器

只有约 30 行，但有两个容易错的细节：

**（1）为什么上下翻转？**
图片第一行通常是顶部；OpenGL 纹理坐标原点在左下角。不翻转贴图会上下颠倒。所以调用：

```cpp
stbi_set_flip_vertically_on_load(1);
```

注意这是 stb 的**全局开关**，会影响同一线程后续所有解码。引擎只有主线程加载纹理，所以安全。

**（2）为什么强制 4 通道？**
`stbi_load_from_memory(..., 4)` 把灰度/RGB/RGBA 统一成 RGBA。渲染器只处理一种像素布局。

流程：读文件字节 → 内存解码 → **拷贝一份到 `TextureData`** → 释放 stb 缓冲区。所有权清晰：`TextureData` 拥有像素，stb 的临时缓冲区用完即还。

`stb_image_impl.cpp` 单独一个文件只为展开 `STB_IMAGE_IMPLEMENTATION` 宏一次——否则多个 `.cpp` 会产生重复符号。

## 3.8 材质：只写想改的字段

```json
{
  "name": "Wood Crate",
  "baseColor": [0.90, 0.78, 0.62, 1.0],
  "specularColor": [0.22, 0.18, 0.12],
  "shininess": 12.0,
  "albedoTexture": "0b6c8a22-61f4-4f4e-9e5b-100000000001"
}
```

加载时用 `json.value("字段", 默认值)` 与 `contains`：

- 没写的字段保留成员初始值；
- 数组维度不对时整体使用默认值；
- JSON 语法错误被 `try/catch` 转成 `Result::failure`，接口仍然不抛异常。

最后一行 `albedoTexture` 正是 `crate.png.meta.json` 里的 GUID——材质引用纹理的全部机制，没有指针、没有路径。

## 3.9 调用链与小结

```text
[启动]
Application::initialize()
   → assets_.scan(assetRoot)              返回 Result<int>
   → renderer_.initialize(assets_)        渲染器只拿走 IAssetDatabase&

[加载场景]
SceneSerializer::load(path)
   → MeshRenderer 存的是 GUID 字符串

[绘制]
renderer.meshFor(guid)
   → assets->loadMesh(guid)
       → findByGuid → loadObjMesh(path) → 解析/缓存
   → uploadMesh(...) → GPU 缓存

[另一个引用同一网格的实体]
renderer.meshFor(同一个 guid) → GPU 缓存命中，零 IO、零上传
```

> **文件是内容，`.meta.json` 是身份证，GUID 是场景里引用的号码，`AssetDatabase` 是户籍科兼缓存。**

## 3.10 检查点（习题）

1. 把 `assets/models/crate.obj` 改名为 `crate_v2.obj`，需要同步修改哪些文件？为什么场景 JSON 不需要动？
2. 删除 `crate.png.meta.json` 后再次启动会发生什么？如果项目已有多份场景引用了旧 GUID，会出什么问题？为什么？
3. OBJ 里一个四边形面 `f 1/1/1 2/2/2 3/3/3 4/4/4` 会生成几个顶点、几条索引、几个三角形？如果这个面是凹的会怎样？
4. `loadMesh` 为什么不直接返回 `MeshData`，而返回 `shared_ptr<MeshData>`？`loadMaterial` 为什么又按值返回？
5. PNG 加载时 `stbi_set_flip_vertically_on_load(1)` 是全局状态；如果将来加一个工作线程也加载纹理，可能出什么问题？应该怎么改？

## 3.11 参考答案

**1.** 只改资产不够，旁车元数据按文件名绑定。正确做法是**资产和 `.meta.json` 一起改名**（`crate_v2.obj` + `crate_v2.obj.meta.json`），GUID 不变，场景 JSON 不用改。如果只改资产、留下旧 meta，扫描器会给新文件自动生成新 GUID，旧 GUID 失去对应文件，所有引用它的 `MeshRenderer` 都加载失败。`findByPath` 主要供编辑器查询，`findByGuid` 才是渲染加载的入口。

**2.** 下次扫描会生成新 GUID（并写回新 meta）。引用旧 GUID 的场景 `loadTexture` 失败，渲染器回退白纹理——不崩溃，但贴图消失。因此 `.meta.json` 必须和资产一起提交版本库；只提交 PNG 不提交 meta，换机器就全断。

**3.** 4 个顶点、6 条索引、2 个三角形。顶点按角点展开，索引为 `(0,1,2)` 和 `(0,2,3)`。凹多边形用扇形三角化会生成跨出多边形之外的三角形，产生视觉错误。

**4.** 网格可能几 MB，多个实体/材质共用；`shared_ptr` 让缓存和所有调用方共享同一份数据。材质只有几个标量加字符串，拷贝更简单、更安全。返回类型跟着**数据大小与共享语义**走。

**5.** stb 的翻转标志是全局状态（不是线程局部），多线程同时解码时一个线程的设置会影响另一个线程，且存在数据竞争。改法：使用线程局部版本 `stbi_set_flip_vertically_on_load_thread`（支持线程局部存储时），或每个线程解码后手动翻转，或约定只在启动单线程阶段设置一次。

## 3.12 动手练习

复制 `assets/textures/crate.png` 为 `crate_copy.png`，不创建 `.meta.json`，启动引擎一次：

```powershell
build\bin\Debug\engine_app.exe --runtime --hidden --no-vsync --frames 10
```

**预期结果**：

- 日志出现 `Generated metadata for '...crate_copy.png': <新 GUID>`；
- 磁盘上多出 `crate_copy.png.meta.json`；
- 新 GUID 是随机生成的，和原图不同。

这验证了“首次扫描自动补身份证”。如果日志没有出现，检查文件是否被扫描器支持的扩展名（`.png`）覆盖。

---

# 第 4 讲：engine_scene —— ECS 与场景数据库

## 4.1 整体心智模型

```text
World = 场景数据库
├─ 实体表：谁存在（Entity 句柄 + 槽位）
├─ 组件池：每个实体挂哪些数据
└─ 层级关系：谁是谁的父亲（Hierarchy 组件）

System = 读写数据库的函数/模块
├─ ScriptHost::update        写 velocity、rotation
├─ SimplePhysicsWorld::step  读 velocity，写 position
├─ updateWorldTransforms     读 position/rotation/scale，写 worldMatrix
└─ extractRenderFrame        只读，生成 RenderFrame
```

**关键认知：这个引擎没有 `System` 类，也没有 `GameObject`。** “系统”只是普通函数或模块方法，World 不拥有它们。

## 4.2 `Entity`：一张会员卡，不是对象

```cpp
struct Entity {
    std::uint32_t index = 0xffffffffu;  // 槽位号；全 1 = 无效
    std::uint32_t generation = 0;       // 版本号
};
```

只有 8 字节，可拷贝、可比较、没有组件。真正的数据在 `World` 的池子里。

**类比**：`Entity` 是健身房会员卡号，不是会员本人。把卡号复制给十个人，不会复制出十个会员。

### 为什么需要 generation

没有 generation 的时序：

```text
1. 创建 Player → index 7
2. C# 脚本保存 entity = 7
3. Player 被销毁；index 7 进入空闲列表
4. 生成 Door → 复用 index 7
5. C# 手里的旧 7 现在指向 Door
```

旧引用不会报错，而是**悄悄操作另一个对象**。有了 generation，销毁时：

```cpp
slot.alive = false;
++slot.generation;          // 0 → 1
freeList_.push_back(index);
```

之后 `create()` 复用 index，但得到 `{7, 1}`；旧句柄 `{7, 0}` 在存活检查中被拒绝：

```cpp
return entity.valid() &&
       entity.index < slots_.size() &&
       slots_[entity.index].alive &&
       slots_[entity.index].generation == entity.generation;
```

> 注意 `Entity{}` 默认是 **{0xffffffff, 0}**，即无效句柄；这比 `{0,0}` 作无效值安全，因为 0 是合法槽位。

### 槽位、存活列表、空闲列表

| 结构 | 作用 |
|---|---|
| `slots_` | `index → {generation, alive}` |
| `alive_` | 当前所有存活实体，供系统遍历 |
| `freeList_` | 可复用的 index，避免槽位无限增长 |

`destroy` 用 swap-and-pop 从 `alive_` 删除，所以 **`World::entities()` 的顺序不保证稳定**。

## 4.3 `SparseSet`：每种组件一个紧凑数据库

```text
sparse_[entity.index] = denseIndex

entities_[dense]   = 实体句柄
components_[dense] = 组件数据
```

| 数组 | 类比 |
|---|---|
| `sparse_` | 门牌号 → 座位号 |
| `entities_` | 座位上坐的是谁 |
| `components_` | 那个人的档案 |

`entities_` 和 `components_` 总是紧凑的（无空洞），遍历组件是连续内存。

### 添加

```cpp
sparse_.resize(entity.index + 1, InvalidIndex);

if (sparse_[entity.index] != InvalidIndex) {
    components_[sparse_[entity.index]] = std::move(component);  // 覆盖
    return;
}

sparse_[entity.index] = entities_.size();
entities_.push_back(entity);
components_.push_back(std::move(component));
```

### 删除：swap-and-pop

删除 E1（当前 `entities_ = [E1, E2, E3]`）：

```text
index = sparse_[E1] = 0
last  = 2

entities_[0] = entities_[2]      // E3 搬到 0 号位
components_[0] = components_[2]
sparse_[E3.index] = 0            // 更新被搬者的反向索引 ← 最容易忘

pop_back()                       // [E3, E2]
sparse_[E1.index] = Invalid
```

普通 `vector::erase` 会让后续元素前移，是 O(n)；swap-and-pop 是 O(1)，代价是顺序被打乱——ECS 本来就不承诺顺序。

### `has` 的三重检查

```cpp
return entity.index < sparse_.size() &&
       sparse_[entity.index] != InvalidIndex &&
       entities_[sparse_[entity.index]] == entity;
```

第三条是**版本校验**：槽位复用后，`sparse_` 可能已指向新实体，只有比较完整句柄才能确认“组件属于你手里那张卡”。

## 4.4 `World` 怎么存“每种类型一个池”

模板在外，虚函数在内：

```cpp
class IComponentPool {
    virtual bool has(Entity) const = 0;
    virtual bool remove(Entity) = 0;
    virtual std::unique_ptr<IComponentPool> clone() const = 0;
};

std::unordered_map<std::type_index, std::unique_ptr<IComponentPool>> pools_;
```

`componentPool<T>()`：

1. 用 `typeid(T)` 查表；
2. 没找到就 `make_unique<SparseSet<T>>()` 存进去——**延迟创建**；
3. 找到后 `static_cast<SparseSet<T>*>` 转回来。

为什么能安全向下转？因为 `type_index` 是 `typeid(T)`，同一类型只会存同一个池。这是**类型擦除**：对外是异构容器，对内类型安全。

`const` 版本找不到时返回共享空池，而不是创建新池——const 查询不应有副作用。

公开接口：

```cpp
world.create() / world.destroy(e)
world.add<Transform>(e, t)        // 返回池内引用
world.tryGet<Transform>(e)        // 不存在返回 nullptr
world.has<Transform>(e)           // 先校验实体存活
world.remove<Transform>(e)
```

## 4.5 组件：纯数据，没有共同基类

| 组件 | 关键字段 | 谁消费 |
|---|---|---|
| `NameComponent` | `value` | 编辑器、日志 |
| `Transform` | position / rotation(quat) / scale / worldMatrix | 所有人 |
| `Hierarchy` | `parent` | 变换系统、编辑器 |
| `CameraComponent` | fov / near / far / primary | 渲染提取 |
| `MeshRenderer` | meshGuid / materialGuid / visible | 渲染提取 |
| `DirectionalLight` / `PointLight` | 颜色、方向、强度 | 渲染提取 |
| `BoxCollider` / `SphereCollider` | 半尺寸/半径、trigger | 物理 |
| `CharacterController` | 半尺寸、velocity、gravity、grounded | 物理 + 脚本 |
| `ScriptComponent` | scriptName / propertiesJson | 脚本宿主 |
| `TagComponent` | `value` | 按标签查找 |

**为什么不用基类？** 一旦所有组件继承 `Component`，池就只能存基类切片（丢字段）或指针（失去连续内存），还要多 vtable 和生命周期管理。当前设计让组件保持可复制、可序列化、可批量遍历。

组件里没有运行期裸指针：`MeshRenderer` 存 GUID，`Hierarchy` 存句柄。这让 World 深拷贝变得简单。

### 持久状态 vs 运行期状态

`CharacterController` 的 `velocity` 和 `grounded` **故意不写入场景文件**；`Transform.worldMatrix` 是派生缓存，也不写。**组件的字段不一定都是场景的字段**——区分权威数据和派生/临时数据是场景设计的基本功。

## 4.6 层级变换：`local = T*R*S`，`world = parentWorld * local`

```cpp
glm::mat4 matrix = glm::translate(glm::mat4(1.0f), transform.position);
matrix *= glm::mat4_cast(transform.rotation);
matrix = glm::scale(matrix, transform.scale);
```

顺序不能换。列向量约定（`M * v`）下：顶点先缩放、再旋转、最后平移；矩阵按作用顺序从右往左读。

世界矩阵：

```cpp
glm::mat4 worldMatrix = localMatrix(transform);
if (parent) {
    worldMatrix = resolve(parent) * worldMatrix;
}
```

父矩阵在左：子节点的局部变换先在父空间发生，再被整体搬到世界空间。父平移 `(10,0,0)`、子 `(1,2,3)`，最终平移列是 `(11,2,3)`。

### 三态 DFS

| 状态 | 含义 | 行为 |
|---:|---|---|
| 0 | 未访问 | 递归解析 |
| 1 | 正在解析 | 再次遇到 = 成环，警告一次，返回单位矩阵 |
| 2 | 已完成 | 直接返回缓存的世界矩阵 |

这解决了重复计算（深度 n 的树 O(n²)）和成环死循环。`setParent` 在写入前也拒绝成环；变换系统是第二道防线。

## 4.7 场景 JSON：为什么必须读两遍

```json
{
  "version": 1,
  "entities": [
    { "id": 6, "name": "Left Gate Post",
      "components": { "hierarchy": {"parent": 4}, ... } }
  ]
}
```

第一遍：创建实体，建立 `文件 id → Entity` 映射。
第二遍：添加组件，此时父引用才能解析。

如果只读一遍，读到实体 6 想挂到 `parent: 4` 时，实体 4 可能还没创建。**顺序依赖决定了必须分两遍。**

### 三个重要约定

**（1）文件 id 不是运行期 `Entity`。**
JSON 的 `id` 只是文件内局部编号，用于表达父子引用；`Entity` 是 `{index, generation}`。保存时重新分配连续 id，加载时建立映射。场景文件因此可跨会话、跨机器使用。

**（2）旋转存欧拉角，运行期用四元数。**
文件里是角度制 `rotationEuler`，人可读可改；加载时转四元数。四元数避免万向锁，但直接写在 JSON 里没人看得懂。

**（3）缺失字段回落到默认值。**
`value.value("fov", camera.fieldOfViewDegrees)` 让旧版本场景文件能被新版本读入，是廉价的向后兼容。

### 失败语义：绝不交半成品

整个解析包在 `try/catch` 里，异常转 `Result::failure`；`world` 是局部 `unique_ptr`，失败时随栈销毁。应用层：

```cpp
auto loaded = SceneSerializer::load(path);
if (!loaded) { L3D_ERROR(...); return false; }  // 旧 World 原封不动
world_ = std::move(loaded.value());            // 成功才替换
```

保存使用原子写：临时文件 + 改名。

## 4.8 Play 快照：整个 World 的深拷贝

```cpp
bool EditorSession::beginPlay(World& scene) {
    if (backup_) return false;
    backup_ = std::make_unique<World>(scene);
    return true;
}

std::unique_ptr<World> EditorSession::endPlay() {
    return std::move(backup_);
}
```

深拷贝：

```cpp
World::World(const World& other)
    : slots_(other.slots_), alive_(other.alive_), freeList_(other.freeList_) {
    for (const auto& [type, pool] : other.pools_) {
        pools_[type] = pool->clone();
    }
}
```

`clone()` 在 `SparseSet<T>` 里就是默认拷贝构造。组件全是值类型，所以整棵树天然深拷贝。

**为什么 Play 期间操作的是原 World、快照单独保存？** 所有系统继续用同一个 `World&`，不需要切换副本；Stop 时把快照换回来。

`stopPlay` 的顺序：

```text
scripts_.stop();                 // 先停脚本，onDestroy 不能看到半恢复的世界
world_ = std::move(restored);    // 换回快照
updateWorldTransforms(*world_);  // 快照里的 worldMatrix 是派生缓存
world_->setEventBus(&eventBus_); // 拷贝不继承事件总线，必须重新绑定
physics_.reset(); timestep_.reset();
```

拷贝构造**不复制** `eventBus_`，`operator=` 也显式置空，避免指向旧应用的总线。

## 4.9 `scene_utils`

| 函数 | 要点 |
|---|---|
| `findEntityByTag` | 线性扫描，返回第一个匹配 |
| `setParent` | 写入前做环检测；parent 无效表示设为根 |
| `collectDescendants` | 显式栈 DFS，避免深层场景爆栈；visited 防环 |
| `destroyEntityRecursive` | 收集后代 → 反转 → 先销毁子、再销毁根 |
| `displayName` | 没名字时回退 `Entity <index>` |

`collectDescendants` 对每个节点扫描全部实体，最坏 O(n²)；当前规模可接受。先正确、后优化。

## 4.10 调用链与小结

```text
[加载]
Application::loadScene
  → SceneSerializer::load       两遍解析，返回全新 World
  → world_->setEventBus(&eventBus_)
  → eventBus_.publish(SceneLoadedEvent)

[每帧模拟]
Application::stepSimulation
  → scripts_.update(*world_, ...)    遍历 entities()，tryGet<ScriptComponent>
  → physics_.step(*world_, ...)      遍历 entities()，tryGet<BoxCollider/...>
  → updateWorldTransforms(*world_)

[渲染]
extractRenderFrame(*world_, ...)     遍历 entities()，tryGet<MeshRenderer>

[Play]
Application::beginPlay  → EditorSession::beginPlay 深拷贝 World
Application::stopPlay   → scripts_.stop → world_ = 快照 → 重算/重绑
```

所有系统只拿 `World&`，不拿 Editor、不拿 Renderer。场景模块不依赖任何上层模块。

## 4.11 检查点（习题）

1. 如果 `destroy()` 只把 `slot.alive = false` 而不递增 `generation`，会在什么具体场景下出错？描述一个“旧句柄成功访问新实体”的时序。
2. `SparseSet::remove` 为什么要更新 `sparse_[entities_[index].index]`？不更新的话，下次查询被搬运的实体会发生什么？
3. `world.add<Transform>(e)` 返回池内引用。如果把它存起来，然后对同一个池再 `add` 另一个实体，或 `destroy` 一个实体，这个引用还安全吗？为什么？
4. 场景 JSON 为什么必须读两遍？如果改成一遍、并假设父实体总是先出现，会有什么隐性风险？
5. `stopPlay` 里为什么在 `world_ = std::move(restored)` 之后还要 `updateWorldTransforms` 和 `setEventBus`？少做任何一步会有什么症状？

## 4.12 参考答案

**1.** Player 是 `{7, 0}`；C# 保存它；销毁后 index 7 进入空闲列表，但 generation 仍是 0；创建 Door 复用 index 7，也得到 `{7, 0}`。新旧句柄完全相同，`alive` 全部通过，`tryGet<Transform>` 返回 Door 的组件，脚本于是移动/销毁了 Door。这是逻辑串线，不是访问已释放内存，所以更难查。

**2.** 删除 E1 时把尾部 E3 搬到 0 号位。如果不更新索引，`sparse_[E3.index]` 仍指向 2，而数组长度已变成 2（合法下标 0..1）。下次 `has(E3)` 会越界读取 `entities_[2]`，未定义行为；轻则误判不存在，重则崩溃或读到脏数据。

**3.** 不能跨结构性修改保存。`components_` 是 `std::vector`，再添加实体可能扩容，旧引用失效；`remove` 的 swap-and-pop 会把尾部组件移到空位，你的引用可能悄悄变成另一个实体的组件。引用只在两次结构性操作之间使用，跨循环或跨帧就重新 `tryGet`。

**4.** 一遍的前提是“父总在子之前”，但 JSON 数组顺序任意：手写文件、编辑器重排、以后支持拖拽父节点都可能打破。两遍解析彻底消除顺序依赖。一遍且父在前时，隐性风险是某些文件静默丢失层级；当前实现在第二遍发现父 id 不存在时会明确报错，不会静默损坏数据。

**5.** 快照里的 `worldMatrix` 是派生缓存，换 World 后必须重算，否则渲染使用旧矩阵。拷贝构造不复制 `eventBus_`，不重绑的话，恢复后的世界销毁实体不再发 `EntityDestroyedEvent`，脚本/编辑器的外部缓存无法清理。两条都是“换数据源就要重新接线”。

## 4.13 动手练习

运行实体测试：

```powershell
ctest --test-dir build -C Debug --output-on-failure -R "Entity generations"
```

打开 `tests/engine_tests.cpp` 的 `Entity generations invalidate stale handles and component storage is reusable`，用纸笔画出销毁前后 `slots_`、`alive_`、`freeList_` 和 `SparseSet<TagComponent>` 的内容。

**预期结果**：新实体复用同一 index，但 generation 不同；`world.has<TagComponent>(replacement)` 为 false，因为旧组件已被删除，新实体没有该组件。如果你能解释这个 false 为什么成立，本讲过关。

---

# 第 5 讲：engine_physics —— 速度如何变成位移

## 5.1 它「不是」什么

这个模块**不是**刚体物理引擎：没有旋转动力学、角动量、关节、连续碰撞检测、求解器迭代。

它是**运动学角色控制器 + 重叠检测器**：

| 有 | 没有 |
|---|---|
| 重力、跳跃、水平移动 | 旋转刚体、力矩 |
| 世界轴 AABB、球体 | OBB、网格碰撞 |
| 触发器 Enter/Exit | 冲量、摩擦、反弹 |
| 射线检测 | 胶囊体、地形 |

**为什么敢只做这些？** 演示闭环只需要“走过去、不穿墙、踩到地面、进门触发”。功能范围由需求决定，不由“物理引擎通常有什么”决定。

依赖只有 `core` 和 `scene`：物理读写 `World` 的组件，但不认识渲染、窗口和脚本。

## 5.2 接口与数据类型

```cpp
class IPhysicsWorld {
    virtual void step(World&, float delta, std::vector<CollisionEvent>&) = 0;
    virtual std::optional<RayHit> raycast(const World&, origin, direction, maxDistance, ignore) const = 0;
    virtual bool overlap(const World&, Entity, Entity) const = 0;
    virtual void reset() = 0;
};
```

| 类型 | 字段 | 注意 |
|---|---|---|
| `RayHit` | `entity`、`distance`、`point` | `point = origin + direction * distance` |
| `CollisionEvent` | `first`、`second`、`phase`、`trigger` | 实体对**已排序** |
| `TriggerPhase` | `Enter` / `Exit` | 只有状态切换才产生 |

`IPhysicsWorld` **不拥有 World**，每次调用由上层传入。物理状态（上一帧重叠集合）在实现类成员里，场景数据在 `World` 里。

## 5.3 `step` 的六步流水线

```text
1. clamp(delta, 0, 0.1)                    ← 防止大步长穿透
2. 遍历实体，移动 CharacterController
3. 收集“角色 ↔ 触发器”重叠对
4. 收集“实体 ↔ 实体”重叠对
5. 与上一步快照比较，生成 Enter/Exit
6. 保存本步结果，作为下一步的“上一步”
```

顺序不能换：

- 先移动再检测：事件描述“这一步结束时”的状态；
- 所有检测完成后才生成事件：否则同一帧可能出现“先 Exit 再 Enter”；
- 最后保存快照：`previous*_` 永远是上一步的最终状态。

## 5.4 角色移动：半隐式欧拉 + 分轴推进

```cpp
controller->velocity.y += controller->gravity * clampedDelta;   // 先更新速度
const glm::vec3 movement = controller->velocity * clampedDelta; // 再用新速度算位移
```

这叫**半隐式欧拉**：先积分速度，再用新速度积分位置。固定小步长下比显式欧拉稳定，重力不会按旧速度多推一截。

`gravity` 默认 **-26**（比现实 -9.8 更游戏化），跳跃初速度 7.5，起跳高度约 `v²/(2g) ≈ 1.08` 米。

### 为什么分 X / Z / Y

如果直接 `position += movement` 再检测，撞墙时整个位移被撤销，角色粘住，沿墙的切向速度也丢了。

分轴：

```text
先试 X：候选位置只改 x
    被挡 → velocity.x = 0，position.x 不变
    没挡 → 接受 position.x
再试 Z：同理
最后试 Y：同理
```

**类比**：在走廊里斜着走，撞到左墙时你仍能继续往前走。只有被挡的那个轴清零，自然得到“贴墙滑动”。

### `grounded` 在哪设置

```cpp
if (blocked on Y) {
    controller->grounded = movement.y < 0.0f;   // 只有“向下被挡”才是落地
    controller->velocity.y = 0.0f;
} else {
    transform->position.y = candidateY.y;
    controller->grounded = false;
}
```

1. **向上撞天花板**也走 blocked 分支，但 `movement.y > 0`，所以 `grounded = false`，同时清零 Y 速度。
2. **站在地上时**，每步重力先让 `velocity.y < 0`，向下移动被挡，`grounded = true`。`grounded` 每帧重新判定，不是永久状态。
3. **`blockedBy` 跳过触发器和角色**：触发器不挡路；角色之间不互相阻挡，否则两个玩家会卡死。代价是不能站在另一个角色头上。

### 为什么 `clampedDelta` 上限 0.1

正常固定步约 0.0167 秒。若某步给 1 秒，位移可能直接跨过一堵 0.3 米厚的门，重力积分也会爆掉。0.1 秒是第二道保险（第一道是 `FixedTimestep`）。

但这不是连续碰撞检测：速度 20 m/s 时一步仍可能走 2 米，薄墙仍可能被穿过。

## 5.5 形状与分类

### AABB

```cpp
struct Aabb { glm::vec3 min, max; };
```

边永远平行世界轴，相交测试是三个轴上的区间比较。便宜，但**无法表示旋转后的盒子**，所以碰撞体忽略旋转。

`colliderBounds` 把局部半尺寸乘缩放：

```cpp
const glm::vec3 extent = glm::abs(box->halfExtents * transform->scale);
```

取 `abs` 防止负缩放颠倒 min/max。这里只用位置和缩放，没有用旋转。

球体在“阻挡检测”里被近似成外接立方体（取最大缩放分量）；在两实体精确重叠时，用“球心到 AABB 最近点”做球-盒测试。**近似用在哪，取决于那里需不需要精确。**

| 判定 | 条件 | 行为 |
|---|---|---|
| `isCharacter` | 有 `CharacterController` | 被物理驱动 |
| `isSolid` | 有角色/盒/球碰撞体 | 参与实体碰撞 |
| `isTrigger` | 盒或球的 `trigger == true` | 只发事件，不挡路 |

## 5.6 触发器与事件：为什么不会每帧重复

物理每步重新检测重叠，但事件只在**状态切换**时产生：

```cpp
// 本步有、上步没有 → Enter
for (pair : currentCollisions)
    if (!containsPair(previousCollisions_, pair)) events.push_back(Enter);

// 上步有、本步没有 → Exit（且实体仍存活）
for (pair : previousCollisions_)
    if (!containsPair(currentCollisions, pair) && alive(first) && alive(second))
        events.push_back(Exit);
```

### 为什么实体对要先排序

`orderedPair` 按 `(index, generation)` 排序。否则 `(A,B)` 和 `(B,A)` 会被当成不同的对，历史比较永远对不上。排序后同一对只有规范表示。

### 为什么 Exit 要检查 `alive`

如果实体在重叠期间被销毁（拾取物被吃掉），`previous*_` 里还留着旧句柄。补发 Exit 会让 C# 收到失效实体 id，所以 Exit 前检查双方仍存活。

### 为什么不立即回调脚本

物理只产生事件，且在所有检测完之后。应用层在所有固定步结束后统一调 `ScriptHost::dispatchEvents`。这样物理迭代期间不会重入脚本；同一帧多个固定步只派发一批；事件看到的是本帧最终状态。

## 5.7 射线检测

```text
direction 归零 → 返回空
归一化 direction          ← 这样 t 才是世界单位距离
遍历所有带 Transform 的实体
    有球体 → raySphere
    否则有碰撞体 → rayAabb
    命中且 t <= maxDistance 且比当前最近更近 → 记录
返回最近命中
```

### 平板法（ray vs AABB）

把射线投影到 x/y/z 三个轴，每轴对应一对平行平面：

```text
近端 = max(各轴进入 t)
远端 = min(各轴离开 t)
近端 > 远端 → 没打中
```

**类比**：光线穿过三对平行门框，必须同时落在每一对门框的区间内才算穿过整个盒子。方向分量为负时要交换 `first/second`，否则“进入”和“离开”会颠倒。

### 球体

标准射线-球相交：把 `|origin + t·dir - center|² = r²` 展开成一元二次方程，判别式小于 0 就没交点，取较小的非负根。

### 为什么需要 `ignore`

射线通常从角色自己位置发出（射击、拾取），不过滤第一个命中的就是自己。

## 5.8 物理不知道“门”是什么

这是本讲最重要的架构点。

物理只报告：“实体 5 和实体 9 在这一步开始重叠，flag=trigger。”

它不知道门、能量球、伤害区域。**事件是事实，后果是玩法。** 这也是物理依赖 scene 却不依赖 scripting 的原因。

脚本派发（`ScriptHost::dispatchEvents`）：

```cpp
const auto callback = event.trigger ? trigger_ : collision_;
if (first has script && world.alive(first)) callback(...);
if (second has script && world.alive(second)) callback(...);
```

第二个 `alive` 检查是必要的：第一次回调可能已经销毁了第二个实体。

## 5.9 调用链

```text
[固定步]
Application::stepSimulation
  → scripts_.update(world, input, dt)
        PlayerController: 读 WASD → velocity.x/z，跳跃 → velocity.y
                         （不碰 position）
  → physics_.step(world, dt, events)
        gravity → velocity.y
        move X → block? zero vx : accept
        move Z → ...
        move Y → grounded = (向下被挡)
        collect trigger pairs / solid pairs
        diff with previous → Enter/Exit
  ↓（所有步结束后）
scripts_.dispatchEvents(world, events, input)
        DoorTrigger → 平滑抬门
        Pickup     → world.destroy(自己)
  ↓
updateWorldTransforms(world)
```

数据所有权始终没变：脚本写 `velocity`，物理写 `position`，变换系统写 `worldMatrix`，渲染器只读。

## 5.10 已知限制与工程取舍

| 限制 | 后果 | 为什么可接受 |
|---|---|---|
| 无旋转碰撞 | 斜盒子用轴对齐盒子近似 | 演示场景没有旋转障碍 |
| 无连续检测 | 高速/大步长可能穿薄墙 | 固定步 1/60 + 0.1 上限 |
| 无穿透修正 | 初始嵌墙会一直卡住 | 场景作者负责摆位 |
| 无台阶/斜坡 | 走不上小台阶 | 场景不用地形 |
| 角色之间不阻挡 | 不能站在别的角色上 | 单人演示 |
| 触发器只由角色主动检测 | 两个静态触发器重叠不发事件 | 玩法只关心“玩家进入区域” |
| 实体对 O(n²) | 实体多时变慢 | 500 实体性能场景仍达标 |

**工程判断**：物理是最容易无限膨胀的模块。把范围钉死在需求上，比写“半吊子通用物理”更有价值。

## 5.11 检查点（习题）

1. 角色站在地面上时，`velocity.y` 每步先变成负数，然后被挡住。为什么这时 `grounded` 是 true？如果角色静止且某一步 `movement.y == 0`，会走哪个分支？
2. 把分轴移动改成“一次性移动 `position += movement`”，撞墙时会出什么现象？为什么？
3. 如果 `orderedPair` 不排序，`containsPair` 比较会发生什么？哪些事件会重复发或漏发？
4. 物理有“角色与触发器”的检测，为什么还要单独维护 `previousTriggers_`，而不是和实体碰撞共用一份？
5. 射线命中球体时，`raySphere` 里为什么写 `distance = first >= 0 ? first : second`？如果两根都是负数说明什么？

## 5.12 参考答案

**1.** 每步先 `velocity.y += gravity * dt`，站着也会得到负速度；`movement.y < 0`，候选位置陷进地面，`blockedBy` 为真，走 `grounded = movement.y < 0` 分支 → true，同时清零 Y 速度。下一步重力又把它压成负数，循环往复。如果某步 `movement.y` 恰好为 0，`std::abs(movement.y) > 0` 不成立，会走 else 分支，`grounded = false`。所以 `grounded` 是“本步是否尝试向下并被挡住”的派生结果，不是地面查询；把重力设为 0、Y 速度设为 0，贴地也会报 false。

**2.** 撞墙时只能整体撤销位移，沿墙的切向速度一起丢掉，角色粘在墙上，没有贴墙滑动；撞角落更明显。分轴移动每次只拒绝被挡的轴，保留其余轴速度，不需要额外的碰撞法线/滑动投影计算。

**3.** `(A,B)` 和 `(B,A)` 会被当成不同的对，`containsPair` 与上一步集合匹配失败 → **同一对重叠实体每步都发 Enter**；Exit 也判断不准。遍历顺序一变结果就变。

**4.** 两者参与者集合和语义都不同：触发器对只由“角色主动检测触发器”产生；实体碰撞对排除触发器、按两两组合产生；事件里的 `trigger` 标志也不同。合并后“同一对实体从触发器变成实体碰撞”会被误判成 Exit+Enter，且无法回答上次的 Enter 是哪种事件。

**5.** `first` 是进入交点、`second` 是离开交点；取第一个非负根就是最近命中。两根都为负，表示球体整个在射线起点背后，没命中。附带观察：起点在球内部时 `raySphere` 返回出射距离，而 `rayAabb` 在起点在盒内时返回 0（`near` 从 0 开始）——两处“起点在内部”的语义并不一致，这类边角差异值得用测试钉住。

## 5.13 动手练习

运行物理测试：

```powershell
ctest --test-dir build -C Debug --output-on-failure -R "Character controller"
```

打开 `tests/engine_tests.cpp` 的 `Character controller settles on a collider and trigger enter/exit fires once`，解释：地面中心 y=-0.05、半高 0.05，顶面在 y=0；角色半高 0.9，所以站稳时中心 y=0.9。

**预期结果**：`grounded == true`，角色 y 约 0.9；持续重叠不再发 Enter；把触发器移远后恰好一次 Exit。把 `gravity` 改成 -60，最终位置不变（仍由地面和角色半高决定），但落地更快。

---

# 第 6 讲：engine_renderer —— 从场景数据到一次 draw call

## 6.1 一条被切成两段的管线

```text
World（ECS：实体 + 组件）
    │  render_extraction.cpp    ← 只读 ECS，纯 CPU
    ▼
RenderFrame（相机矩阵 + 灯光 + 绘制清单）
    │  renderer.cpp             ← 只认 RenderFrame，碰 OpenGL
    ▼
离屏 FBO ──blit──▶ 窗口（Runtime）
        └─纹理──▶ ImGui Viewport（Editor）
```

**类比**：装修时，设计师先出一份施工清单，工人按清单施工。工人不需要知道房主为什么这么摆，设计师也不需要会砌墙。

本讲回答三个问题：

1. 为什么中间必须隔一层 `RenderFrame`？
2. 提取器收集了什么、丢了什么？
3. 一个 `RenderItem` 怎么变成 `glDrawElements`？

## 6.2 `RenderFrame`：与图形 API 无关的清单

```cpp
struct RenderItem {
    std::string meshGuid;
    std::string materialGuid;
    glm::mat4 transform{1.0f};
};

struct RenderFrame {
    glm::mat4 view, projection;
    glm::vec3 cameraPosition;
    glm::vec3 directionalDirection, directionalColor;
    float directionalIntensity;
    std::array<RenderPointerLight, 8> pointLights;
    int pointLightCount;
    std::vector<RenderItem> items;
};
```

### 三个刻意的“缺失”

| 缺失 | 为什么 |
|---|---|
| 没有 `Entity` | 渲染器不需要知道实体是谁，只需要“画哪个网格、在哪” |
| 没有组件指针 | 渲染器不能依赖 ECS 内存布局，场景改结构不用重编渲染器 |
| 没有 `GLuint` | 换 Vulkan/D3D 时，`RenderFrame` 原样可用 |

`RenderPointerLight` 是历史拼写（应为 `PointLight`），注释明确承认；读代码看字段，不要被名字骗。

`pointLights` 是**固定大小 8** 的数组，不是 `vector`。着色器端 GLSL uniform 数组大小是编译期固定的，必须和 C++ 侧一致。

## 6.3 提取器：唯一同时认识 ECS 和渲染的地方

```cpp
updateWorldTransforms(world);     // 1. 刷新所有 worldMatrix

for (entity : world.entities()) {
    if (!transform) continue;     // 2. 没 Transform 的实体跳过
    // 3. 第一盏方向光
    // 4. 最多 8 盏点光
    // 5. visible 的 MeshRenderer → items.push_back(...)
}
```

### 相机矩阵

```cpp
forward = cameraRotation * vec3(0, 0, -1);   // OpenGL 相机看向 -Z
up      = cameraRotation * vec3(0, 1, 0);
view       = glm::lookAt(cameraPosition, cameraPosition + forward, up);
projection = glm::perspective(radians(fov), aspect, near, far);
```

调用方只给“位置 + 四元数 + FOV”，矩阵在这里算。**相机是一种查询方式，不是一种对象**；编辑器和 Runtime 各自维护相机状态，却走同一个提取函数。

### 三个取舍

**（1）只取第一盏方向光。**
`foundDirectional` 标志：多盏会互相覆盖，干脆取第一盏。`RenderFrame` 只有一个方向光三元组，结构与提取逻辑配套。

**（2）点光超过 8 盏静默丢弃。**
按实体遍历顺序取前 8 盏，不是报错，也不是随便挑。这是课程规模下的明确上限。

**（3）点光位置用的是局部坐标。**
`render_extraction.cpp` 有诚实注释：

```cpp
// Transform::position 是相对父实体的局部坐标，而光照需要世界坐标；
// 仅当光源是根节点时两者相同，嵌套场景下这里的位置会偏（疑似缺陷，未修改）。
```

这是读源码时应有的态度：**能识别出的缺陷，比假装没有更可信**。修法是用 `worldMatrix` 的平移列取世界位置，但会改变现有场景的光照表现，所以留作演进点。

### 为什么渲染器不直接遍历 ECS

假设 `renderer.cpp` 直接包含 `world.h` 并遍历组件：

| 后果 | 说明 |
|---|---|
| 编译耦合 | 新增组件可能让渲染器重编 |
| 后端耦合 | 换后端时要重新理解 ECS |
| 测试困难 | 测渲染先要构造完整 World |
| 边界泄漏 | 渲染器可能顺手改场景数据 |

现在耦合被压缩在**一个文件** `render_extraction.cpp`。真正的 `OpenGLRenderer` 实现里没有一行包含 scene 头文件——它只认识 `RenderFrame` 和资产库。

## 6.4 GPU 资源的五个基本对象

`Impl` 用 PIMPL，头文件看不到 GL 类型：

| 对象 | 存什么 | 类比 |
|---|---|---|
| VBO | 顶点数据 | 一箱原材料 |
| EBO | 三角形索引 | 装配说明书 |
| VAO | 当前绑定哪个 VBO/EBO + 属性如何解析 | 取数说明书 |
| Program | 编译链接后的着色器 | 加工工艺 |
| Texture | 像素数据 | 贴纸 |
| FBO | 离屏画布：颜色纹理 + 深度 renderbuffer | 不挂墙的画布 |

VAO 的价值：绘制时只需 `glBindVertexArray(vao)` + `glDrawElements`，不必每次重设属性指针。

### 顶点属性绑定

```cpp
glVertexAttribPointer(0, 3, GL_FLOAT, GL_FALSE, sizeof(MeshVertex),
                      reinterpret_cast<void*>(offsetof(MeshVertex, position)));
```

`location 0/1/2` 对应 GLSL `aPosition/aNormal/aUv`；`stride` 是一个顶点的大小；`offset` 是字段偏移。**这三者必须和 `MeshVertex` 字段顺序、着色器 layout 完全一致**。改一处忘另一处，画面就会错位。

### `GL_FALSE` 与列主序

```cpp
glUniformMatrix4fv(location, 1, GL_FALSE, glm::value_ptr(matrix));
```

`GL_FALSE` 表示“不转置”。OpenGL 和 glm 都用列主序，内存布局天然一致；传 `GL_TRUE` 会悄悄转置矩阵，物体位置会诡异。这是新手最常见的矩阵 bug 之一。

## 6.5 `render()`：每帧做什么

```text
1. 守卫：Impl / assets / shader / FBO 任一不对 → 返回
2. 绑定离屏 FBO，设置 viewport
3. 重新声明 GL 状态（深度测试、LEQUAL、关闭背面剔除）
4. 清颜色 + 深度
5. 上传整帧共享 uniform：view / projection / 相机位置 / 方向光 / 8 盏点光
6. for (item : frame.items)：
       getMesh / getMaterial / getTexture（按 GUID，带缓存）
       算法线矩阵
       上传逐物体 uniform（model、材质、是否有贴图）
       绑定 VAO
       glDrawElements(GL_TRIANGLES, indexCount, GL_UNSIGNED_INT, nullptr)
7. 解绑 VAO/纹理/程序/FBO，恢复干净状态
```

### 为什么每帧重设 GL 状态

同一帧里 ImGui 也会用 GL，而且不确定它改了什么。**不要假设上一帧的状态还在**，这是 OpenGL 全局状态机的特性。

### 法线矩阵不是 model 矩阵

```cpp
normalMatrix = transpose(inverse(mat3(model)));
```

如果模型有非均匀缩放（如 `scale = (3, 1, 0.3)`），直接用 `model` 变换法线会让法线不再垂直于表面，光照会歪。逆转置矩阵在数学上保持“法线与表面垂直”，这是必须靠线性代数推导、不能凭直觉的地方。

### 着色器在算什么

标准 Blinn-Phong：

1. 环境项 `albedo * 0.16`；
2. 方向光：`max(dot(N, L), 0)` 漫反射 + `dot(N, H)^shininess` 高光；
3. 点光：`(1 - d/range)²` 衰减，超出 range 跳过；
4. `pow(color, 1/2.2)` 做 gamma 校正。

`H = normalize(L + V)` 是半程向量，比原始 Phong 少算一次反射向量。**前向渲染**：每个物体一次 draw call，片元阶段直接算最终颜色，没有 G-Buffer、没有延迟着色。

## 6.6 离屏 FBO：为什么先画到“画布”

`render()` 永远画到 `impl_->framebuffer`，不直接画窗口。两个消费者：

| 模式 | 后续 |
|---|---|
| Runtime | `presentToDefaultFramebuffer`：`glBlitFramebuffer` 缩放拷贝到窗口 |
| Editor | `viewportTexture()` 交给 ImGui，作为 Viewport 面板贴图 |

好处：

- 编辑器的视口可以嵌入 UI，而不是占满整个窗口；
- 两种模式共用同一条渲染路径，减少 Runtime/Editor 不一致；
- 将来加后处理，只需在 FBO 上多挂几个 pass。

`ensureFramebuffer` 只在尺寸变化时重建存储，并强制最小 1×1（窗口最小化时宽高会是 0，FBO 会不完整）。

## 6.7 资源缓存：两种“失败缓存”策略

| 资源 | 失败时 | 后果 |
|---|---|---|
| 网格 | **不缓存**，返回 nullptr，跳过该物体 | 下一帧重试，资产补上后可自愈 |
| 纹理 | 缓存为 1×1 白纹理 | 避免每帧重复加载和刷日志；资产修复后要重启才恢复 |
| 材质 | 回退到内置默认材质 | 同上 |

CPU 侧 `AssetDatabase` 只缓存成功结果。完整层次：

```text
文件 → (AssetDatabase) 解析后的 CPU 数据 → (Renderer) GPU 句柄
       成功才缓存                           失败策略按资源类型定
```

**这是有意的取舍**：网格很大，失败可能是暂时的（文件正在写入），值得重试；纹理失败通常是永久性的（不存在/损坏），重试只会刷屏。

## 6.8 生命周期

- `Impl` 析构调用 `shutdown()`，即使忘了显式释放也不泄漏；
- `shutdown()` 幂等，句柄删完置 0；
- `initialize` 前不能 `render`；`render` 有守卫，不满足就静默跳过；
- 所有 GL 调用必须在线程持有当前上下文时进行。

回到第 2 讲的成员顺序：`window_` 最先声明，所以最后析构；`renderer_` 在它之前析构。**先销毁 GL 资源，再销毁上下文**——顺序反了就是未定义行为。

## 6.9 调用链与拾取

```text
[Runtime]
Application::run
  stepSimulation(frameDelta)
  buildRuntimeFrame()                         找到 primary camera → extractRenderFrame
  renderer_.render(frame, fbW, fbH)
  renderer_.presentToDefaultFramebuffer(...)

[Editor]
  editor_->buildRenderFrame(*world_)
        → extractRenderFrameWithCamera(world, view, projection, cameraPos)
  renderer_.render(frame, viewportW, viewportH)
  glBindFramebuffer(0)
  ImGui 用 renderer_.viewportTexture() 显示

[提取内部]
collect()
  → updateWorldTransforms
  → 方向光 / 点光 / visible MeshRenderer
  → items: { meshGuid, materialGuid, worldMatrix }

[绘制内部]
for item:
  getMesh(guid)   → 内置生成 或 assets->loadMesh → uploadMesh → GPU 缓存
  getMaterial     → assets->loadMaterial
  getTexture      → assets->loadTexture → 上传纹理
  glDrawElements
```

编辑器拾取**没有**走 `RenderFrame`：`Editor::pickEntity` 自己用逆 `view*projection` 把鼠标反投影成射线，再对可见网格的 AABB 求最近交点。原因是 `RenderFrame` 故意不带 `Entity`，渲染器也不该承担拾取职责。将来要做精确到三角形的拾取，才需要引入 ID 缓冲，那时再多一个 pass，而不是把 Entity 塞进 `RenderItem`。

## 6.10 检查点（习题）

1. `RenderItem` 里存的是 GUID 字符串和世界矩阵，而不是 `MeshData*` + 组件指针。分别从“生命周期”和“模块边界”两个角度说明理由。
2. 提取器在 `collect` 开头调用 `updateWorldTransforms(world)`，而 `Application::stepSimulation` 末尾也调用了一次。这算重复劳动吗？编辑器的“非 Play”状态下为什么尤其需要它？
3. 为什么法线矩阵是 `transpose(inverse(mat3(model)))` 而不是 `mat3(model)`？举一个会出错的缩放例子。
4. Editor 模式为什么要先渲染到 FBO，再由 ImGui 显示？直接画到默认帧缓冲不行吗？
5. 点光源超过 8 盏时，第 9 盏会发生什么？为什么不做成 `std::vector` 动态上传？如果要做，C++ 和 GLSL 两边分别要改什么？
6. 网格加载失败不缓存、纹理加载失败缓存白纹理——两种策略各自避免了什么问题？

## 6.11 参考答案

**1. 生命周期角度**：`RenderFrame` 是一帧的值快照。ECS 实体可能在提取之后被销毁或修改，组件指针会悬空；GUID 是稳定身份，跨帧、跨资产重载都有效，渲染器再用缓存自行解析。**模块边界角度**：渲染器不需要知道 `Entity` 或组件内存布局，新增组件不会迫使渲染器重编；渲染后端可替换；测试渲染器只需构造 `RenderFrame`。`RenderItem` 里拿不到 Entity，也顺带阻止了渲染器越权修改场景。

**2. 是有意的冗余，不是重复劳动。** 提取函数的契约是“调用后 `worldMatrix` 一定是最新的”，这样任何调用方（Runtime、Editor、测试）都不必记得先刷新。`Application` 在 Play 时确实在 `stepSimulation` 末尾刷新过；但非 Play 的编辑器状态下，Inspector 可能在同一帧刚改过 Transform，而 `buildRenderFrame` 之前必须有最新矩阵。把刷新放进提取器，把正确性责任放在数据出口，比依赖调用顺序更稳。代价是一次 O(n) 遍历，可接受。

**3.** 非均匀缩放会让法线“歪”。例如 `S = diag(2, 1, 1)`，表面法线 `(1,1,0)` 应该变换到 `S^{-T} n = (0.5,1,0)` 的方向（更偏向 y）；直接用 `mat3(S)` 会得到 `(2,1,0)`（更偏向 x），不再垂直于缩放后的表面。逆转置矩阵保持法线与表面的垂直关系。取左上 3×3 是为了排除平移。

**4.** 主要是为了把渲染结果变成一张纹理嵌进 ImGui 的 Viewport 面板；直接画默认帧缓冲会占满窗口，无法作为面板内容，还会和 ImGui 的绘制顺序冲突。附带好处：Runtime 与 Editor 共用同一条渲染路径；视口分辨率可与窗口分离；未来后处理有明确的插入点。

**5.** 提取阶段第 9 盏被直接丢弃（`pointLightCount < 8`），渲染器和着色器根本收不到它。不能直接改成 `std::vector`，因为 GLSL uniform 数组大小是编译期固定的。要做动态数量，可以保留一个较大的编译期上限并用 `uPointLightCount` 控制循环，或改用 UBO/SSBO 传数组；C++ 侧要上传实际数量而不是固定 8 组，GLSL 侧要同步声明相同上限和布局。代价是更多显存/带宽和更复杂的上传逻辑。

**6.** 网格失败不缓存，是为了让**暂时性失败**（文件正在写入、资产刚补上）能在下一帧自愈；否则一个瞬间的 IO 失败会让网格永久空白。纹理失败缓存白纹理，是为了避免每帧重复解码失败的文件并刷屏日志，视觉上也有可接受的兜底；代价是资产修复后要重启或刷新缓存才恢复。两种策略对应两种失败概率，是有意为之。

## 6.12 动手练习

把 `sample.scene.json` 里某个 `meshRenderer.visible` 改成 `false`，启动编辑器：

```powershell
build\bin\Debug\engine_app.exe
```

**预期结果**：画面里该物体消失，但 Hierarchy 里实体仍在，Inspector 仍能选中编辑。再用调试器在 `render_extraction.cpp` 的 `frame.items.push_back(...)` 处下断点，观察 `frame.items.size()` 比修改前少 1（前提是该实体原本有一个可见的 `MeshRenderer`）。这同时验证“可见性过滤发生在提取阶段”和“渲染器只消费清单”。

---

# 附录 A：模块一句话速查

| 模块 | 一句话 | 关键文件 |
|---|---|---|
| `engine_core` | 规定错误、事件、时间、输入、身份、日志的公共语言 | `result.h`、`event_bus.h`、`fixed_timestep.cpp` |
| `engine_platform` | 把窗口、键鼠、GL 上下文翻译成 `Window + InputSnapshot` | `window.cpp` |
| `engine_assets` | 用 GUID 给文件发身份证，按需解析 OBJ/PNG/材质并缓存 | `asset_database.cpp`、`mesh_loader.cpp` |
| `engine_scene` | 场景数据库：实体句柄 + 稀疏组件池 + 层级 + 序列化 + Play 快照 | `world.h`、`transform_system.cpp`、`scene_serializer.cpp` |
| `engine_physics` | 运动学角色、AABB/球体重叠、触发器边沿事件、射线 | `physics_world.cpp` |
| `engine_renderer` | 把 ECS 提取成 `RenderFrame`，再用 OpenGL 消费它 | `render_extraction.cpp`、`renderer.cpp` |
| `engine_scripting` | 通过固定 C ABI 托管 C# 脚本实例与事件回调 | `script_host.cpp`、`scripts/GameScripts/` |
| `engine_editor` | 画 ImGui 面板，只写 `EditorRequests`，不直接改引擎 | `editor.cpp` |
| `engine_app` | 唯一组合根：创建子系统、主循环、模式切换、Play 快照 | `application.cpp` |

# 附录 B：关键概念表

| 术语 | 解释 |
|---|---|
| ECS | Entity-Component-System，实体、组件、系统 |
| Sparse Set | 稀疏数组加速索引、紧凑数组保存数据的容器 |
| Generation | 实体槽位复用时的版本号，用于拒绝旧句柄 |
| Fixed Timestep | 使用固定 delta 推进模拟，避免物理依赖帧率 |
| Accumulator | 固定时间步中累计尚未消费的真实时间 |
| Render Extraction | 从场景数据生成渲染帧的过程 |
| ABI | 二进制接口，规定函数调用、结构布局和数据所有权 |
| NativeAOT | .NET 提前编译为原生 DLL，不嵌入托管运行时 |
| Composition Root | 集中创建并连接所有具体实现的入口 |
| Play Snapshot | 进入 Play 前复制 World，退出时恢复 |
| GUID | 资产的稳定身份，与路径解耦 |
| FBO | 离屏帧缓冲，渲染结果可作为纹理供 UI 使用 |
| VAO | 记录顶点属性如何取数的 OpenGL 对象 |
| 半隐式欧拉 | 先更新速度、再用新速度更新位置的积分方法 |
| 死亡螺旋 | 卡顿后补步越多越卡、越追越远的恶性循环 |

# 附录 C：后续课程大纲（尚未展开）

| 讲次 | 模块 | 计划内容 |
|---:|---|---|
| 7 | `engine_scripting` | C ABI 为什么不能传 `std::string`；`EngineApiV1` 函数表；`LoadLibrary` → 版本校验 → 初始化握手；实体 64 位编码；脚本实例生命周期；C# 异常隔离；`DoorTrigger` / `Pickup` 如何用事件驱动玩法 |
| 8 | `engine_editor` | ImGui 面板作为观察者；`EditorRequests` 为什么把“意图”和“副作用”分开；Hierarchy/Inspector/Assets/Console/Viewport；选择实体时的 `alive` 校验；相机反投影拾取 |
| 9 | `engine_app` | 组合根如何装配所有子系统；Runtime/Editor 两条主循环；固定步与事件派发顺序；Save/Load/Play/Stop；`EditorSession` 快照恢复；从按下 W 到画面更新的一条端到端调用链 |

# 附录 D：推荐断点

| 断点位置 | 观察变量 | 目的 |
|---|---|---|
| `Application::run` | `frameDelta`、`frameCount` | 观察帧循环 |
| `Application::stepSimulation` | `step.steps`、`step.accumulator` | 观察固定步补偿 |
| `World::destroy` | `slot.generation`、`freeList_` | 观察句柄失效与槽位复用 |
| `SparseSet<T>::remove` | `index`、`last`、`sparse_` | 观察 swap-and-pop |
| `SimplePhysicsWorld::step` | `controller->velocity`、`grounded` | 观察角色移动与落地 |
| `ScriptHost::dispatchEvents` | `event.trigger`、`event.phase` | 观察触发事件派发 |
| `extractRenderFrame` | `frame.items.size()` | 观察渲染项数量 |
| `OpenGLRenderer::render` | `width`、`height`、`frame.items.size()` | 观察绘制尺寸与 draw call 数 |
| `Application::beginPlay` / `stopPlay` | World 地址、实体数 | 观察快照恢复 |

# 附录 E：常见误区

| 误区 | 正确理解 |
|---|---|
| “Entity 就是 GameObject” | Entity 只是 index + generation，组件在 World 中 |
| “脚本直接移动玩家” | 脚本通常只设置速度，物理系统执行移动 |
| “渲染器遍历 ECS” | 渲染器只消费提取后的 `RenderFrame` |
| “事件应立即在物理内部回调” | 在固定步批次结束后统一派发 |
| “C# 可以直接使用 C++ 类” | 只能通过固定 C ABI 和函数表 |
| “修改 C# 会自动生效” | 需要重新构建 DLL 并重启，当前无热重载 |
| “Play 修改的就是原场景” | Play 操作的是 World 快照，Stop 后恢复 |
| “Velocity 是位置” | Velocity 是速度，物理乘以 delta 后才变成位移 |
| “GUID 和路径可以互换” | 路径会变，GUID 是资产身份；`.meta.json` 必须随资产提交 |

---

## 结课提示

如果只记三句话：

1. **先跟数据走，再跟函数走；先看边界，再看实现。**
2. **每个模块只做一件事，跨模块只通过显式契约（`Result`、事件、GUID、`RenderFrame`、C ABI）通信。**
3. **能运行、能测试、能替换，比“功能多”更能说明引擎设计得好。**