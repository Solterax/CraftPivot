using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using CraftPivot;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

// Exercise the built assembly with in-memory Dalamud call gates, without touching game state.
var plugin = RuntimeHelpers.GetUninitializedObject(typeof(Plugin));
var flags = BindingFlags.Instance | BindingFlags.NonPublic;
FieldInfo Field(string name) => typeof(Plugin).GetField(name, flags)!;
foreach (var name in new[] { "ipcCleanup", "config", "context", "auto", "totals" })
    Field(name).SetValue(plugin, name == "totals" ? RuntimeHelpers.GetUninitializedObject(Field(name).FieldType) : Activator.CreateInstance(Field(name).FieldType));
var calls = new Dictionary<string, Delegate>();
var onThread = true;
var framework = Gate.Make(typeof(IFramework), (_, _) => onThread);
Field("pi").SetValue(plugin, Gate.Make(typeof(IDalamudPluginInterface), (method, args) =>
{
    string key = (string)args![0]!;
    return Gate.Make(method.ReturnType, (call, values) =>
    {
        if (call.Name == "RegisterFunc") calls.Add(key, (Delegate)values![0]!);
        else if (call.Name == "UnregisterFunc") calls.Remove(key);
        else throw new Exception(call.Name);
        return null;
    });
}));
void Check(bool ok) { if (!ok) throw new Exception("IPC check failed"); }
T Call<T>(string name, params object[] args) => (T)calls["CraftPivot.V1." + name].DynamicInvoke(args)!;
for (var i = 0; i < 2; i++)
{
    typeof(Plugin).GetMethod("RegisterIpc", flags)!.Invoke(plugin, [framework]);
    Check(calls.Count == 9 && Call<int>("ApiVersion") == 1);
    using var state = JsonDocument.Parse(Call<string>("GetState"));
    Check(!state.RootElement.GetProperty("Crafting").GetBoolean());
    using var sim = JsonDocument.Parse(Call<string>("GetSimulation"));
    Check(!sim.RootElement.GetProperty("Running").GetBoolean());
    foreach (var name in new[] { "StartCrafting", "UseNextStep", "StartAuto", "StartSimulation" })
        Check(!Call<bool>(name, 37526u, 1) && !Call<bool>(name, 0u, -1));
    Check(!Call<bool>("CancelSimulation") && Call<bool>("Stop"));
    onThread = false;
    try { Call<bool>("Stop"); throw new Exception("Thread check missing"); }
    catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException) { }
    onThread = true;
    typeof(Plugin).GetMethod("UnregisterIpc", flags)!.Invoke(plugin, null);
    Check(calls.Count == 0);
}
Console.WriteLine("All nine IPC calls passed two load/unload cycles.");

public class Gate : DispatchProxy
{
    private Func<MethodInfo, object?[]?, object?> handler = null!;
    public static object Make(Type type, Func<MethodInfo, object?[]?, object?> handler)
    {
        var gate = (Gate)Create(type, typeof(Gate));
        gate.handler = handler;
        return gate;
    }
    protected override object? Invoke(MethodInfo? method, object?[]? args) => handler(method!, args);
}
