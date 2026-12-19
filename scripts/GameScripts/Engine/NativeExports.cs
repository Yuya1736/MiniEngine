// 引擎提供的 C ABI 导出入口：C++ 通过 GetProcAddress 找到这些名字并调用。
// 托管异常绝不能越过 DLL 边界，所以每个导出函数都整段包在 try/catch 里。
// 本文件属于引擎底层（Engine/），不要随意改名或修改签名。
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace GameScripts;
// 导出给 C++ 的唯一入口集合。每个方法都标了 [UnmanagedCallersOnly]：NativeAOT 会为它生成
// 真正的原生函数入口，名字由 EntryPoint 指定，C++ 用 GetProcAddress/dlsym 按名字找到并调用。
// 这类方法只能使用 blittable 参数（整数、指针、POD 结构体），不能收/发托管对象。
// 托管异常绝不能越过这条边界（那会直接终止进程），所以每个导出函数都整段包在 try/catch 里。
// C++ 只通过这些 EntryPoint 认识脚本 DLL；函数名或签名一变，引擎侧必须同步修改。
internal static unsafe class NativeExports
{
    private const string IntentionalError = "Intentional managed exception from exported ABI";
    // handle 是脚本实例的编号，不是实体 id：C++ 只保存整数，C# 靠它查字典找到托管对象。
    // 用字典而不是返回对象指针，是因为 GC 会移动托管对象，裸指针随时可能失效。
    // 这里假设引擎只在单一线程调用导出函数，所以没有给字典加锁。
    private static readonly Dictionary<long, IScript> s_instances = [];
    private static long s_nextHandle = 1;

    // 导出函数统一用返回值表达结果：0 表示成功，非 0 表示失败；
    // 具体错误码由脚本侧定义，引擎通常只判断是否为 0。
    // 引擎先询问版本号，确认配套后才调用 Initialize；此时还不能使用任何引擎能力。
    // 这里也不检查 EngineApi.Ready，因为初始化之前同样必须能回答版本问题。
    [UnmanagedCallersOnly(EntryPoint = "L3D_ScriptAbiVersion",
        CallConvs = [typeof(CallConvCdecl)])]
    public static uint AbiVersion()
    {
        try
        {
            return EngineApi.AbiVersion;
        }
        catch
        {
            return 0;
        }
    }

    // 初始化失败返回非 0，引擎会卸载插件；即使这里出异常，也只会被吞掉并转成错误码。
    // 参数指针只在本次调用期间有效，EngineApi.Initialize 会把表内容复制走。
    [UnmanagedCallersOnly(EntryPoint = "L3D_ScriptInitialize",
        CallConvs = [typeof(CallConvCdecl)])]
    public static int Initialize(EngineApiV1* api)
    {
        try
        {
            if (!EngineApi.Initialize(api))
            {
                return 1;
            }

            EngineApi.Log(LogLevel.Info, "GameScripts initialized with EngineApiV1");
            return 0;
        }
        catch
        {
            return 2;
        }
    }

    // 目录查询采用“两次调用”协议：entries 为 null 时只返回脚本总数，
    // 引擎据此分配数组后再调一次，capacity 是它给出的数组长度。
    // 两次调用之间目录不会变化，所以第二次可以按索引直接写入。
    [UnmanagedCallersOnly(EntryPoint = "L3D_ScriptCatalog",
        CallConvs = [typeof(CallConvCdecl)])]
    public static uint Catalog(ScriptInfo* entries, uint capacity)
    {
        try
        {
            var count = (uint)ScriptRegistry.Count;
            if (entries == null)
            {
                // entries 为 null：只报告数量，不写任何内存。
                // 返回值始终是总数而不是 capacity，方便引擎按需分配。
                return count;
            }

            // capacity 可能大于脚本数，只写前 count 项，剩余空间保持调用方的原值。
            var written = Math.Min(count, capacity);
            for (var index = 0u; index < written; ++index)
            {
                // 手动清零并逐字节写入，保证 64 字节内以 0 结尾，也不依赖字符串封送。
                var name = entries[index].Name;
                for (var byteIndex = 0; byteIndex < 64; ++byteIndex)
                {
                    name[byteIndex] = 0;
                }

                var encoded = Encoding.UTF8.GetBytes(ScriptRegistry.NameAt((int)index));
                var length = Math.Min(encoded.Length, 63);
                for (var byteIndex = 0; byteIndex < length; ++byteIndex)
                {
                    name[byteIndex] = encoded[byteIndex];
                }
            }

            return count;
        }
        catch (Exception exception)
        {
            EngineApi.Log(LogLevel.Error, $"ScriptCatalog failed: {exception.Message}");
            return 0;
        }
    }

