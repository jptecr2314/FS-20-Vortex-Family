using System;
using UnityEngine;

namespace Japensou.NuclearOption.VortexConventional
{
    internal sealed partial class Fs20VaporSheet
    {
        private readonly MaterialPropertyBlock properties=new MaterialPropertyBlock();
        private readonly Vector4[] pressureVectors=new Vector4[4];
        private static Texture3D volumeNoise, streamNoise;
        // Same two texture fetches per ray step. Fold the small vortices into
        // one repeating R8 field at registration, not into every pixel.
        internal static Texture3D StreamNoise => streamNoise ? streamNoise : (streamNoise=NoiseField(true));
        internal static readonly Vector3 FlowScale = new Vector3(.31f,.63f,.145f);
        internal static Matrix4x4 StreamFrame(Transform root)
        {
            // Inverse of the baked-in anisotropy in Fs20SurfaceMist.shader.
            return Matrix4x4.Scale(new Vector3(FlowScale.x/.42f,FlowScale.y/1.25f,FlowScale.z/.23f))*root.worldToLocalMatrix;
        }
        internal static Vector3 Advect(Vector3 phase,Vector3 air,float dt)
        {
            // Surface flow follows the wing. Limit the normal component so
            // high incidence does not flash through multiple vertical slices.
            air.y*=.105f;
            phase-=Vector3.Scale(air,FlowScale)*(dt*.021f);
            return new Vector3(Mathf.Repeat(phase.x,1f),Mathf.Repeat(phase.y,1f),Mathf.Repeat(phase.z,1f));
        }
        internal Vector3 TextureOffset { get; private set; }
        internal Vector3 FlowState { get; private set; }
        private static readonly int[] BoxTriangles={0,2,1,1,2,3,4,5,6,5,7,6,0,1,4,1,5,4,2,6,3,3,6,7,0,4,2,2,4,6,1,3,5,3,7,5};

        internal static Texture3D VolumeNoise => volumeNoise ? volumeNoise : (volumeNoise=NoiseField(false));
        private static Texture3D NoiseField(bool stream) {
                const int n=32;var pixels=new byte[n*n*n];
                float Hash(int x,int y,int z,int period){
                    uint h=unchecked((uint)((x%period)*73856093^(y%period)*19349663^(z%period)*83492791));
                    h^=h>>13;h=unchecked(h*1274126177u);return (h&65535u)/65535f;
                }
                float Noise(float x,float y,float z,int period){
                    int ix=(int)x,iy=(int)y,iz=(int)z;float a=x-ix,b=y-iy,c=z-iz;
                    a=a*a*(3-2*a);b=b*b*(3-2*b);c=c*c*(3-2*c);
                    float low=Mathf.Lerp(Mathf.Lerp(Hash(ix,iy,iz,period),Hash(ix+1,iy,iz,period),a),Mathf.Lerp(Hash(ix,iy+1,iz,period),Hash(ix+1,iy+1,iz,period),a),b);
                    float high=Mathf.Lerp(Mathf.Lerp(Hash(ix,iy,iz+1,period),Hash(ix+1,iy,iz+1,period),a),Mathf.Lerp(Hash(ix,iy+1,iz+1,period),Hash(ix+1,iy+1,iz+1,period),a),b);
                    return Mathf.Lerp(low,high,c);
                }
                for(int z=0;z<n;z++)for(int y=0;y<n;y++)for(int x=0;x<n;x++){
                    float u=x/(float)n,v=y/(float)n,w=z/(float)n;
                    if(stream){
                        float twist=Noise(u*3,v*3,w*3,3)-.5f;
                        float curl=Noise(v*5,w*5,u*5,5)-.5f;
                        // Keep all three axes periodic, even through the warp.
                        u=1f+u+.19f*twist+.058f*curl;
                        v=1f+v-.15f*twist+.12f*curl;
                        w=1f+w+.08f*curl;
                    }
                    float value=.58f*Noise(u*4,v*4,w*4,4)+.28f*Noise(u*8,v*8,w*8,8)+.14f*Noise(u*16,v*16,w*16,16);
                    if(stream){
                        float ribbon=1f-Mathf.Abs(2f*Noise(u*12,v*12,w*12,12)-1f);
                        value=Mathf.Clamp01(.517f+1.38f*(value-.5f)+.225f*(ribbon-.7f));
                    }
                    pixels[(z*n+y)*n+x]=(byte)Mathf.RoundToInt(value*255f);
                }
                var tex=new Texture3D(n,n,n,TextureFormat.R8,false){name=stream?"FS20 swept mist":"FS20 spatial mist density",wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Bilinear};
                tex.SetPixelData(pixels,0);tex.Apply(false,true);return tex;
        }

