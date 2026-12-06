using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace Japensou.NuclearOption.VortexConventional
{
    // Split drag leaves expose the inside of a skin that was previously hidden
    // in the closed elevon. Give unpaired skin faces a thin inner wall and rim.
    internal static class Fs20NASplitShell
    {
        internal static void Close(Mesh mesh,Material[] materials,int innerSlot=-1,Vector4 linerChart=default,Rect linerAtlas=default)
        {
            float thickness=innerSlot>=0?.0006f:.002f;
            var source=mesh.vertices;var sourceNormals=mesh.normals;var sourceUv=mesh.uv;var sourceColors=mesh.colors32;
            var points=new List<Vector3>(source);var normals=new List<Vector3>(sourceNormals);
            var uv=new List<Vector2>(sourceUv);while(uv.Count<points.Count)uv.Add(Vector2.zero);
            var colors=Enumerable.Range(0,source.Length).Select(i=>sourceColors.Length==source.Length?sourceColors[i]:new Color32(255,255,255,255)).ToList();
            string Key(int i){var p=source[i];return Mathf.RoundToInt(p.x*100000f)+","+Mathf.RoundToInt(p.y*100000f)+","+Mathf.RoundToInt(p.z*100000f);}
            string Face(int a,int b,int c){var keys=new[]{Key(a),Key(b),Key(c)};Array.Sort(keys,StringComparer.Ordinal);return string.Join("/",keys);}
            string Edge(int a,int b){string x=Key(a),y=Key(b);return string.CompareOrdinal(x,y)<0?x+"/"+y:y+"/"+x;}
            var indices=Enumerable.Range(0,mesh.subMeshCount).Select(s=>new List<int>(mesh.GetTriangles(s))).ToArray();
            for(int sub=0;sub<indices.Length&&sub<materials.Length;sub++){
                if(materials[sub]==null||materials[sub].name.IndexOf("skin",StringComparison.OrdinalIgnoreCase)<0)continue;
                var original=indices[sub].ToArray();var lining=indices[innerSlot>=0?innerSlot:sub];var faces=new Dictionary<string,List<int>>();
                for(int i=0;i<original.Length;i+=3){string key=Face(original[i],original[i+1],original[i+2]);if(!faces.TryGetValue(key,out var list))faces.Add(key,list=new List<int>());list.Add(i);}
                var unpaired=faces.Values.Where(v=>innerSlot>=0 || v.Count==1).Select(v=>v[0]).ToArray();
                var back=new Dictionary<int,int>();var edges=new Dictionary<string,List<int[]>>();
                int Inner(int i){if(back.TryGetValue(i,out var j))return j;j=points.Count;back.Add(i,j);points.Add(source[i]-sourceNormals[i]*thickness);normals.Add(-sourceNormals[i]);uv.Add(i<sourceUv.Length?sourceUv[i]:Vector2.zero);colors.Add(colors[i]);return j;}
                foreach(int i in unpaired){
                    int a=original[i],b=original[i+1],c=original[i+2];
                    lining.AddRange(new[]{Inner(c),Inner(b),Inner(a)});
                    foreach(var edge in new[]{new[]{a,b},new[]{b,c},new[]{c,a}}){string key=Edge(edge[0],edge[1]);if(!edges.TryGetValue(key,out var list))edges.Add(key,list=new List<int[]>());list.Add(edge);}
                }
                foreach(var boundary in edges.Values.Where(v=>v.Count==1)){
                    int a=boundary[0][0],b=boundary[0][1];var corners=new[]{source[a],source[b],points[Inner(b)],points[Inner(a)]};
                    var n=Vector3.Cross(corners[1]-corners[0],corners[2]-corners[0]).normalized;int start=points.Count;
                    for(int k=0;k<4;k++){points.Add(corners[k]);normals.Add(n);uv.Add(k==0||k==3?uv[a]:uv[b]);colors.Add(k==0||k==3?colors[a]:colors[b]);}
                    lining.AddRange(new[]{start,start+1,start+2,start,start+2,start+3});
                }
            }
            if(innerSlot>=0)
                FitNativeLinerBands(indices[innerSlot],points,normals,uv,colors,linerChart,linerAtlas);
            mesh.indexFormat=IndexFormat.UInt32;
            // Unity drops the existing submeshes when changing index format.
            if(innerSlot>=0)mesh.subMeshCount=indices.Length;
            mesh.SetVertices(points);mesh.SetNormals(normals);mesh.SetUVs(0,uv);
            mesh.SetColors(colors);
            for(int sub=0;sub<indices.Length;sub++)mesh.SetTriangles(indices[sub],sub,false);
            mesh.RecalculateBounds();mesh.RecalculateTangents();mesh.name="FS20NA closed split skin";
        }

        private readonly struct LinerCorner
        {
            internal readonly Vector3 Position, Normal;
            internal readonly Color Color;
            internal readonly Vector2 Chart;

            internal LinerCorner(Vector3 position,Vector3 normal,Color color,Vector2 chart)
            {
                Position=position;Normal=normal;Color=color;Chart=chart;
            }

            internal static LinerCorner Along(LinerCorner a,LinerCorner b,float chord)
            {
                float t=(chord-a.Chart.y)/(b.Chart.y-a.Chart.y);
                return new LinerCorner(Vector3.Lerp(a.Position,b.Position,t),
                    Vector3.Lerp(a.Normal,b.Normal,t).normalized,Color.Lerp(a.Color,b.Color,t),
                    new Vector2(Mathf.Lerp(a.Chart.x,b.Chart.x,t),chord));
            }
        }

        private static List<LinerCorner> ClipChord(List<LinerCorner> polygon,float limit,bool above)
        {
            var kept=new List<LinerCorner>(polygon.Count+1);
            if(polygon.Count==0)return kept;
            var previous=polygon[polygon.Count-1];
            bool inside=above ? previous.Chart.y>=limit : previous.Chart.y<=limit;
            foreach(var corner in polygon)
            {
                bool nextInside=above ? corner.Chart.y>=limit : corner.Chart.y<=limit;
                if(nextInside!=inside)kept.Add(LinerCorner.Along(previous,corner,limit));
                if(nextInside)kept.Add(corner);
                previous=corner;
                inside=nextInside;
            }
            return kept;
        }

        private static void FitNativeLinerBands(List<int> lining,List<Vector3> points,List<Vector3> normals,
            List<Vector2> uv,List<Color32> colors,Vector4 chart,Rect atlas)
        {
            // All three zones use existing opaque stock metal. Only the
            // recessed center uses the triangular bracing from the well.
            var bands=new[] {
                (a:0f,b:.125f,v0:1576f/2048f,v1:1636f/2048f),
                (a:.125f,b:.80f,v0:atlas.yMin+.018f,v1:atlas.yMax-.010f),
                (a:.80f,b:1f,v0:1946f/2048f,v1:2026f/2048f)
            };
            LinerCorner Corner(int index)
            {
                var p=points[index];
                return new LinerCorner(p,normals[index],colors[index],new Vector2(
                    Mathf.InverseLerp(chart.x,chart.y,p.x),Mathf.InverseLerp(chart.z,chart.w,p.z)));
            }

            float originalArea=0f,mappedArea=0f;
            float Area(LinerCorner a,LinerCorner b,LinerCorner c) =>
                Vector3.Cross(b.Position-a.Position,c.Position-a.Position).magnitude;
            var source=lining.ToArray();
            lining.Clear();
            for(int i=0;i<source.Length;i+=3)
            {
                var triangle=new List<LinerCorner>{Corner(source[i]),Corner(source[i+1]),Corner(source[i+2])};
                originalArea+=Area(triangle[0],triangle[1],triangle[2]);
                foreach(var band in bands)
                {
                    var polygon=ClipChord(ClipChord(triangle,band.a,true),band.b,false);
                    if(polygon.Count<3)continue;
                    int first=points.Count;
                    for(int k=1;k+1<polygon.Count;k++)
                    {
                        float area=Area(polygon[0],polygon[k],polygon[k+1]);
                        if(area<1e-10f)continue;
                        lining.AddRange(new[]{first,first+k,first+k+1});
                        mappedArea+=area;
                    }
                    foreach(var corner in polygon)
                    {
                        points.Add(corner.Position);normals.Add(corner.Normal);colors.Add(corner.Color);
                        uv.Add(new Vector2(Mathf.Lerp(atlas.xMin,atlas.xMax,corner.Chart.x),
                            Mathf.Lerp(band.v0,band.v1,Mathf.InverseLerp(band.a,band.b,corner.Chart.y))));
                    }
                }
            }
            if(originalArea<=0f || Mathf.Abs(originalArea-mappedArea)>originalArea*.0005f)
                throw new InvalidOperationException("Native flaperon liner banding did not preserve its surface area.");
        }
    }
}
