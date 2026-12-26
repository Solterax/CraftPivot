using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    // The client spells this addon name "Pratice".
    private const string TrialName = "RecipeNotePraticeSetting";

    private AtkUnitBase* TrialDialog()
    {
        var dialog = (AtkUnitBase*)gui.GetAddonByName(TrialName).Address;
        return dialog != null && dialog->IsVisible && dialog->IsReady ? dialog : null;
    }

    private AtkComponentButton* TrialButton(AtkUnitBase* dialog)
    {
        // Match the localized Synthesize label, never the nearby Cancel button.
        var log = (AddonRecipeNote*)gui.GetAddonByName("RecipeNote").Address;
        var normal = log != null && log->IsReady ? log->SynthesizeButton : null;
        for (int i = 0; i < dialog->UldManager.NodeListCount; i++)
        {
            var node = dialog->UldManager.NodeList[i];
            if (node == null) continue;
            var button = node->GetAsAtkComponentButton();
            if (button == null || button->ButtonTextNode == null) continue;
            var text = button->ButtonTextNode;
            if (starts[2]?.TextNode == (nint)text) return button;
            var label = text->NodeText.AsSpan();
            if (label.IsEmpty) continue;
            if (label.SequenceEqual("Synthesize"u8) ||
                starts[0] is { } saved && text->NodeText.ToString() == saved.Original ||
                normal != null && normal->ButtonTextNode != null && label.SequenceEqual(normal->ButtonTextNode->NodeText.AsSpan()))
                return button;
        }
        return null;
    }

    private static TrialSettings? ReadTrialSettings(AtkUnitBase* dialog)
    {
        int? quality = null;
        bool? normal = null;
        for (int i = 0; i < dialog->UldManager.NodeListCount; i++)
        {
            var node = dialog->UldManager.NodeList[i];
            if (node == null) continue;
            var input = node->GetAsAtkComponentNumericInput();
            if (input != null) quality = input->Value;
            var check = node->GetAsAtkComponentCheckBox();
            if (check != null) normal = check->IsChecked;
        }
        return quality is >= 0 && normal.HasValue ? new(quality.Value, normal.Value) : null;
    }

    private void TickTrial(Preparation p, long now, bool fed, bool medicated)
    {
        if (p.Trial is not { } settings || p.Recipe.Cosmic) return;
        if (ReadSelection() != p.Recipe)
        { CancelPreparation("Trial recipe changed. Start cancelled."); return; }
        var dialog = TrialDialog();
        if (dialog == null && (p.Done == 0 || p.TrialDialogSeen) && !p.RefreshTrial)
        { CancelPreparation("Trial cancelled."); return; }
        if (dialog != null)
        {
            if (p.RefreshTrial) return;
            p.TrialDialogSeen = true;
            var button = TrialButton(dialog);
            if (button == null || !button->IsEnabled || dialog->NumBlockingAddons > 0) return;
            if (p.Done == 0 && !p.RequestedTrialDialog && ReadTrialSettings(dialog) != settings)
            { CancelPreparation("Trial settings changed. Confirm again."); return; }
        }
        var inv = InventoryManager.Instance();
        var am = ActionManager.Instance();
        if (inv == null || am == null || am->AnimationLock > 0 || am->ActionQueued || am->CastActionId != 0 ||
            conditions[ConditionFlag.ExecutingCraftingAction] || conditions[ConditionFlag.BetweenAreas]) return;
        bool Stock(Supply? item) => item is not { } i || inv->GetInventoryItemCount(i.Id, i.HighQuality) > 0;
        var next = p.Next(now, fed, medicated, Stock(p.Food), Stock(p.Medicine));
        if (next == PrepAction.Stop) { CancelPreparation(p.Message); return; }
        if (next == PrepAction.Wait) return;
        if (next != PrepAction.Start)
        {
            // Leave the modal before using items. The regular log may need to leave crafting stance.
            if (dialog != null)
            {
                p.RefreshTrial = true;
                p.TrialDialogSeen = p.RequestedTrialDialog = false;
                dialog->Close(true);
                return;
            }
            var log = (AtkUnitBase*)gui.GetAddonByName("RecipeNote").Address;
            if (log != null && log->IsReady && log->IsVisible && log->NumBlockingAddons == 0)
                UseSupply(p, now, next, log, am);
            return;
        }
        if (dialog == null)
        {
            if (!p.RequestedTrialDialog) OpenNextTrial(p);
            return;
        }

        // Only the trial settings dialog receives this callback. No ingredient assignment is needed.
        AtkValue* values = stackalloc AtkValue[3];
        values[0] = new() { Type = AtkValueType.Int, Int = 0 };
        values[1] = new() { Type = AtkValueType.Int, Int = settings.Quality };
        values[2] = new() { Type = AtkValueType.Bool, Byte = (byte)(settings.AlwaysNormal ? 1 : 0) };
        p.Sent(PrepAction.Start, now);
        dialog->FireCallback(3, values, true);
    }

    private void OpenNextTrial(Preparation p)
    {
        var log = (AddonRecipeNote*)gui.GetAddonByName("RecipeNote").Address;
        if (log == null || !log->IsVisible || !log->IsReady || log->NumBlockingAddons > 0) return;
        var button = log->TrialSynthesisButton;
        if (button == null || !button->IsEnabled || button->OwnerNode == null || button == log->SynthesizeButton) return;
        int remaining = 64;
        for (var e = button->OwnerNode->AtkResNode.AtkEventManager.Event; e != null && remaining-- > 0; e = e->NextEvent)
        {
            if (e->State.EventType != AtkEventType.ButtonClick || e->Listener != (AtkEventListener*)log ||
                (e->State.StateFlags & AtkEventStateFlags.IsGlobalEvent) != 0) continue;
            var click = *e;
            click.NextEvent = null;
            click.State.ReturnFlags = 0;
            click.State.StateFlags &= ~(AtkEventStateFlags.Handled | AtkEventStateFlags.HasReturnFlags);
            AtkEventData data = default;
            p.RefreshTrial = false;
            p.RequestedTrialDialog = true;
            click.Listener->ReceiveEvent(AtkEventType.ButtonClick, (int)click.Param, &click, &data);
            return;
        }
    }
}
