using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using Footlong;
using Footlong.Content;
using Footlong.VendOS.ChipR;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

[assembly: AssemblyCompany("CHIPR Blueprint Indicators")]
[assembly: AssemblyDescription("Shows permanent blueprint ownership in Hub and Facility CHIPR.")]
[assembly: AssemblyVersion(ChiprBlueprintIndicators.Plugin.Version)]
[assembly: AssemblyFileVersion(ChiprBlueprintIndicators.Plugin.Version + ".0")]
[assembly: AssemblyInformationalVersion(ChiprBlueprintIndicators.Plugin.Version)]

namespace ChiprBlueprintIndicators
{
    [BepInPlugin(Guid, "CHIPR Blueprint Indicators", Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "chipr.blueprint-indicators";
        internal const string Version = "1.0.0";
        private static Plugin instance;
        private readonly Dictionary<ChipR, View> views = new Dictionary<ChipR, View>();
        private readonly List<ChipR> closedViews = new List<ChipR>();
        private ConfigEntry<bool> diagnostics;
        private ConfigEntry<bool> compact;
        private GameMembers members;
        private Harmony harmony;
        private GameModeDef facilityMode;
        private GameModeDef hubMode;
        private float nextCheck;
        private bool warned;

        private sealed class View
        {
            internal object Iterator;
            internal Transform Container;
            internal Progression Progression;
            internal bool ProgressionRead;
            internal bool Suspended;
            internal readonly List<Row> Rows = new List<Row>();
        }

        private sealed class Row
        {
            internal int Slot;
            internal int Index;
            internal CHIP Chip;
            internal ItemDef Item;
            internal ChipRLabel Label;
            internal string Original;
            internal string Applied;
            internal Indicator? Status;
            internal bool? Uploaded;
            internal bool? LevelReward;
            internal bool Compact;
        }

        private void Awake()
        {
            try
            {
                members = new GameMembers();
                diagnostics = Config.Bind("Diagnostics", "LogRecipeRows", true,
                    "Log each newly bound recipe and each change in ownership evidence. Disable after testing.");
                compact = Config.Bind("Display", "CompactMarkers", false,
                    "Use [+] and [!] if full markers are too wide in VR.");
                instance = this;
                harmony = new Harmony(Guid);
                var existing = Harmony.GetPatchInfo(members.MoveNext);
                if (existing != null && existing.Owners.Count > 0)
                    Logger.LogWarning("Other CHIPR iterator patch owners: " + string.Join(", ", existing.Owners));
                harmony.Patch(members.MoveNext,
                    prefix: new HarmonyMethod(typeof(Plugin), nameof(BeforeMoveNext)),
                    postfix: new HarmonyMethod(typeof(Plugin), nameof(AfterMoveNext)));
                harmony.Patch(members.Closed, postfix: new HarmonyMethod(typeof(Plugin), nameof(AfterClosed)));
                SaveManager.ActiveProfileChanged += ProfileChanged;
                SceneManager.sceneUnloaded += SceneUnloaded;
                Logger.LogInfo($"CHIPR {Version} ready for supported H3VR2 v200596. Hub and Facility modes.");
            }
            catch (Exception ex)
            {
                StopPlugin();
                Logger.LogWarning("CHIPR indicators disabled during setup. " + ex);
                enabled = false;
            }
        }

        private static void BeforeMoveNext(object __instance, out int __state)
        {
            __state = -1;
            if (!instance)
                return;
            try { __state = instance.TrackIteration(__instance); }
            catch (Exception ex) { instance.WarnOnce(ex); }
        }

        private static void AfterMoveNext(object __instance, bool __result, int __state)
        {
            if (!instance || !__result || __state < 0)
                return;
            try { instance.BindItemYield(__instance, __state); }
            catch (Exception ex) { instance.WarnOnce(ex); }
        }

        private static void AfterClosed(ChipR __instance)
        {
            if (!instance)
                return;
            try { instance.Forget(__instance); }
            catch (Exception ex) { instance.WarnOnce(ex); }
        }

        private int TrackIteration(object iterator)
        {
            var app = (ChipR)members.App.GetValue(iterator);
            if (!app)
                return -1;
            if (views.TryGetValue(app, out var view) && ReferenceEquals(view.Iterator, iterator))
                return view.Container ? view.Container.childCount : -1;
            if ((int)members.State.GetValue(iterator) != 0 || !IsSupportedChipR(app))
                return -1;

            var container = (Transform)members.Container.GetValue(app);
            if (!container)
                return -1;
            Forget(app);
            views.Add(app, new View
            {
                Iterator = iterator, Container = container, Progression = new Progression(members)
            });
            if (diagnostics.Value)
                Diagnose(app.VendOS.InHubMode ? "Started a Hub CHIPR refresh." : "Started a Facility CHIPR refresh.");
            return container.childCount;
        }

        private bool IsSupportedChipR(ChipR app)
        {
            var vendos = app.VendOS;
            if (!vendos || !vendos.Vendo || !app.IsCurrentApp || !app.isActiveAndEnabled ||
                !vendos.UseResources)
                return false;
            var scene = SceneSettings.Current;
            if (!scene)
                return false;
            if (vendos.InHubMode)
            {
                if (!hubMode)
                    hubMode = CommonGameModes.Hub;
                return scene.GameModeDef == hubMode;
            }
            if (!facilityMode)
                facilityMode = CommonGameModes.Facility;
            return scene.GameModeDef == facilityMode;
        }

        private void BindItemYield(object iterator, int previousChildren)
        {
            if ((int)members.State.GetValue(iterator) != GameMembers.ItemYield)
                return;
            var app = (ChipR)members.App.GetValue(iterator);
            if (!app || !views.TryGetValue(app, out var view) || !ReferenceEquals(view.Iterator, iterator) ||
                !view.Container || !IsSupportedChipR(app))
                return;

            var slot = (int)members.Slot.GetValue(iterator);
            var chip = (CHIP)members.Chip.GetValue(iterator);
            var index = (int)members.ItemIndex.GetValue(iterator);
            if (!TryGetItem(app, slot, chip, index, out var item))
            {
                Diagnose($"Skipped item row whose CHIP binding changed at port {slot + 1}, item {index}.");
                return;
            }
            var count = view.Container.childCount;
            var label = count > previousChildren ? view.Container.GetChild(count - 1).GetComponent<ChipRLabel>() : null;
            var hasSpawnerDefinition = item.TryGetProperty(typeof(ItemSpawnerDef), out var property) &&
                property is ItemSpawnerDef def && def;
            var name = hasSpawnerDefinition ? ((ItemSpawnerDef)property).ItemName : item.name;
            var expected = "<b>ITEM [" + index.ToString(CultureInfo.CurrentCulture) + "]</b>: " + name;
            if (!label || !string.Equals(label.Text, expected, StringComparison.Ordinal))
            {
                Diagnose($"Skipped a row whose label differed from the game template at port {slot + 1}, item {index}.");
                return;
            }

            var row = new Row { Slot = slot, Index = index, Chip = chip, Item = item, Label = label, Original = expected };
            if (!view.ProgressionRead)
                RefreshProgression(app, view);
            Paint(row, view.Progression);
            view.Rows.Add(row);
        }

        private static bool TryGetItem(ChipR app, int slot, CHIP chip, int index, out ItemDef item)
        {
            item = null;
            var attached = app.VendOS?.Vendo?.AttachedCHIPs;
            if (!chip || chip.IsBroken || attached == null || (uint)slot >= (uint)attached.Length ||
                attached[slot] != chip || chip.StoredItems == null || (uint)index >= (uint)chip.StoredItems.Count)
                return false;
            item = chip.StoredItems[index];
            return item;
        }

        private void Update()
        {
            if (views.Count == 0 || Time.unscaledTime < nextCheck)
                return;
            nextCheck = Time.unscaledTime + 0.5f;
            try
            {
                foreach (var pair in views)
                {
                    if (!pair.Key || !pair.Value.Container)
                    {
                        closedViews.Add(pair.Key);
                        continue;
                    }
                    var view = pair.Value;
                    if (!IsSupportedChipR(pair.Key))
                    {
                        // CHIPR can be hidden without rebuilding its rows when shown again.
                        if (!view.Suspended && view.Rows.Count > 0)
                            Diagnose("CHIPR became inactive with item rows retained.");
                        view.Suspended = true;
                        continue;
                    }
                    if (view.Suspended)
                    {
                        view.Suspended = false;
                        if (view.Rows.Count > 0)
                            Diagnose("CHIPR became active again. Rechecking retained item rows.");
                    }
                    RefreshRows(pair.Key, view);
                }
                foreach (var app in closedViews)
                    Forget(app);
            }
            catch (Exception ex) { WarnOnce(ex); }
            finally { closedViews.Clear(); }
        }

        private void RefreshRows(ChipR app, View view)
        {
            if (view.Rows.Count == 0)
                return;
            RefreshProgression(app, view);
            for (var i = view.Rows.Count - 1; i >= 0; --i)
            {
                var row = view.Rows[i];
                if (!row.Label || row.Label.transform.parent != view.Container ||
                    !TryGetItem(app, row.Slot, row.Chip, row.Index, out var item) || item != row.Item)
                {
                    Restore(row);
                    view.Rows.RemoveAt(i);
                }
                else if (row.Label.Text == (row.Applied ?? row.Original))
                {
                    Paint(row, view.Progression);
                }
                else
                {
                    view.Rows.RemoveAt(i);
                }
            }
        }

        private void RefreshProgression(ChipR app, View view)
        {
            try { view.Progression.Refresh(app, Diagnose); }
            catch (Exception ex) { WarnOnce(ex); }
            view.ProgressionRead = true;
        }

        private void Paint(Row row, Progression progression)
        {
            var id = row.Item.RefId;
            var validRecipe = !string.IsNullOrEmpty(id.RefId) &&
                row.Item.TryGetProperty(typeof(ItemSpawnerDef), out var property) &&
                property is ItemSpawnerDef def && def && def.Item == row.Item;
            bool? uploaded = validRecipe ? progression?.WasUploaded(id) : null;
            bool? levelReward = validRecipe ? progression?.IsLevelReward(row.Item, id) : null;
            var status = Ownership.Classify(validRecipe, uploaded, levelReward);
            var changed = row.Status != status || row.Uploaded != uploaded || row.LevelReward != levelReward;
            if (row.Status != status || row.Compact != compact.Value)
            {
                var text = Ownership.Format(row.Original, status, compact.Value);
                row.Label.Text = text;
                row.Applied = text;
                row.Compact = compact.Value;
            }
            row.Status = status;
            row.Uploaded = uploaded;
            row.LevelReward = levelReward;
            if (changed && diagnostics.Value)
                Diagnose($"Port {row.Slot + 1}, item {row.Index}: {id.RefId ?? "(no ID)"} -> {status}; " +
                    $"upload={Evidence(uploaded)}, levelReward={Evidence(levelReward)}, level={progression?.Level?.ToString() ?? "?"}.");
        }

        private static string Evidence(bool? value) => value.HasValue ? (value.Value ? "yes" : "no") : "?";

        private void ProfileChanged()
        {
            try
            {
                foreach (var view in views.Values)
                {
                    view.ProgressionRead = false;
                    foreach (var row in view.Rows)
                    {
                        if (row.Label && row.Label.Text == (row.Applied ?? row.Original))
                            Paint(row, null);
                    }
                }
                nextCheck = 0;
            }
            catch (Exception ex) { WarnOnce(ex); }
        }

        private void SceneUnloaded(Scene scene)
        {
            try
            {
                foreach (var pair in views)
                {
                    if (!pair.Key || !pair.Value.Container ||
                        pair.Key.gameObject.scene == scene || pair.Value.Container.gameObject.scene == scene)
                        closedViews.Add(pair.Key);
                }
                foreach (var app in closedViews)
                    Forget(app);
            }
            catch (Exception ex) { WarnOnce(ex); }
            finally { closedViews.Clear(); }
            facilityMode = null;
            hubMode = null;
        }

        private void Forget(ChipR app)
        {
            if (!views.TryGetValue(app, out var view))
                return;
            views.Remove(app);
            foreach (var row in view.Rows)
                Restore(row);
        }

        private static void Restore(Row row)
        {
            if (row.Label && row.Applied != null && row.Label.Text == row.Applied)
                row.Label.Text = row.Original;
        }

        private void ClearViews()
        {
            foreach (var view in views.Values)
                foreach (var row in view.Rows)
                    Restore(row);
            views.Clear();
        }

        private void Diagnose(string message)
        {
            if (diagnostics.Value)
                Logger.LogInfo(message);
        }

        private void WarnOnce(Exception ex)
        {
            if (warned)
                return;
            warned = true;
            Logger.LogWarning("A CHIPR indicator operation could not complete. " + ex);
        }

        private void OnDestroy() => StopPlugin();

        private void StopPlugin()
        {
            if (instance == this)
                instance = null;
            SaveManager.ActiveProfileChanged -= ProfileChanged;
            SceneManager.sceneUnloaded -= SceneUnloaded;
            try { harmony?.UnpatchSelf(); }
            catch (Exception ex) { WarnOnce(ex); }
            try { ClearViews(); }
            catch (Exception ex) { WarnOnce(ex); }
        }
    }
}
