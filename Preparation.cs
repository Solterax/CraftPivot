namespace CraftPivot;

internal readonly record struct Supply(uint ActionId, string Name, int Status, int Effect, int HqEffect)
{
    internal const uint Hq = 1000000;
    internal bool HighQuality => ActionId >= Hq;
    internal uint Id => ActionId % Hq;
    internal bool Matches(uint status, int param, float remaining) =>
        status == Status && remaining > 0 &&
        (param == HqEffect + 10000 || !HighQuality && param == Effect);
}

internal static class BatchCount
{
    internal static int? Parse(string text)
    {
        int value = 0;
        bool digits = false;
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c) || c is ',' or '.' or '\'') continue;
            if (!char.IsAsciiDigit(c) || value > 99999) return null;
            digits = true;
            value = value * 10 + c - '0';
        }
        return digits ? value : null;
    }

    internal static int Clamp(int count, int? limit) => limit == 0 ? 0 : Math.Clamp(count, 1, limit ?? 1);
    internal static int FromInput(string text, int? limit)
    {
        int value = 0;
        foreach (char digit in text)
        {
            if (!char.IsAsciiDigit(digit)) return Clamp(1, limit);
            if (value > (int.MaxValue - 9) / 10) return Clamp(int.MaxValue, limit);
            value = value * 10 + digit - '0';
        }
        return Clamp(value, limit);
    }

    internal static float CenteredTop(float center, float height) => MathF.Round(center - height * .5f);

    internal static (float X, float Width)? QuickOnlyRow(float logX, float quickX, float startX, float scale)
    {
        float x = Math.Max(logX, startX - 140 * scale);
        float width = startX - x;
        return scale > 0 && width >= 126 * scale && quickX >= x && quickX < startX ? (x, width) : null;
    }

    internal static (float X, float Width)? QuantityOnlyRow(float logX, float startX, float scale)
    {
        float width = 110 * scale;
        float x = startX - 5 * scale - width;
        return scale > 0 && x >= logX ? (x, width) : null;
    }

    // Screen coordinates include the parent transforms and global UI scale.
    // Prefer the measured distance between siblings over the addon zoom.
    internal static float RowScale(float screenGap, float localGap, float transform, float zoom)
    {
        float measured = localGap > 0 ? screenGap / localGap : 0;
        if (measured is >= .25f and <= 10f) return measured;
        return transform is >= .25f and <= 10f ? transform : zoom;
    }

    internal static bool Fits(float left, float leftWidth, float quick, float right, float scale) =>
        scale > 0 && leftWidth > 0 && quick >= left + leftWidth * scale - Math.Max(1f, scale) && quick < right &&
        (right - left) / scale - leftWidth is >= 112 and <= 240;
}

internal enum ExtractionStep { Wait, Confirm, Retry, Complete, Changed }

internal sealed class ExtractionPass
{
    internal int Slot { get; private set; }
    internal uint Item { get; private set; }
    internal int Completed { get; private set; }
    internal int Attempts { get; private set; }
    private long selectedAt;
    private bool sawDialog, confirmed;

    internal void Select(int slot, uint item, long now)
    {
        Slot = slot;
        Item = item;
        selectedAt = now;
        Attempts++;
    }

    internal void Confirmed() => confirmed = true;

    internal ExtractionStep Observe(uint item, int spiritbond, bool dialog, long now)
    {
        if (Attempts == 0 || item == 0) return ExtractionStep.Wait;
        if (item != Item) return ExtractionStep.Changed;
        // The confirmation may open and close between polls. The equipped
        // slot is authoritative even when we never saw the dialog.
        if (spiritbond < 10000)
        {
            Completed++;
            Attempts = 0;
            sawDialog = confirmed = false;
            return ExtractionStep.Complete;
        }
        if (confirmed) return ExtractionStep.Wait;
        if (dialog)
        {
            sawDialog = true;
            return ExtractionStep.Confirm;
        }
        return !sawDialog && Attempts < 3 && now - selectedAt >= 4000
            ? ExtractionStep.Retry : ExtractionStep.Wait;
    }
}

internal enum GearAction { Ready, Stop, SelfRepair, Mender, Extract }
internal readonly record struct GearPolicy(bool Extract, bool Repair, bool Npc, int Minimum)
{
    internal const float MenderRange = 60;
    internal static bool Nearby(float distance) => distance >= 0 && distance <= MenderRange;

    internal static string? MissingMatter(List<(uint Resource, string Name)> repairs, (uint RowId, int Count)[] stock)
    {
        foreach (var piece in repairs.OrderByDescending(r => r.Resource))
        {
            int index = Array.FindIndex(stock, r => r.RowId >= piece.Resource && r.Count > 0);
            if (index < 0) return piece.Name;
            stock[index].Count--;
        }
        return null;
    }

    internal GearAction Check(int condition, bool bonded)
    {
        if (Repair && condition < 300 * Math.Clamp(Minimum, 1, 100))
            return Npc ? GearAction.Mender : GearAction.SelfRepair;
        if (condition <= 0) return GearAction.Stop;
        return Extract && bonded ? GearAction.Extract : GearAction.Ready;
    }
}

