using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Vortex.Buddy
{
    public static partial class BuddyOps
    {
        // Flight data only. Nobody is steered and no fuel is moved by the display.
        internal static bool Instruments(Aircraft a,out BuddyHose hose,out Aircraft receiver,out bool donor){
            hose=null;receiver=null;donor=false;
            if(!LocalPilot(a)||!Air(a))return false;
            var job=Job(a);
            if(job==null||!job.h||!job.d||!job.r||!job.h.isActiveAndEnabled||!Air(job.r))return false;
            if((job.d.transform.position-job.r.transform.position).sqrMagnitude>400*400)return false;
            hose=job.h;receiver=job.r;donor=a==job.d;
            return true;
        }
    }

    // Instrument page in the original tactical camera. The radar keeps scanning
    // behind the page. No second camera, render texture, or shared UI mutation.
    [DefaultExecutionOrder(9900)]
    internal sealed class BuddyScope:MonoBehaviour
    {
        static readonly AccessTools.FieldRef<TacScreen,Camera> Lens=AccessTools.FieldRefAccess<TacScreen,Camera>("cam");
        static readonly AccessTools.FieldRef<TacScreen,Canvas> Board=AccessTools.FieldRefAccess<TacScreen,Canvas>("canvas");
        static readonly AccessTools.FieldRef<TacScreen,GameObject> Video=AccessTools.FieldRefAccess<TacScreen,GameObject>("targetCamDisplay");
        static readonly AccessTools.FieldRef<TacScreen,GameObject> Landing=AccessTools.FieldRefAccess<TacScreen,GameObject>("landingCamDisplay");
        static readonly AccessTools.FieldRef<TacScreen,TextMeshProUGUI> Clock=AccessTools.FieldRefAccess<TacScreen,TextMeshProUGUI>("timeDisplay");
        static BuddyScope active;
        internal static bool Showing(Aircraft a)=>active&&active.plane==a&&active.page&&active.page.gameObject.activeInHierarchy;
        internal static void Install(Harmony h){
            h.Patch(AccessTools.Method(typeof(TacScreen),"Initialize"),
                postfix:new HarmonyMethod(typeof(BuddyScope),nameof(Attach)){priority=Priority.Last});
        }
        static void Attach(TacScreen __instance,Aircraft __0){
            var scope=__instance.GetComponent<BuddyScope>();
            if(scope){scope.Hide();scope.plane=null;}
            if(!__0||!__0.definition||!BuddyPlugin.Family.Contains(__0.definition.jsonKey)||!BuddyOps.ActiveWorld)return;
            if(!scope)scope=__instance.gameObject.AddComponent<BuddyScope>();
            scope.plane=__0;scope.screen=__instance;scope.tick=0;
        }
        TacScreen screen;
        Aircraft plane;
        RectTransform page;
        BuddyPlot plot;
        TextMeshProUGUI role,state,readX,readY,range,rate,footer;
        float tick;
        static readonly Color Green=new Color(.5f,1,.53f),Cyan=new Color(.35f,.95f,1),Amber=new Color(1,.76f,.18f);
        void Hide(){
            if(page&&page.gameObject.activeSelf)page.gameObject.SetActive(false);
            if(active==this)active=null;
        }
        void OnDisable()=>Hide();
        void OnDestroy(){Hide();if(page)Destroy(page.gameObject);}
        TextMeshProUGUI Label(string id,float x,float y,float w,float size,TextAlignmentOptions align){
            var go=new GameObject(id,typeof(RectTransform));go.layer=page.gameObject.layer;
            go.transform.SetParent(page,false);
            var txt=go.AddComponent<TextMeshProUGUI>();
            txt.font=Clock(screen).font;txt.fontSize=size;txt.alignment=align;txt.color=Green;
            txt.raycastTarget=false;txt.richText=false;
            txt.rectTransform.sizeDelta=new Vector2(w,30);
            txt.rectTransform.anchoredPosition=new Vector2(x,y);
            return txt;
        }
        bool Mount(Transform parent){
            if(!Clock(screen)||!Clock(screen).font)return false;
            if(!page){
                var go=new GameObject("FS20 Probe Director",typeof(RectTransform));go.layer=parent.gameObject.layer;
                page=(RectTransform)go.transform;page.SetParent(parent,false);
                page.sizeDelta=Vector2.one*352;
                plot=go.AddComponent<BuddyPlot>();plot.raycastTarget=false;
                role=Label("Service",-108,156,115,21,TextAlignmentOptions.Left);
                state=Label("Status",60,156,205,21,TextAlignmentOptions.Right);
                readX=Label("Lateral",-117,102,107,19,TextAlignmentOptions.Left);
                readY=Label("Vertical",117,102,107,19,TextAlignmentOptions.Right);
                range=Label("Separation",-82,-118,160,20,TextAlignmentOptions.Left);
                rate=Label("Closure",82,-118,160,20,TextAlignmentOptions.Right);
                footer=Label("Command",0,-154,342,21,TextAlignmentOptions.Center);
            }
            if(page.parent!=parent)page.SetParent(parent,false);
            if(parent==Board(screen).transform){
                // Measured 1024 x 512 donor atlas. Inset the radar border and leave
                // the control strip, fuel gauges and weapon panel untouched.
                var camera=Lens(screen);
                if(!camera)return false;
                float z=camera.WorldToViewportPoint(parent.position).z;
                Vector3 Point(float x,float y)=>parent.InverseTransformPoint(camera.ViewportToWorldPoint(new Vector3(x/1024f,y/512f,z)));
                var lo=Point(98,157);var hi=Point(447,505);
                page.localScale=new Vector3((hi.x-lo.x)/352,(hi.y-lo.y)/352,1);
                page.localPosition=(lo+hi)*.5f;
            }else{
                // The optional E single-pass layout moves the physical radar into
                // a clipped tile. Follow that tile across cockpit/chase switches.
                var box=(RectTransform)parent;
                page.localScale=new Vector3(box.rect.width/358,box.rect.height/358,1);
                page.localPosition=box.rect.center;
            }
            page.SetAsLastSibling();page.gameObject.SetActive(true);active=this;return true;
        }
        static string Off(float value,string plus,string minus)=>Mathf.Abs(value)<.005f?"0.00":(value>0?plus:minus)+Mathf.Min(99,Mathf.Abs(value)).ToString("0.00");
        void LateUpdate(){
            if(!screen||!plane||!Board(screen)||!Video(screen)||Video(screen).activeSelf||
                (Landing(screen)&&Landing(screen).activeSelf)||BootHandler.IsBooting||
                !CombatHUD.i||CombatHUD.i.aircraft!=plane){Hide();return;}
            bool refresh=Time.time>=tick;
            if(!refresh&&(!page||!page.gameObject.activeSelf))return;
            if(refresh)tick=Time.time+.05f;
            if(!BuddyOps.Instruments(plane,out var h,out var r,out var tanker)){Hide();return;}
            var parent=Video(screen).transform.parent;
            if(parent!=Board(screen).transform&&(!parent||parent.name!="Radar and target video")){Hide();return;}
            if((!page||!page.gameObject.activeSelf||page.parent!=parent)&&!Mount(parent))return;
            var d=h.Donor;
            var p=r.cockpit.GetComponent<BuddyReceiver>();
            bool ready=h.PaidOut==1&&h.Commanded&&p&&p.Ready&&p.Extension>=.999f;
            role.text=tanker?"AAR  TX":"AAR  RX";
            if(!ready){
                if(!refresh&&state.text=="PRECONTACT")return;
                state.text=h.Commanded?(h.PaidOut<1?"TRAILING":"PRECONTACT"):"RENDEZVOUS";
                state.color=Green;readX.text=readY.text="";
                range.text=$"{Vector3.Distance(d.transform.position,r.transform.position):0} M";
                rate.text=(tanker?r:d).definition.code;
                footer.text=!h.Commanded?(tanker?"DEPLOY HOSE":"WAIT FOR HOSE"):!h.Cleared?(tanker?"CLEAR VIA REFUEL":"HOLD POSITION"):p&&p.Requested?"PROBE EXTENDING":"AWAIT PROBE";
                footer.color=Cyan;plot.Pose(Vector2.zero,false,false,false);return;
            }
            // Probe position as seen facing forward, at the drogue plane.
            // Subtract in world space before rotation (floating origin).
            var offset=h.MeasureTip(r,p.Tip,out float gap,out float closing,out bool fast);
            bool overshot=gap<-.16f;
            bool skew=Vector3.Dot(p.ProbeAxis,h.BasketAxis)<=.73f;
            bool alert=!h.Flowing&&(overshot||fast||skew||offset.magnitude>.38f);
            plot.Pose(offset,true,h.Flowing,alert);
            if(!refresh&&state.text==(h.Flowing?"CONNECTED":h.InBasket?"IN BASKET":"PROBE"))return;
            state.text=h.Flowing?"CONNECTED":h.InBasket?"IN BASKET":"PROBE";
            state.color=h.Flowing?Green:Cyan;
            readX.text=Off(offset.x,"R ","L ");readY.text=Off(offset.y,"UP ","DN ");
            readX.color=readY.color=Cyan;
            range.text=h.Flowing?$"+{h.Delivered:0} KG":$"GAP {gap:0.0} M";
            rate.text=h.Flowing?$"RX {100*r.GetFuelLevel():0.0}%":BuddySpeed.ClosureReading(closing);
            footer.color=alert?Amber:Green;
            footer.text=h.Flowing?"FUEL TRANSFER":tanker?"HOLD LEVEL":overshot?"FALL BACK":fast?(closing>=3?"SLOW DOWN":"MATCH SPEED"):skew||offset.magnitude>.38f?"ALIGN PROBE":h.InBasket?"HOLD STEADY":"CLOSE SLOWLY";
        }
    }

    // One batched graphic, with a fixed one-metre outer ring. At the limit
    // the hollow cursor becomes an outward triangle and numbers stay live.
    internal sealed class BuddyPlot:MaskableGraphic
    {
        static readonly Color Grid=new Color(.13f,.43f,.29f),Gate=new Color(.33f,.95f,.40f),
            Blue=new Color(.4f,1,1),Warning=new Color(1,.75f,.16f);
        static readonly Vector2 O=new Vector2(0,18);
        Vector2 dot;bool visible,locked,alert;
        internal void Pose(Vector2 position,bool show,bool contact,bool warn){
            if(dot==position&&show==visible&&contact==locked&&warn==alert)return;
            dot=position;visible=show;locked=contact;alert=warn;SetVerticesDirty();
        }
        static void Quad(VertexHelper vh,Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color color){
            int i=vh.currentVertCount;
            vh.AddVert(a,color,Vector2.zero);vh.AddVert(b,color,Vector2.zero);
            vh.AddVert(c,color,Vector2.zero);vh.AddVert(d,color,Vector2.zero);
            vh.AddTriangle(i,i+1,i+2);vh.AddTriangle(i,i+2,i+3);
        }
        static void Line(VertexHelper vh,Vector2 a,Vector2 b,float width,Color color){
            var n=Vector2.Perpendicular((b-a).normalized)*(width*.5f);
            Quad(vh,a+n,b+n,b-n,a-n,color);
        }
        static Vector2 Dir(float t)=>new Vector2(Mathf.Cos(t),Mathf.Sin(t));
        static void Ring(VertexHelper vh,Vector2 center,float radius,float width,Color color,int n){
            Vector2 a=center+Vector2.right*radius;
            for(int i=1;i<=n;i++){
                var b=center+Dir(i*(2*Mathf.PI/n))*radius;
                Line(vh,a,b,width,color);a=b;
            }
        }
        protected override void OnPopulateMesh(VertexHelper vh){
            vh.Clear();
            Quad(vh,new Vector2(-176,-176),new Vector2(-176,176),new Vector2(176,176),new Vector2(176,-176),new Color(.007f,.023f,.025f));
            Line(vh,new Vector2(-168,139),new Vector2(168,139),2,Grid);
            Line(vh,new Vector2(-168,-135),new Vector2(168,-135),2,Grid);
            Ring(vh,O,99,2,Grid,72);
            for(int i=0;i<24;i++){
                var dir=Dir(i*Mathf.PI/12);
                Line(vh,O+dir*99,O+dir*(i%6==0?111:104),i%6==0?3:2,Grid);
                if(i%6==0){
                    Line(vh,O+dir*10,O+dir*34,2,Gate);
                    Line(vh,O+dir*42,O+dir*96,1.6f,Grid);
                }
            }
            Ring(vh,O,37.62f,2.5f,Gate,48);
            Ring(vh,O,6.435f,2,Gate,18);
            if(!visible)return;
            Color c=locked?Gate:alert?Warning:Blue;
            var pt=O+Vector2.ClampMagnitude(dot,1)*99;
            if(dot.sqrMagnitude>1){
                var n=dot.normalized;
                var v=Vector2.Perpendicular(n)*9;
                Line(vh,pt-v-n*10,pt+n*4,5,c);Line(vh,pt+v-n*10,pt+n*4,5,c);
            }else{
                var x=Vector2.right*11;var y=Vector2.up*11;
                Line(vh,pt-x,pt+y,4,c);Line(vh,pt+y,pt+x,4,c);
                Line(vh,pt+x,pt-y,4,c);Line(vh,pt-y,pt-x,4,c);
                Line(vh,pt-Vector2.right*2,pt+Vector2.right*2,4,c);
            }
        }
    }
}
