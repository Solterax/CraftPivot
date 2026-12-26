using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace CraftPivot;

public sealed unsafe partial class Plugin
{
    private readonly IAddonLifecycle lifecycle;
    private static readonly string[] RecipeLogs = ["RecipeNote", "WKSRecipeNotebook"];
    private const string StartLabel = "Start Crafting";
    private sealed record NativeStart(uint Recipe, nint TextNode, string Original);
    private readonly NativeStart?[] starts = new NativeStart?[2];

    private static AtkComponentButton* SynthesizeButton(AtkUnitBase* addon, bool cosmic) =>
        cosmic ? addon->GetComponentButtonById(50) : ((AddonRecipeNote*)addon)->SynthesizeButton;

    private void RegisterSynthesisButtons()
    {
        foreach (var name in RecipeLogs)
        {
            lifecycle.RegisterListener(AddonEvent.PreReceiveEvent, name, OnSynthesisClick);
            lifecycle.RegisterListener(AddonEvent.PreDraw, name, UpdateSynthesisButton);
            lifecycle.RegisterListener(AddonEvent.PreFinalize, name, UpdateSynthesisButton);
        }
    }

    private void RemoveSynthesisButtons()
    {
        for (int i = 0; i < RecipeLogs.Length; i++)
        {
            var name = RecipeLogs[i];
            lifecycle.UnregisterListener(AddonEvent.PreDraw, name, UpdateSynthesisButton);
            lifecycle.UnregisterListener(AddonEvent.PreFinalize, name, UpdateSynthesisButton);
            lifecycle.UnregisterListener(AddonEvent.PreReceiveEvent, name, OnSynthesisClick);
            if (starts[i] == null) continue;
            var addon = (AtkUnitBase*)gui.GetAddonByName(name).Address;
            if (addon != null && addon->IsReady) RestoreStart(i, SynthesizeButton(addon, i == 1));
        }
    }

    private bool NativeStartAvailable(Preview recipe) =>
        starts[recipe.Cosmic ? 1 : 0]?.Recipe == recipe.Id;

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
        bool cosmic = args.AddonNameSpan.SequenceEqual("WKSRecipeNotebook"u8);
        int i = cosmic ? 1 : 0;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (type == AddonEvent.PreFinalize || addon == null || !addon->IsReady)
        {
            starts[i] = null;
            return;
        }
        if (starts[i] == null && (context.Selection?.Cosmic != cosmic || !config.ReplaceSynthesize)) return;
        var button = SynthesizeButton(addon, cosmic);
        if (!config.ReplaceSynthesize || context.Live || context.Dismissed || !(config.AutoShow || settings || preparation != null)
            || context.Selection is not { } recipe || recipe.Cosmic != cosmic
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

    private void OnSynthesisClick(AddonEvent type, AddonArgs args)
    {
        if (args is not AddonReceiveEventArgs click || (AtkEventType)click.AtkEventType != AtkEventType.ButtonClick ||
            click.AtkEvent == 0 || args.PreventOriginalRequested) return;
        bool cosmic = args.AddonNameSpan.SequenceEqual("WKSRecipeNotebook"u8);
        if (starts[cosmic ? 1 : 0] is not { } saved) return;
        var addon = (AtkUnitBase*)args.Addon.Address;
        if (addon == null || !addon->IsReady) return;
        var button = SynthesizeButton(addon, cosmic);
        if (button == null || button->OwnerNode == null || (nint)button->ButtonTextNode != saved.TextNode) return;
        if (!HasStartEvent(addon, button, (AtkEvent*)click.AtkEvent)) return;

        // Only intercept the user event. TickPreparation sends its final callback directly.
        args.PreventOriginal();
        if (!config.ReplaceSynthesize || context.Dismissed || preparation != null || auto.Running || context.Live || transitioning || !button->IsEnabled ||
            addon->NumBlockingAddons > 0 || context.Selection is not { } recipe || recipe.Id != saved.Recipe ||
            recipe.Cosmic != cosmic || ReadSelection() != recipe) return;
        nextCollapsed = false;
        BeginPreparation(recipe, Environment.TickCount64);
    }
}