internal enum RecipeCheck { Continue, Wait, Missing, Changed }
internal enum PrepAction { Wait, Food, Medicine, Start, Stop }

internal readonly record struct TrialSettings(int Quality, bool AlwaysNormal);

internal sealed class JobChange(uint target, string name, int gearset)
{
    internal uint Target => target;
    internal string Name => name;
    internal int Gearset => gearset;
    internal bool Sent { get; private set; }
    private long readyAt;
    internal void Requested(long now)
    {
        Sent = true;
        readyAt = now + 800;
    }

    internal bool Confirmed(uint current, long now) => current == target && (!Sent || now >= readyAt);
    internal static bool Eligible(uint target, uint job, bool valid, bool missingTool) =>
        target is >= 8 and <= 15 && job == target && valid && !missingTool;
}

internal sealed record BatchOptions
{
    public int? MaxMaterialMiracle { get; init; }
    public int? MaxStellarSteadyHand { get; init; }
    public bool? ProgressOnly { get; init; }
    public uint? FoodId { get; init; }
    public bool? FoodHq { get; init; }
    public uint? MedicineId { get; init; }
    public bool? MedicineHq { get; init; }
    public bool? UseAuto { get; init; }

    private static readonly System.Text.Json.JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    internal static BatchOptions? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var options = System.Text.Json.JsonSerializer.Deserialize<BatchOptions>(json, Json);
            return options is { MaxMaterialMiracle: not (< 0 or > 5), MaxStellarSteadyHand: not (< 0 or > 5),
                FoodId: not >= Supply.Hq, MedicineId: not >= Supply.Hq }
                ? options : null;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }

    // Null skips this slot. A zero saved ID with supplies enabled still needs validation.
    internal static uint? Item(bool enabled, uint saved, uint? id, bool? hq)
    {
        if (id == 0 || id == null && !enabled) return null;
        uint item = id ?? saved % Supply.Hq;
        return item + ((hq ?? (saved >= Supply.Hq)) ? Supply.Hq : 0);
    }

    // Accept old v0.20.36 payloads without storing or applying their delay.
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonPropertyName("MinStepsBeforeMiracle")]
    private int? LegacyDelay { set { } }
}

internal sealed class Preparation(Preview recipe, ulong character, Supply? food, Supply? medicine, bool useAuto, long now, int count, TrialSettings? trial = null)
{
    internal GearPolicy Gear { get; init; }
    internal void Maintaining(long time, string message)
    {
        deadline = time + 30000;
        Message = message;
    }
    internal JobChange? Switch { get; private set; }
    internal void ChangeJob(JobChange change)
    {
        Switch = change;
        Message = $"Switching to {change.Name}...";
    }

    internal void JobReady(long time, bool logClosed)
    {
        Switch = null;
        Reopening |= logClosed;
        refreshUntil = time + 5000;
        deadline = time + 30000;
        Message = "Checking recipe after job change...";
    }

    internal readonly TrialSettings? Trial = trial;
    // A first click only opens settings. A confirmed trial may also use supplies and start.
    internal uint TrialPreviewJob { get; init; }
    internal bool PreviewOnly => TrialPreviewJob != 0;
    internal bool RequestedTrialDialog, TrialDialogSeen, RefreshTrial;
    private long nextTrialRequest;
    private int trialRequests;
    internal bool MissingDialogMeansCancelled => !PreviewOnly && !RefreshTrial &&
        (TrialDialogSeen || Done == 0 && !RequestedTrialDialog);
    internal bool RequestTrial(long time)
    {
        if (Starting || Live || TrialDialogSeen || trialRequests >= 3 || time < nextTrialRequest) return false;
        trialRequests++;
        nextTrialRequest = time + 1800;
        RequestedTrialDialog = true;
        RefreshTrial = false;
        Message = "Opening Trial Synthesis settings...";
        return true;
    }

