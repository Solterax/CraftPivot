using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    private readonly IAddonLifecycle lifecycle;
    private static readonly string[] RecipeLogs = ["RecipeNote", "WKSRecipeNotebook", TrialName];
    private const string StartLabel = "Start Crafting";
    private sealed record NativeStart(uint Recipe, nint TextNode, string Original);
    private readonly NativeStart?[] starts = new NativeStart?[RecipeLogs.Length];

    private static AtkComponentButton* SynthesizeButton(AtkUnitBase* addon, bool cosmic) =>
        cosmic ? addon->GetComponentButtonById(50) : ((AddonRecipeNote*)addon)->SynthesizeButton;

    private static int LogIndex(AddonArgs args) => args.AddonNameSpan.SequenceEqual("RecipeNotePraticeSetting"u8)
        ? 2 : args.AddonNameSpan.SequenceEqual("WKSRecipeNotebook"u8) ? 1 : 0;

    private AtkComponentButton* StartButton(AtkUnitBase* addon, int index) =>
        index == 2 ? TrialButton(addon) : SynthesizeButton(addon, index == 1);

    private void OnCraftHidden(AddonEvent type, AddonArgs args)
    {
        if (preparation is not { } p) return;
        if (args.AddonNameSpan.SequenceEqual("Synthesis"u8))
        {
            if (p.Live || p.Starting && context.Live)
                InterruptBatch("Synthesis closed before a confirmed finish.");
        }
        else if (p.RequiresLog && p.Recipe.Cosmic == args.AddonNameSpan.SequenceEqual("WKSRecipeNotebook"u8))
            InterruptBatch("The crafting log closed.");
    }

    private static readonly string[] BatchWindows = ["Synthesis", "RecipeNote", "WKSRecipeNotebook"];

    private void RegisterSynthesisButtons()
    {
        foreach (var name in BatchWindows)
            lifecycle.RegisterListener(AddonEvent.PostHide, name, OnCraftHidden);
        lifecycle.RegisterListener(AddonEvent.PreFinalize, "Synthesis", OnCraftHidden);
        lifecycle.RegisterListener(AddonEvent.PreRequestedUpdate, "RecipeNote", ResetTrialButton);
        foreach (var name in RecipeLogs)
        {
            lifecycle.RegisterListener(AddonEvent.PreReceiveEvent, name, OnSynthesisClick);
            lifecycle.RegisterListener(AddonEvent.PreDraw, name, UpdateSynthesisButton);
            lifecycle.RegisterListener(AddonEvent.PreFinalize, name, UpdateSynthesisButton);
        }
    }

    private void RemoveSynthesisButtons()
    {
        foreach (var name in BatchWindows)
            lifecycle.UnregisterListener(AddonEvent.PostHide, name, OnCraftHidden);
        lifecycle.UnregisterListener(AddonEvent.PreFinalize, "Synthesis", OnCraftHidden);
        lifecycle.UnregisterListener(AddonEvent.PreRequestedUpdate, "RecipeNote", ResetTrialButton);
        if (enabledTrial != 0) RestoreTrialButton((AddonRecipeNote*)gui.GetAddonByName("RecipeNote").Address);
        for (int i = 0; i < RecipeLogs.Length; i++)
        {
            var name = RecipeLogs[i];
            lifecycle.UnregisterListener(AddonEvent.PreDraw, name, UpdateSynthesisButton);
            lifecycle.UnregisterListener(AddonEvent.PreFinalize, name, UpdateSynthesisButton);
            lifecycle.UnregisterListener(AddonEvent.PreReceiveEvent, name, OnSynthesisClick);
            if (starts[i] == null) continue;
            var addon = (AtkUnitBase*)gui.GetAddonByName(name).Address;
            if (addon != null && addon->IsReady) RestoreStart(i, StartButton(addon, i));
        }
    }

    private bool NativeStartAvailable(Preview recipe) =>
        starts[recipe.Cosmic ? 1 : 0]?.Recipe == recipe.Id || TrialDialog() != null;

    private void RestoreStart(int index, AtkComponentButton* button)
    {
        var saved = starts[index];
        starts[index] = null;
        if (saved == null || button == null || button->ButtonTextNode == null ||
            saved.TextNode != (nint)button->ButtonTextNode) return;
        if (button->ButtonTextNode->NodeText.AsSpan().SequenceEqual("Start Crafting"u8))
            button->SetText(saved.Original);
    }

    private void UpdateSynthesisButton(AddonEvent type, AddonArgs args)
    {
        int i = LogIndex(args);
        bool cosmic = i == 1;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (type == AddonEvent.PreFinalize || addon == null || !addon->IsReady)
        {
            starts[i] = null;
            if (i == 0) enabledTrial = 0;
            return;
        }
        if (i == 0) UpdateTrialButton((AddonRecipeNote*)addon);
        if (starts[i] == null && (context.Selection?.Cosmic != cosmic || !config.ReplaceSynthesize)) return;
        var button = StartButton(addon, i);
        if (!config.ReplaceSynthesize || context.Live || context.Dismissed || !(config.AutoShow || settings || preparation != null)
            || context.Selection is not { } recipe || recipe.Cosmic != cosmic
            || i == 2 && ReadTrialSettings(addon) == null
            || button == null || !button->IsEnabled || button->ButtonTextNode == null || !HasStartEvent(addon, button, null))
        {
            RestoreStart(i, button);
            return;
        }
        var text = button->ButtonTextNode;
        if (text->NodeText.AsSpan().SequenceEqual("Start Crafting"u8))
        {
            if (starts[i] is { } saved && saved.TextNode == (nint)text && saved.Recipe != recipe.Id)
                starts[i] = saved with { Recipe = recipe.Id };
            return;
        }
        starts[i] = new(recipe.Id, (nint)text, text->NodeText.ToString());
        button->SetText(StartLabel);
    }

    private static bool PressNativeButton(AtkUnitBase* window, AtkComponentButton* button)
    {
        if (window == null || button == null || button->OwnerNode == null || !button->IsEnabled || !HasStartEvent(window, button, null)) return false;
        for (var e = button->OwnerNode->AtkResNode.AtkEventManager.Event; e != null; e = e->NextEvent)
        {
            if (e->State.EventType != AtkEventType.ButtonClick || e->Listener != (AtkEventListener*)window ||
                (e->State.StateFlags & AtkEventStateFlags.IsGlobalEvent) != 0) continue;
            AtkEvent copy = *e;
            AtkEventData eventData = default;
            e->Listener->ReceiveEvent(AtkEventType.ButtonClick, (int)e->Param, &copy, &eventData);
            return true;
        }
        return false;
    }

    private static bool HasStartEvent(AtkUnitBase* addon, AtkComponentButton* button, AtkEvent* click)
    {
        if (button->OwnerNode == null) return false;
        int remaining = 64;
        for (var e = button->OwnerNode->AtkResNode.AtkEventManager.Event; e != null && remaining-- > 0; e = e->NextEvent)
        {
            if (e->State.EventType != AtkEventType.ButtonClick || e->Listener != (AtkEventListener*)addon ||
                (e->State.StateFlags & AtkEventStateFlags.IsGlobalEvent) != 0) continue;
            // The game can dispatch either the registered event or a copy.
            if (click == null || click == e || click->Param == e->Param &&
                (click->Node == (AtkResNode*)button->OwnerNode || click->Target == (AtkEventTarget*)button->OwnerNode))
                return true;
        }
        return false;
    }

    // The game can disable Trial Synthesis on the wrong job. Temporarily allow
    // that click only to request the job change. Restore before the log refreshes.
    private nint enabledTrial;

    private void ResetTrialButton(AddonEvent type, AddonArgs args) =>
        RestoreTrialButton((AddonRecipeNote*)args.Addon.Address);

    private void RestoreTrialButton(AddonRecipeNote* log)
    {
        if (enabledTrial != 0 && log != null && log->IsReady && (nint)log->TrialSynthesisButton == enabledTrial)
            log->TrialSynthesisButton->SetEnabledState(false);
        enabledTrial = 0;
    }

    private void UpdateTrialButton(AddonRecipeNote* log)
    {
        var button = log->TrialSynthesisButton;
        if (!config.ReplaceSynthesize || context.Dismissed || context.Live || preparation != null ||
            auto.Running || transitioning || log->NumBlockingAddons > 0 ||
            context.Selection is not { Cosmic: false, Job: >= 8 and <= 15 } recipe ||
            objects.LocalPlayer is not { } player || player.ClassJob.RowId == recipe.Job ||
            button == null || button == log->SynthesizeButton)
        {
            RestoreTrialButton(log);
            return;
        }
        if (!button->IsEnabled && HasStartEvent((AtkUnitBase*)log, button, null))
        {
            enabledTrial = (nint)button;
            button->SetEnabledState(true);
        }
    }

    private bool HandleTrialClick(AddonRecipeNote* log, AddonReceiveEventArgs click)
    {
        var trial = log->TrialSynthesisButton;
        if (trial == null || trial == log->SynthesizeButton || !HasStartEvent((AtkUnitBase*)log, trial, (AtkEvent*)click.AtkEvent))
            return false;
        if (enabledTrial != 0)
        {
            click.PreventOriginal();
            RestoreTrialButton(log);
        }
        if (preparation != null)
        {
            if (!click.PreventOriginalRequested) click.PreventOriginal();
            return true;
        }
        if (!config.ReplaceSynthesize || context.Dismissed || context.Live || auto.Running || transitioning ||
            log->NumBlockingAddons > 0 || objects.LocalPlayer is not { } player ||
            ReadSelection() is not { Cosmic: false, Job: >= 8 and <= 15 } recipe) return true;
        uint target = recipe.Job;
        if (player.ClassJob.RowId == target) return true;

        if (!click.PreventOriginalRequested) click.PreventOriginal();
        prepRecipe = recipe.Id;
        prepError = null;
        diagnostics.StartBatch(Environment.TickCount64, recipe.Id, recipe.Name, $"Trial job change to {target}");
        nextCollapsed = false;
        string name = data.GetExcelSheet<ClassJob>().GetRow(target).Name.ToString();
        int gearset = FindGearset(target);
        if (gearset < 0)
        {
            RejectPreparation($"Save a {name} gearset with its main tool available before starting.");
            return true;
        }
        preparation = new(recipe, player.GameObjectId, null, null, false, Environment.TickCount64, 1)
            { TrialPreviewJob = target };
        preparation.ChangeJob(new(target, name, gearset));
        return true;
    }

    private void OnSynthesisClick(AddonEvent type, AddonArgs args)
    {
        if (args is not AddonReceiveEventArgs click || (AtkEventType)click.AtkEventType != AtkEventType.ButtonClick ||
            click.AtkEvent == 0 || args.PreventOriginalRequested) return;
        int i = LogIndex(args);
        bool cosmic = i == 1;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null || !addon->IsReady) return;
        if (i == 0 && HandleTrialClick((AddonRecipeNote*)addon, click)) return;
        if (starts[i] is not { } saved) return;
        var button = StartButton(addon, i);
        if (button == null || button->OwnerNode == null || (nint)button->ButtonTextNode != saved.TextNode) return;
        if (!HasStartEvent(addon, button, (AtkEvent*)click.AtkEvent)) return;

        // Only intercept the user event. TickPreparation sends its final callback directly.
        args.PreventOriginal();
        // A fast confirm can arrive before the next preparation poll sees the dialog.
        if (i == 2 && preparation is { PreviewOnly: true, RequestedTrialDialog: true } preview &&
            preview.Recipe.Id == saved.Recipe && objects.LocalPlayer?.ClassJob.RowId == preview.TrialPreviewJob)
        {
            diagnostics.EndBatch(Environment.TickCount64, "Trial dialog ready.", false);
            preparation = null;
        }
        if (!config.ReplaceSynthesize || context.Dismissed || preparation != null || auto.Running || context.Live || transitioning || !button->IsEnabled ||
            addon->NumBlockingAddons > 0 || context.Selection is not { } recipe || recipe.Id != saved.Recipe ||
            recipe.Cosmic != cosmic || ReadSelection() != recipe) return;
        nextCollapsed = false;
        if (i == 2)
        {
            if (ReadTrialSettings(addon) is { } trial)
                BeginPreparation(recipe, Environment.TickCount64, trial: trial);
            return;
        }
        BeginPreparation(recipe, Environment.TickCount64);
    }
}
