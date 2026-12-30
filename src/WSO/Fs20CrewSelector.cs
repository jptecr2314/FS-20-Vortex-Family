using System;
using HarmonyLib;
using NuclearOption.Networking;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Vortex.StrikeCrew
{
    internal sealed partial class Fs20CrewSelector : MonoBehaviour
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

        private AircraftSelectionMenu menu;
        private Airbase requestedBase;
        private bool dispatchingAi;
        private RectTransform panel, readouts;
        private Button pilot, wso, cancel, buy, requisition;
        private TMP_Text seat, status, flyCaption;
        private string savedCaption;
        private Vector2 originalTop, captionSize;
        private PanelHeight column, info;
        private const float SeatHeight = 44f;
        private const string AiFlight = "FLY WITH AI PILOT >";

        // LowRow sizes RightPanel, which in turn sizes InfoPanel. Respect each layout
        // controller and keep the stock payload grid and Fly button at their old height.
        private sealed class PanelHeight
        {
            private readonly RectTransform rect;
            private readonly LayoutElement layout;
            private readonly float preferred, minimum, height;
            private readonly bool driven;

            internal PanelHeight(RectTransform frame)
            {
                rect = frame;
                layout = frame.GetComponent<LayoutElement>();
                var group = frame.parent.GetComponent<HorizontalOrVerticalLayoutGroup>();
                driven = group && group.childControlHeight && layout;
                preferred = layout ? layout.preferredHeight : -1f;
                minimum = layout ? layout.minHeight : -1f;
                height = driven ? LayoutUtility.GetPreferredHeight(frame) : frame.rect.height;
            }

            internal void Reserve(float extra)
            {
                if (!rect) return;
                if (driven && layout)
                {
                    layout.minHeight = extra > 0 ? height + extra : minimum;
                    layout.preferredHeight = extra > 0 ? height + extra : preferred;
                }
                else rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height + extra);
            }
        }

        private bool inventoryHidden, restoreBuy, restoreRequisition;
        private bool? laidOutQueued;
        private bool laidOutWso, laidOutStatus;
        private AircraftDefinition soloWsoFor;
        private bool soloLaunchRejected;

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
            aircraft && Fs20Multicrew.Matches(aircraft);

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
            if (!MayFlyMultiplayer(__instance) && FlyButton(__instance))
                FlyButton(__instance).interactable = false;
        }

        // DelayedUpdateStats can resume after Fly has destroyed the selector.
        private static bool BeforeUpdateReadouts(AircraftSelectionMenu __instance) =>
            __instance && FlyButton(__instance);

        private static bool BeforeFly(AircraftSelectionMenu __instance)
        {
            if (!IsTandem(__instance.GetSelectedType())) return true;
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
            var crew = Fs20Multicrew.Instance;
            if (GameManager.gameState == GameState.Multiplayer && crew && crew.IsQueuedFor(definition) && crew.QueuedAsWso)
            {
                var airbase = SelectedAirbase(__instance);
                if (crew.LaunchingAi) return controls && controls.dispatchingAi && controls.requestedBase == airbase;
                if (!controls || !crew.CanRequestAi || !airbase || !airbase.CanSpawnAircraft(definition) ||
                    !FlyButton(__instance).IsInteractable()) return false;
                controls.requestedBase = airbase;
                crew.RequestAiPilot();
                return false;
            }
            return MayFlyMultiplayer(__instance);
        }

        private static bool MayFlyMultiplayer(AircraftSelectionMenu __instance)
        {
            if (!IsTandem(__instance.GetSelectedType())) return true;
            if (!InventoryMatches(__instance)) return false;
            var crew = Fs20Multicrew.Instance;
            if (GameManager.gameState != GameState.Multiplayer || !crew) return true;
            if (crew.IsSelectorBoarding) return false;
            if (!crew.IsQueuedFor(__instance.GetSelectedType())) return true;
            return crew.QueuedAsWso ? crew.CanRequestAi || crew.AiApproved : crew.IsMatched;
        }

        private static bool BeforeReturnToMap(AircraftSelectionMenu __instance)
        {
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
                (crew.IsSelectorBoarding || crew.QueuedAsWso && !crew.CanRequestAi && crew.IsQueuedFor(selection.GetSelectedType()));
        }

        private void Bind(AircraftSelectionMenu selection)
        {
            menu = selection;
            var nativeFly = FlyButton(menu);
            var nativeStats = LoadoutValue(menu);
            if (!nativeFly || !nativeStats) return;
            var frame = nativeFly.transform.parent as RectTransform;
            readouts = nativeStats.transform.parent.parent as RectTransform;
            if (!frame || !readouts || readouts.parent != frame || !(frame.parent is RectTransform)) return;

            var inventory = Inventory(menu);
            if (inventory)
            {
                buy = BuyButton(inventory);
                requisition = RequisitionButton(inventory);
            }

            flyCaption = nativeFly.GetComponentInChildren<TMP_Text>(true);
            var nativeText = flyCaption ? flyCaption : nativeStats;
            panel = MakeRect("FS-20 Crew Roles", frame);
            panel.gameObject.SetActive(false);
            seat = Label(MakeRect("Seat", panel), nativeStats, "Seat :");
            seat.alignment = TextAlignmentOptions.MidlineLeft;
            pilot = RoleButton("Pilot", nativeFly, nativeText, () => ChooseRole(asWso: false));
            wso = RoleButton("WSO", nativeFly, nativeText, () => ChooseRole(asWso: true));
            cancel = RoleButton("Cancel", nativeFly, nativeText, () => Fs20Multicrew.Instance?.CancelQueue());
            var statusRow = MakeRect("Crew Status", panel);
            var line = MakeRect("Divider", panel);
            var divider = line.gameObject.AddComponent<Image>();
            divider.raycastTarget = false;
            divider.color = new Color(1f, 1f, 1f, .17f);
            Place(line, 0f, 1f, 0f, 0f, Vector2.zero, Vector2.up * 2f);
            status = Label(MakeRect("Label", statusRow), nativeText, string.Empty);
            status.alignment = TextAlignmentOptions.Center;
            status.enableWordWrapping = true;
            status.fontSize = 18f;
            status.fontSizeMin = 12f;
            status.fontSizeMax = 18f;
            status.enableAutoSizing = true;
            Place(status.rectTransform, 0f, 1f, 0f, 1f, new Vector2(7f, 3f), new Vector2(-7f, -3f));
            if (GameManager.gameState == GameState.Multiplayer) BuildCrewList(nativeFly, nativeText);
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

        private void LateUpdate()
        {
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
            bool aiOption = queued && asWso && crew.CanRequestAi;
            SetInventoryHidden(queued && asWso && !aiOption);
            if (!solo && crew && crew.AiApproved && current == this)
            {
                var fly = FlyButton(menu);
                if (!queued || !asWso || !requestedBase || requestedBase != SelectedAirbase(menu) ||
                    !requestedBase.CanSpawnAircraft(definition) || !fly || !fly.isActiveAndEnabled)
                {
                    crew.CancelQueue();
                    return;
                }
                // A reply can arrive after the menu's Update. Wait for the native button to
                // re-evaluate the loadout on the next frame, without forcing it enabled.
                if (!fly.IsInteractable()) return;
                crew.LaunchAiPilot();
                dispatchingAi = true;
                try { menu.FlyAircraft(); }
                finally { dispatchingAi = false; }
                return;
            }
            if (cancel) cancel.interactable = solo || !crew || !crew.LaunchingAi;
            if (!visible)
            {
                RestoreLayout();
                return;
            }
            string message = solo ? crew.SoloBoardingNotice : crew.QueueStatus;
            if (solo && asWso && soloLaunchRejected)
                message = "WSO launch unavailable. Check the airframe and airbase.";
            if (queued && string.IsNullOrWhiteSpace(message))
                message = asWso ? "Waiting for a pilot…" : "Waiting for a WSO…";
            bool hasStatus = !string.IsNullOrWhiteSpace(message);
            if (!hasStatus) message = string.Empty;
            UpdateFlyCaption(solo && asWso || aiOption);
            float extra = solo ? 0f : RefreshCrewList(queued ? crew : null, ref message);
            if (laidOutQueued != queued || laidOutWso != asWso || laidOutStatus != hasStatus || listHeight != extra)
            {
                listHeight = extra;
                LayoutRoles(queued, solo, asWso, hasStatus);
            }
            if (status.text != message) status.text = message;
        }

        private void UpdateFlyCaption(bool ai)
        {
            if (!flyCaption) return;
            if (ai)
            {
                if (flyCaption.text == AiFlight) return;
                if (savedCaption == null) captionSize = flyCaption.rectTransform.sizeDelta;
                savedCaption = flyCaption.text;
                var rect = flyCaption.rectTransform;
                if (rect.anchorMin.x == rect.anchorMax.x)
                    rect.sizeDelta = new Vector2(Mathf.Max(captionSize.x, ((RectTransform)rect.parent).rect.width - 12f), captionSize.y);
                flyCaption.text = AiFlight;
            }
            else if (savedCaption != null)
            {
                if (flyCaption.text == AiFlight) flyCaption.text = savedCaption;
                flyCaption.rectTransform.sizeDelta = captionSize;
                savedCaption = null;
            }
        }

        private void RestoreLayout()
        {
            UpdateFlyCaption(false);
            if (!laidOutQueued.HasValue) return;
            if (panel) SetActive(panel.gameObject, false);
            if (readouts) readouts.offsetMax = originalTop;
            column.Reserve(0);
            info.Reserve(0);
            laidOutQueued = null;
        }

        private void LayoutRoles(bool queued, bool solo, bool asWso, bool hasStatus)
        {
            if (!laidOutQueued.HasValue)
            {
                var frame = (RectTransform)panel.parent;
                column = new PanelHeight((RectTransform)frame.parent);
                info = new PanelHeight(frame);
                originalTop = readouts.offsetMax;
            }
            float height = SeatHeight + (hasStatus ? 44f : 0f) + listHeight;
            column.Reserve(height);
            info.Reserve(height);
            readouts.offsetMax = originalTop - Vector2.up * height;
            Place(panel, 0f, 1f, 1f, 1f, new Vector2(5f, -height), new Vector2(-5f, -4f));
            SetActive(panel.gameObject, true);
            laidOutQueued = queued;
            laidOutWso = asWso;
            laidOutStatus = hasStatus;
            const float row = 35f;
            Place(seat.rectTransform, 0f, .34f, 1f, 1f, new Vector2(5f, -row), Vector2.zero);
            SetActive(seat.gameObject, !queued);
            float split = queued ? 1f / 3f : .67f;
            Place((RectTransform)pilot.transform, queued ? 0 : .34f, split, 1f, 1f,
                new Vector2(0, -row), new Vector2(-2, 0));
            Place((RectTransform)wso.transform, split, queued ? 2f / 3f : 1f, 1f, 1f,
                new Vector2(2, -row), new Vector2(queued ? -2 : 0, 0));
            Place((RectTransform)cancel.transform, 2f / 3f, 1f, 1f, 1f, new Vector2(2, -row), Vector2.zero);
            var statusRow = (RectTransform)status.transform.parent;
            Place(statusRow, 0f, 1f, 0f, 1f, new Vector2(0, 2 + listHeight), new Vector2(0, -row));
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
            RestoreLayout();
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
            // The shared UISprite is white. Selection is driven by the Button's
            // ColorBlock, separately from transient focus and pointer hover.
            var colors = FlyButton(menu).colors;
            if (!selected)
            {
                colors.normalColor = new Color(.23f, .29f, .32f, .75f);
                colors.highlightedColor = colors.selectedColor = new Color(.34f, .46f, .48f, 1f);
            }
            else colors.normalColor = Color.Lerp(colors.normalColor, colors.highlightedColor, .38f);
            colors.disabledColor = colors.normalColor;
            button.colors = colors;
        }

        private static TMP_Text Label(RectTransform rect, TMP_Text template, string text)
        {
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = template.font;
            label.fontSharedMaterial = template.fontSharedMaterial;
            label.color = template.color;
            label.characterSpacing = template.characterSpacing;
            label.fontSize = 20f;
            label.enableAutoSizing = false;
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
