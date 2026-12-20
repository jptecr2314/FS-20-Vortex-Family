using UnityEngine;

namespace Vortex.Buddy
{
    // World-axis offsets from the fairlead, so an origin shift moves no mass.
    // A position-based flexible line. SI units, coefficients tuned for this pod.
    internal sealed class BuddyCable
    {
        internal const int N=20;
        internal const float Reach=20f, Head=.32f;
        const float Step=1f/120, LineMass=1.15f, BasketMass=12f;
        internal readonly Vector3[] P=new Vector3[N+1];
        readonly Vector3[] old=new Vector3[N+1], v=new Vector3[N+1];
        internal float Length, Pull, Path;
        internal Vector3 Forward, Reaction;
        Vector3 previousVelocity, acceleration;
        float debt;
        internal void Reset(){
            Length=Pull=Path=debt=0;
            Reaction=acceleration=Vector3.zero;
        }
        internal void Advance(float dt,float length,Vector3 velocity,Vector3 wind,float density,
            Vector3 wake,Vector3 disturbance,Vector3 aim, bool guide, bool pinned)
        {
            if(length<=.001f){Reset();return;}
            var air=velocity-wind;
            float speed=air.magnitude;
            var stream=speed>1? -air/speed:Vector3.back;
            if(Length==0){
                previousVelocity=velocity;
                Forward=-stream;
                Length=length;
                for(int i=0;i<=N;i++){P[i]=stream*(length*i/N);v[i]=Vector3.zero;}
            }
            var a=Vector3.ClampMagnitude((velocity-previousVelocity)/dt,78);
            previousVelocity=velocity;
            acceleration=Vector3.Lerp(acceleration,a,1-Mathf.Exp(-dt*10));
            var g=Physics.gravity-acceleration;
            float rho=Mathf.Clamp(density,.1f,1.45f);
            float cd=Mathf.Clamp(.095f*22500f/Mathf.Max(speed*speed,1),.03f,.132f);
            float q=.5f*rho*speed*speed;
            debt+=dt;
            int steps=Mathf.FloorToInt(debt/Step);
            debt-=steps*Step;
            Vector3 start=P[N];
            for(int s=0;s<steps;s++){
                float f=(s+1f)/steps;
                float next=Length+(length-Length)/(steps-s);
                // Advect markers with payout, excluding motor speed from the free velocities.
                float ratio=next/Length;
                Length=next;
                float segment=Length/N;
                for(int i=1;i<=N;i++){
                    var axis=((i==N?P[i]:P[i+1])-old[i-1]).normalized;
                    var flow=Vector3.ClampMagnitude(-air+wake+(i==N?disturbance:Vector3.zero)-v[i],310f);
                    var cross=flow-axis*Vector3.Dot(flow,axis);
                    var force=i==N?flow*(cd*.5f*rho*flow.magnitude/BasketMass):
                        cross*(.5f*rho*.058f*cross.magnitude/LineMass)+flow*(.00019f*rho*flow.magnitude/LineMass);
                    // Curvature resistance of the reinforced line, not a prescribed curve.
                    if(i<N)force+=Vector3.ClampMagnitude((old[i-1]+P[i+1]-2*P[i])*90,40);
                    if(i==N && guide)force+=Vector3.ClampMagnitude((aim-P[i])*324-v[i]*28,42);
                    old[i]=P[i]*ratio;
                    P[i]=old[i]+v[i]*Step+(force+g)*(Step*Step);
                }
                // Alternate direction to propagate the load through the line.
                // The heavy basket shares less of each correction than a hose link.
                float tipWeight=segment*LineMass/BasketMass;
                var target=Vector3.Lerp(start,aim,f);
                for(int pass=0;pass<12;pass++){
                    if(pinned)P[N]=target;
                    if(pass==0 || pass==6){
                        for(int i=1;i<N;i++)P[i]+=(P[i-1]+P[i+1]-P[i]*2)*.12f;
                    }
                    for(int k=1;k<=N;k++){
                        int i=(pass&1)==0?N-k+1:k;
                        Vector3 link=P[i]-P[i-1];
                        float d=link.magnitude;
                        if(d<1e-6f)continue;
                        float w=i==N?(pinned?0:tipWeight):1;
                        float b=i==1?0:1;
                        var correction=link*((d-segment)/(d*(w+b)));
                        P[i]-=w*correction;
                        P[i-1]+=b*correction;
                    }
                    if(!pinned)P[N]=Vector3.ClampMagnitude(P[N],Length);
                }
                for(int i=1;i<=N;i++){
                    v[i]=Vector3.ClampMagnitude((P[i]-old[i])*(.985f/Step),18);
                }
                if(pinned)v[N]=Vector3.zero;
                var tangent=(P[N-1]-P[N]).normalized;
                Forward=Vector3.Slerp(Forward,(-stream+.36f*tangent).normalized,Step*12).normalized;
            }
            Path=0;
            for(int i=1;i<=N;++i)Path+=Vector3.Distance(P[i],P[i-1]);
            // Effective aerodynamic reaction only. Never create a joint between aircraft.
            Pull=Mathf.Clamp(q*(cd+.00038f*Length),0,2400)*Mathf.SmoothStep(0,1,length/3);
            Reaction=Vector3.Lerp(Reaction,P[1].normalized*Pull,1-Mathf.Exp(-dt*7));
        }
    }