    internal void RefreshTrialAfterSupplies()
    {
        RefreshTrial = true;
        RequestedTrialDialog = TrialDialogSeen = false;
        trialRequests = 0;
        nextTrialRequest = 0;
    }
    internal bool MatchesMode(bool isTrial) => isTrial == Trial.HasValue;
    internal readonly Preview Recipe = recipe;
    internal readonly ulong Character = character;
    internal BatchOptions? Options { get; init; }
    internal readonly Supply? Food = food, Medicine = medicine;
    internal readonly bool UseAuto = useAuto;
    internal readonly int Total = Math.Max(count, 1);
    internal int Done { get; private set; }
    internal bool Live { get; private set; }
    internal bool Returning { get; private set; }
    internal ushort MissionId { get; init; }
    internal readonly MissionPace Pace = new();
    internal bool TiedToMission => Recipe.Cosmic && Total > 1 && !PreviewOnly;
    internal bool MissionLost(ushort current) => TiedToMission && (current == 0 || current != MissionId);

    // Normal completion closes Synthesis before the crafting log returns. Once
    // the recipe returns, closing it again must cancel even during the delay.
    private bool recipeReturned;
    internal bool RequiresLog => Done > 0 && !Live && !Starting && !Reopening &&
        (!Returning || recipeReturned);

    private long unavailableSince = -1;
    internal RecipeCheck CheckRecipe(Preview? selection, bool synthesisVisible, long time)
    {
        if (Done == 0 || Live || Starting || Reopening) return RecipeCheck.Continue;
        if (selection is { } selected)
        {
            if (selected.Id != Recipe.Id || selected.Cosmic != Recipe.Cosmic)
                return RecipeCheck.Changed;
            recipeReturned = true;
            unavailableSince = -1;
            return RecipeCheck.Continue;
        }

        // Completion can be confirmed well before the final animation ends.
        // Start timing only when Synthesis actually leaves the screen. A missing
        // selection during a notebook redraw is not a confirmed close event.
        if (synthesisVisible) return RecipeCheck.Continue;
        if (unavailableSince < 0) unavailableSince = time;
        long grace = RequiresLog ? 1000 : 5000;
        return time - unavailableSince < grace ? RecipeCheck.Wait : RecipeCheck.Missing;
    }
    internal long ResumeAt { get; private set; }
    internal bool Starting { get; private set; }
    internal bool Reopening { get; private set; }
    internal bool OpenRequested { get; set; }
    private byte[]? qualityMix;
    private long ingredientSentAt;
    private int pendingSlot = -1, pendingCount;

    // Inventory includes the quantities already selected in the notebook.
    internal static int RequiredHq(int amount, int nq, int hq, int stockNq, int stockHq)
    {
        if (nq + hq >= amount || nq > stockNq || hq > stockHq || stockNq + stockHq < amount)
            return -1;
        int target = amount - stockNq;
        return Math.Max(hq, target);
    }

    internal bool PlanIngredients(ReadOnlySpan<byte> target, ReadOnlySpan<bool> filling)
    {
        if (target.SequenceEqual(qualityMix)) return true;
        if (qualityMix != null)
        {
            if (qualityMix.Length != target.Length) return false;
            for (int i = 0; i < target.Length; i++)
                if (qualityMix[i] != target[i] && (!filling[i] || target[i] < qualityMix[i])) return false;
        }
        qualityMix = target.ToArray();
        return true;
    }

    internal bool IngredientTimedOut(long time) => pendingSlot >= 0 && time - ingredientSentAt >= 5000;

    internal bool RequestIngredient(int slot, int selected, long time)
    {
        if (pendingSlot >= 0 && (time - ingredientSentAt < 75 || pendingSlot == slot && pendingCount == selected)) return false;
        pendingSlot = slot;
        pendingCount = selected;
        ingredientSentAt = time;
        Message = "Assigning missing materials...";
        return true;
    }
    internal bool SameMix(ReadOnlySpan<byte> hq)
    {
        qualityMix ??= hq.ToArray();
        if (!hq.SequenceEqual(qualityMix)) return false;
        pendingSlot = -1;
        return true;
    }

    internal void LeaveStance(long time)
    {
        Reopening = true;
        OpenRequested = false;
        ResumeAt = time + 1000;
        deadline = time + 15000;
        Message = Switch == null ? "Leaving crafting stance to refresh buffs..." : $"Leaving crafting stance to switch to {Switch.Name}...";
    }

    internal void Reopened(long time)
    {
        Reopening = false;
        refreshUntil = Math.Max(refreshUntil, time + 5000);
        deadline = time + 30000;
    }

    internal void Enter()
    {
        Starting = false;
        Live = true;
    }