        internal static Shape PanelSkin(Mesh surface,Transform frame,Transform root)
        {
            var vertices=surface.vertices;
            var frameToRoot=root.worldToLocalMatrix*frame.localToWorldMatrix;
            for(int i=0;i<vertices.Length;i++)vertices[i]=frameToRoot.MultiplyPoint3x4(vertices[i]);
            var shape=new Shape();
            BuildVolumeSkin(shape,vertices,surface.triangles,frame,root);
            return shape;
        }

        private static void BuildVolumeSkin(Shape shape,Vector3[] vertices,int[] indices,Transform frame,Transform root)
        {
            var bounds=new Bounds(vertices[0],Vector3.zero);foreach(var p in vertices)bounds.Encapsulate(p);
            var low=bounds.min-new Vector3(.24f,.05f,.24f);var high=bounds.max+new Vector3(.24f,1.1f,.24f);
            int width=Mathf.Clamp(Mathf.CeilToInt((high.x-low.x)/.045f),24,128),height=Mathf.Clamp(Mathf.CeilToInt((high.z-low.z)/.045f),24,256);
            float sx=(high.x-low.x)/width,sz=(high.z-low.z)/height;
            var valid=new bool[width*height];var heights=new float[valid.Length];for(int i=0;i<heights.Length;i++)heights[i]=float.NegativeInfinity;
            for(int tri=0;tri<indices.Length;tri+=3){
                var a=vertices[indices[tri]];var b=vertices[indices[tri+1]];var c=vertices[indices[tri+2]];
                float det=(b.z-c.z)*(a.x-c.x)+(c.x-b.x)*(a.z-c.z);if(Mathf.Abs(det)<1e-8f)continue;
                int x0=Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(a.x,Mathf.Min(b.x,c.x))-low.x)/sx),0,width-1),x1=Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(a.x,Mathf.Max(b.x,c.x))-low.x)/sx),0,width-1);
                int z0=Mathf.Clamp(Mathf.FloorToInt((Mathf.Min(a.z,Mathf.Min(b.z,c.z))-low.z)/sz),0,height-1),z1=Mathf.Clamp(Mathf.CeilToInt((Mathf.Max(a.z,Mathf.Max(b.z,c.z))-low.z)/sz),0,height-1);
                for(int z=z0;z<=z1;z++)for(int x=x0;x<=x1;x++){
                    float px=low.x+(x+.5f)*sx,pz=low.z+(z+.5f)*sz;
                    float u=((b.z-c.z)*(px-c.x)+(c.x-b.x)*(pz-c.z))/det,v=((c.z-a.z)*(px-c.x)+(a.x-c.x)*(pz-c.z))/det;
                    if(u<-.00001f||v<-.00001f||u+v>1.00001f)continue;
                    int i=z*width+x;float y=u*a.y+v*b.y+(1-u-v)*c.y;
                    if(y>heights[i]){heights[i]=y;valid[i]=true;}
                }
            }
            int[] Nearest(bool inside){
                var nearest=new int[valid.Length];for(int i=0;i<nearest.Length;i++)nearest[i]=valid[i]==inside?i:-1;
                float Distance(int x,int z,int i){float dx=(x-i%width)*sx,dz=(z-i/width)*sz;return dx*dx+dz*dz;}
                void Try(int x,int z,int xx,int zz){
                    if(xx<0||zz<0||xx>=width||zz>=height)return;int i=z*width+x,other=nearest[zz*width+xx];
                    if(other>=0&&(nearest[i]<0||Distance(x,z,other)<Distance(x,z,nearest[i])))nearest[i]=other;
                }
                for(int z=0;z<height;z++)for(int x=0;x<width;x++){Try(x,z,x-1,z);Try(x,z,x,z-1);Try(x,z,x-1,z-1);Try(x,z,x+1,z-1);}
                for(int z=height-1;z>=0;z--)for(int x=width-1;x>=0;x--){Try(x,z,x+1,z);Try(x,z,x,z+1);Try(x,z,x+1,z+1);Try(x,z,x-1,z+1);}
                return nearest;
            }
            var filled=Nearest(true);var empty=Nearest(false);var pixels=new Color[valid.Length];
            for(int z=0;z<height;z++)for(int x=0;x<width;x++){
                int i=z*width+x,source=filled[i],opposite=valid[i]?empty[i]:filled[i];
                float distance=-10f;if(opposite>=0){float dx=(x-opposite%width)*sx,dz=(z-opposite/width)*sz;distance=Mathf.Sqrt(dx*dx+dz*dz)*(valid[i]?1f:-1f);}
                float chord=Mathf.InverseLerp(bounds.max.z,bounds.min.z,low.z+(z+.5f)*sz);
                pixels[i]=new Color(source<0?0f:heights[source],0f,chord,distance);
            }
            shape.VolumeSkin=new Texture2D(width,height,TextureFormat.RGBAHalf,false,true){name="FS20 cached upper skin",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            shape.VolumeSkin.SetPixels(pixels);shape.VolumeSkin.Apply(false,false);
            shape.VolumeMin=low;shape.VolumeMax=high;shape.GridToFrame=frame.worldToLocalMatrix*root.localToWorldMatrix;shape.FrameToGrid=shape.GridToFrame.inverse;
        }

        private static void JoinVolumeSkin(Shape shape,Vector3[] neighbor,int[] triangles,Transform frame,Transform root,int border)
        {
            var map=shape.VolumeSkin;var pixels=map.GetPixels();
            for(int z=0;z<map.height;z++){
                float pz=Mathf.Lerp(shape.VolumeMin.z,shape.VolumeMax.z,(z+.5f)/map.height);
                float station=Mathf.InverseLerp(shape.VolumeMax.z-.24f,shape.VolumeMin.z+.24f,pz);
                int row=Mathf.RoundToInt(station*(Rows-1));var edge=root.InverseTransformPoint(frame.TransformPoint(shape.Points[row*Across+border]));
                var spans=Fs20TVaporPath.Slice(neighbor,triangles,pz);float nearest=float.PositiveInfinity,joinX=0;
                foreach(var span in spans){float x=Mathf.Clamp(edge.x,span.Min,span.Max),distance=Mathf.Abs(x-edge.x);if(distance<nearest){nearest=distance;joinX=x;}}
                if(nearest>.12f || !Fs20TVaporPath.Height(neighbor,triangles,joinX,pz,out float y,out _) || Mathf.Abs(y-edge.y)>.16f)continue;
                for(int x=0;x<map.width;x++){
                    float px=Mathf.Lerp(shape.VolumeMin.x,shape.VolumeMax.x,(x+.5f)/map.width);
                    pixels[z*map.width+x].g=1f-Mathf.SmoothStep(0,1,Mathf.Abs(px-edge.x)/.5f);
                }
            }
            map.SetPixels(pixels);map.Apply(false,false);
        }

        // Extra vertical depth only on the intact lifting panels. Both the
        // world sample and skin height use this scale so contact stays fixed.
        private const float HeightScale=.64f;

        // Trace the outboard chine on each row of the real cockpit skin.
        // Leave a narrow, soft core forward, then fan into the wing shoulder.
        // Stored as signed distances in the existing atlas, no new ray steps.
        internal static void BakeForebody(Shape shape,bool left)
        {
            var map=shape.VolumeSkin;
            var pixels=map.GetPixels();
            int w=map.width,h=map.height;
            float dx=(shape.VolumeMax.x-shape.VolumeMin.x)/w;
            for(int z=0;z<h;z++){
                int row=z*w,lo=0,hi=w-1;
                while(lo<w && pixels[row+lo].a<=0f)lo++;
                while(hi>=lo && pixels[row+hi].a<=0f)hi--;
                if(hi<=lo)continue;
                float chord=pixels[row+lo].b;
                float merge=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.46f,.94f,chord));
                float width=(hi-lo+1)*dx;
                float center=Mathf.Min(.46f*width,.092f+.25f*merge);
                float radius=Mathf.Min(width*.48f,.058f+.054f*chord+.35f*merge);
                for(int x=0;x<w;x++){
                    float inward=((left?x-lo:hi-x)+.5f)*dx;
                    float gap=Mathf.Abs(inward-center);
                    int i=row+x;
                    pixels[i].a=Mathf.Min(pixels[i].a,1.45f*(radius-gap));
                    pixels[i].r+=.065f*(1f-merge)*Mathf.Clamp01(1f-gap/(radius+.14f));
                }
            }
            BakeSites(shape,pixels,.42f,.055f);
            map.SetPixels(pixels);
            map.Apply(false,false);
        }

        internal static void BakeSites(Shape shape,Color[] source,float chord,float edge)
        {
            int w=shape.VolumeSkin.width,h=shape.VolumeSkin.height;
            {
                // Pick actual upper-surface points across the panel once.
                // Keep positions in the moving part's own frame.
                var sites=new System.Collections.Generic.List<Vector3>(w);
                for(int x=0;x<w;x++){
                    int lo=0,hi=h-1;
                    while(lo<h && source[lo*w+x].a<edge)lo++;
                    while(hi>lo && source[hi*w+x].a<edge)hi--;
                    if(hi<=lo)continue;
                    int z=Mathf.RoundToInt(Mathf.Lerp(lo,hi,chord));
                    Color skin=source[z*w+x];
                    if(skin.a<=0f)continue;
                    var p=new Vector3(Mathf.Lerp(shape.VolumeMin.x,shape.VolumeMax.x,(x+.5f)/w),
                        skin.r+.21f,Mathf.Lerp(shape.VolumeMin.z,shape.VolumeMax.z,(z+.5f)/h));
                    sites.Add(shape.GridToFrame.MultiplyPoint3x4(p));
                }
                shape.PlumePoints=sites.ToArray();
            }
        }
        internal static void BakeFlowSkin(Shape shape,Color[] source,bool wake)
        {
            int w=shape.VolumeSkin.width,h=shape.VolumeSkin.height;
            if(wake)BakeSites(shape,source,.35f,.08f);
            for(int i=0;i<source.Length;i++)source[i].r*=HeightScale;
            var map=new Texture2D(w,h,TextureFormat.RGBAHalf,false,true){
                name="FS20 deep upper mist",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp};
            map.SetPixels(source);map.Apply(false,true);
            shape.FlowSkin=map;
        }

        private ParticleSystem plume;
        private float births;
        internal int WakeEmitted {get;private set;}
        private uint seed;
        internal void BindPlume(ParticleSystem ps,Material material,bool configure)
        {
            if(!ps || !material || layer.SheetShapes[0].PlumePoints==null)return;
            plume=ps;
            seed=unchecked((uint)ps.GetInstanceID()*2654435761u+(uint)layer.Frame.GetInstanceID()*2246822519u);
            layer.WakeRate=45f;layer.WakeSize=1f;
            if(!configure)return;
            ps.Stop(false,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main=ps.main;
            main.playOnAwake=false;main.startSize3D=false;main.startRotation3D=false;
            main.loop=false;main.duration=.36f;
            main.simulationSpace=ParticleSystemSimulationSpace.Local;
            main.simulationSpeed=1f;main.gravityModifier=0f;main.maxParticles=22;
            var emission=ps.emission;emission.enabled=false;
            var shape=ps.shape;shape.enabled=false;
            var velocity=ps.velocityOverLifetime;velocity.enabled=false;
            var size=ps.sizeOverLifetime;size.enabled=true;size.separateAxes=false;
            size.size=new ParticleSystem.MinMaxCurve(1f,AnimationCurve.EaseInOut(0f,.64f,1f,1.16f));
            var fade=ps.colorOverLifetime;fade.enabled=true;
            var gradient=new Gradient();
            gradient.SetKeys(new[]{new GradientColorKey(Color.white,0f),new GradientColorKey(Color.white,1f)},
                new[]{new GradientAlphaKey(0f,0f),new GradientAlphaKey(.9f,.24f),new GradientAlphaKey(.55f,.63f),new GradientAlphaKey(0f,1f)});
            fade.color=gradient;
            var sheet=ps.textureSheetAnimation;sheet.enabled=false;
            var r=ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode=ParticleSystemRenderMode.Billboard;r.alignment=ParticleSystemRenderSpace.View;
            r.sharedMaterial=material;r.enabled=true;
        }
        private float NextSample()
        {
            seed=unchecked(seed*1664525u+1013904223u);
            return (seed>>8)*(1f/16777216f);
        }
        private void Shed(Shape skin,Vector3 flow,float dt,float amount,Transform root)
        {
            var sites=skin.PlumePoints;
            if(sites==null || sites.Length==0 || !plume || !plume.gameObject.activeInHierarchy)return;
            bool narrow=layer.WakeSize<.6f;
            float load=narrow ? Mathf.InverseLerp(.10f,.42f,amount) : Mathf.InverseLerp(.18f,.86f,amount);
            births+=dt*layer.WakeRate*load;
            if(births<1f)return;
            if(!plume.isPlaying)plume.Play(false);
            var receiver=plume.transform;
            var air=root.InverseTransformDirection(flow);
            float speed=Mathf.Clamp(air.z*.101f,9f,26f);
            while(births>=1f){
                births-=1f;
                Vector3 origin=layer.Frame.TransformPoint(sites[(int)(NextSample()*sites.Length)]);
                float sweep=layer.Role=="canard" || layer.Role=="body" ? (layer.Left?-1f:1f)*speed*.15f : 0f;
                var drift=new Vector3(sweep-air.x*.063f+1.6f*(NextSample()-.5f),
                    Mathf.Clamp(-air.y*.027f,.5f,3.6f)+NextSample(),-speed*(.84f+.32f*NextSample()));
                var p=new ParticleSystem.EmitParams{
                    position=receiver.InverseTransformPoint(origin),
                    velocity=receiver.InverseTransformDirection(root.TransformDirection(drift)),
                    startLifetime=.17f+.085f*NextSample(),startSize=layer.WakeSize*(2.65f+1.13f*NextSample()),
                    rotation=360f*NextSample(),startColor=new Color(1,1,1,(narrow?.20f:.27f)*load),
                    applyShapeToPosition=false};
                plume.Emit(p,1);
                WakeEmitted++;
            }
        }

        private void RenderVolume(Shape shape,float[] profile,Vector3 worldFlow,float strength,float visibility,int damageState,Camera camera,Vector3 transport,Transform aircraftRoot,float dt)
        {
            bool expanded=conformal && damageState==0 && shape.FlowSkin;
            var low=shape.VolumeMin;
            var high=shape.VolumeMax;
            if(expanded)high.y+=.28f;
            // The proxy is parented to its own moving surface. Only changes
            // in topology require an upload, including after a damage swap.
            bool changed=state!=damageState;
            if(changed || !conformal){
                var matrix=conformal?shape.GridToFrame:Renderer.transform.worldToLocalMatrix*layer.Frame.localToWorldMatrix*shape.GridToFrame;
                for(int i=0;i<8;i++)positions[i]=matrix.MultiplyPoint3x4(new Vector3((i&1)==0?low.x:high.x,(i&2)==0?low.y:high.y,(i&4)==0?low.z:high.z));
                mesh.SetVertices(positions,0,8);
                if(changed){state=damageState;mesh.SetTriangles(BoxTriangles,0);TriangleCount=12;}
                mesh.RecalculateBounds();
            }
            PeakAlpha=0f;for(int i=0;i<16;i++){float opacity=profile[i]*visibility;pressureVectors[i/4][i%4]=opacity;PeakAlpha=Mathf.Max(PeakAlpha,opacity);}
            FlowState=shape.FrameToGrid.MultiplyVector(layer.Frame.InverseTransformDirection(worldFlow));TextureOffset=transport;
            float incidence=FlowState.magnitude<1?0f:Mathf.Clamp01(-FlowState.normalized.y);
            var grid=shape.FrameToGrid*layer.Frame.worldToLocalMatrix;
            if(conformal)grid.m13+=.012f;
            if(expanded){
                grid.SetRow(1,grid.GetRow(1)*HeightScale);
                low.y*=HeightScale;high.y*=HeightScale;
            }
            properties.SetTexture("_SkinMap",expanded?shape.FlowSkin:shape.VolumeSkin);properties.SetMatrix("_GridFromWorld",grid);
            properties.SetMatrix("_NoiseFromWorld",conformal ? layer.NoiseTransform : aircraftRoot.worldToLocalMatrix);
            properties.SetVector("_GridMin",low);properties.SetVector("_GridMax",high);
            properties.SetVectorArray("_Profiles",pressureVectors);properties.SetVector("_Transport",transport);
            properties.SetVector("_Envelope",new Vector4(strength,incidence,damageState,layer.JoinMix));
            var direction=FlowState.normalized;
            properties.SetVector("_Flow",new Vector4(direction.x,direction.y,direction.z,layer.Role=="tip"?1f:0f));Renderer.SetPropertyBlock(properties);
            Renderer.enabled=PeakAlpha>.001f;
            if(conformal && damageState==0 && plume){
                float amount=Mathf.Min(layer.PlumeDrive,PeakAlpha);
                float threshold=layer.WakeSize<.6f?.10f:.18f;
                if(camera && amount>threshold){
                    float distance=(camera.transform.position-aircraftRoot.position).sqrMagnitude;
                    amount*=1f-Mathf.InverseLerp(120f*120f,320f*320f,distance);
                }
                if(amount>threshold)Shed(shape,worldFlow,dt,amount,aircraftRoot);
                else births=0f;
            }
        }
    }
}