    // Round braided hose with UV distance measured from the coupling.
    internal sealed class BuddyTube
    {
        const int S=12, Stride=S+1, Rings=BuddyCable.N+1;
        readonly Vector3[] vertices=new Vector3[Rings*Stride], normals=new Vector3[Rings*Stride];
        readonly Vector2[] uv=new Vector2[Rings*Stride];
        readonly Vector4[] tangents=new Vector4[Rings*Stride];
        readonly Vector2[] ring=new Vector2[Stride];
        readonly Mesh mesh;
        readonly Transform frame;
        readonly MeshRenderer renderer;
        internal BuddyTube(Transform parent){
            var go=new GameObject("Fuel line");
            frame=go.transform;frame.SetParent(parent,false);go.layer=parent.gameObject.layer;
            mesh=new Mesh{name="Buddy articulated fuel hose"};
            mesh.MarkDynamic();
            var tri=new int[(Rings-1)*6*S];
            for(int j=0;j<=S;j++)ring[j]=new Vector2(Mathf.Cos(2*Mathf.PI*j/S),Mathf.Sin(2*Mathf.PI*j/S));
            for(int i=0;i<Rings-1;i++)for(int j=0;j<S;j++){
                int a=i*Stride+j,b=(i*S+j)*6;
                tri[b]=a;tri[b+1]=a+1;tri[b+2]=a+Stride;
                tri[b+3]=a+1;tri[b+4]=a+1+Stride;tri[b+5]=a+Stride;
            }
            mesh.vertices=vertices;mesh.triangles=tri;
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            renderer=go.AddComponent<MeshRenderer>();renderer.sharedMaterial=BuddyFinish.Get("Hose");Hide();
        }
        internal void Hide(){if(renderer)renderer.enabled=false;}
        internal void Release(){if(mesh)Object.Destroy(mesh);}
        internal void Draw(Vector3 origin,Vector3[] p,Vector3 up){
            var toLocal=frame.worldToLocalMatrix;
            float dist=0;
            for(int i=Rings-1;i>=0;i--){
                if(i<Rings-1)dist+=Vector3.Distance(p[i],p[i+1]);
                var axis=(p[Mathf.Min(i+1,Rings-1)]-p[Mathf.Max(i-1,0)]).normalized;
                var side=Vector3.Cross(axis,up).normalized;
                if(side.sqrMagnitude<.5f)side=Vector3.Cross(axis,Vector3.right).normalized;
                up=Vector3.Cross(side,axis);
                var center=toLocal.MultiplyPoint3x4(origin+p[i]);
                var t=toLocal.MultiplyVector(-axis).normalized;
                for(int j=0;j<=S;j++){
                    int k=i*Stride+j;
                    var n=toLocal.MultiplyVector(up*ring[j].x+side*ring[j].y);
                    vertices[k]=center+n*.029f;
                    normals[k]=n.normalized;
                    tangents[k]=new Vector4(t.x,t.y,t.z,1);
                    uv[k]=new Vector2(dist,j/(float)S);
                }
            }
            mesh.vertices=vertices;mesh.normals=normals;mesh.tangents=tangents;mesh.uv=uv;mesh.RecalculateBounds();
            renderer.enabled=true;
        }
    }
}
