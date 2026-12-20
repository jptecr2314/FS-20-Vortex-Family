using UnityEngine;

namespace Vortex.Buddy
{
    internal static class BuddyVisual
    {
        static Material dark,metal,cloth,amber,green,paint;
        static Material Finish(string label, Color c, float shine=.35f,float metallic=.15f,bool glow=false){
            var m=new Material(Shader.Find("Universal Render Pipeline/Lit")){name=label};
            m.SetColor("_BaseColor",c);m.SetFloat("_Smoothness",shine);m.SetFloat("_Metallic",metallic);
            if(glow){m.EnableKeyword("_EMISSION");m.SetColor("_EmissionColor",c*2f);}
            return m;
        }
        static Transform Child(Transform parent,string name,Vector3 p){
            var t=new GameObject(name).transform;t.SetParent(parent,false);t.localPosition=p;
            t.gameObject.layer=parent.gameObject.layer;return t;
        }
        // Lathe section points are (axial position, radius). Inward faces use
        // a second ring winding for the open fabric and the recessed coupling.
        static Transform Turn(Transform parent,string name,Material mat,params float[] section)
        {
            var t=Child(parent,name,Vector3.zero);
            int sides=name=="Fabric skirt"||name=="Edge tape"?80:32,stride=sides+1;
            int n=section.Length/2;
            var v=new Vector3[n*stride];var uv=new Vector2[v.Length];
            var tri=new int[6*(n-1)*sides];
            float[] run=new float[n];
            for(int k=1;k<n;k++)
                run[k]=run[k-1]+new Vector2(section[2*k]-section[2*k-2],section[2*k+1]-section[2*k-1]).magnitude;
            float wraps=name=="Fabric skirt"?20:1;
            for(int k=0;k<n;k++)for(int s=0;s<=sides;s++){
                float a=2*Mathf.PI*s/sides-Mathf.PI;
                int i=k*stride+s,j=i+1;
                float r=section[2*k+1];
                if(name=="Fabric skirt"){
                    float span=Mathf.Clamp01((-section[2*k]-.402f)/.198f);
                    r+=.009f*Mathf.Sin(span*Mathf.PI)*(1-Mathf.Cos(a*20));
                }
                v[i]=new Vector3(Mathf.Cos(a)*r,Mathf.Sin(a)*r,section[2*k]);
                uv[i]=new Vector2(run[k]/run[n-1],wraps*(float)s/sides);
                if(k+1==n || s==sides)continue;
                int p=6*(k*sides+s);tri[p]=i;tri[p+1]=j;tri[p+2]=j+stride;tri[p+3]=i;tri[p+4]=j+stride;tri[p+5]=i+stride;
            }
            var mesh=new Mesh{name=name,vertices=v,uv=uv,triangles=tri};
            mesh.RecalculateNormals();
            // Split UVs at the back of the cylinder without splitting shading.
            var normals=mesh.normals;
            for(int k=0;k<n;k++){
                int i=k*stride,j=i+sides;
                normals[i]=normals[j]=(normals[i]+normals[j]).normalized;
            }
            mesh.normals=normals;mesh.RecalculateTangents();mesh.RecalculateBounds();
            t.gameObject.AddComponent<MeshFilter>().sharedMesh=mesh;
            t.gameObject.AddComponent<MeshRenderer>().sharedMaterial=mat;
            return t;
        }
        static Mesh basketRib;
        static Transform basketTemplate,probeTemplate,seatTemplate;
        internal static void Fit(Transform shell,bool left){
            if(!dark){
                dark=BuddyFinish.Get("Seal");metal=BuddyFinish.Get("Steel");
                cloth=BuddyFinish.Get("Cloth");paint=BuddyFinish.Get("Shell");
                amber=Finish("Ready",new Color(1,.47f,.035f),.6f,.1f,true);
                green=Finish("Flow",new Color(.015f,.93f,.32f),.6f,.1f,true);
            }
            if(!left)return;
            var bounds=shell.GetComponentInChildren<MeshFilter>(true).sharedMesh.bounds;
            var nozzle=Child(shell,"Outlet",new Vector3(bounds.center.x,bounds.center.y,bounds.min.z-.24f));
            Turn(nozzle,"Reel fairing",paint,0,.105f,.04f,.135f,.29f,.185f,.53f,.194f,.73f,.162f,.8f,.08f);
            Turn(nozzle,"Housing band",dark,.06f,.143f,.09f,.15f);
            Turn(nozzle,"Exit lip",metal,-.02f,.078f,-.02f,.107f,0,.113f,.027f,.118f,.027f,.079f,-.02f,.078f);
            Turn(nozzle,"Recess",dark,-.016f,0,-.016f,.082f,.05f,.084f);
            var basket=Child(shell.parent.parent,"Drogue template",Vector3.zero);
            basket.gameObject.SetActive(false);basketTemplate=basket;
            // The probe seats at z=0. The rotary throat and the drag skirt
            // have independent axes. The hose terminates inside the strain relief.
            var swivel=Child(basket,"Universal joint",Vector3.zero);
            Turn(swivel,"Bellmouth",metal,.009f,.049f,-.012f,.049f,-.048f,.055f,-.09f,.082f,
                -.121f,.099f,-.126f,.11f,-.119f,.118f,-.095f,.115f,-.045f,.088f,.038f,.077f);
            Turn(swivel,"Seat",dark,.004f,0,.004f,.046f,-.033f,.046f,-.034f,.054f);
            Turn(swivel,"Valve",metal,.001f,0,.001f,.019f,-.003f,.022f,-.003f,.026f,.001f,.03f);
            Turn(swivel,"Seal carrier",dark,-.103f,.116f,-.094f,.119f,-.065f,.104f,-.059f,.098f);
            Turn(swivel,"Contact ring",amber,-.1265f,.102f,-.127f,.109f,-.12f,.119f,-.112f,.119f);
            Turn(basket,"Coupling",paint,-.008f,.082f,.014f,.099f,.072f,.099f,.086f,.091f,.153f,.079f,.176f,.054f,.202f,.054f);
            Turn(basket,"Retainer",metal,.038f,.101f,.041f,.106f,.057f,.106f,.068f,.104f,.071f,.096f);
            Turn(basket,"Shoulder",dark,.081f,.095f,.089f,.095f,.092f,.091f,.106f,.09f,.109f,.088f);
            Turn(basket,"Hose ferrule",metal,.169f,.059f,.186f,.061f,.195f,.056f,.229f,.052f,.233f,.046f);
            Turn(basket,"Strain relief",dark,.215f,.049f,.239f,.049f,.245f,.045f,.25f,.048f,.26f,.048f,.264f,.043f,.273f,.045f,.298f,.042f,.328f,.035f,.33f,.027f);
            var canopy=Child(basket,"Canopy",Vector3.forward*.056f);
            var skirt=Child(canopy,"Panels",Vector3.back*.056f);
            Turn(skirt,"Fabric skirt",cloth,-.60f,.504f,-.55f,.497f,-.402f,.382f,-.402f,.373f,-.55f,.489f,-.60f,.496f,-.60f,.504f);
            Turn(skirt,"Edge tape",dark,-.614f,.49f,-.614f,.526f,-.582f,.526f,-.582f,.49f,-.614f,.49f);
            Turn(skirt,"Webbing",dark,-.415f,.373f,-.415f,.403f,-.392f,.386f,-.392f,.36f,-.415f,.373f);
            for(int s=0;s<20;s++){
                var u=Quaternion.AngleAxis(s*18,Vector3.forward)*Vector3.up;
                var a=u*.093f+Vector3.forward*.056f;
                var b=u*.501f-Vector3.forward*.595f;
                var strut=Child(basket,"Rib",a);
                strut.localRotation=Quaternion.LookRotation(b-a,u);
                if(!basketRib)basketRib=Turn(strut,"Stay",metal,0,.011f,.04f,.012f,.048f,.007f,.52f,.006f,(b-a).magnitude,.006f).GetComponent<MeshFilter>().sharedMesh;
                else{strut.gameObject.AddComponent<MeshFilter>().sharedMesh=basketRib;strut.gameObject.AddComponent<MeshRenderer>().sharedMaterial=metal;}
            }
            probeTemplate=Child(shell.parent.parent,"Receiver probe template",Vector3.zero);
            probeTemplate.gameObject.SetActive(false);
            Turn(probeTemplate,"Swivel",dark,-.084f,0,-.08f,.044f,-.055f,.067f,-.021f,.077f,.025f,.077f,.055f,.065f,.067f,.057f);
            Turn(probeTemplate,"Swivel race",metal,.038f,.072f,.046f,.070f);
            Turn(probeTemplate,"Barrel",BuddyFinish.Get("Body"),.054f,.063f,.105f,.062f,.131f,.058f,.36f,.058f,.369f,.054f);
            var section=probeTemplate;
            for(int i=0;i<5;i++){
                float radius=.058f-i*.0056f;
                Turn(section,"Guide",dark,.338f,radius+.001f,.346f,radius+.004f,.362f,radius+.004f,.368f,radius-.005f);
                Turn(section,"Ring",metal,.351f,radius+.005f,.357f,radius+.005f);
                section=Turn(section,"Stage "+(i+1),BuddyFinish.Get("Slide"),0,radius-.0056f,.366f,radius-.0056f);
            }
            Turn(section,"Coupling",dark,.321f,.031f,.336f,.04f,.351f,.042f,.366f,.034f);
            Turn(section,"Tip",metal,.361f,.034f,.372f,.043f,.386f,.043f,.402f,.03f,.402f,.018f);
            Turn(section,"Valve",dark,.401f,.019f,.401f,0);
            seatTemplate=Child(shell.parent.parent,"Probe trunnion",Vector3.zero);
            seatTemplate.gameObject.SetActive(false);
            Turn(seatTemplate,"Pedestal",dark,-.065f,.098f,-.018f,.098f,0,.092f,.008f,.088f);
            Turn(seatTemplate,"Retainer",metal,-.013f,.100f,.001f,.099f,.009f,.089f);
            Turn(seatTemplate,"Gasket",dark,.006f,.092f,.019f,.088f,.024f,.074f,.024f,.062f);
            Turn(seatTemplate,"Hydraulic collar",metal,.018f,.060f,.019f,.060f,.021f,.055f,.021f,0);
            for(int k=0;k<8;k++){
                var bolt=Turn(seatTemplate,"Fastener",dark,0,.006f,.004f,.006f,.006f,.004f,.006f,0);
                bolt.localPosition=Quaternion.AngleAxis(45*k,Vector3.forward)*Vector3.up*.094f+Vector3.forward*.005f;
            }
        }
        internal static void Hinges(Transform door,Vector3 pivot,Vector3 axis){
            foreach(float offset in new[]{.065f,.322f}){
                var joint=Turn(door,"Hinge",dark,0,.012f,.084f,.012f);
                joint.localRotation=Quaternion.LookRotation(axis);
                joint.localPosition=pivot+axis*offset-Vector3.up*.009f;
                Turn(joint,"Bushing",metal,.017f,.0125f,.025f,.0125f);
                Turn(joint,"Bushing",metal,.060f,.0125f,.068f,.0125f);
            }
        }
        internal static Transform Seat(Transform parent)=>Object.Instantiate(seatTemplate,parent,false);
        internal static Transform Basket(Transform parent)=>Object.Instantiate(basketTemplate,parent,false);
        internal static Transform Probe(Transform parent)=>Object.Instantiate(probeTemplate,parent,false);
        internal static Material Lamp(bool flow)=>flow?green:amber;
    }
}

