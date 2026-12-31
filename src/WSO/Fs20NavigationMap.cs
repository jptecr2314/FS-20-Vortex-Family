using System.Collections.Generic;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace Vortex.StrikeCrew
{
    // The ring and vectors share one non-interactive UI mesh. The map underneath
    // still receives clicks on contacts, including those inside the orbit.
    internal sealed class FlightPathGraphic : Graphic
    {
        private Vector2 axis;
        private int turn;
        internal void Show(Vector2 centre,Vector2 axisPixels,int direction)
        {
            rectTransform.anchoredPosition = centre;
            if (axis == axisPixels && turn == direction) return;
            axis = axisPixels;
            turn = direction;
            SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            float radius = axis.magnitude;
            if (radius < 3) return;
            Vector2 tip, tangent;
            if (turn != 0)
            {
                int count = Mathf.Clamp(Mathf.RoundToInt(radius*.38f),24,160);
                float angle = Mathf.PI*2/count;
                Vector2 At(float a) => new Vector2(Mathf.Cos(a),Mathf.Sin(a))*radius;
                for (int i=0;i<count;i++) Stroke(At(i*angle),At((i+.7f)*angle),1.6f);
                tip = Vector2.up*radius;
                tangent = Vector2.right*turn;
            }
            else
            {
                tip = axis;
                tangent = axis.normalized;
                Stroke(tangent*13,tip,2);
            }
            var side = new Vector2(-tangent.y,tangent.x)*6;
            Stroke(tip-tangent*12+side,tip,3);
            Stroke(tip-tangent*12-side,tip,3);
            void Stroke(Vector2 a,Vector2 b,float width)
            {
                var v = (b-a).normalized;
                var n = new Vector2(-v.y,v.x)*(.5f*width);
                int i = mesh.currentVertCount;
                mesh.AddVert(a-n,color,Vector2.zero);
                mesh.AddVert(a+n,color,Vector2.zero);
                mesh.AddVert(b+n,color,Vector2.zero);
                mesh.AddVert(b-n,color,Vector2.zero);
                mesh.AddTriangle(i,i+1,i+2);
                mesh.AddTriangle(i,i+2,i+3);
            }
        }
    }

    public sealed partial class Fs20Multicrew
    {
        private sealed class NavPage
        {
            // Use an unclaimed soft key after the standard pages (including TNK) are set up.
            private static readonly AccessTools.FieldRef<VirtualMFD,List<Button>> LeftKeys =
                AccessTools.FieldRefAccess<VirtualMFD,List<Button>>("leftButtons");
            private static readonly AccessTools.FieldRef<VirtualMFD,List<Button>> RightKeys =
                AccessTools.FieldRefAccess<VirtualMFD,List<Button>>("rightButtons");
            private static readonly AccessTools.FieldRef<VirtualMFD,List<MFDScreen>> LeftPages =
                AccessTools.FieldRefAccess<VirtualMFD,List<MFDScreen>>("leftScreens");
            private static readonly AccessTools.FieldRef<VirtualMFD,List<MFDScreen>> RightPages =
                AccessTools.FieldRefAccess<VirtualMFD,List<MFDScreen>>("rightScreens");

            private VirtualMFD mfd;
            private MFDScreen page;
            private Button key;
            private bool left, oldEnabled, oldInteractable;
            private int slot;
            private string oldLabel, status;
            private float statusUntil;
            private RectTransform overlay, panel;
            private TextMeshProUGUI header, summary, readout, feedback, cue;
            private FlightPathGraphic path;
            private TextMeshProUGUI pointData;
            private readonly RectTransform[] markers = new RectTransform[Route.Capacity];
            private readonly RectTransform[] lines = new RectTransform[Route.Capacity];
            private readonly Dictionary<Order, SoftKey> actions = new Dictionary<Order, SoftKey>();
            private readonly Vector3[] corners = new Vector3[4];
            private static readonly Color Green = new Color(.52f,1,.63f);
            private static readonly Color Text = new Color(.85f,.93f,.88f);
            private static readonly Color Dark = new Color(.045f,.085f,.081f,.97f);
            private static readonly Color Accent = new Color(.41f,.92f,.9f);
            private TMP_FontAsset font;

            internal static void Install(Harmony h)
            {
                h.Patch(AccessTools.Method(typeof(VirtualMFD), "SetupButtons"),
                    postfix: new HarmonyMethod(typeof(NavPage), nameof(Setup)));
                h.Patch(AccessTools.Method(typeof(VirtualMFD), "VirtualMFD_onMapMinimized"),
                    prefix: new HarmonyMethod(typeof(NavPage), nameof(Minimize)));
                global::JpT.NuclearOption.VortexConventional.StoreInterop.InstallMap(
                    AccessTools.DeclaredMethod(typeof(DynamicMap), "MapControls"),
                    AccessTools.DeclaredMethod(typeof(NavPage), nameof(MapInput)));
            }

            private static void Setup(VirtualMFD __instance)
            {
                if (!Instance) return;
                var nav = Instance.navigation;
                if (nav.mfd != __instance) nav.Dispose();
                nav.mfd = __instance;
            }

            private static void Minimize(VirtualMFD __instance)
            {
                if (Instance && Instance.navigation.mfd == __instance) Instance.navigation.Close();
            }

            private bool Bind(bool onLeft)
            {
                var buttons = onLeft ? LeftKeys(mfd) : RightKeys(mfd);
                var pages = onLeft ? LeftPages(mfd) : RightPages(mfd);
                if (buttons == null || pages == null) return false;
                for (int i = 0; i < buttons.Count; ++i)
                {
                    var button = buttons[i];
                    if (!button || (i < pages.Count && pages[i]) || button.onClick.GetPersistentEventCount() != 1) continue;
                    var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
                    var light = button.transform.Find("Highlight")?.GetComponent<Image>();
                    if (!label || !light) continue;
                    string name = label.text?.Trim();
                    if (!string.IsNullOrEmpty(name) && name != "-" && name != "–") continue;
                    slot = i;
                    key = button;
                    oldEnabled = key.enabled;
                    oldInteractable = key.interactable;
                    oldLabel = label.text;
                    left = onLeft;
                    var holder = Node(mfd.transform, "FS-20 NAV");
                    page = holder.gameObject.AddComponent<MFDScreen>();
                    page.label = label;
                    page.highlight = light;
                    page.highlight.enabled = false;
                    page.aircraftOnly = false;
                    page.displayPanel = Node(holder, "Route controls").gameObject;
                    page.displayPanel.SetActive(false);
                    while (pages.Count <= slot) pages.Add(null);
                    pages[slot] = page;
                    page.Setup(mfd,"NAV");
                    key.enabled = key.interactable = true;
                    return true;
                }
                return false;
            }

            private bool Open => page && page.isActive && page.displayPanel.activeInHierarchy;
            private void Close()
            {
                if (page && page.isActive && key && mfd)
                {
                    if (left) mfd.PressLeftButton(key);
                    else mfd.PressRightButton(key);
                }
                if (panel) panel.gameObject.SetActive(false);
            }

            private void Unbind()
            {
                if (!page) return;
                var pages = mfd ? (left ? LeftPages(mfd) : RightPages(mfd)) : null;
                if (pages != null && pages.Count > slot && pages[slot] == page)
                {
                    Close();
                    pages[slot] = null;
                    if (page.label) page.label.text = oldLabel;
                    if (key) { key.enabled = oldEnabled; key.interactable = oldInteractable; }
                }
                Object.Destroy(page.gameObject);
                page = null;
                key = null;
            }

            internal void Hide()
            {
                Unbind();
                if (overlay && overlay.gameObject.activeSelf) overlay.gameObject.SetActive(false);
                statusUntil = 0;
                editingId = 0;
                editing = null;
            }

            internal void Dispose()
            {
                Hide();
                if (overlay) Object.Destroy(overlay.gameObject);
                overlay = null;
                actions.Clear();
                mfd = null;
            }

            internal void Status(string message)
            {
                status = message;
                statusUntil = Time.unscaledTime + 2.5f;
            }

            private delegate void NextMap(DynamicMap map);
            private static void MapInput(NextMap next, DynamicMap map)
            {
                if (HandleMap(map)) next(map);
            }

            private static bool HandleMap(DynamicMap __instance)
            {
                if (!Instance || !DynamicMap.mapMaximized || !Fs20WsoView.IsActive) return true;
                var nav = Instance.navigation;
                if (nav.Open && nav.panel && RectTransformUtility.RectangleContainsScreenPoint(nav.panel, Input.mousePosition))
                    return false;
                if (!Input.GetMouseButtonDown(1) || !Instance.MfdKeysAvailable || GameplayUI.GameIsPaused ||
                    InputFieldChecker.InsideInputField || Fs20WsoView.RadialMenuIsVisible) return true;
                var hit = EventSystem.current?.currentSelectedGameObject;
                if (hit && hit.GetComponent<TMP_InputField>()) return true;
                if (EventSystem.current)
                {
                    var results = new List<RaycastResult>();
                    EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = Input.mousePosition }, results);
                    foreach (var r in results)
                    {
                        if (r.gameObject.GetComponentInParent<MapIcon>()) break;
                        if (r.gameObject.GetComponentInParent<Selectable>() || r.gameObject.GetComponentInParent<MFDScreen>()) return true;
                        if (r.gameObject.transform.IsChildOf(__instance.transform)) break;
                    }
                }
                if (!__instance.TryGetCursorCoordinates(out var point)) return true;
                nav.Place(point, Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
                return false;
            }

            private void Place(GlobalPosition point, bool append)
            {
                Instance.IssueOrder(append ? Order.Append : Order.Direct, new Vector2(point.x, point.z));
                if (!Open && key && mfd)
                {
                    if (left) mfd.PressLeftButton(key);
                    else mfd.PressRightButton(key);
                }
            }

            private static RectTransform Node(Transform parent, string name)
            {
                var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
                rect.SetParent(parent,false);
                rect.anchorMin = rect.anchorMax = Vector2.zero;
                rect.pivot = Vector2.zero;
                return rect;
            }

            private static Image Box(Transform parent, string name, float x,float y,float w,float h,Color color)
            {
                var rect = Node(parent,name);
                rect.anchoredPosition = new Vector2(x,y);
                rect.sizeDelta = new Vector2(w,h);
                var image = rect.gameObject.AddComponent<Image>();
                image.color = color;
                image.raycastTarget = false;
                return image;
            }

            private TextMeshProUGUI Label(Transform parent, string text, float x,float y,float width,float height,
                float size, Color color, TextAlignmentOptions align = TextAlignmentOptions.Left)
            {
                var rect = Node(parent,text);
                rect.anchoredPosition = new Vector2(x,y);
                rect.sizeDelta = new Vector2(width,height);
                var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
                label.font = font;
                label.fontSize = size;
                label.color = color;
                label.raycastTarget = false;
                label.alignment = align;
                label.enableWordWrapping = false;
                label.text = text;
                return label;
            }

            private void Build()
            {
                var sample = mfd.GetComponentInChildren<TextMeshProUGUI>(true);
                if (!sample) return;
                font = sample.font;
                actions.Clear();
                overlay = Node(null, "FS-20 crew navigation");
                var canvas = overlay.gameObject.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = 31000;
                overlay.gameObject.AddComponent<GraphicRaycaster>();
                path = Node(overlay,"Orbit and heading").gameObject.AddComponent<FlightPathGraphic>();
                path.raycastTarget = false;
                path.color = Green;
                for (int i=0;i<Route.Capacity;i++)
                {
                    lines[i] = Box(overlay,"Route leg",0,0,1,1.5f,Accent).rectTransform;
                }
                for (int i=0;i<Route.Capacity;i++)
                {
                    markers[i] = Box(overlay,"Waypoint",0,0,30,21,i == 0 ? Green : Accent).rectTransform;
                    Box(markers[i],"Inset",1,1,28,19,Dark);
                    Label(markers[i],(i+1).ToString("00"),0,0,30,21,15,i == 0 ? Green : Text,TextAlignmentOptions.Center);
                }
                var strip = Box(overlay,"Selected leg",0,0,165,24,Dark);
                pointData = Label(strip.transform,"",0,0,165,24,15,Green,TextAlignmentOptions.Center);
                cue = Label(overlay,"WSO",0,0,310,46,17,Green,TextAlignmentOptions.Center);
                cue.outlineWidth = .075f;
                cue.outlineColor = new Color32(0,20,0,220);
                var box = Box(overlay,"NAV panel",0,0,286,602,new Color(.052f,.097f,.106f,.98f));
                box.raycastTarget = true;
                panel = box.rectTransform;
                Box(panel,"Title",0,565,286,37,new Color(.08f,.185f,.15f));
                header = Label(panel,"NAV",12,565,262,37,17,Green);
                summary = Label(panel,"Route",12,532,262,32,16,Text);
                readout = Label(panel,"Leg",12,505,262,28,15,Accent);
                Rule(501);
                Control("PREV","<",12,460,38,35,()=>SelectLeg(-1));
                pick = Control("PROFILE","ALL",54,460,178,35,()=>editingId=0);
                Control("NEXT",">",236,460,38,35,()=>SelectLeg(1));
                Stepper(Order.Altitude,"ALT",420);
                Stepper(Order.Speed,"SPD",382);
                Rule(374);
                Stepper(Order.Heading,"HDG",333);
                Stepper(Order.Climb,"CLIMB",295);
                Stepper(Order.Descent,"DESC",257);
                Rule(250);
                Stepper(Order.Radius,"RAD",209);
                Label(panel,"TURN",12,171,68,34,16,Text);
                Control("LEFT","LEFT",86,171,92,34,()=>Adjust(Order.Turn,-1));
                Control("RIGHT","RIGHT",182,171,92,34,()=>Adjust(Order.Turn,1));
                Rule(164);
                MakeKey(Order.Orbit,"ORBIT",12,123);
                MakeKey(Order.Hold,"HOLD ALT",145,123);
                MakeKey(Order.Return,"RTB",12,85);
                MakeKey(Order.Auto,"AUTO",145,85);
                feedback = Label(panel,"Status",12,57,262,26,14,Green);
                Rule(55);
                Label(panel,"RMB",12,28,104,24,14,Green);
                Label(panel,"DIRECT TO",122,28,152,24,14,Text,TextAlignmentOptions.Right);
                Label(panel,"SHIFT + RMB",12,5,115,24,14,Green);
                Label(panel,"ADD POINT",130,5,144,24,14,Text,TextAlignmentOptions.Right);
                void Rule(float y)=> Box(panel,"Rule",12,y,262,1,new Color(.26f,.46f,.34f));
            }

            private sealed class SoftKey
            {
                internal Button Button;
                internal Image Highlight;
                internal TextMeshProUGUI Label;
                internal void Display(bool enabled, bool active)
                {
                    Button.interactable = enabled;
                    Highlight.enabled = active;
                    Label.color = !enabled ? new Color(.45f,.54f,.5f) : active ? Text : Green;
                }
            }
            private readonly Dictionary<string,SoftKey> controls = new Dictionary<string,SoftKey>();
            private readonly Dictionary<Order,SoftKey> values = new Dictionary<Order,SoftKey>();
            private Route editing;
            private int editingId;
            private SoftKey pick;

            private void SelectLeg(int step)
            {
                if (editing == null) return;
                int count = editing.Legs.Count + 1;
                int idx = (editing.Legs.IndexOf(editing.Find(editingId)) + 1 + step + count) % count;
                editingId = idx == 0 ? 0 : editing.Legs[idx-1].Id;
            }

            private void Adjust(Order op,int step)
            {
                int id = op == Order.Altitude || op == Order.Speed ? editingId : 0;
                Instance.IssueOrder(op,new Vector2(step,id));
            }

            private void Stepper(Order op,string label,float y)
            {
                Label(panel,label,12,y,73,34,16,Text);
                Control(label+"-","-",86,y,34,34,()=>Adjust(op,-1));
                values[op] = Control(label,"",124,y,112,34,()=>Adjust(op,0));
                Control(label+"+","+",240,y,34,34,()=>Adjust(op,1));
            }

            private void MakeKey(Order order,string title,float x,float y)
            {
                actions.Add(order,Control(title,title,x,y,129,34,()=>Instance.IssueOrder(order)));
            }

            private SoftKey Control(string name,string title,float x,float y,float width,float height,UnityEngine.Events.UnityAction action)
            {
                var sample = key ? key : LeftKeys(mfd)?.Find(b => b && b.image);
                var face = Box(panel,name,x,y,width,height,new Color(.12f,.21f,.2f));
                face.raycastTarget = true;
                var button = face.gameObject.AddComponent<Button>();
                button.targetGraphic = face;
                button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
                var edge = Box(face.transform,"Highlight",3,3,width-6,height-6,Green);
                edge.enabled = false;
                if (sample && sample.image)
                {
                    face.sprite = sample.image.sprite;
                    face.type = sample.image.type;
                    face.color = sample.image.color;
                    button.colors = sample.colors;
                    button.spriteState = sample.spriteState;
                    button.transition = sample.transition;
                    var outline = sample.transform.Find("Highlight")?.GetComponent<Image>();
                    if (outline)
                    {
                        edge.sprite = outline.sprite;
                        edge.type = outline.type;
                        edge.color = outline.color;
                        edge.pixelsPerUnitMultiplier = 2f;
                    }
                }
                if (!edge.sprite) edge.rectTransform.sizeDelta = new Vector2(width-6,2);
                edge.fillCenter = false;
                button.onClick.AddListener(() => { if (Open && Instance && !GameplayUI.GameIsPaused) action(); });
                var label = Label(face.transform,title,0,0,width,height,width<50 ? 20 : 16,Green,TextAlignmentOptions.Center);
                return controls[name] = new SoftKey {Button=button,Highlight=edge,Label=label};
            }

            internal void Tick(Aircraft plane, Route plan, bool rear, bool ai)
            {
                if (!mfd && DynamicMap.mapMaximized) mfd = Object.FindFirstObjectByType<VirtualMFD>();
                if (!mfd) { Hide(); return; }
                if (rear && !page && DynamicMap.mapMaximized && !Bind(true)) Bind(false);
                if (!rear && page) Unbind();
                bool map = DynamicMap.i && DynamicMap.mapMaximized;
                bool showCue = !rear && !map && (plan.Active || statusUntil > Time.unscaledTime)
                    && CombatHUD.i && CombatHUD.i.isActiveAndEnabled && !GameplayUI.GameIsPaused;
                if (!overlay && (map || showCue)) Build();
                if (!overlay) return;
                overlay.gameObject.SetActive(map || showCue);
                if (!map && !showCue) return;
                bool visible = map && rear && Open;
                panel.gameObject.SetActive(visible);
                if (visible) DrawPanel(plane, plan, ai);
                cue.gameObject.SetActive(showCue || (map && !visible && statusUntil > Time.unscaledTime));
                if (cue.gameObject.activeSelf) DrawCue(plane, plan, map);
                DrawLegs(plane, plan, map);
            }

            private static Camera CanvasCamera(Transform t)
            {
                var canvas = t.GetComponentInParent<Canvas>()?.rootCanvas;
                return canvas && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            }

            private void DrawPanel(Aircraft plane, Route plan, bool ai)
            {
                float scale = Mathf.Min(1.75f,Screen.height/790f,Screen.width/1290f);
                var cam = CanvasCamera(key.transform);
                ((RectTransform)key.transform).GetWorldCorners(corners);
                float min = RectTransformUtility.WorldToScreenPoint(cam,corners[0]).x;
                float max = RectTransformUtility.WorldToScreenPoint(cam,corners[2]).x;
                float available = (left ? min : Screen.width-max)-12;
                if (available >= 286*scale*.8f) scale = Mathf.Min(scale,available/286);
                float width = 286 * scale;
                float x = left ? min-width-6 : max+6;
                if (x<4 || x+width>Screen.width-4) x = left ? max+6 : min-width-6;
                panel.localScale = Vector3.one * scale;
                panel.anchoredPosition = new Vector2(Mathf.Clamp(x,4,Screen.width-width-4),Screen.height*.5f-301*scale);
                editing = plan;
                var profile = plan.Find(editingId);
                if (profile == null) { editingId=0; profile=plan.Defaults; }
                int idx = plan.Legs.IndexOf(profile);
                bool vector = plan.Course >= 0;
                header.text = ai ? "NAV   /   AI PILOT" : "NAV   /   PILOT CUE";
                summary.text = plan.Landing ? "NATIVE APPROACH" : plan.Returning ? "RETURN TO BASE" :
                    vector ? "PRESS HDG TO RESUME" :
                    plan.Orbit ? $"ORBIT   {plan.Radius/1000f:0.0} KM   {(plan.Turn < 0 ? "L" : "R")}" :
                    plan.Points.Count > 0 ? $"ACTIVE WP   01 / {plan.Points.Count:00}" :
                    plan.Active ? "HOLD COURSE" : ai ? "AUTONOMOUS" : "NO ROUTE";
                readout.text = Leg(plane,plan);
                bool editable = !plan.Returning && !plan.Landing;
                foreach (var control in controls.Values) control.Display(editable,false);
                controls["PREV"].Display(editable && plan.Legs.Count>0,false);
                controls["NEXT"].Display(editable && plan.Legs.Count>0,false);
                pick.Label.text = idx < 0 ? "ALL LEGS" : $"WAYPOINT  {idx+1:00}";
                pick.Display(editable,idx>=0);
                int alt = profile.Altitude > 0 ? profile.Altitude : plan.Defaults.Altitude;
                int spd = profile.Speed > 0 ? profile.Speed : plan.Defaults.Speed;
                Set(Order.Altitude,alt > 0 ? $"{alt} M" : "AUTO",profile.Altitude>0);
                Set(Order.Speed,spd > 0 ? $"{spd} KM/H" : "AUTO",profile.Speed>0);
                Set(Order.Heading,vector ? $"{plan.Course:000} DEG" : plan.Points.Count>0 ? "ROUTE" : "AUTO",vector);
                Set(Order.Climb,$"{plan.Climb} M/S",false);
                Set(Order.Descent,$"{plan.Descent} M/S",false);
                Set(Order.Radius,$"{plan.Radius/1000f:0.0} KM",false);
                controls["LEFT"].Display(editable,plan.Turn<0);
                controls["RIGHT"].Display(editable,plan.Turn>0);
                feedback.text = statusUntil > Time.unscaledTime ? status : plan.Height > 0 ?
                    $"HOLD   {plan.Height} M MSL" : ai ? "PRESS VALUE TO RESET" : "ADVISORY ONLY";
                foreach (var pair in actions)
                {
                    var op = pair.Key;
                    bool active = op == Order.Hold ? plan.Height > 0 : op == Order.Orbit ? plan.Orbit && !vector :
                        op == Order.Return ? plan.Returning || plan.Landing : !plan.Active && !plan.Landing;
                    pair.Value.Display(!plan.Landing && (op != Order.Hold ||
                        !plan.Returning && (plane.radarAlt >= 30f || plan.Height > 0)),active);
                }
                void Set(Order order,string value,bool active)
                {
                    var field = values[order];
                    field.Label.text = value;
                    field.Display(editable,active);
                    if (!active && editable) field.Label.color = Text;
                }
            }

            private static string Leg(Aircraft plane, Route plan)
            {
                if (plan.Course >= 0) return $"HDG {plan.Course:000} DEG";
                if (plan.Points.Count == 0) return plan.Height == 0 ? "BRG ---    RNG --.- KM" : $"ALT {plan.Height} M MSL";
                var d = plan.Points[0] - Ground(plane);
                int brg = Mathf.RoundToInt(Mathf.Atan2(d.x,d.y) * Mathf.Rad2Deg + 360) % 360;
                return $"BRG {brg:000}    {d.magnitude/1000f:0.0} KM";
            }

            private void DrawCue(Aircraft plane, Route plan, bool map)
            {
                string mode = plan.Course >= 0 ? "VEC" : plan.Returning ? "RTB" : plan.Orbit ? "ORBIT" : "NAV";
                cue.text = !plan.Active ? "WSO  " + status : $"WSO {mode}  {Leg(plane,plan)}";
                if (plan.Active && (plan.TargetAltitude > 0 || plan.TargetSpeed > 0))
                    cue.text += "\n" + (plan.TargetAltitude > 0 ? $"{plan.TargetAltitude} M  " : "") +
                        (plan.TargetSpeed > 0 ? $"{plan.TargetSpeed} KM/H" : "");
                float x = Screen.width * .5f;
                if (!map && plan.Points.Count > 0 && plan.Course < 0)
                {
                    var d = plan.Points[0] - Ground(plane);
                    float delta = Vector2.SignedAngle(d,Forward(plane));
                    x += Mathf.Clamp(delta/55f,-1,1) * (Screen.width*.5f-170);
                    if (delta < -55) cue.text = "< " + cue.text;
                    if (delta > 55) cue.text += " >";
                }
                cue.rectTransform.anchoredPosition = new Vector2(x-155,Screen.height*.76f);
            }

            private void DrawLegs(Aircraft plane, Route plan, bool map)
            {
                var layer = map && DynamicMap.i.iconLayer ? DynamicMap.i.iconLayer.transform : null;
                int count = layer ? plan.Points.Count : 0;
                var cam = layer ? CanvasCamera(layer) : null;
                Vector2 prev = layer ? Project(Ground(plane)) : Vector2.zero;
                bool vector = layer && plan.Course >= 0;
                path.gameObject.SetActive(vector || count>0 && plan.Orbit);
                if (vector)
                {
                    float a = plan.Course*Mathf.Deg2Rad;
                    var d = new Vector2(Mathf.Sin(a),Mathf.Cos(a));
                    path.Show(prev,(Project(Ground(plane)+d*1000)-prev).normalized*110,0);
                }
                else if (count>0 && plan.Orbit)
                {
                    Vector2 centre = Project(plan.Points[0]);
                    path.Show(centre,Project(plan.Points[0]+Vector2.right*plan.Radius)-centre,plan.Turn);
                }
                var details = (RectTransform)pointData.transform.parent;
                int selection = Open && editingId!=0 ? plan.Legs.IndexOf(plan.Find(editingId)) : -1;
                details.gameObject.SetActive(selection>=0 && selection<count);
                for (int i = 0; i < markers.Length; ++i)
                {
                    bool active = i < count;
                    var p = active ? Project(plan.Points[i]) : Vector2.zero;
                    markers[i].gameObject.SetActive(active);
                    lines[i].gameObject.SetActive(active);
                    if (!active) continue;
                    markers[i].GetComponent<Image>().color = selection == i ? Color.white : i==0 ? Green : Accent;
                    if (selection == i)
                    {
                        var profile = plan.Legs[i];
                        int alt = profile.Altitude != 0 ? profile.Altitude : plan.Defaults.Altitude;
                        int spd = profile.Speed != 0 ? profile.Speed : plan.Defaults.Speed;
                        pointData.text = (alt>0 ? $"{alt} M" : "AUTO") + "   " + (spd>0 ? $"{spd} KM/H" : "AUTO");
                        details.anchoredPosition = new Vector2(Mathf.Clamp(p.x-82,2,Screen.width-167),p.y>40?p.y-36:p.y+13);
                    }
                    markers[i].anchoredPosition = p - new Vector2(15,10);
                    var delta = p-prev;
                    lines[i].anchoredPosition = prev;
                    lines[i].sizeDelta = new Vector2(delta.magnitude,1.5f);
                    lines[i].localRotation = Quaternion.Euler(0,0,Mathf.Atan2(delta.y,delta.x) * Mathf.Rad2Deg);
                    prev = p;
                }
                Vector2 Project(Vector2 p) => RectTransformUtility.WorldToScreenPoint(cam,
                    layer.TransformPoint(new Vector3(p.x,p.y,0) * DynamicMap.i.mapDisplayFactor));
            }
        }
    }
}
