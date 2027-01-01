using System.Numerics;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    private enum Phase { Leave, Walk, Interact, Repair, ConfirmRepair, Extract, ConfirmExtract, Verify, Close }
    private sealed class Maintenance(GearAction action, uint zone, uint job, long now)
    {
        internal readonly GearAction Action = action;
        internal readonly uint Zone = zone, Job = job;
        internal Phase Phase;
        internal Phase? LoggedPhase;
        internal (bool Self, AgentRepair.ItemFilter Filter)? LastRepair;
        internal long Deadline = now + 15000, Next = now + 600;
        internal Task? Route;
        internal ulong Mender;
        internal int Menu = -1;
        internal uint Window;
        internal readonly ExtractionPass Extraction = new();
        internal string Timeout = "Could not leave crafting stance.";
        internal void Wait(Phase phase, long time, string error, int seconds = 12)
        {
            Phase = phase;
            Next = time + 350;
            Deadline = time + seconds * 1000;
            Timeout = error;
        }
    }

    private Maintenance? maintenance;

    private void StopMaintenance()
    {
        var route = maintenance?.Route;
        maintenance = null;
        if (route is not { IsCompleted: false }) return;
        try { pi.GetIpcSubscriber<object>("MappingTheRealm.Stop").InvokeAction(); }
        catch (Exception e) { log.Warning(e, "Could not stop the mender route"); }
    }

    private bool GearFailure(string reason)
    {
        if (maintenance is { } m)
        {
            diagnostics.BatchEvent(Environment.TickCount64, $"Maintenance stopped | Phase={m.Phase} Action={m.Action} Slot={m.Extraction.Slot} Item={m.Extraction.Item} Attempts={m.Extraction.Attempts} Extracted={m.Extraction.Completed}");
            log.Warning($"Gear maintenance stopped. {reason} Phase={m.Phase} Action={m.Action} " +
                $"Slot={m.Extraction.Slot} Item={m.Extraction.Item} Attempts={m.Extraction.Attempts} Extracted={m.Extraction.Completed}");
        }
        var message = $"Crafting stopped. {reason}";
        auto.Stop(message);
        CancelPreparation(message);
        chat.PrintError($"[Craft Pivot] {message}");
        return false;
    }

    private AtkUnitBase* VisibleWindow(string name)
    {
        var window = (AtkUnitBase*)gui.GetAddonByName(name).Address;
        return window != null && window->IsVisible && window->IsReady ? window : null;
    }

    private bool GearReady(Preparation p, long now, AtkUnitBase* logWindow, AtkUnitBase* trial = null)
    {
        var inv = InventoryManager.Instance();
        var equipped = inv->GetInventoryContainer(InventoryType.EquippedItems);
        if (equipped == null || !equipped->IsLoaded || equipped->Size < 13 || equipped->Items == null ||
            equipped->Items[0].ItemId == 0) return GearFailure("Equipped gear is unavailable. Check your main tool.");
        int lowest = int.MaxValue;
        bool bonded = false;
        string name = "";
        List<(uint Resource, string Name)>? repairs = null;
        var sheet = data.GetExcelSheet<Item>();
        for (int i = 0; i < 13; i++)
        {
            var slot = equipped->Items + i;
            if (i == 5 || slot->ItemId == 0) continue;
            if (!sheet.TryGetRow(slot->ItemId, out var item)) return GearFailure("Cannot read equipped gear.");
            bonded |= slot->SpiritbondOrCollectability >= 10000;
            if (item.ItemRepair.RowId == 0) continue;
            if (p.Gear.Check(slot->Condition, false) == GearAction.SelfRepair)
            {
                var state = PlayerState.Instance();
                int required = Math.Max(1, item.LevelEquip - 10);
                if (item.ClassJobRepair.RowId == 0) return GearFailure($"{item.Name} cannot be self-repaired.");
                if (state == null ||
                    state->GetClassJobLevel((int)item.ClassJobRepair.RowId) < required)
                    return GearFailure($"{item.Name} requires {item.ClassJobRepair.Value.Name} level {required} for self-repair.");
                (repairs ??= new()).Add((item.ItemRepair.RowId, item.Name.ToString()));
            }
            if (slot->Condition >= lowest) continue;
            lowest = slot->Condition;
            if (p.Gear.Check(lowest, false) != GearAction.Ready) name = item.Name.ToString();
        }
        var action = p.Gear.Check(lowest, bonded);
        if (action == GearAction.Ready) return true;
        diagnostics.BatchStatus(now, $"Gear {action} | Lowest {lowest / 300f:0.##}% {name} | Threshold {p.Gear.Minimum}% | Fully bonded item {bonded}");
        if (action == GearAction.Stop) return GearFailure($"{name} is broken. Enable repairs or repair it manually.");
        if (action == GearAction.Extract && inv->GetEmptySlotsInBag() == 0)
            return GearFailure("Free an inventory slot for materia.");
        if (repairs != null)
        {
            var stock = data.GetExcelSheet<ItemRepairResource>().Where(r => r.Item.RowId != 0)
                .Select(r => (r.RowId, Count: inv->GetInventoryItemCount(r.Item.RowId))).ToArray();
            if (GearPolicy.MissingMatter(repairs, stock) is { } piece)
                return GearFailure($"Not enough suitable dark matter for {piece}.");
        }
        if (trial != null)
        {
            p.RefreshTrialAfterSupplies();
            trial->Close(true);
            return false;
        }
        if (logWindow == null || !logWindow->IsReady || !logWindow->IsVisible || logWindow->NumBlockingAddons > 0) return false;
        if (VisibleWindow("Repair") != null || VisibleWindow("Materialize") != null || VisibleWindow("SelectYesno") != null)
            return GearFailure("Close the current repair, extraction or confirmation window.");
        maintenance = new(action, clientState.TerritoryType, objects.LocalPlayer!.ClassJob.RowId, now);
        p.LeaveStance(now);
        p.Maintaining(now, action == GearAction.Extract ? "Extracting materia..." : $"Repairing gear. {name} at {lowest / 300f:0.##}%.");
        AtkValue close = new() { Type = AtkValueType.Int, Int = -1 };
        logWindow->FireCallback(1, &close, true);
        return false;
    }

    private void SelectExtraction(Maintenance m, InventoryManager* inv, AtkUnitBase* window, AgentMaterialize* materia, long now)
    {
        var pass = m.Extraction;
        if (window == null || materia == null || materia->ItemArraySorted == null ||
            window->NumBlockingAddons != 0 || VisibleWindow("MaterializeDialog") != null ||
            conditions[ConditionFlag.Occupied39]) return;
        if (inv->GetEmptySlotsInBag() == 0) { GearFailure("No room for more materia."); return; }
        for (int i = 0; i < Math.Min(materia->ItemCount, 140); i++)
        {
            var entry = materia->ItemArraySorted[i];
            var item = entry == null ? null : entry->Item;
            if (item == null || item->Container != InventoryType.EquippedItems || item->Slot is < 0 or >= 13 ||
                item->SpiritbondOrCollectability < 10000) continue;
            // Rows reorder after each extraction. Never reuse a previous list index.
            var equipped = inv->GetInventorySlot(InventoryType.EquippedItems, item->Slot);
            if (equipped == null || equipped->ItemId == 0 || equipped->ItemId != item->ItemId ||
                equipped->SpiritbondOrCollectability < 10000) continue;
            if (pass.Attempts > 0 && (pass.Slot != item->Slot || pass.Item != item->ItemId)) continue;
            pass.Select(item->Slot, item->ItemId, now);
            m.Window = window->Id;
            AtkValue* select = stackalloc AtkValue[2];
            select[0] = new() { Type = AtkValueType.Int, Int = 2 };
            select[1] = new() { Type = AtkValueType.UInt, UInt = (uint)i };
            diagnostics.BatchEvent(now, $"Extracting materia. Slot={pass.Slot} Item={pass.Item} Row={i} Attempt={pass.Attempts}");
            m.Wait(Phase.ConfirmExtract, now, "Could not confirm extraction from equipped gear.");
            window->FireCallback(2, select);
            return;
        }
    }

    private void TickMaintenance(Preparation p, long now)
    {
        var m = maintenance!;
        if (m.LoggedPhase != m.Phase)
        {
            m.LoggedPhase = m.Phase;
            diagnostics.BatchEvent(now, $"Maintenance {m.Action} | Phase {m.Phase}");
        }
        var player = objects.LocalPlayer;
        if (context.Live || player == null || player.GameObjectId != p.Character || player.ClassJob.RowId != m.Job || clientState.TerritoryType != m.Zone ||
            conditions[ConditionFlag.BetweenAreas] || conditions[ConditionFlag.InCombat] || conditions[ConditionFlag.Unconscious] ||
            context.Selection is { } current && (current.Id != p.Recipe.Id || current.Cosmic != p.Recipe.Cosmic))
        { GearFailure("Job, location, recipe or crafting state changed during gear maintenance."); return; }
        if (now >= m.Deadline) { GearFailure(m.Timeout); return; }
        if (now < m.Next) return;
        var inv = InventoryManager.Instance();
        var am = ActionManager.Instance();
        if (inv == null || am == null || am->AnimationLock > 0 || am->CastActionId != 0 || conditions[ConditionFlag.Crafting]) return;
        bool extract = m.Action == GearAction.Extract, npc = m.Action == GearAction.Mender;
        var window = VisibleWindow(extract ? "Materialize" : "Repair");
        var repair = AgentRepair.Instance();
        var materia = AgentMaterialize.Instance();
        var yes = VisibleWindow("SelectYesno");
        if (m.Phase is Phase.Repair or Phase.ConfirmRepair && window != null && repair != null && !repair->IsAddonRefreshPending)
        {
            var observed = (repair->UseSelfRepair, repair->Filter);
            if (m.LastRepair != observed)
            {
                m.LastRepair = observed;
                diagnostics.BatchEvent(now, CraftTrace.RepairCheck(npc, repair->UseSelfRepair, repair->Filter.ToString()));
            }
        }
        if (yes != null && m.Phase == Phase.Verify) return;
        if (yes != null && m.Phase != Phase.ConfirmRepair)
        { GearFailure("Unexpected confirmation dialog during gear maintenance."); return; }

        var pass = m.Extraction;
        switch (m.Phase)
        {
            case Phase.Leave:
                if (context.Selection != null) return;
                if (window != null || VisibleWindow("SelectIconString") != null)
                { GearFailure("Unexpected service window. Close it before restarting."); return; }
                if (npc) { FindMender(m, p, now, player.Position); return; }
                if (!am->UseAction(ActionType.GeneralAction, extract ? 14u : 6u))
                {
                    m.Timeout = extract ? "Materia Extraction is unavailable. Check that it is unlocked." : "Self-repair action unavailable.";
                    m.Next = now + 800;
                    return;
                }
                m.Wait(extract ? Phase.Extract : Phase.Repair, now, extract
                    ? "Check that Materia Extraction is unlocked and equipped gear is selected."
                    : "Self-repair unavailable. Check your repair job levels and dark matter.");
                return;
            case Phase.Walk:
                if (m.Route is { IsCompleted: false }) return;
                if (m.Route is { IsCompletedSuccessfully: false })
                { GearFailure("Mapping The Realm could not reach the mender."); return; }
                var target = objects.FirstOrDefault(o => o.GameObjectId == m.Mender && o.IsTargetable);
                if (target == null || Vector3.Distance(target.Position, player.Position) > 6)
                { GearFailure("Mender is out of interaction range."); return; }
                TargetSystem.Instance()->OpenObjectInteraction((FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)target.Address);
                m.Wait(Phase.Interact, now, "Could not open the mender's repair service.");
                return;
            case Phase.Interact:
                if (window == null)
                {
                    var targetNpc = TargetSystem.Instance()->Target;
                    if (targetNpc == null || (nint)targetNpc != objects.FirstOrDefault(o => o.GameObjectId == m.Mender)?.Address) return;
                    var menu = VisibleWindow("SelectIconString");
                    if (menu == null || m.Menu < 0) return;
                    AtkValue choice = new() { Type = AtkValueType.Int, Int = m.Menu };
                    menu->FireCallback(1, &choice, true);
                }
                m.Wait(Phase.Repair, now, "The mender did not offer repairs.");
                return;
            case Phase.Repair:
                if (window == null || repair == null || repair->IsAddonRefreshPending) return;
                if (repair->Filter != AgentRepair.ItemFilter.Equipped || repair->UseSelfRepair == npc)
                { GearFailure("Repair window does not match the requested service and equipped gear."); return; }
                if (npc && repair->TotalRepairCost > inv->GetInventoryItemCount(1))
                { GearFailure("Not enough gil for the mender."); return; }
                m.Window = window->Id;
                if (!PressNativeButton(window, ((AddonRepair*)window)->RepairAllButton)) return;
                m.Wait(Phase.ConfirmRepair, now, "Could not confirm Repair All. Check gear, repair requirements and funds.");
                return;
            case Phase.ConfirmRepair:
                if (window == null || window->Id != m.Window || repair == null || repair->UseSelfRepair == npc ||
                    repair->Filter != AgentRepair.ItemFilter.Equipped) return;
                if (yes == null || repair->DialogAddonId != yes->Id) return;
                if (!PressNativeButton(yes, ((AddonSelectYesno*)yes)->YesButton)) return;
                m.Wait(Phase.Verify, now, npc ? "Mender repair did not restore gear to the minimum." :
                    "Gear still below minimum. Check dark matter and repair job levels.");
                return;
            case Phase.Extract:
                SelectExtraction(m, inv, window, materia, now);
                return;
            case Phase.ConfirmExtract:
            case Phase.Verify:
                if (extract)
                {
                    var item = inv->GetInventorySlot(InventoryType.EquippedItems, pass.Slot);
                    if (item == null) return;
                    var dialog = (AddonMaterializeDialog*)VisibleWindow("MaterializeDialog");
                    switch (pass.Observe(item->ItemId, item->SpiritbondOrCollectability, dialog != null, now))
                    {
                        case ExtractionStep.Changed:
                            GearFailure("Equipped item changed during extraction.");
                            return;
                        case ExtractionStep.Retry:
                            if (window == null || window->Id != m.Window) return;
                            // Stay in ConfirmExtract until a fresh selection is actually sent.
                            // A late reset or confirmation is still observed on the next tick.
                            SelectExtraction(m, inv, window, materia, now);
                            return;
                        case ExtractionStep.Confirm:
                            if (window == null || window->Id != m.Window || materia == null) return;
                            var selected = materia->SelectedItem;
                            if (selected == null) return;
                            if (selected->Container != InventoryType.EquippedItems || selected->Slot != pass.Slot ||
                                selected->ItemId != pass.Item || selected->SpiritbondOrCollectability < 10000)
                            { GearFailure("Selected extraction item changed."); return; }
                            if (!PressNativeButton(&dialog->AtkUnitBase, dialog->YesButton)) return;
                            pass.Confirmed();
                            m.Wait(Phase.Verify, now, "Spiritbond did not reset. Check inventory space and extraction requirements.");
                            return;
                        case ExtractionStep.Complete:
                            log.Debug($"Materia extracted. Slot={pass.Slot} Item={pass.Item} Total={pass.Completed}");
                            break;
                        default:
                            return;
                    }
                }
                else
                {
                    for (int i = 0; i < 13; i++)
                    {
                        var item = inv->GetInventorySlot(InventoryType.EquippedItems, i);
                        if (item == null) return;
                        if (item->ItemId != 0 && data.GetExcelSheet<Item>().GetRow(item->ItemId).ItemRepair.RowId != 0 &&
                            p.Gear.Check(item->Condition, false) != GearAction.Ready) return;
                    }
                }
                diagnostics.BatchEvent(now, extract ? $"Materia extraction confirmed | Total {pass.Completed}" : $"{m.Action} confirmed | Equipped gear meets threshold.");
                activity.Maintained((int)p.Recipe.Id, extract);
                if (extract && window != null && window->Id == m.Window)
                {
                    for (int i = 0; i < 13; i++)
                    {
                        var next = inv->GetInventorySlot(InventoryType.EquippedItems, i);
                        if (next == null || next->ItemId == 0 || next->SpiritbondOrCollectability < 10000) continue;
                        if (inv->GetEmptySlotsInBag() == 0) { GearFailure("No room for more materia."); return; }
                        p.Maintaining(now, $"Materia extracted: {pass.Completed}. Checking the next piece...");
                        m.Wait(Phase.Extract, now, "Could not extract the next equipped item.");
                        m.Next = now + 1200;
                        return;
                    }
                }
                if (window != null && window->Id == m.Window) window->Close(true);
                m.Wait(Phase.Close, now, "Could not close the gear maintenance window.");
                return;
            case Phase.Close:
                if (window != null || conditions[ConditionFlag.OccupiedInQuestEvent]) return;
                StopMaintenance();
                p.Maintaining(now, "Gear checked. Reopening the recipe...");
                return;
        }
    }

    // MTR maps the public movement options across the Dalamud IPC boundary.
    public sealed record WalkingOptions(bool UseMount = false, bool UseFlight = false, bool UseAetherytes = false,
        bool UseAethernet = false, bool UseWarps = false, bool UseChocoboPorter = false);

    private Task? WalkToMender(uint zone, Vector3 position)
    {
        if (pi.GetIpcSubscriber<bool>("MappingTheRealm.IsPathing").InvokeFunc()) return null;
        return pi.GetIpcSubscriber<uint, Vector3, WalkingOptions, Task>("MappingTheRealm.PathTo")
            .InvokeFunc(zone, position, new());
    }

    private void FindMender(Maintenance m, Preparation p, long now, Vector3 position)
    {
        IGameObject? nearest = null;
        float range = GearPolicy.MenderRange;
        var sheet = data.GetExcelSheet<ENpcBase>();
        foreach (var o in objects)
        {
            if (o.ObjectKind != ObjectKind.EventNpc || !o.IsTargetable || !sheet.TryGetRow(o.BaseId, out var npc)) continue;
            float distance = Vector3.Distance(o.Position, position);
            if (!GearPolicy.Nearby(distance) || distance > range) continue;
            int index = 0;
            foreach (var service in npc.ENpcData)
            {
                if (service.RowId == 720915)
                {
                    nearest = o;
                    m.Menu = index;
                    range = distance;
                    break;
                }
                index++;
            }
        }
        if (nearest == null) { GearFailure("No targetable mender within 60 yalms."); return; }
        m.Mender = nearest.GameObjectId;
        if (range > 5)
        {
            try
            {
                m.Route = WalkToMender(m.Zone, nearest.Position);
                if (m.Route == null) { GearFailure("Mapping The Realm is already navigating."); return; }
            }
            catch (Exception e)
            {
                log.Warning(e, "Mender navigation unavailable");
                GearFailure("Enable Mapping The Realm and vnavmesh or move next to the mender.");
                return;
            }
        }
        p.Maintaining(now, "Going to the nearby mender...");
        m.Wait(Phase.Walk, now, "Mender travel timed out.", 25);
    }
}