    internal bool Complete(long time)
    {
        if (!Live) return false;
        Live = false;
        blockedSince = -1;
        Done++;
        if (Done == Total) return false;
        RequestedTrialDialog = TrialDialogSeen = false;
        trialRequests = 0;
        nextTrialRequest = 0;
        unavailableSince = -1;
        recipeReturned = false;
        Returning = true;
        ResumeAt = time + 1500;
        deadline = time + 30000;
        Message = $"Completed {Done} of {Total}. Waiting for the recipe...";
        cooldownDeadline = 0;
        foodSent = medicineSent = false;
        settleUntil = refreshUntil = 0;
        return true;
    }

    private long blockedSince = -1;

    // One window per craft, even when the log alternates between missing and disabled.
    internal PrepAction BlockedStart(long time, string reason, string? shortage)
    {
        if (shortage != null) return Fail(shortage);
        if (blockedSince < 0) blockedSince = time;
        if (time - blockedSince >= 5000)
            return Fail($"Could not start after 5 seconds. {reason}");
        Message = $"Completed {Done} of {Total}. Waiting for Synthesize... {reason}";
        return PrepAction.Wait;
    }

    internal void Ready() => Returning = false;

    internal bool NeedsRefresh(bool fed, bool medicated) =>
        Done > 0 && Done < Total && !Live && !Starting && !Returning &&
        (Food != null && !fed || Medicine != null && !medicated);

    // Recast may last longer than the ordinary start timeout. Bound the extension
    // to the first observed cooldown so a stuck timer cannot wait forever.
    private long cooldownDeadline;
    internal void WaitForCooldown(PrepAction item, float seconds, long time)
    {
        if (!float.IsFinite(seconds) || seconds <= 0) return;
        if (cooldownDeadline == 0) cooldownDeadline = time + (long)Math.Ceiling(Math.Min(600, seconds) * 1000) + 15000;
        deadline = Math.Max(deadline, cooldownDeadline);
        Message = $"Waiting for {(item == PrepAction.Food ? "food" : "medicine")} cooldown ({Math.Ceiling(seconds):0}s)...";
    }
    internal bool Expired(long time) => time >= deadline;
    internal string Message { get; private set; } = "Checking recipe...";
    private long deadline = now + 30000;
    private bool foodSent, medicineSent;

    internal PrepAction Next(long time, bool fed, bool medicated, bool haveFood, bool haveMedicine)
    {
        if (Expired(time)) return Fail("Timed out. Check buffs and item cooldowns.");
        if (PreviewOnly || Switch != null || Starting || Live || Returning || Reopening || Done >= Total || WaitForItem(time)) return PrepAction.Wait;
        if (Food != null && !fed && !foodSent && !haveFood) return Fail("Selected food is out of stock.");
        if (Medicine != null && !medicated && !medicineSent && !haveMedicine) return Fail("Selected medicine is out of stock.");
        if (Food != null && !fed)
        {
            Message = foodSent ? "Waiting for Well Fed..." : "Waiting to use food...";
            return foodSent ? PrepAction.Wait : PrepAction.Food;
        }
        if (Medicine != null && !medicated)
        {
            Message = medicineSent ? "Waiting for Medicated..." : "Waiting to use medicine...";
            return medicineSent ? PrepAction.Wait : PrepAction.Medicine;
        }
        Message = "Waiting to start synthesis...";
        return PrepAction.Start;
    }

    private PrepAction Fail(string message)
    {
        Message = message;
        return PrepAction.Stop;
    }

    private PrepAction pendingItem;
    private long settleUntil, refreshUntil;
    internal bool PendingItem => pendingItem is PrepAction.Food or PrepAction.Medicine;
    internal bool Refreshing(long time) => PendingItem || time < refreshUntil;
    internal bool WaitForItem(long time) => PendingItem || time < settleUntil;

    internal PrepAction ConfirmItem(bool fed, bool medicated, long time)
    {
        if (pendingItem == PrepAction.Food && !fed || pendingItem == PrepAction.Medicine && !medicated)
            return PrepAction.Wait;
        if (!PendingItem) return PrepAction.Wait;
        var item = pendingItem;
        pendingItem = PrepAction.Wait;
        // Statuses may update before the crafting log refreshes its button and ingredient rows.
        settleUntil = time + 900;
        refreshUntil = time + 6000;
        Message = "Buff active. Waiting for the crafting log...";
        return item;
    }

    internal void Sent(PrepAction action, long time)
    {
        if (action is PrepAction.Food or PrepAction.Medicine)
        {
            cooldownDeadline = 0;
            pendingItem = action;
            Message = action == PrepAction.Food ? "Waiting for Well Fed..." : "Waiting for Medicated...";
        }
        if (action == PrepAction.Food) foodSent = true;
        if (action == PrepAction.Medicine) medicineSent = true;
        if (action == PrepAction.Start) { Starting = true; Message = "Starting synthesis..."; }
        deadline = time + (Starting ? 12000 : 30000);
    }
}
