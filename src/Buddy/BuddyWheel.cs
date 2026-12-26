using System;
using System.Linq;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using TMPro;
using Object=UnityEngine.Object;

namespace Vortex.Buddy
{
    // The native wheel owns the sectors, dead zone, both control modes and release.
    // Cache per menu, never edit the game's shared action ScriptableObjects.
    internal sealed class BuddyWheel:MonoBehaviour
    {
        static readonly AccessTools.FieldRef<RadialMenuMain,RadialMenuAction[]> Actions=AccessTools.FieldRefAccess<RadialMenuMain,RadialMenuAction[]>("actionsMain");
        static readonly AccessTools.FieldRef<RadialMenuMain,RadialMenuAction> Focus=AccessTools.FieldRefAccess<RadialMenuMain,RadialMenuAction>("selectedAction");
        static readonly AccessTools.FieldRef<RadialMenuMain,Aircraft> Plane=AccessTools.FieldRefAccess<RadialMenuMain,Aircraft>("aircraft");
        static readonly AccessTools.FieldRef<RadialMenuMain,TMP_Text> Label=AccessTools.FieldRefAccess<RadialMenuMain,TMP_Text>("selectedActionText");
        static readonly AccessTools.FieldRef<RadialMenuMain,Vector3> Motion=AccessTools.FieldRefAccess<RadialMenuMain,Vector3>("mouseDelta");
        static readonly AccessTools.FieldRef<RadialMenuMain,int> Index=AccessTools.FieldRefAccess<RadialMenuMain,int>("currentIndex");
        static readonly AccessTools.FieldRef<RadialMenuAction,Sprite> Icon=AccessTools.FieldRefAccess<RadialMenuAction,Sprite>("iconSprite");
        static readonly System.Reflection.MethodInfo Layout=AccessTools.Method(typeof(RadialMenuMain),"SetupMain");
        static readonly Dictionary<RadialMenuAction,BuddyWheel> owners=new Dictionary<RadialMenuAction,BuddyWheel>();
        readonly Dictionary<Command,RadialMenuAction> items=new Dictionary<Command,RadialMenuAction>();
        readonly List<Object> resources=new List<Object>();
        RadialMenuMain menu;
        Aircraft owner,client;
        bool sub,center;
        float since=-1,primeUntil,refresh;
        TextMeshProUGUI cue;
        UnityEngine.UI.Image display;
        internal static void Install(Harmony h){
            HarmonyMethod Hook(string method)=>new HarmonyMethod(typeof(BuddyWheel),method);
            h.Patch(AccessTools.Method(typeof(RadialMenuMain),"OnEnable"),postfix:Hook(nameof(Attach)));
            h.Patch(Layout,prefix:Hook(nameof(Build)),finalizer:Hook(nameof(Restore)));
            h.Patch(AccessTools.Method(typeof(RadialMenuMain),"OpenMenu"),prefix:Hook(nameof(Open)));
            h.Patch(AccessTools.Method(typeof(RadialMenuMain),"CheckAction"),postfix:Hook(nameof(Hold)));
            h.Patch(AccessTools.Method(typeof(RadialMenuAction),"TriggerAction"),prefix:Hook(nameof(Select)));
        }
        static void Attach(RadialMenuMain __instance){
            if(!__instance.GetComponent<BuddyWheel>())__instance.gameObject.AddComponent<BuddyWheel>().menu=__instance;
        }
        static void Open(RadialMenuMain __instance){
            if(!GameManager.GetLocalAircraft(out Aircraft a)||Plane(__instance)!=a)return;
            var w=__instance.GetComponent<BuddyWheel>();
            if(!w){
                if(BuddyOps.LocalPilot(a))Layout.Invoke(__instance,null);
                return;
            }
            w.since=-1;
            bool go=w.owner==a&&w.primeUntil>Time.unscaledTime&&BuddyOps.LocalPilot(a);
            w.primeUntil=0;
            if(w.sub||go||w.owner!=a&&BuddyOps.LocalPilot(a)||w.owner&&!BuddyOps.LocalPilot(a))w.Show(go);
        }
        static void Build(RadialMenuMain __instance,out RadialMenuAction[] __state){
            __state=null;
            var a=Plane(__instance);
            var w=__instance.GetComponent<BuddyWheel>();
            if(!BuddyOps.LocalPilot(a)){
                if(w){w.sub=false;w.owner=null;w.primeUntil=0;}
                return;
            }
            var src=Actions(__instance);
            // Gear is always allowed and has a standard single-icon background.
            var model=src.FirstOrDefault(x=>x&&x.GetActionType()==RadialMenuAction.ActionType.Gear);
            if(!model)return;
            if(!w){w=__instance.gameObject.AddComponent<BuddyWheel>();w.menu=__instance;}
            if(w.owner!=a){w.sub=false;w.owner=a;w.primeUntil=0;}
            w.client=BuddyOps.Client(a);
            var page=w.sub?BuddyOps.Options(a).Select(c=>w.Item(c,model)).ToArray():
                src.Concat(new[]{w.Item(Command.Refuel,model)}).ToArray();
            __state=src;Actions(__instance)=page;
        }
        static void Restore(RadialMenuMain __instance,RadialMenuAction[] __state){
            if(__state!=null)Actions(__instance)=__state;
        }
        void Show(bool page){
            if(Focus(menu))Focus(menu).UnHover();
            Focus(menu)=null;Index(menu)=-1;Motion(menu)=Vector3.zero;
            sub=page;since=-1;center=false;
            Layout.Invoke(menu,null);
            Label(menu).text=sub?"REFUEL":"";
        }
        static void Hold(RadialMenuMain __instance,string __2){
            if(__2!="Radial Menu")return;
            var w=__instance.GetComponent<BuddyWheel>();
            if(!w||!w.owner)return;
            if(w.center){
                if(Focus(__instance)){
                    Focus(__instance).UnHover();Focus(__instance)=null;
                    Label(__instance).text="CENTER STICK";
                }else w.center=false;
                return;
            }
            Command target=w.sub?Command.Back:Command.Refuel;
            if(!w.items.TryGetValue(target,out var entry)||entry!=Focus(__instance)){w.since=-1;return;}
            if(w.since<0)w.since=Time.unscaledTime;
            if(Time.unscaledTime-w.since<.4f)return;
            w.Show(!w.sub);
            w.center=PlayerSettings.radialControl==0;
        }
        static bool Select(RadialMenuAction __instance,Aircraft __0){
            if(!owners.TryGetValue(__instance,out var w))return true;
            if(!w||w.owner!=__0||!BuddyOps.LocalPilot(__0)||w.center)return false;
            var cmd=w.items.First(p=>p.Value==__instance).Key;
            if(cmd==Command.Refuel){
                // A quick release closes the game wheel. Prime one reopening.
                w.primeUntil=Time.unscaledTime+5;
                if(AircraftActionsReport.i)AircraftActionsReport.i.ReportText("REFUEL / OPEN RADIAL AGAIN",3);
            }else if(cmd!=Command.Back)BuddyOps.Execute(__0,cmd,w.client);
            return false;
        }
        static readonly string[] Names={"REFUEL\nHOLD","Request Refueling","Cancel Request","Extend Probe","Retract Probe","Disconnect",
            "Available for Refueling","End Service","Deploy Hose","Retract Hose","Clear for Contact","Breakaway","Back"};
        RadialMenuAction Item(Command c,RadialMenuAction model){
            if(items.TryGetValue(c,out var item))return item;
            item=Object.Instantiate(model);
            item.name="FS20 Buddy "+c;item.DisplayName=Names[(int)c];item.Caution=c==Command.Breakaway||c==Command.Disconnect;
            Icon(item)=Glyph(c);
            owners.Add(item,this);items.Add(c,item);return item;
        }
        Sprite Glyph(Command c){
            const int n=96;
            var tex=new Texture2D(n,n,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
            var pixels=new Color32[n*n];
            void Line(float x,float y,float u,float v){
                var a=new Vector2(x,y);var d=new Vector2(u,v)-a;
                for(int j=0;j<n;j++)for(int i=0;i<n;i++){
                    var q=new Vector2(i,j)-a;
                    float r=(q-d*Mathf.Clamp01(Vector2.Dot(q,d)/d.sqrMagnitude)).magnitude;
                    if(r<3.5f)pixels[i+j*n]=new Color32(255,255,255,(byte)Mathf.Max(pixels[i+j*n].a,255*Mathf.Clamp01(3.5f-r)));
                }
            }
            void Drop(){
                Line(48,84,27,51);Line(48,84,69,51);
                for(int i=0;i<16;i++){
                    float t=-.48f+i*.255f,u=t+.255f;
                    Line(48-24*Mathf.Cos(t),40-24*Mathf.Sin(t),48-24*Mathf.Cos(u),40-24*Mathf.Sin(u));
                }
            }
            switch(c){
                case Command.Back:Line(18,48,78,48);Line(18,48,45,75);Line(18,48,45,21);break;
                case Command.Clear:Line(14,46,39,21);Line(39,21,80,72);break;
                case Command.Breakaway:case Command.Disconnect:
                    Line(41,20,41,72);Line(55,76,55,24);Line(41,72,20,51);Line(55,24,76,45);break;
                case Command.Retract:case Command.Extend:case Command.Reel:case Command.Deploy:
                    bool hose=c==Command.Reel||c==Command.Deploy;
                    Line(32,14,32,53);
                    if(hose){Line(32,53,14,77);Line(32,53,50,77);Line(14,77,50,77);}
                    else {Line(21,50,43,50);Line(32,53,32,81);}
                    int p=c==Command.Retract||c==Command.Reel?-1:1;
                    Line(70,24,70,68);Line(70,46+p*22,58,46+p*9);Line(70,46+p*22,82,46+p*9);break;
                default:
                    Drop();
                    if(c==Command.Offer||c==Command.Request){
                        int m=c==Command.Offer?1:-1;
                        Line(48,29,48,53);Line(48,41+m*12,38,41+m*2);Line(48,41+m*12,58,41+m*2);
                    }else if(c==Command.Cancel||c==Command.StandDown)Line(18,16,78,76);
                    else {Line(34,39,37,31);Line(37,31,44,27);}
                    break;
            }
            tex.SetPixels32(pixels);tex.Apply(false,true);
            var sprite=Sprite.Create(tex,new Rect(0,0,n,n),Vector2.one*.5f,100,0,SpriteMeshType.FullRect);
            resources.Add(sprite);resources.Add(tex);return sprite;
        }
        // Optional integration. Bind once per menu, after plugin discovery.
        static Func<bool> FindExternalHud(){
            const string name="JP.MercatorVtol.RefuelHud";
            foreach(var assembly in AppDomain.CurrentDomain.GetAssemblies()){
                if(assembly.IsDynamic)continue;
                var type=assembly.GetType(name,false);
                if(type==null)continue;
                var getter=AccessTools.Property(type,"Active")?.GetGetMethod(true);
                if(getter!=null&&getter.IsStatic&&getter.ReturnType==typeof(bool)&&getter.GetParameters().Length==0)
                    return (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>),getter);
                var field=AccessTools.Field(type,"Active");
                if(field!=null&&field.IsStatic&&field.FieldType==typeof(bool))
                    return ()=> (bool)field.GetValue(null);
            }
            return ()=>false;
        }
        Func<bool> externalHud;
        static Color CueColor(string message){
            if(message.Contains("FALL BACK")||message.Contains("BREAKAWAY"))return new Color(1,.32f,.24f);
            if(message.Contains("SLOW DOWN")||message.Contains("STANDBY")||message.Contains("CONTACT"))return new Color(1,.8f,.36f);
            if(message.Contains("CONNECTED")||message.Contains("TRANSFER"))return new Color(.52f,1,.67f);
            return new Color(.52f,.87f,1);
        }
        void LateUpdate(){
            if((externalHud??(externalHud=FindExternalHud()))()){
                if(display&&display.gameObject.activeSelf)display.gameObject.SetActive(false);
                return;
            }
            if(Time.time<refresh)return;
            refresh=Time.time+.05f;
            string message=null;
            if(GameManager.GetLocalAircraft(out Aircraft a))message=BuddyOps.Readout(a);
            if(message==null){if(display&&display.gameObject.activeSelf)display.gameObject.SetActive(false);return;}
            if(!cue){
                var canvas=menu.GetComponentInParent<Canvas>();
                if(!canvas)return;
                var panel=new GameObject("FS20 Refueling",typeof(RectTransform));
                panel.layer=canvas.gameObject.layer;panel.transform.SetParent(canvas.transform,false);
                display=panel.AddComponent<UnityEngine.UI.Image>();display.raycastTarget=false;
                display.color=new Color(.025f,.08f,.105f,.68f);
                var rt=display.rectTransform;
                rt.anchorMin=rt.anchorMax=new Vector2(.265f,.745f);
                rt.anchoredPosition=Vector2.zero;rt.sizeDelta=new Vector2(407,62);
                var obj=new GameObject("FS20 Refueling HUD",typeof(RectTransform));
                obj.transform.SetParent(panel.transform,false);obj.layer=panel.layer;
                cue=obj.AddComponent<TextMeshProUGUI>();cue.raycastTarget=false;
                cue.font=Label(menu).font;cue.fontSize=21;cue.alignment=TextAlignmentOptions.Center;
                cue.rectTransform.sizeDelta=new Vector2(397,60);
                cue.enableAutoSizing=true;cue.fontSizeMax=21;cue.fontSizeMin=15;
            }
            if(!display.gameObject.activeSelf)display.gameObject.SetActive(true);
            if(cue.text!=message){
                cue.color=CueColor(message);
                cue.text=message;
            }
        }
        void OnDisable(){if(display)display.gameObject.SetActive(false);primeUntil=0;since=-1;}
        void OnDestroy(){
            foreach(var action in items.Values){owners.Remove(action);Object.Destroy(action);}
            foreach(var obj in resources)Object.Destroy(obj);
            if(display)Object.Destroy(display.gameObject);
        }
    }
}