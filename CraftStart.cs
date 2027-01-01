using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    private Preparation? preparation;
    private int craftCount = 1;
    private BatchOptions? OptionsFor(uint id) => preparation is { } p && p.Recipe.Id == id ? p.Options : null;
    private int MiracleCap(uint id) => OptionsFor(id)?.MaxMaterialMiracle ?? config.Miracle;
    private int SteadyCap(uint id) => OptionsFor(id)?.MaxStellarSteadyHand ?? config.Steady;

    private void StopCrafting()
    {
        auto.Stop();
        CancelPreparation();
    }

    private void InterruptBatch(string reason)
    {
        if (preparation is { } p)
        {
            diagnostics?.BatchEvent(Environment.TickCount64, $"Interrupted | Mission={p.MissionId} Live={p.Live} Returning={p.Returning} Reopening={p.Reopening} Selected={context.Selection?.Id} SelectedCosmic={context.Selection?.Cosmic}");
            log.Warning($"Batch interrupted. {reason} Recipe={p.Recipe.Id} Cosmic={p.Recipe.Cosmic} " +
                $"Mission={p.MissionId} Completed={p.Done}/{p.Total} Live={p.Live} Returning={p.Returning} " +
                $"Reopening={p.Reopening} Selected={context.Selection?.Id} SelectedCosmic={context.Selection?.Cosmic}");
        }
        string message = $"Batch stopped. {reason}";
        auto.Stop(message);
        CancelPreparation(message);
        chat.PrintError($"[Craft Pivot] {message}");
    }

    private void ConfirmCraft(uint id, bool success)
    {
        if (preparation is not { Live: true } p) return;
        auto.Stop();
        if (p.Recipe.Id != id || !success)
        {
            CancelPreparation("Craft failed or changed. Batch stopped.");
            return;
        }
        diagnostics?.BatchEvent(Environment.TickCount64, $"Confirmed craft {p.Done + 1}/{p.Total}.");
        if (!p.Complete(Environment.TickCount64))
        {
            CancelPreparation($"Completed {p.Done} of {p.Total}.");
        }
    }
    private string? prepError;
    private uint prepRecipe;
    private readonly Dictionary<uint, Supply?> supplies = new();
    private readonly List<(Supply Item, int Count)> inBag = new();
    private long refreshBag;

    private Supply? LookupSupply(uint actionId)
    {
        if (actionId == 0) return null;
        if (supplies.TryGetValue(actionId, out var cached)) return cached;
        bool hq = actionId >= Supply.Hq;
        if (actionId >= 2 * Supply.Hq || !data.GetExcelSheet<Item>().TryGetRow(actionId % Supply.Hq, out var item)
            || item.ItemUICategory.RowId is not (44 or 46) || !item.ItemAction.IsValid || hq && !item.CanBeHq)
            return supplies[actionId] = null;
        var action = item.ItemAction.Value;
        int status = action.Data[0];
        if (status != (item.ItemUICategory.RowId == 46 ? 48 : 49)
            || !data.GetExcelSheet<ItemFood>().TryGetRow(action.Data[1], out var effect)
            || !effect.Params.Any(p => p.BaseParam.RowId is 11 or 70 or 71 ||
                status == 49 && p.BaseParam.RowId is 68 or 69)) return supplies[actionId] = null;
        return supplies[actionId] = new Supply(actionId, item.Name.ToString() + (hq ? " HQ" : " NQ"),
            status, action.Data[1], action.DataHQ[1]);
    }

    private void ReadBag(long now)
    {
        if (now < refreshBag) return;
        refreshBag = now + 1000;
        inBag.Clear();
        var inv = InventoryManager.Instance();
        if (inv == null) return;
        for (int i = 0; i < 4; i++)
        {
            var bag = inv->GetInventoryContainer((InventoryType)((int)InventoryType.Inventory1 + i));
            if (bag == null || !bag->IsLoaded) continue;
            for (int j = 0; j < bag->Size; j++)
            {
                var slot = bag->GetInventorySlot(j);
                if (slot == null || slot->ItemId == 0 || slot->Quantity <= 0 || slot->IsSymbolic) continue;
                uint id = slot->ItemId + ((slot->Flags & InventoryItem.ItemFlags.HighQuality) != 0 ? Supply.Hq : 0);
                if (LookupSupply(id) is not { } item) continue;
                int index = inBag.FindIndex(row => row.Item.ActionId == id);
                if (index < 0) inBag.Add((item, slot->Quantity));
                else inBag[index] = (item, inBag[index].Count + slot->Quantity);
            }
        }
        inBag.Sort((a, b) => string.Compare(a.Item.Name, b.Item.Name, StringComparison.CurrentCulture));
    }

    private bool Active(Supply? supply)
    {
        if (supply == null) return true;
        if (objects.LocalPlayer is not { } player) return false;
        foreach (var b in player.StatusList)
            if (supply.Value.Matches(b.StatusId, b.Param, b.RemainingTime)) return true;
        return false;
    }

    private bool SupplyCombo(string label, int status, ref uint choice)
    {
        var selected = LookupSupply(choice);
        string text = selected?.Name ?? "Select " + label.ToLowerInvariant();
        ImGui.SetNextItemWidth(Unit * 19);
        bool edit = false;
        bool active = selected != null && Active(selected);
        ImGui.PushStyleColor(ImGuiCol.Text, selected == null ? Muted : active ? Good : Bad);
        bool open;
        try { open = ImGui.BeginCombo(label, text); }
        finally { ImGui.PopStyleColor(); }
        if (open)
        {
            bool any = false;
            foreach (var (item, count) in inBag)
            {
                if (item.Status != status) continue;
                any = true;
                if (ImGui.Selectable($"{item.Name}   x{count}##{item.ActionId}", item.ActionId == choice))
                { choice = item.ActionId; edit = true; }
            }
            if (!any) ImGui.TextDisabled("No crafting items in your bags.");
            ImGui.EndCombo();
        }
        else if (ImGui.IsItemHovered() && selected is { } s)
        {
            int count = inBag.FirstOrDefault(x => x.Item.ActionId == s.ActionId).Count;
            string stock = count == 0 ? "Out of stock" : $"{count} in inventory";
            ImGui.SetTooltip($"{text}\n{(active ? "Active" : "Inactive")} · {stock}");
        }
        return edit;
    }

    private void PreparationControls(long now)
    {
        ImGui.BeginDisabled(preparation != null);
        bool edit = ImGui.Checkbox("Start Auto with each craft", ref config.AutoOnStart);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Applies to Start Crafting only. Runs the selected number of crafts.");
        ImGui.EndDisabled();
        float group = ImGui.CalcTextSize("Simulate").X + ImGui.GetStyle().FramePadding.X * 2
            + ImGui.GetStyle().ItemSpacing.X + ImGui.GetFrameHeight();
        Right(group);
        if (Button("Simulate")) simulationOpen = !simulationOpen;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(simulationOpen
            ? "Hide the simulator. Running simulations will continue."
            : "Show the simulator below Details. No items are spent.");
        ImGui.SameLine();
        if (ToolIcon(true)) settings = !settings;
        ImGui.BeginDisabled(preparation != null);
        edit |= ImGui.Checkbox("Use food and medicine", ref config.UseSupplies);
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("Start Crafting uses missing buffs only. Different active buffs may be replaced.");
        if (config.UseSupplies)
        {
            ReadBag(now);
            edit |= SupplyCombo("Food", 48, ref config.Food);
            edit |= SupplyCombo("Medicine", 49, ref config.Medicine);
        }
        ImGui.EndDisabled();
        if (edit) { prepError = null; pi.SavePluginConfig(config); }
        if (preparation is { } prep) ImGui.TextWrapped(prep.Message);
        else if (prepError != null && prepRecipe == CurrentRecipe) ImGui.TextWrapped(prepError);
    }

    private void CancelPreparation(string? message = null)
    {
        if (preparation is { } batch)
        {
            if (!batch.PreviewOnly) craftCount = 1;
            diagnostics?.EndBatch(Environment.TickCount64,
                $"Batch recipe #{batch.Recipe.Id} ended after {batch.Done}/{batch.Total}. {message ?? "Cancelled."}",
                batch.Done < batch.Total && message != null);
        }
        StopMaintenance();
        preparation = null;
        prepError = message;
    }

    private void RejectPreparation(string reason)
    {
        prepError = reason;
        diagnostics.EndBatch(Environment.TickCount64, reason, true);
    }

    private void BeginPreparation(Preview recipe, long now, int? count = null, TrialSettings? trial = null, BatchOptions? options = null)
    {
        if (trial == null && TrialDialog() != null) return;
        prepRecipe = recipe.Id;
        prepError = null;
        if (objects.LocalPlayer is not { } player) return;
        diagnostics.StartBatch(now, recipe.Id, recipe.Name, $"Count {count ?? (countRecipe == recipe.Id ? craftCount : 1)} | Job {player.ClassJob.RowId} | Cosmic {recipe.Cosmic} | Trial {trial != null}");
        if (!data.GetExcelSheet<Recipe>().TryGetRow(recipe.Id, out var row) ||
            row.CraftType.RowId > 7 || row.CraftType.RowId + 8 == player.ClassJob.RowId &&
            !ConditionBook.Supported(RecipeTable(row, player.Level).ConditionsFlag))
        {
            RejectPreparation("Recipe or condition unavailable. Check for a Craft Pivot update.");
            return;
        }
        var foodId = BatchOptions.Item(config.UseSupplies, config.Food, options?.FoodId, options?.FoodHq);
        var medicineId = BatchOptions.Item(config.UseSupplies, config.Medicine, options?.MedicineId, options?.MedicineHq);
        var food = foodId.HasValue ? LookupSupply(foodId.Value) : null;
        var medicine = medicineId.HasValue ? LookupSupply(medicineId.Value) : null;
        if (foodId.HasValue && food?.Status != 48 || medicineId.HasValue && medicine?.Status != 49)
        {
            RejectPreparation("Select both food and medicine first.");
            return;
        }
        int requestedCount = count ?? (countRecipe == recipe.Id ? craftCount : 1);
        if (trial == null)
        {
            int? limit = AvailableCrafts(recipe);
            if (limit == 0) { RejectPreparation("No crafts available. Check your materials."); return; }
            requestedCount = BatchCount.Clamp(requestedCount, limit);
        }
        var start = new Preparation(recipe, player.GameObjectId, food, medicine, options?.UseAuto ?? config.AutoOnStart, now, requestedCount, trial)
        {
            Options = options,
            Gear = new(config.ExtractMateria, config.RepairGear, config.RepairAtMender, config.RepairBelow),
            MissionId = recipe.Cosmic ? ActiveMissionId() : (ushort)0
        };
        if (start.TiedToMission && start.MissionId == 0)
        { RejectPreparation("No active Cosmic mission. Batch cancelled."); return; }
        uint job = row.CraftType.RowId + 8;
        if (player.ClassJob.RowId != job)
        {
            string name = data.GetExcelSheet<ClassJob>().GetRow(job).Name.ToString();
            int gearset = FindGearset(job);
            if (gearset < 0)
            {
                RejectPreparation($"Save a {name} gearset with its main tool available before starting.");
                return;
            }
            start.ChangeJob(new(job, name, gearset));
        }
        preparation = start;
        diagnostics.BatchEvent(now, $"Preparing {start.Total} craft(s) | Job {job} | Mission {start.MissionId} | Auto {start.UseAuto} | {start.Gear} | Food {food?.Name ?? "off"} | Medicine {medicine?.Name ?? "off"}");
    }

    private static int FindGearset(uint job)
    {
        var module = RaptureGearsetModule.Instance();
        if (module == null) return -1;
        foreach (ref var set in module->Entries)
        {
            if (set.ClassJob != job || (set.Flags & RaptureGearsetModule.GearsetFlag.Exists) == 0) continue;
            if (JobChange.Eligible(job, set.ClassJob, module->IsValidGearset(set.Id),
                (set.Flags & RaptureGearsetModule.GearsetFlag.MainHandMissing) != 0)) return set.Id;
        }
        return -1;
    }

    private void TickJobChange(Preparation p, JobChange change, uint current, long now)
    {
        if (context.Live || context.Selection is { } selected &&
            (selected.Id != p.Recipe.Id || selected.Cosmic != p.Recipe.Cosmic))
        { CancelPreparation("Recipe changed. Job switch cancelled."); return; }
        if (conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.InCombat])
        { CancelPreparation("Cannot switch jobs here."); return; }
        if (conditions[ConditionFlag.ExecutingCraftingAction] || conditions[ConditionFlag.PreparingToCraft]) return;
        if (change.Confirmed(current, now))
        {
            diagnostics.BatchEvent(now, $"Confirmed job {current} ({change.Name})");
            p.JobReady(now, context.Selection == null);
            return;
        }
        if (change.Sent) return;
        if (p.Reopening)
        {
            if (now < p.ResumeAt || conditions[ConditionFlag.Crafting]) return;
        }
        else
        {
            if (ReadSelection() != p.Recipe)
            { CancelPreparation("Recipe changed. Job switch cancelled."); return; }
            var dialog = TrialDialog();
            if (dialog != null)
            {
                if (p.Trial == null || ReadTrialSettings(dialog) != p.Trial)
                { CancelPreparation("Trial settings changed. Start cancelled."); return; }
                if (!p.RefreshTrial) { p.RefreshTrial = true; dialog->Close(true); }
                return;
            }
            if (p.Trial != null && !p.RefreshTrial)
            { CancelPreparation("Trial cancelled."); return; }
            var addon = (AtkUnitBase*)gui.GetAddonByName(p.Recipe.Cosmic ? "WKSRecipeNotebook" : "RecipeNote").Address;
            if (addon == null || !addon->IsReady || !addon->IsVisible || addon->NumBlockingAddons > 0) return;
            if (!p.PreviewOnly && p.Trial == null) CheckMaterials(p, addon, now, true, out _, out _);
            if (conditions[ConditionFlag.Crafting])
            {
                p.LeaveStance(now);
                AtkValue close = new() { Type = AtkValueType.Int, Int = -1 };
                addon->FireCallback(1, &close, true);
                return;
            }
        }
        var am = ActionManager.Instance();
        if (am == null || am->AnimationLock > 0 || am->ActionQueued || am->CastActionId != 0) return;
        var module = RaptureGearsetModule.Instance();
        if (module == null || FindGearset(change.Target) != change.Gearset)
        { CancelPreparation($"Check your saved {change.Name} gearset."); return; }
        diagnostics.BatchEvent(now, $"Switch job {current} to {change.Target} ({change.Name}) | Gearset index {change.Gearset}");
        change.Requested(now);
        if (module->EquipGearset(change.Gearset) < 0)
            CancelPreparation($"Could not equip your {change.Name} gearset.");
    }

    private string? MaterialShortage(Preparation p)
    {
        var inv = InventoryManager.Instance();
        if (inv == null || !data.GetExcelSheet<Recipe>().TryGetRow(p.Recipe.Id, out var recipe)) return null;
        for (int i = 0; i < recipe.Ingredient.Count; i++)
        {
            int need = recipe.AmountIngredient[i];
            uint id = recipe.Ingredient[i].RowId;
            if (need <= 0 || id == 0) continue;
            int have = inv->GetInventoryItemCount(id) + inv->GetInventoryItemCount(id, true);
            if (have < need)
                return $"Insufficient {recipe.Ingredient[i].Value.Name.ExtractText()} (have {have}, need {need}).";
        }
        return null;
    }

    private void WaitForStart(Preparation p, long now, string reason)
    {
        if (p.BlockedStart(now, reason, MaterialShortage(p)) == PrepAction.Stop)
            InterruptBatch($"{p.Message} Completed {p.Done} of {p.Total}.");
    }

    private bool CheckMaterials(Preparation p, AtkUnitBase* addon, long now, bool captureOnly, out int craftsmanship, out int control)
    {
        craftsmanship = control = 0;
        var note = RecipeNote.Instance();
        var list = note == null ? null : note->RecipeList;
        if (list == null || list->Recipes == null || list->SelectedIndex >= list->RecipeCount) return false;
        var entry = list->SelectedRecipe;
        if (entry == null || entry->RecipeId != p.Recipe.Id) return false;
        Span<byte> hq = stackalloc byte[entry->Ingredients.Length];
        Span<bool> filling = stackalloc bool[hq.Length];
        filling.Clear();
        int slot = -1, selected = 0;
        bool useHq = false;
        for (int i = 0; i < hq.Length; i++)
        {
            ref var ingredient = ref entry->Ingredients[i];
            hq[i] = ingredient.HQCount;
            int count = ingredient.NQCount + ingredient.HQCount;
            if (ingredient.Amount == 0 || count == ingredient.Amount) continue;
            if (captureOnly || p.Refreshing(now)) return false;
            var inv = InventoryManager.Instance();
            uint id = ingredient.ItemId;
            if (inv == null || id == 0) return false;
            int target = Preparation.RequiredHq(ingredient.Amount, ingredient.NQCount, ingredient.HQCount,
                inv->GetInventoryItemCount(id), inv->GetInventoryItemCount(id, true));
            if (target < 0)
            {
                if (p.Done > 0) WaitForStart(p, now, "Recipe ingredients are not fully assigned.");
                else CancelPreparation(MaterialShortage(p) ?? "Assign all recipe ingredients before starting.");
                return false;
            }
            hq[i] = (byte)target;
            filling[i] = true;
            if (slot >= 0) continue;
            slot = i;
            selected = count;
            useHq = ingredient.NQCount == ingredient.Amount - target;
        }
        if (slot >= 0)
        {
            if (!p.PlanIngredients(hq, filling))
            {
                CancelPreparation("HQ materials changed. Check the recipe before restarting.");
                return false;
            }
            // Never resend an increment until the previous selection is visible.
            if (!p.RequestIngredient(slot, selected, now))
            {
                if (p.IngredientTimedOut(now)) CancelPreparation("Ingredient selection was not confirmed. Check your materials.");
                return false;
            }
            journal.Write(CraftLevel.Debug, $"Recipe #{p.Recipe.Id} selecting {(useHq ? "HQ" : "NQ")} ingredient in slot {slot + 1}, {selected} already assigned.");
            if (p.Recipe.Cosmic)
            {
                if (!PressNativeButton(addon, addon->GetComponentButtonById(useHq ? 40u : 39u)))
                    CancelPreparation("Could not select Cosmic materials. Assign them in the crafting log.");
            }
            else
            {
                var logWindow = (AddonRecipeNote*)addon;
                var row = slot < logWindow->Ingredients.Length ? logWindow->Ingredients[slot] : default;
                var picker = row.Component == null ? null : row.Component->GetNodeById(7);
                if ((useHq ? row.QuantityIncrementButtonHq : row.QuantityIncrementButtonNq) == null ||
                    picker != null && picker->IsVisible())
                {
                    CancelPreparation("Select this ingredient manually in the crafting log.");
                    return false;
                }
                AtkValue* args = stackalloc AtkValue[3];
                args[0] = new() { Type = AtkValueType.Int, Int = 6 };
                args[1] = new() { Type = AtkValueType.UInt, UInt = (uint)slot | (useHq ? 0x10000u : 0u) };
                args[2] = new() { Type = AtkValueType.Int, Int = 0 };
                addon->FireCallback(3, args, false);
            }
            return false;
        }
        if (!p.SameMix(hq))
        {
            if (!captureOnly && !p.Refreshing(now)) CancelPreparation("HQ materials changed. Check the recipe before restarting.");
            return false;
        }
        craftsmanship = entry->RequiredCraftsmanship;
        control = entry->RequiredControl;
        return true;
    }

    private void TickPreparation(long now, State? liveState)
    {
        if (preparation is not { } p) return;
        if (!p.Live && maintenance == null) diagnostics.BatchStatus(now, p.Message);
        if (p.TiedToMission && p.MissionLost(ActiveMissionId()))
        { InterruptBatch("Cosmic mission ended or changed."); return; }
        if (maintenance != null)
        {
            TickMaintenance(p, now);
            return;
        }
        if (objects.LocalPlayer is not { } player || player.GameObjectId != p.Character || !p.Live && p.Expired(now))
        { CancelPreparation(p.Switch is { } pending ? $"Could not confirm {pending.Name}. Check your gearset and job restrictions."
            : p.RequestedTrialDialog && !p.TrialDialogSeen ? "Trial settings did not open. Check the recipe and job."
            : "Start timed out or character changed. Check buffs and item cooldowns."); return; }
        switch (p.CheckRecipe(context.Selection, context.Live, now))
        {
            case RecipeCheck.Wait:
                return;
            case RecipeCheck.Changed:
                InterruptBatch("A different recipe or crafting log was selected.");
                return;
            case RecipeCheck.Missing:
                InterruptBatch("The crafting log did not restore the selected recipe.");
                return;
        }
        if (p.Switch is { } change)
        {
            TickJobChange(p, change, player.ClassJob.RowId, now);
            return;
        }
        if (p.Live)
        {
            if (!context.Live || recipeId != p.Recipe.Id || liveState == null)
                InterruptBatch("Synthesis disappeared before a confirmed finish.");
            return;
        }
        if (p.Reopening)
        {
            if (context.Live) { CancelPreparation("Unexpected synthesis. Batch stopped."); return; }
            if (now < p.ResumeAt || conditions[ConditionFlag.Crafting] || conditions[ConditionFlag.BetweenAreas]) return;
            if (context.Selection == null)
            {
                var agent = AgentRecipeNote.Instance();
                if (!p.OpenRequested && agent != null)
                {
                    p.OpenRequested = true;
                    agent->OpenRecipeByRecipeId(p.Recipe.Id);
                }
                return;
            }
            p.Reopened(now);
        }
        if (p.PreviewOnly)
        {
            if (context.Live || player.ClassJob.RowId != p.TrialPreviewJob ||
                context.Selection != p.Recipe || ReadSelection() != p.Recipe)
            { CancelPreparation("Recipe or job changed. Trial cancelled."); return; }
            if (TrialDialog() != null) { diagnostics.EndBatch(now, "Trial dialog ready.", false); preparation = null; return; }
            OpenNextTrial(p, now);
            return;
        }
        if (p.Returning)
        {
            if (liveState != null)
            { CancelPreparation("Recipe or craft changed. Batch stopped."); return; }
            if (now < p.ResumeAt || context.Live || context.Selection == null) return;
            p.Ready();
        }
        if (p.Starting)
        {
            if (liveState is not { } s) return;
            if (recipeId != p.Recipe.Id || s.Step != 1) { CancelPreparation("Unexpected synthesis. Batch stopped."); return; }
            p.Enter();
            if (p.UseAuto) auto.Start(1, now);
            return;
        }
        if (context.Live || context.Selection is { } current && (current.Id != p.Recipe.Id || current.Cosmic != p.Recipe.Cosmic))
        { CancelPreparation("Recipe changed. Start cancelled."); return; }
        bool fed = Active(p.Food), medicated = Active(p.Medicine);
        var consumed = p.ConfirmItem(fed, medicated, now);
        if (consumed is PrepAction.Food or PrepAction.Medicine)
        {
            diagnostics.BatchEvent(now, $"{consumed} buff confirmed.");
            activity.Consumed((int)p.Recipe.Id, consumed == PrepAction.Food);
            refreshBag = 0;
        }
        if (p.WaitForItem(now) || context.Selection == null && p.Refreshing(now)) return;
        if (context.Selection is not { } selected)
        { CancelPreparation("Recipe changed. Start cancelled."); return; }
        if (!data.GetExcelSheet<Recipe>().TryGetRow(selected.Id, out var recipe) || recipe.CraftType.RowId + 8 != player.ClassJob.RowId)
        { CancelPreparation("Crafting job changed. Start cancelled."); return; }
        if (!ConditionBook.Supported(RecipeTable(recipe, player.Level).ConditionsFlag))
        { CancelPreparation("Unsupported crafting condition. Start cancelled."); return; }
        if (p.Trial != null)
        {
            TickTrial(p, now, fed, medicated);
            return;
        }
        if (TrialDialog() != null) { CancelPreparation("Trial settings opened. Start cancelled."); return; }
        var addon = (AtkUnitBase*)gui.GetAddonByName(selected.Cosmic ? "WKSRecipeNotebook" : "RecipeNote").Address;
        if (addon == null || !addon->IsVisible || !addon->IsReady || addon->NumBlockingAddons > 0) return;
        if (!CheckMaterials(p, addon, now, false, out var craftsmanship, out var control)) return;
        var inv = InventoryManager.Instance();
        var am = ActionManager.Instance();
        if (inv == null || am == null || am->AnimationLock > 0 || am->ActionQueued || am->CastActionId != 0
            || conditions[ConditionFlag.ExecutingCraftingAction] || conditions[ConditionFlag.BetweenAreas]) return;
        bool Stock(Supply? item) => item is not { } i || inv->GetInventoryItemCount(i.Id, i.HighQuality) > 0;
        if (!GearReady(p, now, addon)) return;
        var next = p.Next(now, fed, medicated, Stock(p.Food), Stock(p.Medicine));
        if (next == PrepAction.Stop) { CancelPreparation(p.Message); return; }
        if (next == PrepAction.Wait) return;
        // Losing a stat buff can itself disable Synthesize. Reapply the batch's
        // original selections before testing the button, then reread the recipe.
        if (next is PrepAction.Food or PrepAction.Medicine && p.NeedsRefresh(fed, medicated))
        {
            UseSupply(p, now, next, addon, am);
            return;
        }
        var button = SynthesizeButton(addon, selected.Cosmic);
        if (next != PrepAction.Start && p.Refreshing(now) && (button == null || !button->IsEnabled)) return;
        if (next == PrepAction.Start && (button == null || !button->IsEnabled))
        {
            var ps = PlayerState.Instance();
            string reason = button == null ? "Synthesize button is missing."
                : ps != null && ps->Attributes[70] < craftsmanship ? $"Craftsmanship is below {craftsmanship}."
                : ps != null && ps->Attributes[71] < control ? $"Control is below {control}."
                : "Synthesize is disabled. Check recipe requirements and inventory space.";
            WaitForStart(p, now, reason);
            return;
        }
        if (button == null) { CancelPreparation("Synthesize button unavailable."); return; }
        if (!button->IsEnabled)
        {
            var ps = PlayerState.Instance();
            if (ps == null || (ps->Attributes[70] >= craftsmanship && ps->Attributes[71] >= control))
            { CancelPreparation("Synthesize is unavailable. Check your materials."); return; }
        }
        if (next == PrepAction.Start)
        {
            diagnostics.BatchEvent(now, $"Request synthesis {p.Done + 1}/{p.Total} | Food ready {fed} | Medicine ready {medicated}");
            p.Sent(next, now);
            AtkValue callback = new() { Type = AtkValueType.Int, Int = selected.Cosmic ? 6 : 8 };
            addon->FireCallback(1, &callback, true);
            return;
        }
        UseSupply(p, now, next, addon, am);
    }

    private void UseSupply(Preparation p, long now, PrepAction next, AtkUnitBase* addon, ActionManager* am)
    {
        var supply = (next == PrepAction.Food ? p.Food : p.Medicine)!.Value;
        bool unavailable = am->GetActionStatus(ActionType.Item, supply.ActionId) != 0;
        if (conditions[ConditionFlag.Crafting] && (p.Done > 0 || unavailable))
        {
            p.LeaveStance(now);
            AtkValue close = new() { Type = AtkValueType.Int, Int = -1 };
            addon->FireCallback(1, &close, true);
            return;
        }
        if (unavailable)
        {
            if (am->IsRecastTimerActive(ActionType.Item, supply.ActionId))
                p.WaitForCooldown(next, am->GetRecastTime(ActionType.Item, supply.ActionId)
                    - am->GetRecastTimeElapsed(ActionType.Item, supply.ActionId), now);
            return;
        }
        if (config.AutoRaphael && requested == p.Recipe.Id)
        {
            generationCancel?.Cancel();
            macro = null;
            requested = 0;
        }
        p.Sent(next, now);
        // Use the observed status as confirmation even if the client queued the request.
        // Never resend an unconfirmed consumable.
        bool accepted = am->UseAction(ActionType.Item, supply.ActionId, extraParam: 65535);
        diagnostics.BatchEvent(now, $"Requested {next} {supply.Name} | UseAction returned {accepted}");
        if (!accepted)
            log.Debug("Item request returned false. Waiting for the buff before starting synthesis.");
    }
}
