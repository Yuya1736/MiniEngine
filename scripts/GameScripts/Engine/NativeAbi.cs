// 引擎提供的 C ABI 底层（脚本插件侧镜像）。
// 本目录（Engine/）承载引擎与插件之间的固定契约和宿主胶水，玩法开发通常不需要修改：
// 结构体布局、函数表顺序、导出入口名都必须与 C++ 侧 script_abi.h / script_host.cpp 逐字一致。
// 修改任何字段或导出签名前，先看 engine/scripting/include/l3d/scripting/script_abi.h 的约束。
using System.Runtime.InteropServices;

namespace GameScripts;
// 按键枚举。跨 ABI 只传整数，所以这些数值必须与 C++ 侧完全一致，改名无所谓、改值会错位。
// 新增按键时两边要同步加值，否则同一个数字会代表不同的键。
internal enum KeyCode
{
    W = 1,
    A = 2,
    S = 3,
    D = 4,
    Q = 5,
    E = 6,
    Space = 7,
    LeftShift = 8,
    Escape = 9,
    Delete = 10,
    Enter = 11,
    Tab = 12,
    Num1 = 13,
    Num2 = 14,
    Num3 = 15,
    F = 16,
    R = 17,
}

// 日志级别，编号与引擎侧一一对应；传错级别只会让日志落到别的分类里。
// 日志通过函数表交给引擎输出，脚本不直接写控制台或文件。
internal enum LogLevel
{
    Info = 0,
    Warning = 1,
    Error = 2,
}

// 鼠标键编号：0 左、1 右、2 中，具体含义同样由 C++ 端解释。
internal enum MouseButton
{
    Left = 0,
    Right = 1,
    Middle = 2,
}

// 与 C++ Vec3 逐字段对齐的 POD 结构。LayoutKind.Sequential 保证字段按声明顺序排列，
// 双方看到的内存布局一致，才能安全地按值传递，或让引擎通过指针写入。
// 浮点统一用 4 字节 float；换成 double 会改变布局，导致双方读数错位。
[StructLayout(LayoutKind.Sequential)]
internal struct Vec3
{
    public float X;
    public float Y;
    public float Z;

    public Vec3(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }
}

// 二维向量，用途与约束同 Vec3：布局必须与 C++ Vec2 一致。
[StructLayout(LayoutKind.Sequential)]
internal struct Vec2
{
    public float X;
    public float Y;

    public Vec2(float x, float y)
    {
        X = x;
        Y = y;
    }
}

// 引擎能力表（版本 1）。可以把它想象成 C++ 递过来的一本“电话簿”：每项都是一个函数指针，
// 双方按约定好的顺序解读同一块内存，字段的数量、顺序和类型都不能随意改动。
// 表内只能出现 POD 参数（整数、浮点、结构体指针、void*），不能出现 C# 对象或 GC 引用；
// 所有函数都使用 Cdecl 调用约定，与 C++ 侧 extern "C" 的导出方式匹配。
// 每个函数都以 UserData 作为第一个参数，脚本只需原样转发，不要自己另存一份。
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct EngineApiV1
{
    // 双方约定的版本号；对不上说明引擎与脚本 DLL 不是配套构建。
    public uint AbiVersion;
    // 本结构的字节大小，用于发现“旧 DLL 配新引擎”这类布局差异。
    public uint StructSize;
    // 引擎自己的上下文指针；每次调用都原样带回，脚本不要解读其内容。
    public void* UserData;
    // 返回值约定：Get*/Is* 用 0 表示失败或“否”，非 0 表示成功或“是”。
    // 输出结果由调用方提供指针、引擎写回，绝不返回托管对象。
    public delegate* unmanaged[Cdecl]<void*, int, byte*, uint, void> LogMessage;
    // 实体状态读写：entity 是 64 位实体 id，数值按值或指针传递。
    // 只传 id 不传裸指针：对象生命周期由引擎掌握，C# 持有指针随时可能悬空。
    public delegate* unmanaged[Cdecl]<void*, ulong, Vec3*, int> GetPosition;
    public delegate* unmanaged[Cdecl]<void*, ulong, Vec3, void> SetPosition;
    public delegate* unmanaged[Cdecl]<void*, ulong, Vec3*, int> GetRotationEuler;
    public delegate* unmanaged[Cdecl]<void*, ulong, Vec3, void> SetRotationEuler;
    public delegate* unmanaged[Cdecl]<void*, ulong, Vec3*, int> GetVelocity;
    public delegate* unmanaged[Cdecl]<void*, ulong, Vec3, void> SetVelocity;
    // 物理查询：返回非 0 表示角色当前踩在地面上。
    public delegate* unmanaged[Cdecl]<void*, ulong, int> IsGrounded;
    // 输入快照：只回答“这一帧按没按”，不提供按下/抬起事件。
    public delegate* unmanaged[Cdecl]<void*, int, int> IsKeyDown;
    // 实体管理：标签是引擎中实体的字符串标识，找不到时返回 InvalidEntity。
    public delegate* unmanaged[Cdecl]<void*, byte*, uint, ulong> FindEntityByTag;
    public delegate* unmanaged[Cdecl]<void*, ulong, int> HasCharacterController;
    // 销毁后该 id 失效，脚本不应再拿它读写。
    public delegate* unmanaged[Cdecl]<void*, ulong, void> DestroyEntity;
    // 返回新实体的 id，标签用于之后按名字查找；失败时同样返回 InvalidEntity。
    public delegate* unmanaged[Cdecl]<void*, byte*, uint, ulong> CreateEntity;
    // 射线检测：命中时返回 1，并通过后三个指针写回命中实体、距离和命中点。
    // direction 通常应先归一化，这样得到的 distance 才等于实际距离。
    public delegate* unmanaged[Cdecl]<void*, Vec3, Vec3, float, ulong, ulong*, float*,
        Vec3*, int> Raycast;
    // 以下四个是鼠标状态的“本帧快照”，不是会排队的输入事件。
    // 坐标和增量都由引擎填进 Vec2，单位与坐标原点由引擎约定。
    public delegate* unmanaged[Cdecl]<void*, int, int> IsMouseButtonDown;
    public delegate* unmanaged[Cdecl]<void*, Vec2*, void> GetMouseDelta;
    public delegate* unmanaged[Cdecl]<void*, Vec2*, void> GetMousePosition;
    public delegate* unmanaged[Cdecl]<void*, float> GetMouseScrollDelta;
    // 缩放属于 Transform，读写方式与位置、旋转相同。
    public delegate* unmanaged[Cdecl]<void*, ulong, Vec3*, int> GetScale;
    public delegate* unmanaged[Cdecl]<void*, ulong, Vec3, void> SetScale;
}

// 目录项：固定 64 字节的 UTF-8 名称缓冲区。定长让 C++ 可以一次性分配数组，
// 无需管理字符串生命周期；名字以 0 结尾，实际最多存放 63 字节加终止符。
// 引擎会先把名字复制到自己的缓冲区再返回，所以这里不需要脚本管理内存。
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct ScriptInfo
{
    public fixed byte Name[64];
}
