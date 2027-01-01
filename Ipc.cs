using Dalamud.Plugin.Services;
using System.Text.Json;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    private sealed record CraftResult(long Sequence, uint RecipeId, bool Success, int Quality, int MaxQuality, int Step);
    private CraftResult? lastResult;
    private bool resultRecorded;
    private readonly Stack<Action> ipcCleanup = new();

    private bool IpcBusy => preparation != null || maintenance != null || context.Live ||
        transitioning || auto.Running || Simulating;

    private bool SetConsumables(bool enabled, uint food, uint medicine)
    {
        if (IpcBusy) return false;
        // Zero retains the current selection so callers can toggle without replacing item IDs.
        if (food == 0) food = config.Food;
        if (medicine == 0) medicine = config.Medicine;
        if ((enabled || food != 0) && LookupSupply(food)?.Status != 48 ||
            (enabled || medicine != 0) && LookupSupply(medicine)?.Status != 49) return false;
        if ((config.UseSupplies, config.Food, config.Medicine) == (enabled, food, medicine)) return true;
        (config.UseSupplies, config.Food, config.Medicine) = (enabled, food, medicine);
        pi.SavePluginConfig(config);
        prepError = null;
        return true;
    }

    private bool SetDutyLimits(int miracle, int steady)
    {
        if (IpcBusy || miracle is < 0 or > 5 || steady is < 0 or > 5) return false;
        if ((config.Miracle, config.Steady) == (miracle, steady)) return true;
        (config.Miracle, config.Steady) = (miracle, steady);
        pi.SavePluginConfig(config);
        return true;
    }

    private void RegisterIpc(IFramework framework)
    {
        const string prefix = "CraftPivot.V1.";
        void CheckThread()
        {
            if (!framework.IsInFrameworkUpdateThread)
                throw new InvalidOperationException("Call Craft Pivot on the Dalamud framework thread.");
        }
        void Query<T>(string name, Func<T> read)
        {
            var gate = pi.GetIpcProvider<T>(prefix + name);
            gate.RegisterFunc(() => { CheckThread(); return read(); });
            ipcCleanup.Push(gate.UnregisterFunc);
        }
        void Command(string name, Func<uint, int, bool> run)
        {
            var gate = pi.GetIpcProvider<uint, int, bool>(prefix + name);
            gate.RegisterFunc((id, arg) => { CheckThread(); return run(id, arg); });
            ipcCleanup.Push(gate.UnregisterFunc);
        }
        bool Selected(uint id) => id != 0 && !context.Live && !transitioning && preparation == null &&
            !auto.Running && context.Selection?.Id == id && ReadSelection()?.Id == id;
        bool Current(uint id, int step) => id != 0 && step > 0 && context.Live && !transitioning && !auto.Running &&
            recipeId == id && snapshot is { } craft && craft.S.Step == step && Read() == craft;

        bool Start(uint id, int count, BatchOptions? options)
        {
            if (count is < 1 or > 999 || !Selected(id) || context.Selection is not { } recipe) return false;
            BeginPreparation(recipe, Environment.TickCount64, count, options: options);
            return preparation != null;
        }

        try
        {
            Query("ApiVersion", () => 1);
            Query("GetState", IpcState);
            Query("IsBusy", () => IpcBusy);
            var suppliesGate = pi.GetIpcProvider<bool, uint, uint, bool>(prefix + "SetConsumables");
            suppliesGate.RegisterFunc((enabled, food, medicine) =>
            {
                CheckThread();
                return SetConsumables(enabled, food, medicine);
            });
            ipcCleanup.Push(suppliesGate.UnregisterFunc);
            var dutyGate = pi.GetIpcProvider<int, int, bool>(prefix + "SetDutyLimits");
            dutyGate.RegisterFunc((miracle, steady) =>
            {
                CheckThread();
                return SetDutyLimits(miracle, steady);
            });
            ipcCleanup.Push(dutyGate.UnregisterFunc);
            Query("GetSimulation", IpcSimulation);
            Command("StartCrafting", (id, count) => Start(id, count, null));
            var batchGate = pi.GetIpcProvider<uint, int, string, bool>(prefix + "StartCraftingWithOptions");
            batchGate.RegisterFunc((id, count, json) =>
            {
                CheckThread();
                return BatchOptions.Parse(json) is { } options && Start(id, count, options);
            });
            ipcCleanup.Push(batchGate.UnregisterFunc);
            Command("StartAuto", (id, step) =>
            {
                if (!Current(id, step)) return false;
                auto.Start(step, Environment.TickCount64);
                return true;
            });
            Command("UseNextStep", (id, step) =>
            {
                if (!Current(id, step)) return false;
                UseNextStep(Environment.TickCount64);
                return auto.Waiting;
            });
            Query("Stop", () => { StopCrafting(); return true; });
            Command("StartSimulation", (id, count) =>
            {
                if (count is < 1 or > Simulation.MaxCount || Simulating || !Selected(id)) return false;
                StartSimulation(count, fresh: true);
                return simulationError == null;
            });
            Query("CancelSimulation", () =>
            {
                if (!Simulating || simulationCancel == null) return false;
                simulationCancel.Cancel();
                return true;
            });
        }
        catch
        {
            UnregisterIpc();
            throw;
        }
    }

    private void UnregisterIpc()
    {
        while (ipcCleanup.TryPop(out var remove))
        {
            try { remove(); }
            catch (Exception e) { log.Error(e, "Removing Craft Pivot IPC provider"); }
        }
    }

    private string IpcState()
    {
        var id = CurrentRecipe;
        var craft = context.Live && !transitioning && !resultRecorded ? snapshot : null;
        var plan = craft != null && pending is { IsCompletedSuccessfully: true } ? pending.Result : null;
        var move = plan?.Moves.FirstOrDefault() ?? Move.None;
        var usable = mission.Usable(id, MiracleCap(id), SteadyCap(id), MissionAttempts(id));
        return JsonSerializer.Serialize(new
        {
            IsBusy = IpcBusy,
            Settings = new { config.UseSupplies, config.Food, config.Medicine,
                MaterialMiracle = config.Miracle, StellarSteadyHand = config.Steady },
            RecipeId = id, Crafting = context.Live, Transitioning = transitioning,
            Step = craft?.S.Step ?? 0, Condition = craft?.S.Condition.ToString(),
            Progress = craft?.S.P, Goal = craft?.R.Goal, Quality = craft?.S.Q, Target = craft?.R.Target,
            Durability = craft?.S.D, Cp = craft?.S.Cp,
            Solving = pending is { IsCompleted: false }, Auto = auto.Continuous, Waiting = auto.Waiting,
            NextAction = move == Move.None || auto.Waiting ? null : Solver.Name(move),
            Message = auto.Message.Length > 0 ? auto.Message : preparation?.Message ??
                (craft != null ? pending?.IsFaulted == true ? "Solver error" :
                pending is { IsCompletedSuccessfully: true, Result: null } ? "No reliable finish found" : "" : prepError),
            Batch = preparation is { } p ? new { RecipeId = p.Recipe.Id, p.Done, p.Total, p.UseAuto } : null,
            Duty = new
            {
                mission.MainRecipe, Reserved = mission.Reserves(id) && (mission.Miracle > 0 || mission.Steady > 0),
                MaterialMiracle = craft?.S.Miracles ?? usable.Miracles,
                StellarSteadyHand = craft?.S.Charges ?? usable.Steady
            },
            LastResult = lastResult
        });
    }

    private string IpcSimulation()
    {
        var task = simulationTask;
        var running = task is { IsCompleted: false };
        var t = Volatile.Read(ref totals);
        return JsonSerializer.Serialize(new
        {
            RecipeId = simulated?.Recipe.Id, Requested = simulated?.Count, Running = running,
            Cancelled = task?.IsCanceled == true, Error = simulationError ?? task?.Exception?.GetBaseException().Message,
            t.Done, t.Success, t.Target, t.Max, t.Steps, Delineations = t.Items, t.Miracles, t.Steady,
            t.Blocked, t.Limited, t.BelowMinimum,
            AverageQuality = t.Done > 0 ? (double?)t.Quality / t.Done : null,
            QualityPerAttempt = t.Done > 0 ? (double?)t.Passed / t.Done : null,
            ExpectedHqPercent = simulated?.Recipe.Stats.HqCap > 0 && t.Done > 0 ? (double?)t.Chance / t.Done : null
        });
    }
}