    // name 和 properties 都是“UTF-8 字节指针 + 长度”，不是 C# string；
    // entity 是引擎实体 id，脚本之后靠它读写该实体的 Transform。
    // 名字不要求以 0 结尾，一律按长度解码，避免越界读取。
    [UnmanagedCallersOnly(EntryPoint = "L3D_ScriptCreate",
        CallConvs = [typeof(CallConvCdecl)])]
    public static long Create(byte* name, uint nameLength, ulong entity, byte* properties,
        uint propertiesLength)
    {
        try
        {
            if (!EngineApi.Ready || name == null || nameLength == 0)
            {
                return 0;
            }

            var scriptName = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(name, (int)nameLength));
            // 属性为空时当作空 JSON，让各 Parse* 使用默认配置。
            var json = properties == null || propertiesLength == 0
                ? "{}"
                : Encoding.UTF8.GetString(new ReadOnlySpan<byte>(properties, (int)propertiesLength));
            var script = ScriptRegistry.Create(scriptName, entity, json);
            if (script == null)
            {
                // 名字拼错或 DLL 版本旧时走到这里；返回 0 表示创建失败，引擎会跳过该脚本。
                EngineApi.Log(LogLevel.Warning, $"Unknown script type '{scriptName}'");
                return 0;
            }

            // 句柄从 1 开始递增；0 留作失败标记，C++ 侧只需判断非 0。
            // 句柄用 long，对应 C++ 的 int64，不要截断成 int 再传回来。
            // 字典把整数句柄映射到托管实例，避免把对象指针直接交给 C++。
            var handle = s_nextHandle++;
            s_instances[handle] = script;
            return handle;
        }
        catch (Exception exception)
        {
            EngineApi.Log(LogLevel.Error, $"ScriptCreate failed: {exception.Message}");
            return 0;
        }
    }

    // 每帧由引擎调用，delta 单位为秒。脚本抛异常时只禁用该实例，而不让异常穿出边界。
    // delta 由引擎提供，脚本不要自己用计时器测量帧间隔，否则和引擎不同步。
    [UnmanagedCallersOnly(EntryPoint = "L3D_ScriptUpdate",
        CallConvs = [typeof(CallConvCdecl)])]
    public static void Update(long handle, float delta)
    {
        try
        {
            // 句柄找不到通常表示实例已销毁或被禁用，静默跳过。
            if (!s_instances.TryGetValue(handle, out var script))
            {
                return;
            }

            // 两层 try 分工：内层只包脚本逻辑，外层兜住边界代码自身的异常。
            try
            {
                script.Update(delta);
            }
            catch (Exception exception)
            {
                // 移除实例等于禁用它，避免坏脚本每帧重复抛异常、刷爆日志。
                EngineApi.Log(LogLevel.Error,
                    $"Script update failed and instance was disabled: {exception.Message}");
                s_instances.Remove(handle);
            }
        }
        // 外层 catch 兜住边界代码自身的异常（例如字典操作），保证一定返回。
        catch (Exception exception)
        {
            EngineApi.Log(LogLevel.Error, $"ScriptUpdate boundary failure: {exception.Message}");
        }
    }

    // 引擎在触发事件的“进入”和“离开”时各调用一次；布尔值以 int 传递，非 0 即 true。
    [UnmanagedCallersOnly(EntryPoint = "L3D_ScriptTrigger",
        CallConvs = [typeof(CallConvCdecl)])]
    public static void Trigger(long handle, ulong other, int entered)
    {
        try
        {
            // 事件可能晚于 Destroy 到达，句柄失效时直接忽略。
            if (!s_instances.TryGetValue(handle, out var script))
            {
                return;
            }

            try
            {
                script.OnTrigger(other, entered != 0);
            }
            catch (Exception exception)
            {
                EngineApi.Log(LogLevel.Error,
                    $"Script trigger failed and instance was disabled: {exception.Message}");
                s_instances.Remove(handle);
            }
        }
        catch (Exception exception)
        {
            EngineApi.Log(LogLevel.Error, $"ScriptTrigger boundary failure: {exception.Message}");
        }
    }

    // 碰撞事件走独立入口，参数含义与 Trigger 相同。
    [UnmanagedCallersOnly(EntryPoint = "L3D_ScriptCollision",
        CallConvs = [typeof(CallConvCdecl)])]
    public static void Collision(long handle, ulong other, int entered)
    {
        try
        {
            if (!s_instances.TryGetValue(handle, out var script))
            {
                return;
            }

            try
            {
                script.OnCollision(other, entered != 0);
            }
            catch (Exception exception)
            {
                EngineApi.Log(LogLevel.Error,
                    $"Script collision failed and instance was disabled: {exception.Message}");
                s_instances.Remove(handle);
            }
        }
        catch (Exception exception)
        {
            EngineApi.Log(LogLevel.Error, $"ScriptCollision boundary failure: {exception.Message}");
        }
    }

    // 引擎销毁实体或卸载脚本时调用；Remove 是幂等的，重复调用不会出错。
    [UnmanagedCallersOnly(EntryPoint = "L3D_ScriptDestroy",
        CallConvs = [typeof(CallConvCdecl)])]
    public static void Destroy(long handle)
    {
        try
        {
            // 只断开引擎到脚本的引用，托管对象何时释放由 GC 决定。
            s_instances.Remove(handle);
        }
        catch (Exception exception)
        {
            EngineApi.Log(LogLevel.Error, $"ScriptDestroy failed: {exception.Message}");
        }
    }

    // 引擎退出前的最后调用：先清空实例，再让包装层失效，之后任何调用都变成空操作。
    [UnmanagedCallersOnly(EntryPoint = "L3D_ScriptShutdown",
        CallConvs = [typeof(CallConvCdecl)])]
    public static void Shutdown()
    {
        try
        {
            // 清空后所有句柄失效，引擎不应再调用其他导出函数。
            s_instances.Clear();
            EngineApi.Shutdown();
        }
        catch
        {
            // Exceptions must never cross the C ABI.
        }
    }
}
