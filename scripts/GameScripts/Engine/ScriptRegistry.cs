// 引擎提供的脚本注册表：维护"脚本类名字符串 → 创建函数"的映射，替代 Unity 那类反射扫描。
// 引擎底层只负责查找与调度；具体注册哪些脚本由玩法侧在 Scripts/ScriptRegistration.cs 里通过
// partial 方法 RegisterAll() 完成，所以新增玩法脚本不需要修改 Engine/ 目录。
namespace GameScripts;

internal static partial class ScriptRegistry
{
    private static readonly List<string> s_names = [];
    private static readonly Dictionary<string, Func<ulong, string, IScript?>> s_factories = [];

    // 第一次访问注册表时调用玩法侧登记；若没有实现 RegisterAll，编译器会移除这次调用。
    static ScriptRegistry()
    {
        RegisterAll();
    }

    // 登记一个脚本类型：name 必须与场景 JSON 的 script.name 完全一致（区分大小写）。
    // 同名重复登记按新工厂覆盖，避免生成重复目录项。
    internal static void Register(string name, Func<ulong, string, IScript?> factory)
    {
        if (s_factories.ContainsKey(name))
        {
            s_factories[name] = factory;
            return;
        }

        s_names.Add(name);
        s_factories.Add(name, factory);
    }

    // 目录顺序即登记顺序，导出给引擎后出现在编辑器的脚本下拉框里。
    internal static int Count => s_names.Count;
    internal static string NameAt(int index) => s_names[index];

    // 未知类型返回 null，由导出层记录警告；属性 JSON 解析由玩法侧工厂函数负责。
    internal static IScript? Create(string name, ulong entity, string json)
    {
        return s_factories.TryGetValue(name, out var factory) ? factory(entity, json) : null;
    }

    // 由 Scripts/ScriptRegistration.cs 提供实现：在这里调用 Register(...) 登记用户脚本。
    private static partial void RegisterAll();
}