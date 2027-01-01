using Lumina.Excel.Sheets;

namespace CraftPivot;

// Read sheets on the framework thread only. Workers receive immutable quality thresholds.
public sealed unsafe partial class Plugin
{
    private readonly Dictionary<uint, RewardTable?> rewardBook = new();
    private Dictionary<uint, RewardTable>? shops;
    private Dictionary<(uint Group, uint Item), RewardTable>? deliveries;
    private (uint Id, int Level, int Cap, int Mode, int Tier) rewardKey;
    private Restoration? selection;

    private Restoration? RewardsFor(uint id, RecipeStats stats, int cap, bool expert, int minimum)
    {
        if (minimum != 0 || stats.Target != cap || cap <= 0 || stats.HqCap != 0) return null;
        var request = (id, stats.Level, cap, config.RewardMode, config.RewardTier);
        if (rewardKey == request) return selection;
        if (!rewardBook.TryGetValue(id, out var table))
        {
            try
            {
                if (data.GetExcelSheet<Recipe>().TryGetRow(id, out var recipe))
                    table = ReadRewardTable(recipe);
            }
            catch (Exception ex)
            {
                log.Warning(ex, $"Missing reward data for recipe {id}. Retaining standard quality planning.");
            }
            rewardBook[id] = table;
        }
        rewardKey = request;
        return selection = table?.Select(stats.Level, cap, expert, (RewardGoal)config.RewardMode, config.RewardTier);
    }

    private RewardTable? ReadRewardTable(Recipe recipe)
    {
        uint item = recipe.ItemResult.RowId;
        if (item == 0) return null;
        uint key = recipe.CollectableMetadata.RowId;
        switch (recipe.CollectableMetadataKey)
        {
            case 1:
                if (shops == null)
                {
                    var book = new Dictionary<uint, RewardTable>();
                    var types = new Dictionary<uint, int>();
                    foreach (var shop in data.GetExcelSheet<CollectablesShop>())
                    foreach (var group in shop.ShopItems)
                        if (group.RowId != 0) types[group.RowId] = shop.RewardType;
                    foreach (var group in data.GetSubrowExcelSheet<CollectablesShopItem>())
                    foreach (var row in group)
                    {
                        if (row.Item.RowId == 0 || row.CollectablesShopRefine.RowId == 0 ||
                            !types.TryGetValue(row.RowId, out int type)) continue;
                        var r = row.CollectablesShopRefine.Value;
                        var reward = row.CollectablesShopRewardScrip;
                        if (type == 1 && reward.IsValid)
                        {
                            var v = reward.Value;
                            book[row.Item.RowId] = new("Appraiser", r.LowCollectability, r.MidCollectability, r.HighCollectability,
                                new(v.LowReward, v.MidReward, v.HighReward), new(v.ExpRatioLow, v.ExpRatioMid, v.ExpRatioHigh),
                                row.LevelMin, row.LevelMax, v.Currency);
                        }
                        else if (type == 2 && data.GetExcelSheet<CollectablesShopRewardItem>().TryGetRow(reward.RowId, out var v))
                            book[row.Item.RowId] = r.HighCollectability == 0 && v.RewardHigh == 0
                                ? new("Exchange", r.LowCollectability, r.LowCollectability, r.MidCollectability,
                                    new(v.RewardLow, v.RewardLow, v.RewardMid))
                                : new("Exchange", r.LowCollectability, r.MidCollectability, r.HighCollectability,
                                    new(v.RewardLow, v.RewardMid, v.RewardHigh));
                    }
                    shops = book;
                }
                return shops.GetValueOrDefault(item);
            case 2:
                foreach (var p in data.GetExcelSheet<HWDCrafterSupply>().GetRow(key).HWDCrafterSupplyParams)
                {
                    if (p.ItemTradeIn.RowId != item) continue;
                    var a = p.BaseCollectableRewardPostPhase.Value;
                    var b = p.MidCollectableRewardPostPhase.Value;
                    var c = p.HighCollectableRewardPostPhase.Value;
                    return new("Firmament", p.BaseCollectableRating, p.MidCollectableRating, p.HighCollectableRating,
                        new(a.ScriptRewardAmount, b.ScriptRewardAmount, c.ScriptRewardAmount),
                        new((int)a.ExpReward, (int)b.ExpReward, (int)c.ExpReward), p.Level, p.LevelMax);
                }
                break;
            case 3:
                if (deliveries == null)
                {
                    // One item can pay differently at different client ranks.
                    var book = new Dictionary<(uint, uint), RewardTable>();
                    foreach (var group in data.GetSubrowExcelSheet<SatisfactionSupply>())
                    foreach (var p in group)
                    {
                        if (p.Item.RowId == 0 || p.Reward.RowId == 0) continue;
                        var v = p.Reward.Value.SatisfactionSupplyRewardData[0];
                        book[(p.RowId, p.Item.RowId)] = new("Custom delivery", p.CollectabilityLow, p.CollectabilityMid, p.CollectabilityHigh,
                            new(v.QuantityLow, v.QuantityMid, v.QuantityHigh), Currency: v.RewardCurrency);
                    }
                    deliveries = book;
                }
                return deliveries.GetValueOrDefault((key, item));
            case 4:
                foreach (var p in data.GetExcelSheet<SharlayanCraftWorksSupply>().GetRow(key).Item)
                    if (p.ItemId.RowId == item)
                        return RewardTable.Quest("Studium", p.CollectabilityMid, p.CollectabilityHigh,
                            p.ScripReward, p.HighScripMultiplier, (int)p.XPReward, p.HighXPMultiplier, p.Level);
                break;
            case 6:
                foreach (var row in data.GetExcelSheet<BankaCraftWorksSupply>())
                foreach (var p in row.Item)
                    if (p.ItemId.RowId == item && p.Collectability.RowId == key)
                    {
                        var r = p.Collectability.Value;
                        if (r.CollectabilityHigh != 0) return null;
                        return RewardTable.Quest("Wachumeqimeqi", r.CollectabilityLow, r.CollectabilityMid,
                            p.ScripReward, p.HighScripMultiplier, (int)p.XPReward, p.HighXPMultiplier, p.Level);
                    }
                break;
            case 7:
                var t = data.GetExcelSheet<WKSMissionToDoEvalutionRefin>().GetRow(key);
                return new("Cosmic", t.Unknown0, t.Unknown1, t.Unknown2, default);
        }
        return null;
    }
}
