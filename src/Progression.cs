using System;
using System.Collections.Generic;
using Footlong;
using Footlong.Content;
using Footlong.Save;
using Footlong.VendOS.ChipR;
using Footlong.VendOS.ItemSpawner;
using UnityEngine;

namespace ChiprBlueprintIndicators
{
    internal sealed class Progression
    {
        private readonly GameMembers members;
        private LevelUpRewardsSO indexedRewards;
        private Dictionary<string, Reward> rewards;
        private float retryAfter;
        private ItemSpawner spawner;

        private struct Reward
        {
            internal int Level;
            internal ItemDef Item;
        }

        internal Progression(GameMembers members) => this.members = members;

        internal void Refresh(ChipR app, Action<string> diagnose)
        {
            Uploaded = null;
            Level = null;
            cachedLevelItems = null;
            if (SaveManager.CurrentProfileIndex < 0 ||
                SaveManager.CurrentProfileIndex >= SaveManager.Profiles.Count)
                return;

            var scope = SaveManager.CurrentProfile;
            var vendos = app.VendOS;
            if (scope == null || !vendos)
                return;

            var vendosSave = vendos.SaveData;
            if (vendosSave != null && ReferenceEquals(vendosSave.Scope, scope))
                Uploaded = vendosSave.UploadedItems;

            var experienceManager = Singleton<ExperienceManager>.I;
            if (!experienceManager)
                return;
            var experience = (ExperienceManager.ExperienceSaveData)members.CachedExperience.GetValue(experienceManager);
            if (experience == null || !ReferenceEquals(experience.Scope, scope) || experience.Experience < 0)
                return;
            var level = ExperienceManager.GetLevelAndRemainder(experience.Experience, out _);
            if (level < 1)
                return;
            Level = level;

            if (!spawner)
            {
                foreach (var candidate in vendos.AllApps)
                {
                    if (candidate is ItemSpawner itemSpawner && itemSpawner)
                    {
                        spawner = itemSpawner;
                        break;
                    }
                }
            }
            if (!spawner)
                return;

            var asset = (LevelUpRewardsSO)members.LevelRewards.GetValue(spawner);
            if (asset != indexedRewards)
            {
                rewards = null;
                indexedRewards = asset;
                retryAfter = 0;
            }
            if (!asset)
                return;
            if (rewards == null && Time.unscaledTime >= retryAfter)
            {
                retryAfter = Time.unscaledTime + 5;
                rewards = IndexRewards(asset);
                diagnose(rewards == null
                    ? "The level reward table contains unavailable or unsupported entries."
                    : $"Validated {rewards.Count} distinct direct level rewards on this VendO.");
            }
            if ((int)members.CachedLevel.GetValue(spawner) == level)
                cachedLevelItems = (List<ItemDef>)members.CachedLevelItems.GetValue(spawner);
        }

        private HashSet<ExternalReference> Uploaded { get; set; }
        internal int? Level { get; private set; }
        private List<ItemDef> cachedLevelItems;

        internal bool? WasUploaded(ExternalReference id) => Uploaded?.Contains(id);

        internal bool? IsLevelReward(ItemDef item, ExternalReference id)
        {
            if (Level == null)
                return null;

            // Same object membership as SpawnR. A trustworthy positive can also come from the validated table.
            bool? fromGameCache = cachedLevelItems?.Contains(item);
            if (rewards == null)
                return fromGameCache == true ? true : (bool?)null;

            var earned = false;
            if (rewards.TryGetValue(id.RefId, out var reward))
            {
                if (reward.Item != item)
                    return null;
                earned = Level.Value >= reward.Level;
            }
            if (fromGameCache.HasValue && fromGameCache.Value != earned)
                return null;
            return earned;
        }

        private static Dictionary<string, Reward> IndexRewards(LevelUpRewardsSO asset)
        {
            var index = new Dictionary<string, Reward>(StringComparer.Ordinal);
            if (asset.levelUpRewards == null || asset.levelUpRewards.Count == 0)
                return null;
            foreach (var tier in asset.levelUpRewards)
            {
                if (tier == null || tier.level < 1 || !tier.lootGroup || tier.lootGroup.loot == null)
                    return null;
                foreach (var entry in tier.lootGroup.loot)
                {
                    if (entry == null || entry.multiple || entry.probability != 1)
                        return null;

                    // Copy the reference before resolving it. Resolution looks up already-loaded content.
                    var reference = entry.loot;
                    if (reference.IsEmpty || !reference.TryGetAsset(out var resolved) ||
                        !(resolved is ItemDef item) || !item ||
                        !string.Equals(reference.RefId, item.RefId.RefId, StringComparison.Ordinal))
                        return null;
                    if (index.TryGetValue(reference.RefId, out var previous))
                    {
                        if (previous.Item != item)
                            return null;
                        if (previous.Level <= tier.level)
                            continue;
                    }
                    index[reference.RefId] = new Reward { Level = tier.level, Item = item };
                }
            }
            return index.Count > 0 ? index : null;
        }
    }
}
