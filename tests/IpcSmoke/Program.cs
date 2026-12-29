using FFXIVClientStructs.FFXIV.Component.GUI;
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
foreach (var name in new[] { "ipcCleanup", "config", "context", "auto", "supplies", "totals" })
    Field(name).SetValue(plugin, name == "totals" ? RuntimeHelpers.GetUninitializedObject(Field(name).FieldType) : Activator.CreateInstance(Field(name).FieldType));
var stocks = (System.Collections.IDictionary)Field("supplies").GetValue(plugin)!;
object Supply(uint id, int status) => Activator.CreateInstance(typeof(Plugin).Assembly.GetType("CraftPivot.Supply")!, id, "Test", status, 1, 2)!;
stocks[1000001u] = Supply(1000001, 48);
stocks[2u] = Supply(2, 49);
var saves = 0;
var calls = new Dictionary<string, Delegate>();
var onThread = true;
var framework = Gate.Make(typeof(IFramework), (_, _) => onThread);
Field("pi").SetValue(plugin, Gate.Make(typeof(IDalamudPluginInterface), (method, args) =>
{
    if (method.Name == "SavePluginConfig") { saves++; return null; }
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
    Check(calls.Count == 13 && Call<int>("ApiVersion") == 1);
    Check(!Call<bool>("IsBusy"));
    Check(!Call<bool>("StartCraftingWithOptions", 0u, 1, """{"ProgressOnly":true}""") &&
        !Call<bool>("StartCraftingWithOptions", 1u, 1000, "{}") &&
        !Call<bool>("StartCraftingWithOptions", 1u, 1, "{"));
    using (var idle = JsonDocument.Parse(Call<string>("GetState")))
        Check(idle.RootElement.GetProperty("Batch").ValueKind == JsonValueKind.Null &&
              !idle.RootElement.GetProperty("Auto").GetBoolean());
    Check(!Call<bool>("SetConsumables", true, 2u, 1000001u));
    Check(Call<bool>("SetConsumables", true, 1000001u, 2u));
    Check(Call<bool>("SetDutyLimits", 0, 5));
    Check(!Call<bool>("SetDutyLimits", -1, 2) && !Call<bool>("SetDutyLimits", 1, 6));
    Field("transitioning").SetValue(plugin, true);
    Check(Call<bool>("IsBusy") && !Call<bool>("SetDutyLimits", 3, 3) &&
        !Call<bool>("SetConsumables", false, 0u, 0u));
    Field("transitioning").SetValue(plugin, false);
    var prep = Field("preparation").FieldType;
    var ctor = prep.GetConstructors(flags | BindingFlags.Public).Single();
    var preview = Activator.CreateInstance(ctor.GetParameters()[0].ParameterType, 123u, "test", 100, 100, 40, true, 8u);
    var opt = prep.GetProperty("Options", flags)!;
    var parsed = opt.PropertyType.GetMethod("Parse", BindingFlags.Static | BindingFlags.NonPublic)!
        .Invoke(null, ["""{"MaxMaterialMiracle":1,"MaxStellarSteadyHand":0,"UseAuto":true,"ProgressOnly":true}"""]);
    object Batch()
    {
        var instance = ctor.Invoke([preview, 1UL, null, null, true, 0L, 2, null]);
        opt.SetValue(instance, parsed);
        Field("preparation").SetValue(plugin, instance);
        return instance;
    }
    int Cap(string method) => (int)typeof(Plugin).GetMethod(method, flags)!.Invoke(plugin, [123u])!;
    var batch = Batch();
    for (int n = 1; n <= 2; n++)
    {
        Check(Cap("MiracleCap") == 1 && Cap("SteadyCap") == 0);
        prep.GetMethod("Enter", flags)!.Invoke(batch, null);
        typeof(Plugin).GetMethod("ConfirmCraft", flags)!.Invoke(plugin, [123u, true]);
        using var snapshot = JsonDocument.Parse(Call<string>("GetState"));
        var active = snapshot.RootElement.GetProperty("Batch");
        Check(n == 1 ? active.GetProperty("Done").GetInt32() == 1 && active.GetProperty("Total").GetInt32() == 2 &&
            active.GetProperty("UseAuto").GetBoolean() : active.ValueKind == JsonValueKind.Null);
    }
    Check(Cap("MiracleCap") == 0 && Cap("SteadyCap") == 5);
    Batch();
    Check(Call<bool>("IsBusy"));
    Check(Call<bool>("Stop") && !Call<bool>("IsBusy"));
    var gate = Field("auto").GetValue(plugin)!;
    gate.GetType().GetMethod("Start")!.Invoke(gate, [1, 0L, false]);
    using (var running = JsonDocument.Parse(Call<string>("GetState")))
        Check(running.RootElement.GetProperty("Auto").GetBoolean() &&
            running.RootElement.GetProperty("Batch").ValueKind == JsonValueKind.Null);
    Check(Call<bool>("Stop"));
    using var state = JsonDocument.Parse(Call<string>("GetState"));
    Check(!state.RootElement.GetProperty("Crafting").GetBoolean());
    var settings = state.RootElement.GetProperty("Settings");
    Check(!state.RootElement.GetProperty("IsBusy").GetBoolean() && settings.GetProperty("UseSupplies").GetBoolean() &&
        settings.GetProperty("Food").GetUInt32() == 1000001 && settings.GetProperty("Medicine").GetUInt32() == 2 &&
        settings.GetProperty("MaterialMiracle").GetInt32() == 0 && settings.GetProperty("StellarSteadyHand").GetInt32() == 5);
    Check(Call<bool>("SetConsumables", false, 0u, 0u) && Call<bool>("SetConsumables", true, 0u, 0u));
    Check(saves == 4 + 2 * i);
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
Console.WriteLine("All thirteen IPC calls passed two load/unload cycles.");

// Interruption must discard both the queued repeat and Auto, even if the same log reappears.
var messages = 0;
var warnings = 0;
Field("log").SetValue(plugin, Gate.Make(typeof(IPluginLog), (method, args) =>
{
    if (method.Name == "Warning") warnings++;
    return null;
}));
Field("chat").SetValue(plugin, Gate.Make(typeof(IChatGui), (method, args) =>
{
    if (method.Name == "PrintError") messages++;
    return null;
}));
var prepType = Field("preparation").FieldType;
Field("preparation").SetValue(plugin, RuntimeHelpers.GetUninitializedObject(prepType));
var auto = Field("auto").GetValue(plugin)!;
auto.GetType().GetMethod("Start")!.Invoke(auto, [1, 0L, false]);
typeof(Plugin).GetMethod("InterruptBatch", flags)!.Invoke(plugin, ["Cosmic mission ended or changed."]);
Check(Field("preparation").GetValue(plugin) == null && messages == 1 && warnings == 1 &&
    !(bool)auto.GetType().GetProperty("Running")!.GetValue(auto)!);
Console.WriteLine("Interrupted batch cleared, Auto stopped and chat notified.");

var walking = true;
var routes = 0;
var destination = new System.Numerics.Vector3(10, 1, 5);
Field("pi").SetValue(plugin, Gate.Make(typeof(IDalamudPluginInterface), (method, args) =>
{
    string key = (string)args![0]!;
    return Gate.Make(method.ReturnType, (call, values) =>
    {
        if (key == "MappingTheRealm.IsPathing") return walking;
        Check(key == "MappingTheRealm.PathTo" && (uint)values![0]! == 123 && destination.Equals(values[1]));
        var options = JsonSerializer.SerializeToElement(values![2]);
        foreach (var name in new[] { "UseMount", "UseFlight", "UseAetherytes", "UseAethernet", "UseWarps", "UseChocoboPorter" })
            Check(!options.GetProperty(name).GetBoolean());
        routes++;
        return Task.CompletedTask;
    });
}));
var walk = typeof(Plugin).GetMethod("WalkToMender", flags)!;
Check(walk.Invoke(plugin, [123u, destination]) == null && routes == 0);
walking = false;
Check(walk.Invoke(plugin, [123u, destination]) is Task { IsCompletedSuccessfully: true } && routes == 1);
Console.WriteLine("Mender IPC request and busy route guard passed.");

var listeners = new HashSet<(object, string, Delegate)>();
Field("starts").SetValue(plugin, Array.CreateInstance(Field("starts").FieldType.GetElementType()!, 3));
Field("lifecycle").SetValue(plugin, Gate.Make(typeof(IAddonLifecycle), (method, args) =>
{
    var key = (args![0]!, (string)args[1]!, (Delegate)args[2]!);
    Check(method.Name == "RegisterListener" ? listeners.Add(key) : listeners.Remove(key));
    return null;
}));
for (int i = 0; i < 2; i++)
{
    typeof(Plugin).GetMethod("RegisterSynthesisButtons", flags)!.Invoke(plugin, null);
    Check(listeners.Count == 14 && listeners.Count(l => l.Item2 == "Synthesis") == 2 &&
        listeners.Count(l => l.Item2 == "RecipeNote") == 5 &&
        listeners.Count(l => l.Item2 == "WKSRecipeNotebook") == 4 && listeners.Count(l => l.Item2 == "RecipeNotePraticeSetting") == 3);
    typeof(Plugin).GetMethod("RemoveSynthesisButtons", flags)!.Invoke(plugin, null);
    Check(listeners.Count == 0);
}

unsafe
{
    var matches = typeof(Plugin).GetMethod("HasStartEvent", BindingFlags.Static | BindingFlags.NonPublic)!
        .CreateDelegate<MatchesStart>();
    AtkUnitBase log = default;
    AtkComponentNode owner = default, other = default;
    AtkComponentButton button = default;
    AtkEvent click = default;
    button.OwnerNode = &owner;
    Check(!matches(&log, &button, null));
    owner.AtkResNode.AtkEventManager.Event = &click;
    click.Listener = (AtkEventListener*)&log;
    click.State.EventType = AtkEventType.ButtonClick;
    click.Node = (AtkResNode*)&owner;
    click.Param = 42;
    Check(matches(&log, &button, null) && matches(&log, &button, &click));
    var press = typeof(Plugin).GetMethod("PressNativeButton", BindingFlags.Static | BindingFlags.NonPublic)!
        .CreateDelegate<PressButton>();
    AtkEventListener.AtkEventListenerVirtualTable table = default;
    table.ReceiveEvent = &NativeClick.Receive;
    click.Listener->VirtualTable = &table;
    Check(!press(&log, &button) && NativeClick.Count == 0);
    owner.AtkResNode.NodeFlags |= NodeFlags.Enabled;
    Check(press(&log, &button) && NativeClick.Count == 1 && NativeClick.Param == 42);
    var copy = click;
    Check(matches(&log, &button, &copy));
    copy.Node = (AtkResNode*)&other;
    Check(!matches(&log, &button, &copy));
    copy.Node = click.Node;
    copy.Param++;
    Check(!matches(&log, &button, &copy));
    click.State.EventType = AtkEventType.MouseOver;
    Check(!press(&log, &button) && NativeClick.Count == 1);
    Check(!matches(&log, &button, &click));
}
Console.WriteLine("Synthesis button event filtering and listener cleanup passed.");

unsafe delegate bool PressButton(AtkUnitBase* addon, AtkComponentButton* button);
static unsafe class NativeClick
{
    internal static int Count, Param;
    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    internal static void Receive(AtkEventListener* listener, AtkEventType type, int param, AtkEvent* click, AtkEventData* data)
    {
        if (type != AtkEventType.ButtonClick || listener != click->Listener) return;
        Count++;
        Param = param;
    }
}

unsafe delegate bool MatchesStart(AtkUnitBase* addon, AtkComponentButton* button, AtkEvent* click);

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
