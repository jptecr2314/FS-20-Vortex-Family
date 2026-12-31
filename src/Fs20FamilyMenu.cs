using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using NuclearOption.MissionEditorScripts.Buttons;
using NuclearOption.Networking;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace JpT.NuclearOption.VortexConventional
{
    // The B tile opens the native A/B/C/T variant tiles.
    public sealed class Fs20FamilyMenu : MonoBehaviour
    {
        // A late definition can miss the native Initialize snapshot. Refresh only updates
        // existing buttons. Recover this family's missing entries without re-initializing
        // the inventory (which also subscribes to reserve notifications).
        private sealed class LateRoster : MonoBehaviour
        {
            private static readonly string[] Keys = Fs20VariantPolicy.Keys;
            private const string Donor = "SmallFighter1";
            private AircraftInventoryMenu owner;
            private Player pilot;
            private HoverText hover;
            private List<AircraftSelectionButton> buttons;
            private List<AircraftDefinition> snapshot;
            private GameObject prefab;
            private float next;
            private readonly List<string> missing = new List<string>();
            internal static void Bind(AircraftInventoryMenu menu, Player local, HoverText tip,
                List<AircraftSelectionButton> current)
            {
                var pending = menu.GetComponent<LateRoster>();
                if (pending) pending.enabled = false;
                if (!local || current == null || !current.Exists(b => b && b.definition?.jsonKey == Donor)) return;
                var original = (List<AircraftDefinition>)AccessTools.Field(typeof(AircraftInventoryMenu),"sortedAircraftList").GetValue(menu);
                foreach (string key in Keys)
                {
                    if (key == Donor || original.Exists(d => d && d.jsonKey == key) ||
                        current.Exists(b => b && b.definition?.jsonKey == key)) continue;
                    if (!pending) pending = menu.gameObject.AddComponent<LateRoster>();
                    if (!pending.enabled || !pending.owner)
                    {
                        pending.owner = menu;
                        pending.pilot = local;
                        pending.hover = tip;
                        pending.snapshot = original;
                        pending.buttons = current;
                        pending.prefab = (GameObject)AccessTools.Field(typeof(AircraftInventoryMenu),"buttonPrefab").GetValue(menu);
                        pending.missing.Clear();
                        pending.enabled = true;
                        pending.next = 0;
                    }
                    pending.missing.Add(key);
                }
            }

            private void LateUpdate()
            {
                if (Time.unscaledTime < next) return;
                next = Time.unscaledTime + .45f;
                if (!owner || !pilot || !prefab || !owner.buttonsContainer || !owner.isActiveAndEnabled ||
                    !owner.buttonsContainer.gameObject.activeInHierarchy || Encyclopedia.i == null ||
                    Encyclopedia.i.aircraft == null || Encyclopedia.Lookup == null) return;
                bool changed = false;
                for (int i = missing.Count - 1; i >= 0; i--)
                {
                    string key = missing[i];
                    if (!Encyclopedia.Lookup.TryGetValue(key, out var asset) ||
                        !(asset is AircraftDefinition def) || !def || !def.unitPrefab ||
                        !Encyclopedia.i.aircraft.Contains(def) || def.NotAllowed(MissionManager.AllowEventContent)) continue;
                    if (!buttons.Exists(b => b && b.definition?.jsonKey == key))
                    {
                        var tile = Instantiate(prefab, owner.buttonsContainer);
                        try
                        {
                            var button = tile.GetComponent<AircraftSelectionButton>();
                            button.definition = def;
                            button.Initialize(owner,pilot,hover);
                            buttons.Add(button);
                        }
                        catch
                        {
                            Destroy(tile);
                            enabled = false;
                            throw;
                        }
                    }
                    if (!snapshot.Contains(def)) snapshot.Add(def);
                    missing.RemoveAt(i);
                    changed = true;
                }
                if (missing.Count == 0) enabled = false;
                if (!changed) return;
                var selected = (AircraftDefinition)AccessTools.Field(typeof(AircraftInventoryMenu),"selectedType").GetValue(owner);
                var group = owner.GetComponent<Fs20FamilyMenu>() ?? owner.gameObject.AddComponent<Fs20FamilyMenu>();
                group.Rebuild(owner,buttons,pilot,hover);
                owner.Refresh();
                Debug.Log("[Fs20FamilyMenu] Recovered late hangar entries. Pending: " + missing.Count);
            }
        }


        // Shared Airframes reads these fields by reflection.
        private AircraftSelectionButton family;
        private Player player;
        private readonly List<AircraftSelectionButton> models = new List<AircraftSelectionButton>();
        private readonly List<Row> rows = new List<Row>();
        private AircraftInventoryMenu inventory;
        private AircraftSelectionMenu selection;
        private RectTransform popup, panel, canvasRect;
        private GameObject backend, previousFocus;
        private AircraftDefinition selected;
        private bool expanded;
        private GameObject nativeTooltip;
        private Canvas tooltipCanvas;
        private bool createdTooltipCanvas, tooltipRaised, oldOverride;
        private int oldOrder, oldLayer;
        private float refreshAt;
        private int anLevel;
        private List<AircraftSelectionButton> sourceButtons;
        private HoverText sourceHover;
        private static readonly System.Reflection.FieldInfo Label = Fs20Tuning.Field(typeof(AircraftSelectionButton), "label");
        private static readonly System.Reflection.FieldInfo Icon = Fs20Tuning.Field(typeof(AircraftSelectionButton), "image");
        private static readonly System.Reflection.FieldInfo Selection = Fs20Tuning.Field(typeof(AircraftInventoryMenu), "selectionMenu");
        private static readonly System.Reflection.FieldInfo OwnedValue = Fs20Tuning.Field(typeof(AircraftSelectionButton), "ownedValue");
        private sealed class Row
        {
            internal AircraftSelectionButton Model;
            internal Button Button;
            internal AircraftSelectionButton View;
        }

        internal void Rebuild(AircraftInventoryMenu menu, List<AircraftSelectionButton> buttons, Player localPlayer, HoverText hover)
        {
            Close();
            // Return every original native button before destroying the old
            // portal, including variants that have just become hidden.
            foreach (var model in buttons)
                if (model != null && ((backend != null && model.transform.IsChildOf(backend.transform)) || (popup != null && model.transform.IsChildOf(popup))))
                    model.transform.SetParent(menu.buttonsContainer, false);
            anLevel=AnBay.Level;
            sourceButtons=buttons;sourceHover=hover;inventory=menu;player=localPlayer;
            models.Clear();
            rows.Clear();
            var nextTooltip = hover == null ? null : (GameObject)Fs20Tuning.Field(typeof(HoverText), "hover").GetValue(hover);
            if (nextTooltip != nativeTooltip)
            {
                ReleaseTooltip();
                nativeTooltip = nextTooltip;
            }

            foreach (string key in new[]
            {
                "JP_FS20_A", "JP_FS20_AHS", "SmallFighter1",
                "JP_FS20_CTOL", "JP_FS20_CHS", "JP_FS20_T",
                "JP_FS20_NA", Fs20EPlugin.Key, Fs20EPlugin.ExKey,
                Fs20EEscort.Ef20gTanks.AircraftKey, Fq20Airframe.Key, AnBay.Key
            })
            {
                var model = buttons.FirstOrDefault(b => b && b.definition?.jsonKey == key);
                if (model != null && Fs20VariantAvailability.Selectable(model.definition,localPlayer))
                    models.Add(model);
            }

            family = buttons.FirstOrDefault(b => b && b.definition?.jsonKey == "SmallFighter1");
            if (family == null)
                return;
            var canvas = menu.GetComponentInParent<Canvas>(true);
            if (canvas == null)
                return;
            canvas = canvas.rootCanvas;
            canvasRect = (RectTransform)canvas.transform;
            inventory = menu;
            player = localPlayer;
            selection = (AircraftSelectionMenu)Selection.GetValue(menu);
            if(selection) AnBadge.BindTitle((TMPro.TMP_Text)Fs20Tuning.Field(typeof(AircraftSelectionMenu),"aircraftName").GetValue(selection));
            // Detach reused buttons before deferred destruction of their old container.
            foreach (var model in models)
                if ((backend != null && model.transform.IsChildOf(backend.transform)) || (popup != null && model.transform.IsChildOf(popup)))
                    model.transform.SetParent(menu.buttonsContainer, false);
            if (backend != null)
                DisposeOwned(backend);
            if (popup != null)
                DisposeOwned(popup.gameObject);
            backend = new GameObject("FS-20 native selection backends");
            backend.transform.SetParent(menu.transform, false);
            backend.SetActive(false);
            foreach (var model in buttons)
                if (model != null && model != family && Fs20VariantPolicy.Keys.Contains(model.definition?.jsonKey))
                    model.transform.SetParent(backend.transform, false);
            family.gameObject.SetActive(models.Count > 0);
            ((Text)Label.GetValue(family)).text = "FS-20";
            var toggle = family.GetComponent<Button>();
            toggle.onClick = new Button.ButtonClickedEvent();
            toggle.onClick.AddListener(Toggle);
            family.GetComponent<ShowHoverText>().SetText("FS-20 Vortex\nSelect variant");
            popup = Rect("FS-20 variant overlay", canvas.transform);
            popup.pivot = canvasRect.pivot;
            Stretch(popup);
            // Root-canvas portal, outside grid layouts and clipping masks.
            var layer = popup.gameObject.AddComponent<Canvas>();
            layer.overrideSorting = true;
            layer.sortingLayerID = canvas.sortingLayerID;
            layer.sortingOrder = canvas.sortingOrder + 50;
            layer.worldCamera = canvas.worldCamera;
            popup.gameObject.AddComponent<GraphicRaycaster>();
            var shade = popup.gameObject.AddComponent<Image>();
            shade.color = Color.clear;
            var outside = popup.gameObject.AddComponent<Button>();
            outside.targetGraphic = shade;
            outside.transition = Selectable.Transition.None;
            outside.onClick.AddListener(Close);
            outside.navigation = new Navigation
            {
                mode = Navigation.Mode.None
            };
            panel = Rect("FS-20 native variant tiles", popup);
            panel.anchorMin = panel.anchorMax = canvasRect.pivot;
            panel.pivot = new Vector2(0, 1);
            var background = panel.gameObject.AddComponent<Image>();
            // Native tile sprites remain translucent at alpha=1; use an opaque quad.
            background.sprite = null;
            background.type = Image.Type.Simple;
            background.material = null;
            background.color = Color.black;
            var blocker = panel.gameObject.AddComponent<Button>();
            blocker.targetGraphic = background;
            blocker.transition = Selectable.Transition.None;
            blocker.navigation = new Navigation
            {
                mode = Navigation.Mode.None
            };
            foreach (var model in models)
            {
                // Keep the original B as launcher; reuse the native A/C/T buttons.
                var view = model == family ? Instantiate(model, panel, false) : model;
                view.transform.SetParent(panel, false);
                view.Initialize(menu, player, hover);
                if(view.definition?.jsonKey==AnBay.Key)
                    AnBadge.BindTile((Text)Label.GetValue(view),(RectTransform)view.transform);
                var button = view.GetComponent<Button>();
                button.onClick = new Button.ButtonClickedEvent();
                var captured = model;
                button.onClick.AddListener(() => Choose(captured));
                AddCancel(view.gameObject);
                rows.Add(new Row { Model = model, View = view, Button = button });
            }

            int columns = Fs20VariantOverlayLayout.Columns(rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                int rowStart = i < columns ? 0 : columns;
                int rowLength = Mathf.Min(columns, rows.Count - rowStart);
                int column = i - rowStart;
                rows[i].Button.navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnLeft = rows[rowStart + (column + rowLength - 1) % rowLength].Button,
                    selectOnRight = rows[rowStart + (column + 1) % rowLength].Button,
                    selectOnUp = rowStart == 0 ? null : rows[column].Button,
                    selectOnDown = rowStart == 0 && rows.Count > columns
                        ? rows[Mathf.Min(i + columns, rows.Count - 1)].Button : null
                };
            }
            popup.gameObject.SetActive(false);
            expanded = false;
        }

        private bool Available(AircraftSelectionButton model) => Fs20VariantAvailability.Selectable(model.definition,player) && selection != null && selection.CanFlyAircraft(model.definition);
        private void Choose(AircraftSelectionButton model)
        {
            if (!Fs20VariantAvailability.Selectable(model.definition,player)) return;
            inventory.OnAircraftButtonClick(model);
            Close();
        }

        private void Toggle()
        {
            if (expanded)
                Close();
            else
                Open();
        }

        private void Open()
        {
            if (popup == null || family == null || canvasRect == null || rows.Count == 0)
                return;
            previousFocus = EventSystem.current == null ? null : EventSystem.current.currentSelectedGameObject;
            var corners = new Vector3[4];
            ((RectTransform)family.transform).GetWorldCorners(corners);
            var local = corners.Select(p => canvasRect.InverseTransformPoint(p)).ToArray();
            var b = canvasRect.rect;
            var layout = Fs20VariantOverlayLayout.Fit(b.xMin, b.yMin, b.xMax, b.yMax, local.Min(p => p.x), local.Max(p => p.x), local.Max(p => p.y), rows.Count, local.Max(p => p.x) - local.Min(p => p.x), local.Max(p => p.y) - local.Min(p => p.y));
            panel.anchoredPosition = new Vector2(layout.X, layout.Y);
            panel.sizeDelta = new Vector2(layout.Width, layout.Height);
            int columns = Fs20VariantOverlayLayout.Columns(rows.Count);
            for (int i = 0; i < rows.Count; i++)
                TopLeft((RectTransform)rows[i].View.transform, layout.ColumnLeft(i % columns),
                    layout.RowTop(i / columns), layout.TileWidth, layout.RowHeight);
            expanded = true;
            popup.gameObject.SetActive(true);
            RefreshRows();
            RaiseTooltip();
            if (rows.Count > 0)
                rows[0].Button.Select();
        }

        internal void Close()
        {
            RestoreTooltip();
            expanded = false;
            if (popup != null)
                popup.gameObject.SetActive(false);
            if (previousFocus != null && previousFocus.activeInHierarchy && EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(previousFocus);
            previousFocus = null;
        }

        internal void Refresh(AircraftDefinition selectionType)
        {
            if (inventory != null && sourceButtons != null && sourceButtons.Any(b => b != null && Fs20VariantPolicy.Keys.Contains(b.definition?.jsonKey) &&
                    models.Contains(b) != Fs20VariantAvailability.Selectable(b.definition,player)))
                Rebuild(inventory,sourceButtons,player,sourceHover);
            bool changed = selected != selectionType;
            selected = selectionType;
            if (family == null || player == null || models.Count == 0)
                return;
            bool selectedFamily = models.Any(m => selected == m.definition);
            family.Setup(models.Any(m => player.OwnsAirframe(m.definition, true)), models.Any(Available));
            family.SetActive(selectedFamily);
            int owned = player.OwnedAirframeTypeCount(family.definition, true);
            ((Text)OwnedValue.GetValue(family)).text = owned > 0 ? owned.ToString() : "";
            if (changed && !selectedFamily && expanded)
                Close();
            if (expanded)
                RefreshRows();
        }

        private void RefreshRows()
        {
            if (player == null)
                return;
            foreach (var row in rows)
            {
                row.View.Setup(player.OwnsAirframe(row.Model.definition, true), Available(row.Model));
                row.View.SetActive(selected == row.Model.definition);
            }
        }

        private void Update()
        {
            if (inventory && selection && family && player && sourceButtons!=null && anLevel!=AnBay.Level)
            {
                bool wasOpen=expanded;
                bool onAn=selection.GetSelectedType()?.jsonKey==AnBay.Key;
                Rebuild(inventory,sourceButtons,player,sourceHover);
                if(onAn)selection.SetSelectedType(anLevel>0 ? selection.GetSelectedType() : family.definition);
                if(wasOpen)Open();
            }
            if (!expanded)
                return;
            if (inventory == null || family == null || !family.gameObject.activeInHierarchy)
            {
                Close();
                return;
            }

            if (Time.unscaledTime >= refreshAt)
            {
                refreshAt = Time.unscaledTime + .25f;
                RefreshRows();
            }
        }

        private void OnDisable()
        {
            Close();
        }

        private void RaiseTooltip()
        {
            if (nativeTooltip == null || popup == null)
                return;
            tooltipCanvas = nativeTooltip.GetComponent<Canvas>();
            if (tooltipCanvas == null)
            {
                tooltipCanvas = nativeTooltip.AddComponent<Canvas>();
                createdTooltipCanvas = true;
            }

            oldOverride = tooltipCanvas.overrideSorting;
            oldOrder = tooltipCanvas.sortingOrder;
            oldLayer = tooltipCanvas.sortingLayerID;
            var overlay = popup.GetComponent<Canvas>();
            tooltipCanvas.overrideSorting = true;
            tooltipCanvas.sortingLayerID = overlay.sortingLayerID;
            tooltipCanvas.sortingOrder = overlay.sortingOrder + 1;
            tooltipRaised = true;
        }

        private void RestoreTooltip()
        {
            if (!tooltipRaised || tooltipCanvas == null)
                return;
            tooltipCanvas.overrideSorting = oldOverride;
            tooltipCanvas.sortingOrder = oldOrder;
            tooltipCanvas.sortingLayerID = oldLayer;
            tooltipRaised = false;
        }

        private void ReleaseTooltip()
        {
            RestoreTooltip();
            if (createdTooltipCanvas && tooltipCanvas != null)
                DisposeOwned(tooltipCanvas);
            tooltipCanvas = null;
            createdTooltipCanvas = false;
            nativeTooltip = null;
        }

        private void OnDestroy()
        {
            ReleaseTooltip();
            if (popup != null)
                DisposeOwned(popup.gameObject);
            if (backend != null)
                DisposeOwned(backend);
        }

        private static void DisposeOwned(Object target)
        {
            if (target == null) return;
            if (Application.isPlaying) Destroy(target); else DestroyImmediate(target);
        }

        private void AddCancel(GameObject target)
        {
            (target.GetComponent<Fs20OverlayCancel>() ?? target.AddComponent<Fs20OverlayCancel>()).Owner = this;
        }

        private static RectTransform Rect(string name, Transform parent)
        {
            var r = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            r.SetParent(parent, false);
            r.gameObject.layer = parent.gameObject.layer;
            return r;
        }

        private static void Stretch(RectTransform r)
        {
            r.anchorMin = Vector2.zero;
            r.anchorMax = Vector2.one;
            r.offsetMin = r.offsetMax = Vector2.zero;
        }

        private static void TopLeft(RectTransform r, float x, float y, float width, float height)
        {
            r.anchorMin = r.anchorMax = new Vector2(0, 1);
            r.pivot = new Vector2(0, 1);
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(width, height);
        }

        private static System.IDisposable initHook, refreshHook;
        private delegate void InitializeNext(AircraftInventoryMenu menu, Player player);
        private delegate void RefreshNext(AircraftInventoryMenu menu);

        // Stay on the native button list, including when another UI supplies the layout.
        // A later failed HarmonyX rebuild may drop an earlier, valid postfix.
        // Subscribe once outside that chain and always finish the native call first.
        internal static void Install(Fs20Modules report)
        {
            report.Run(Fs20Modules.Hangar, "Initialize", () =>
            {
                var init = AccessTools.DeclaredMethod(typeof(AircraftInventoryMenu), "Initialize", new[] { typeof(Player) });
                if (MenuFields.Buttons == null || MenuFields.Pilot == null || MenuFields.Hover == null || MenuFields.Selected == null)
                    throw new System.MissingFieldException("AircraftInventoryMenu.Initialize fields");
                initHook = Fs20SharedMethods.Wrap(init, AccessTools.DeclaredMethod(typeof(Fs20FamilyMenu), nameof(InitializeCompat)));
                report.Watch(Fs20Modules.Hangar, init);
            });
            report.Run(Fs20Modules.Hangar, "Refresh", () =>
            {
                var refresh = AccessTools.DeclaredMethod(typeof(AircraftInventoryMenu), "Refresh", System.Type.EmptyTypes);
                if (MenuFields.Selected == null) throw new System.MissingFieldException("AircraftInventoryMenu.selectedType");
                refreshHook = Fs20SharedMethods.Wrap(refresh, AccessTools.DeclaredMethod(typeof(Fs20FamilyMenu), nameof(RefreshCompat)));
                report.Watch(Fs20Modules.Hangar, refresh);
            });
        }

        internal static void Uninstall()
        {
            try { initHook?.Dispose(); }
            finally { initHook = null; refreshHook?.Dispose(); refreshHook = null; }
        }

        private static class MenuFields
        {
            internal static readonly System.Reflection.FieldInfo Buttons = AccessTools.Field(typeof(AircraftInventoryMenu), "listAircraftButtons");
            internal static readonly System.Reflection.FieldInfo Pilot = AccessTools.Field(typeof(AircraftInventoryMenu), "localPlayer");
            internal static readonly System.Reflection.FieldInfo Hover = AccessTools.Field(typeof(AircraftInventoryMenu), "hoverText");
            internal static readonly System.Reflection.FieldInfo Selected = AccessTools.Field(typeof(AircraftInventoryMenu), "selectedType");
        }

        private static void InitializeCompat(InitializeNext next, AircraftInventoryMenu menu, Player player)
        {
            next(menu, player);
            if (!menu) return;
            InitializePatch.Postfix(menu, (List<AircraftSelectionButton>)MenuFields.Buttons.GetValue(menu),
                (Player)MenuFields.Pilot.GetValue(menu), (HoverText)MenuFields.Hover.GetValue(menu),
                (AircraftDefinition)MenuFields.Selected.GetValue(menu));
        }

        private static void RefreshCompat(RefreshNext next, AircraftInventoryMenu menu)
        {
            next(menu);
            if (menu) RefreshPatch.Postfix(menu, (AircraftDefinition)MenuFields.Selected.GetValue(menu));
        }

        internal static class InitializePatch
        {
            internal static void Postfix(AircraftInventoryMenu __instance, List<AircraftSelectionButton> ___listAircraftButtons, Player ___localPlayer, HoverText ___hoverText, AircraftDefinition ___selectedType)
            {
                if (!__instance || !___localPlayer || ___listAircraftButtons == null) return;
                LateRoster.Bind(__instance,___localPlayer,___hoverText,___listAircraftButtons);
                var group = __instance.GetComponent<Fs20FamilyMenu>() ?? __instance.gameObject.AddComponent<Fs20FamilyMenu>();
                group.Rebuild(__instance, ___listAircraftButtons, ___localPlayer, ___hoverText);
                group.Refresh(___selectedType);
            }
        }

        internal static class RefreshPatch
        {
            internal static void Postfix(AircraftInventoryMenu __instance, AircraftDefinition ___selectedType)
            {
                __instance.GetComponent<Fs20FamilyMenu>()?.Refresh(___selectedType);
            }
        }
    }

    public sealed class Fs20OverlayCancel : MonoBehaviour, ICancelHandler
    {
        internal Fs20FamilyMenu Owner;
        public void OnCancel(BaseEventData eventData)
        {
            if (Owner != null)
                Owner.Close();
            eventData.Use();
        }
    }
}
