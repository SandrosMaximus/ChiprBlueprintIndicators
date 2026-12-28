using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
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
[assembly: AssemblyFileVersion(ChiprBlueprintIndicators.Plugin.Version + "." + ChiprBlueprintIndicators.LocalBuild.FileRevision)]
[assembly: AssemblyInformationalVersion(ChiprBlueprintIndicators.Plugin.BuildVersion)]

namespace ChiprBlueprintIndicators
{
    [BepInPlugin(Guid, "CHIPR Blueprint Indicators", Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string Guid = "chipr.blueprint-indicators";
        internal const string Version = "1.0.1";
        internal const string BuildVersion = Version + LocalBuild.Suffix;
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
                    transpiler: new HarmonyMethod(typeof(Plugin), nameof(CaptureItemLabelWrite)));
                harmony.Patch(members.Closed, postfix: new HarmonyMethod(typeof(Plugin), nameof(AfterClosed)));
                SaveManager.ActiveProfileChanged += ProfileChanged;
                SceneManager.sceneUnloaded += SceneUnloaded;
                Logger.LogInfo($"CHIPR {BuildVersion} ready. Verified CHIPR row layout. Hub and Facility modes.");
            }
            catch (Exception ex)
            {
                StopPlugin();
                Logger.LogWarning("CHIPR indicators disabled during setup. " + ex);
                enabled = false;
            }
        }

        private static void BeforeMoveNext(object __instance)
        {
            if (!instance)
                return;
            try { instance.TrackIteration(__instance); }
            catch (Exception ex) { instance.WarnOnce(ex); }
        }

        private static IEnumerable<CodeInstruction> CaptureItemLabelWrite(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var caption = code.FindIndex(IsItemCaption);
            var setter = typeof(ChipRLabel).GetProperty(nameof(ChipRLabel.Text))?.GetSetMethod();
            var write = caption < 0 || setter == null ? -1 :
                code.FindIndex(caption + 1, instruction => instruction.Calls(setter));
            if (caption < 0 || caption != code.FindLastIndex(IsItemCaption) ||
                write < 0 || code[write].blocks.Count != 0)
                throw new InvalidOperationException("The live CHIPR patch could not identify the item label write.");

            // The original stack already holds the label and caption. Pass the iterator as the third argument.
            var writeItemLabel = typeof(Plugin).GetMethod(nameof(WriteItemLabel), BindingFlags.Static | BindingFlags.NonPublic);
            if (writeItemLabel == null)
                throw new MissingMethodException(typeof(Plugin).FullName, nameof(WriteItemLabel));
            var loadIterator = new CodeInstruction(OpCodes.Ldarg_0);
            loadIterator.labels.AddRange(code[write].labels);
            code[write] = new CodeInstruction(OpCodes.Call, writeItemLabel);
            code.Insert(write, loadIterator);
            return code;
        }

        private static bool IsItemCaption(CodeInstruction instruction) =>
            instruction.opcode == OpCodes.Ldstr && Equals(instruction.operand, "ITEM [");

        private static void WriteItemLabel(ChipRLabel label, string caption, object iterator)
        {
            label.Text = caption;
            if (!instance)
                return;
            try { instance.BindItemRow(iterator, label, caption); }
            catch (Exception ex) { instance.WarnOnce(ex); }
        }

        private static void AfterClosed(ChipR __instance)
        {
            if (!instance)
                return;
            try { instance.Forget(__instance); }
            catch (Exception ex) { instance.WarnOnce(ex); }
        }

        private void TrackIteration(object iterator)
        {
            if ((int)members.State.GetValue(iterator) != 0)
                return;
            var app = (ChipR)members.App.GetValue(iterator);
            if (!app || !IsSupportedChipR(app))
                return;

            var container = (Transform)members.Container.GetValue(app);
            if (!container)
                return;
            Forget(app);
            views.Add(app, new View
            {
                Iterator = iterator, Container = container, Progression = new Progression(members)
            });
            if (diagnostics.Value)
                Diagnose(app.VendOS.InHubMode ? "Started a Hub CHIPR refresh." : "Started a Facility CHIPR refresh.");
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

        private void BindItemRow(object iterator, ChipRLabel label, string caption)
        {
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
            if (!label || label.transform.parent != view.Container || !IsItemCaptionForIndex(caption, index))
            {
                Diagnose($"Skipped an item label with an unexpected parent or index at port {slot + 1}, item {index}.");
                return;
            }
            var original = label.Text;
            if (string.IsNullOrEmpty(original))
                return;

            var row = new Row { Slot = slot, Index = index, Chip = chip, Item = item, Label = label, Original = original };
            if (!view.ProgressionRead)
                RefreshProgression(app, view);
            Paint(row, view.Progression);
            view.Rows.Add(row);
        }

        private static bool IsItemCaptionForIndex(string caption, int index) =>
            caption != null && caption.StartsWith(
                "<b>ITEM [" + index.ToString(CultureInfo.CurrentCulture) + "]</b>: ", StringComparison.Ordinal);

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
