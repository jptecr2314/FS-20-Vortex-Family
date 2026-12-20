using System;
using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Vortex.StrikeCrew
{
    internal sealed class Fs20CrewSelector : MonoBehaviour
    {
        private static readonly AccessTools.FieldRef<AircraftSelectionMenu, Button> FlyButton =
            AccessTools.FieldRefAccess<AircraftSelectionMenu, Button>("flyButton");
        private static readonly AccessTools.FieldRef<AircraftSelectionMenu, TMP_Text> LoadoutValue =
            AccessTools.FieldRefAccess<AircraftSelectionMenu, TMP_Text>("loadoutValue");
        private static readonly AccessTools.FieldRef<AircraftSelectionMenu, AircraftInventoryMenu> Inventory =
            AccessTools.FieldRefAccess<AircraftSelectionMenu, AircraftInventoryMenu>("aircraftInventoryMenu");
        private static readonly AccessTools.FieldRef<AircraftSelectionMenu, Airbase> SelectedAirbase =
            AccessTools.FieldRefAccess<AircraftSelectionMenu, Airbase>("airbase");
        private static readonly AccessTools.FieldRef<AircraftInventoryMenu, AircraftSelectionMenu> InventorySelection =
            AccessTools.FieldRefAccess<AircraftInventoryMenu, AircraftSelectionMenu>("selectionMenu");
        private static readonly AccessTools.FieldRef<AircraftInventoryMenu, AircraftDefinition> InventoryType =
            AccessTools.FieldRefAccess<AircraftInventoryMenu, AircraftDefinition>("selectedType");
        private static readonly AccessTools.FieldRef<AircraftInventoryMenu, Button> BuyButton =
            AccessTools.FieldRefAccess<AircraftInventoryMenu, Button>("buyButton");
        private static readonly AccessTools.FieldRef<AircraftInventoryMenu, Button> RequisitionButton =
            AccessTools.FieldRefAccess<AircraftInventoryMenu, Button>("requestButton");
        private static readonly Action<AircraftSelectionMenu> HideSelection = AccessTools.MethodDelegate<Action<AircraftSelectionMenu>>(
            AccessTools.Method(typeof(AircraftSelectionMenu), "HideSelection"));
        private static Fs20CrewSelector current;

        private readonly Vector3[] corners = new Vector3[4];
        private readonly List<Rect> obstacles = new List<Rect>(4);
        private readonly List<float> candidateX = new List<float>(11);
        private readonly List<float> candidateY = new List<float>(11);
        private AircraftSelectionMenu menu;
        private RectTransform root, canvas, panel, fly, stats, inventoryTiles;
        private Button pilot, wso, cancel, buy, requisition;
        private TMP_Text status;
        private Color roleColor;
        private bool inventoryHidden, restoreBuy, restoreRequisition;
        private bool? laidOutQueued;
        private bool laidOutWso, laidOutStatus;
        private AircraftDefinition soloWsoFor;
        private bool soloLaunchRejected;
        private MonoBehaviour familyPicker;
        private bool familyPickerWasOpen;
        private bool suppressHeldPause;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(AircraftSelectionMenu), nameof(AircraftSelectionMenu.Initialize)),
                postfix: Patch(nameof(AfterInitialize)));
            harmony.Patch(AccessTools.Method(typeof(AircraftSelectionMenu), "Update"),
                postfix: Patch(nameof(AfterUpdate)));
            harmony.Patch(AccessTools.Method(typeof(AircraftSelectionMenu), "UpdateReadouts"),
                prefix: Patch(nameof(BeforeUpdateReadouts)));
            harmony.Patch(AccessTools.Method(typeof(AircraftSelectionMenu), nameof(AircraftSelectionMenu.FlyAircraft)),
                prefix: Patch(nameof(BeforeFly)));
            harmony.Patch(AccessTools.Method(typeof(AircraftSelectionMenu), nameof(AircraftSelectionMenu.ReturnToMap)),
                prefix: Patch(nameof(BeforeReturnToMap)));
            harmony.Patch(AccessTools.Method(typeof(AircraftInventoryMenu), nameof(AircraftInventoryMenu.SetSelectedType)),
                postfix: Patch(nameof(AfterInventorySelection)));
            var inventoryGuard = Patch(nameof(BeforeInventoryAction));
            harmony.Patch(AccessTools.Method(typeof(AircraftInventoryMenu), nameof(AircraftInventoryMenu.BuyAirframe)), prefix: inventoryGuard);
            harmony.Patch(AccessTools.Method(typeof(AircraftInventoryMenu), nameof(AircraftInventoryMenu.RequestAirframe)), prefix: inventoryGuard);
        }

        private static HarmonyMethod Patch(string name) => new HarmonyMethod(typeof(Fs20CrewSelector), name);

        internal static Airbase HideForBoarding()
        {
            if (!current || !current.menu || !current.menu.isActiveAndEnabled) return null;
            var selection = current.menu;
            var airbase = SelectedAirbase(selection);
            HideSelection(selection);
            selection.gameObject.SetActive(false);
            return airbase;
        }

        private static bool IsTandem(AircraftDefinition aircraft) =>
            aircraft && Fs20EPlugin.IsEFamily(aircraft.jsonKey);

        private static void AfterInitialize(AircraftSelectionMenu __instance)
        {
            if (!Fs20Multicrew.Instance ||
                (GameManager.gameState != GameState.Multiplayer && GameManager.gameState != GameState.SinglePlayer)) return;
            var controls = __instance.GetComponent<Fs20CrewSelector>();
            if (!controls)
            {
                controls = __instance.gameObject.AddComponent<Fs20CrewSelector>();
                controls.Bind(__instance);
            }
            current = controls;
        }

        private static void AfterUpdate(AircraftSelectionMenu __instance)
        {
            var controls = __instance.GetComponent<Fs20CrewSelector>();
            if (controls && GameManager.playerInput?.GetButton("Pause") != true) controls.suppressHeldPause = false;
            if (!MayFlyMultiplayer(__instance) && FlyButton(__instance))
                FlyButton(__instance).interactable = false;
        }

        // DelayedUpdateStats can resume after Fly has destroyed the selector.
        private static bool BeforeUpdateReadouts(AircraftSelectionMenu __instance) =>
            __instance && FlyButton(__instance);

        private static bool BeforeFly(AircraftSelectionMenu __instance)
        {
            if (!InventoryMatches(__instance)) return false;
            var definition = __instance.GetSelectedType();
            var controls = __instance.GetComponent<Fs20CrewSelector>();
            if (GameManager.gameState == GameState.SinglePlayer && controls && definition &&
                controls.soloWsoFor == definition)
            {
                var airbase = SelectedAirbase(__instance);
                bool ready = airbase && airbase.CanSpawnAircraft(definition) &&
                    Fs20Multicrew.Instance && Fs20Multicrew.Instance.PrepareSinglePlayerWso(definition, airbase);
                controls.soloLaunchRejected = !ready;
                if (!ready) controls.Refresh();
                return ready;
            }
            return MayFlyMultiplayer(__instance);
        }

        private static bool MayFlyMultiplayer(AircraftSelectionMenu __instance)
        {
            if (!InventoryMatches(__instance)) return false;
            var crew = Fs20Multicrew.Instance;
            if (GameManager.gameState != GameState.Multiplayer || !crew) return true;
            if (crew.IsSelectorBoarding) return false;
            if (!crew.IsQueuedFor(__instance.GetSelectedType())) return true;
            return !crew.QueuedAsWso && crew.IsMatched;
        }

        private static bool BeforeReturnToMap(AircraftSelectionMenu __instance)
        {
            var controls = __instance.GetComponent<Fs20CrewSelector>();
            var airbase = SelectedAirbase(__instance);
            if (controls && controls.familyPicker && airbase && !airbase.UnitDestroyed() && GameManager.GetLocalPlayer(out Player local) &&
                local.HQ == airbase.CurrentHQ)
            {
                bool pauseHeld = GameManager.playerInput?.GetButton("Pause") == true;
                if (pauseHeld && controls.suppressHeldPause) return false;
                if ((Input.GetKeyDown(KeyCode.Escape) || pauseHeld) &&
                    (controls.IsFamilyPickerOpen() || controls.familyPickerWasOpen))
                {
                    AccessTools.Method(controls.familyPicker.GetType(), "Close").Invoke(controls.familyPicker, null);
                    controls.familyPickerWasOpen = false;
                    controls.suppressHeldPause = pauseHeld;
                    return false;
                }
            }
            var crew = Fs20Multicrew.Instance;
            if (GameManager.gameState == GameState.Multiplayer && crew) crew.CancelSelectorBoarding();
            return true;
        }

        private static bool InventoryMatches(AircraftSelectionMenu selection)
        {
            var inventory = Inventory(selection);
            var preview = selection.GetSelectedType();
            var chosen = inventory ? InventoryType(inventory) : null;
            return !chosen || chosen == preview || (!IsTandem(chosen) && !IsTandem(preview));
        }

        private static void AfterInventorySelection(AircraftInventoryMenu __instance)
        {
            var selection = InventorySelection(__instance);
            var controls = selection ? selection.GetComponent<Fs20CrewSelector>() : null;
            if (controls) controls.OnSelectionChanged(controls.CrewDefinition());
        }

        private static bool BeforeInventoryAction(AircraftInventoryMenu __instance)
        {
            var selection = InventorySelection(__instance);
            return !selection || !IsCurrentWso(selection);
        }

        private static bool IsCurrentWso(AircraftSelectionMenu selection)
        {
            var crew = Fs20Multicrew.Instance;
            return GameManager.gameState == GameState.Multiplayer && crew &&
                (crew.IsSelectorBoarding || crew.QueuedAsWso && crew.IsQueuedFor(selection.GetSelectedType()));
        }

        private void Bind(AircraftSelectionMenu selection)
        {
            menu = selection;
            root = menu.transform as RectTransform;
            var parentCanvas = menu.GetComponentInParent<Canvas>(true);
            canvas = parentCanvas ? parentCanvas.rootCanvas.transform as RectTransform : root;
            var nativeFly = FlyButton(menu);
            var nativeStats = LoadoutValue(menu);
            fly = nativeFly ? nativeFly.transform as RectTransform : null;
            stats = nativeStats ? nativeStats.rectTransform : null;
            if (!root || !fly || !stats) return;

            var inventory = Inventory(menu);
            if (inventory)
            {
                buy = BuyButton(inventory);
                requisition = RequisitionButton(inventory);
                inventoryTiles = inventory.buttonsContainer as RectTransform;
                foreach (var component in inventory.GetComponents<MonoBehaviour>())
                    if (component && component.GetType().Name == "Fs20FamilyMenu") familyPicker = component;
            }

            var nativeText = nativeFly.GetComponentInChildren<TMP_Text>(true);
            if (!nativeText) nativeText = nativeStats;
            panel = MakeRect("FS-20 Crew Roles", root);
            panel.anchorMin = panel.anchorMax = root.pivot;
            panel.pivot = new Vector2(1f, 0f);
            var roleTemplate = requisition && requisition.targetGraphic is Image ? requisition : nativeFly;
            roleColor = roleTemplate.targetGraphic ? roleTemplate.targetGraphic.color : new Color(.23f, .40f, .20f, 1f);
            pilot = RoleButton("Pilot", roleTemplate, nativeText, () => ChooseRole(asWso: false));
            wso = RoleButton("WSO", roleTemplate, nativeText, () => ChooseRole(asWso: true));
            cancel = RoleButton("Cancel", nativeFly, nativeText, () => Fs20Multicrew.Instance?.CancelQueue());
            var statusRow = MakeRect("Crew Status", panel);
            var statusBackground = statusRow.gameObject.AddComponent<Image>();
            statusBackground.color = new Color(.022f, .035f, .029f, .91f);
            statusBackground.raycastTarget = false;
            status = Label(MakeRect("Label", statusRow), nativeText, string.Empty);
            status.alignment = TextAlignmentOptions.MidlineLeft;
            status.enableWordWrapping = true;
            status.fontSizeMax = 18f;
            Place(status.rectTransform, 0f, 1f, 0f, 1f, new Vector2(7f, 3f), new Vector2(-7f, -3f));
            menu.OnSelectedAircraftChange += OnSelectionChanged;
            Refresh();
        }

        private void OnSelectionChanged(AircraftDefinition definition)
        {
            // The native preview sends this event again when it rebuilds the same aircraft.
            if (soloWsoFor != definition)
            {
                soloWsoFor = null;
                soloLaunchRejected = false;
            }
            var crew = Fs20Multicrew.Instance;
            if (crew && crew.HasSelectorBooking && !crew.IsSelectorBookingFor(definition))
                crew.CancelSelectorBoarding();
            Refresh();
        }

        private void ChooseRole(bool asWso)
        {
            var crew = Fs20Multicrew.Instance;
            var definition = CrewDefinition();
            if (crew && IsTandem(definition))
            {
                if (GameManager.gameState == GameState.SinglePlayer)
                {
                    crew.DismissSoloBoardingNotice();
                    soloWsoFor = asWso ? definition : null;
                    soloLaunchRejected = false;
                }
                else if (crew.CrewQueueAvailable && !crew.IsSelectorBoarding) crew.QueueCrew(definition, asWso);
            }
            Refresh();
        }

        private AircraftDefinition CrewDefinition() => InventoryMatches(menu) && menu.CanFlyAircraft(menu.GetSelectedType())
            ? menu.GetSelectedType() : null;

        private bool IsFamilyPickerOpen() => familyPicker &&
            AccessTools.Field(familyPicker.GetType(), "popup").GetValue(familyPicker) is RectTransform popup &&
            popup && popup.gameObject.activeInHierarchy;

        private void LateUpdate()
        {
            familyPickerWasOpen = IsFamilyPickerOpen();
            Refresh();
        }

        private void Refresh()
        {
            if (!panel || !menu) return;
            var crew = Fs20Multicrew.Instance;
            var definition = CrewDefinition();
            bool solo = GameManager.gameState == GameState.SinglePlayer;
            bool visible = crew && (solo || crew.CrewQueueAvailable) && IsTandem(definition);
            bool queued = visible && !solo && crew.IsQueuedFor(definition);
            bool asWso = solo ? definition && soloWsoFor == definition : queued && crew.QueuedAsWso;
            SetInventoryHidden(queued && asWso);
            if (!visible)
            {
                SetActive(panel.gameObject, false);
                return;
            }
            string message = solo ? (asWso ? "AI pilot · Fly as WSO" : crew.SoloBoardingNotice) : crew.QueueStatus;
            if (solo && asWso && soloLaunchRejected)
                message = "WSO launch unavailable. Check the airframe and airbase.";
            if (queued && string.IsNullOrWhiteSpace(message))
                message = asWso ? "Waiting for a pilot…" : "Waiting for a WSO…";
            bool hasStatus = !string.IsNullOrWhiteSpace(message);
            if (!hasStatus) message = string.Empty;
            if (!PositionPanel(hasStatus))
            {
                SetActive(panel.gameObject, false);
                return;
            }
            SetActive(panel.gameObject, true);
            if (laidOutQueued != queued || laidOutWso != asWso || laidOutStatus != hasStatus)
                LayoutRoles(queued, solo, asWso, hasStatus);
            if (status.text != message) status.text = message;
        }

        private void LayoutRoles(bool queued, bool solo, bool asWso, bool hasStatus)
        {
            laidOutQueued = queued;
            laidOutWso = asWso;
            laidOutStatus = hasStatus;
            float roleWidth = queued ? 1f / 3f : .5f;
            const float rowHeight = 37f;
            var buttonTop = new Vector2(-2f, 0f);
            Place((RectTransform)pilot.transform, 0f, roleWidth, 1f, 1f, new Vector2(0f, -rowHeight), buttonTop);
            Place((RectTransform)wso.transform, roleWidth, roleWidth * 2f, 1f, 1f,
                new Vector2(2f, -rowHeight), queued ? buttonTop : Vector2.zero);
            if (queued)
                Place((RectTransform)cancel.transform, roleWidth * 2f, 1f, 1f, 1f,
                    new Vector2(2f, -rowHeight), Vector2.zero);
            var statusRow = (RectTransform)status.transform.parent;
            Place(statusRow, 0f, 1f, 0f, 1f, Vector2.zero, new Vector2(0f, -rowHeight - 2f));
            SetActive(statusRow.gameObject, hasStatus);
            var events = EventSystem.current;
            var previousFocus = events ? events.currentSelectedGameObject : null;
            SetActive(cancel.gameObject, queued);
            pilot.interactable = !queued;
            wso.interactable = !queued;
            SetRoleTint(pilot, (solo || queued) && !asWso);
            SetRoleTint(wso, asWso);
            if (events && queued && (previousFocus == pilot.gameObject || previousFocus == wso.gameObject))
                cancel.Select();
            else if (events && !queued && previousFocus == cancel.gameObject)
                pilot.Select();
        }

        private bool PositionPanel(bool hasStatus)
        {
            Rect bounds = Bounds(canvas);
            Rect flyRect = Bounds(fly);
            // The native layout can report the Fly widget outside the canvas on its first frame.
            if (!bounds.Contains(flyRect.center) || flyRect.width < 1f || flyRect.height < 1f) return false;
            bounds.xMin += 8f;
            bounds.xMax -= 8f;
            bounds.yMin += 8f;
            bounds.yMax -= 8f;
            if (bounds.width < 1f || bounds.height < 1f) return false;
            var size = new Vector2(
                Mathf.Min(bounds.width, Mathf.Max(225f, flyRect.width)),
                Mathf.Min(bounds.height, hasStatus ? 77f : 37f));
            var preferred = new Vector2(flyRect.xMax - size.x, Bounds(stats).yMax + 6f);

            obstacles.Clear();
            Avoid(fly);
            Avoid(buy ? buy.transform as RectTransform : null);
            Avoid(requisition ? requisition.transform as RectTransform : null);
            Avoid(inventoryTiles);

            float xmin = bounds.xMin, xmax = bounds.xMax - size.x;
            float ymin = bounds.yMin, ymax = bounds.yMax - size.y;
            candidateX.Clear();
            candidateY.Clear();
            candidateX.Add(preferred.x);
            candidateX.Add(xmin);
            candidateX.Add(xmax);
            candidateY.Add(preferred.y);
            candidateY.Add(ymin);
            candidateY.Add(ymax);
            foreach (var obstacle in obstacles)
            {
                candidateX.Add(obstacle.xMin - size.x);
                candidateX.Add(obstacle.xMax);
                candidateY.Add(obstacle.yMin - size.y);
                candidateY.Add(obstacle.yMax);
            }

            Vector2 origin = new Vector2(Mathf.Clamp(preferred.x, xmin, xmax), Mathf.Clamp(preferred.y, ymin, ymax));
            float best = float.PositiveInfinity;
            foreach (float x in candidateX)
            foreach (float y in candidateY)
            {
                var point = new Vector2(Mathf.Clamp(x, xmin, xmax), Mathf.Clamp(y, ymin, ymax));
                float distance = (point - preferred).sqrMagnitude;
                if (distance >= best) continue;
                if (!IsClear(new Rect(point, size))) continue;
                origin = point;
                best = distance;
            }

            if (float.IsPositiveInfinity(best)) return false;
            var position = new Vector2(origin.x + size.x, origin.y);
            if (panel.anchoredPosition != position) panel.anchoredPosition = position;
            if (panel.sizeDelta != size) panel.sizeDelta = size;
            return true;
        }

        private bool IsClear(Rect candidate)
        {
            foreach (var obstacle in obstacles)
                if (obstacle.Overlaps(candidate)) return false;
            return true;
        }

        private Rect Bounds(RectTransform item)
        {
            item.GetWorldCorners(corners);
            var first = root.InverseTransformPoint(corners[0]);
            Vector2 min = first, max = first;
            for (int i = 1; i < corners.Length; i++)
            {
                Vector2 point = root.InverseTransformPoint(corners[i]);
                min = Vector2.Min(min, point);
                max = Vector2.Max(max, point);
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        private void Avoid(RectTransform item)
        {
            if (!item || !item.gameObject.activeInHierarchy) return;
            Rect area = Bounds(item);
            if (area.width < 1f || area.height < 1f) return;
            const float gap = 5f;
            obstacles.Add(Rect.MinMaxRect(area.xMin - gap, area.yMin - gap, area.xMax + gap, area.yMax + gap));
        }

        private void SetInventoryHidden(bool hidden)
        {
            if (inventoryHidden == hidden) return;
            inventoryHidden = hidden;
            if (hidden)
            {
                restoreBuy = buy && buy.gameObject.activeSelf;
                restoreRequisition = requisition && requisition.gameObject.activeSelf;
            }
            if (buy) SetActive(buy.gameObject, !hidden && restoreBuy);
            if (requisition) SetActive(requisition.gameObject, !hidden && restoreRequisition);
        }

        private void OnDisable()
        {
            soloWsoFor = null;
            soloLaunchRejected = false;
            SetInventoryHidden(false);
        }

        private void OnDestroy()
        {
            if (menu) menu.OnSelectedAircraftChange -= OnSelectionChanged;
            if (current == this) current = null;
        }

        private Button RoleButton(string name, Button template, TMP_Text nativeText, UnityEngine.Events.UnityAction action)
        {
            var rect = MakeRect(name, panel);
            var image = rect.gameObject.AddComponent<Image>();
            if (template.targetGraphic is Image stock)
            {
                image.sprite = stock.sprite;
                image.type = stock.type;
                image.fillCenter = stock.fillCenter;
                image.color = stock.color;
            }
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.colors = template.colors;
            button.onClick.AddListener(action);
            var label = Label(MakeRect("Label", rect), nativeText, name);
            Place(label.rectTransform, 0f, 1f, 0f, 1f, new Vector2(4f, 1f), new Vector2(-4f, -1f));
            label.alignment = TextAlignmentOptions.Center;
            return button;
        }

        private void SetRoleTint(Button button, bool selected)
        {
            button.targetGraphic.color = selected ? Color.Lerp(roleColor, Color.white, .21f) : roleColor;
        }

        private static TMP_Text Label(RectTransform rect, TMP_Text template, string text)
        {
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = template.font;
            label.fontSharedMaterial = template.fontSharedMaterial;
            label.color = template.color;
            label.characterSpacing = template.characterSpacing;
            label.enableAutoSizing = true;
            label.fontSizeMin = 12f;
            label.fontSizeMax = 20f;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        private static RectTransform MakeRect(string name, Transform parent)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            return rect;
        }

        private static void Place(RectTransform rect, float left, float right, float bottom, float top,
            Vector2 insetMin, Vector2 insetMax)
        {
            rect.anchorMin = new Vector2(left, bottom);
            rect.anchorMax = new Vector2(right, top);
            rect.offsetMin = insetMin;
            rect.offsetMax = insetMax;
        }

        private static void SetActive(GameObject obj, bool active)
        {
            if (obj.activeSelf != active) obj.SetActive(active);
        }
    }
}
