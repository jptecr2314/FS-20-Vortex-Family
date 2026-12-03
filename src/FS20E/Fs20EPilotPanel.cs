using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

// Fixed front instruments. Shared native tactical graphics keep their own
// live data source; the local atlas supplies two permanent lower MFDs.
public sealed class Fs20EPilotPanel : MonoBehaviour
{
    static readonly AccessTools.FieldRef<LandingGear,float> GearFold=AccessTools.FieldRefAccess<LandingGear,float>("foldAmount");
    static readonly AccessTools.FieldRef<LandingGear,AeroPart> GearSupport=AccessTools.FieldRefAccess<LandingGear,AeroPart>("attachedPart");
    static readonly AccessTools.FieldRef<Airbrake,float> BrakeTravel=AccessTools.FieldRefAccess<Airbrake,float>("openAmount");
    [SerializeField] MeshRenderer lens;
    [SerializeField] Material dark;
    Aircraft craft;
    Fs20EPilotCanvas canvas;
    Fs20EPilotPages pages;
    Material custom,native;
    Airbase[] fields;
    Airbase field;
    Turbojet[] jets;
    LandingGear[] gear;
    Airbrake brake;
    readonly float[] folds=new float[3];
    float nextDraw,nextField;
    bool powered;
    TMP_Text clock;
    public int Frames { get; private set; }
    public bool FixedLayout=>true;
    public Texture Display=>canvas?.Texture;
    public string FontName=>canvas?.FontName;
    public string FieldName=>field?field.SavedAirbase?.DisplayName:null;
    public string MapName=>pages?.MapName;
    public object InstrumentReadings=>pages?.Evidence();

    sealed class Geometry
    {
        internal readonly Vector3[] vertices,normals;
        internal readonly Vector2[] uv;
        internal readonly int[] triangles;
        internal Geometry(BinaryReader r)
        {
            int count=r.ReadInt32(),indices=r.ReadInt32();
            if(count<=0||count>1000000||indices<=0||indices>3000000||indices%3!=0)
                throw new InvalidDataException("FS-20E fixed display geometry");
            vertices=new Vector3[count];normals=new Vector3[count];uv=new Vector2[count];triangles=new int[indices];
            for(int i=0;i<count;i++)
            {
                vertices[i]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                normals[i]=new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle());
                uv[i]=new Vector2(r.ReadSingle(),r.ReadSingle());
            }
            for(int i=0;i<indices;i++)
            {
                triangles[i]=r.ReadInt32();
                if(triangles[i]<0||triangles[i]>=count)throw new InvalidDataException("FS-20E display index");
            }
        }
    }
    static string Label(BinaryReader r)
    {
        int n=r.ReadInt32();if(n<0||n>512)throw new InvalidDataException("FS-20E material label");
        return Encoding.UTF8.GetString(r.ReadBytes(n));
    }
    static Mesh Build(string name,Matrix4x4 map,IList<Geometry> geometry)
    {
        var vertices=new List<Vector3>();var normals=new List<Vector3>();var uv=new List<Vector2>();
        var groups=new List<int[]>();var normalMap=map.inverse.transpose;
        foreach(var g in geometry)
        {
            int start=vertices.Count;
            vertices.AddRange(g.vertices.Select(map.MultiplyPoint3x4));
            normals.AddRange(g.normals.Select(n=>normalMap.MultiplyVector(n).normalized));
            uv.AddRange(g.uv);groups.Add(g.triangles.Select(i=>i+start).ToArray());
        }
        var mesh=new Mesh {name=name,indexFormat=vertices.Count>65535?IndexFormat.UInt32:IndexFormat.UInt16};
        mesh.SetVertices(vertices);mesh.SetNormals(normals);mesh.SetUVs(0,uv);mesh.subMeshCount=groups.Count;
        for(int i=0;i<groups.Count;i++)mesh.SetTriangles(groups[i],i,false);
        mesh.RecalculateTangents();mesh.RecalculateBounds();return mesh;
    }
    internal static void Configure(Aircraft plane)
    {
        var meshes=plane.GetComponentsInChildren<MeshFilter>(true);
        var decks=meshes.Where(f=>f.sharedMesh&&f.sharedMesh.name=="FS-20E FS-20E | pilot panel and controls").ToArray();
        var front=meshes.Single(f=>f.name=="tacScreen"&&f.sharedMesh);
        if(decks.Length!=2)throw new InvalidDataException("Missing FS-20E front cockpit layers");
        var source=decks.Single(f=>!f.name.StartsWith("FS-20E cockpit camera ",StringComparison.Ordinal));
        var original=source.GetComponent<MeshRenderer>().sharedMaterial;
        using(var stream=typeof(Fs20EPilotPanel).Assembly.GetManifestResourceStream("Fs20EPilotPanel.bin"))
        using(var reader=new BinaryReader(stream??throw new InvalidDataException("Missing FS-20E fixed panel")))
        {
            if(reader.ReadUInt32()!=0x32475046)throw new InvalidDataException("FS-20E fixed panel format");
            int count=reader.ReadInt32();if(count<1||count>64)throw new InvalidDataException("FS-20E panel material count");
            var groups=new List<Geometry>();var materials=new List<Material>();
            for(int i=0;i<count;i++)
            {
                string label=Label(reader);bool cockpit=reader.ReadInt32()!=0;
                var color=new Color(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                float metal=reader.ReadSingle(),smooth=reader.ReadSingle();
                groups.Add(new Geometry(reader));
                var material=cockpit?new Material(original):new Material(Shader.Find("Universal Render Pipeline/Lit"));
                material.name="FS-20E fixed panel / "+label;
                if(!cockpit){material.SetColor("_BaseColor",color);material.SetFloat("_Metallic",metal);material.SetFloat("_Smoothness",smooth);}
                materials.Add(material);
            }
            var deck=Build("FS-20E pilot panel and controls / reference geometry",source.transform.worldToLocalMatrix*plane.transform.localToWorldMatrix,groups);
            foreach(var f in decks){f.sharedMesh=deck;f.GetComponent<MeshRenderer>().sharedMaterials=materials.ToArray();}
            var nativeLens=new Geometry(reader);var telemetryLens=new Geometry(reader);
            front.sharedMesh=Build("FS-20E pilot glass / fixed displays",front.transform.worldToLocalMatrix*plane.transform.localToWorldMatrix,new[]{nativeLens,telemetryLens});
            if(stream.Position!=stream.Length)throw new InvalidDataException("Trailing FS-20E display data");
        }
        var controller=plane.gameObject.AddComponent<Fs20EPilotPanel>();controller.enabled=false;
        controller.lens=front.GetComponent<MeshRenderer>();
        controller.dark=new Material(controller.lens.sharedMaterial){name="FS-20E pilot glass off"};
        controller.dark.SetColor("_BaseColor",Color.black);controller.dark.SetTexture("_BaseMap",Texture2D.blackTexture);
        controller.dark.SetTexture("_EmissionMap",Texture2D.blackTexture);controller.dark.SetColor("_EmissionColor",Color.black);
        controller.lens.sharedMaterials=new[]{controller.dark,controller.dark};
    }
    internal static void OnDisplay(TacScreen screen, Aircraft plane)
    {
        var self = plane ? plane.GetComponent<Fs20EPilotPanel>() : null;
        if (!self || !CombatHUD.i || CombatHUD.i.aircraft != plane)
            return;
        var feed = AccessTools.Field(typeof(TacScreen), "renderTexture").GetValue(screen) as RenderTexture;
        var label = AccessTools.Field(typeof(TacScreen), "timeDisplay").GetValue(screen) as TMP_Text;
        if (!feed || !label || !label.font)
            return;
        self.StartPages(plane, label.font, feed);
        self.clock=label;
    }

    void StartPages(Aircraft owner, TMP_FontAsset font, RenderTexture feed)
    {
        StopPages();
        craft = owner;
        canvas = new Fs20EPilotCanvas(font);
        pages = new Fs20EPilotPages(canvas);
        custom = new Material(dark)
        {
            name = "FS-20E live pilot glass"
        };
        custom.SetColor("_BaseColor", new Color(.025f, .025f, .025f));
        custom.SetTexture("_BaseMap", canvas.Texture);
        custom.SetTexture("_EmissionMap", canvas.Texture);
        custom.SetColor("_EmissionColor", Color.white);
        custom.EnableKeyword("_EMISSION");
        native = new Material(custom)
        {
            name = "FS-20E native tactical repeat"
        };
        native.SetTexture("_BaseMap", feed);
        native.SetTexture("_EmissionMap", feed);
        native.SetTextureScale("_BaseMap", Vector2.one);
        native.SetTextureOffset("_BaseMap", Vector2.zero);
        native.SetTextureScale("_EmissionMap", Vector2.one);
        native.SetTextureOffset("_EmissionMap", Vector2.zero);
        fields = FindObjectsOfType<Airbase>();
        FindSensors();
        craft.onDisableUnit += Disabled;
        craft.onEject += StopPages;
        nextDraw = nextField = 0;
        Frames = 0;
        powered = false;
        enabled = true;
    }

    void FindSensors()
    {
        var roots = craft.GetAllParts().Where(p => p).Select(p => p.transform).Concat(new[] { craft.transform }).ToArray();
        var engines = roots.SelectMany(t => t.GetComponentsInChildren<Turbojet>(true)).Distinct().ToArray();
        jets = new[]
        {
            engines.FirstOrDefault(v => v.name == "engine"),
            engines.FirstOrDefault(v => v.name == "engine_R")
        };
        var legs = roots.SelectMany(t => t.GetComponentsInChildren<LandingGear>(true)).Distinct().ToArray();
        gear = new[]
        {
            "gear_L",
            "gear_F",
            "gear_R"
        }.Select(key => legs.FirstOrDefault(l => l.name.StartsWith(key, StringComparison.Ordinal))).ToArray();
        brake = roots.SelectMany(t => t.GetComponentsInChildren<Airbrake>(true)).FirstOrDefault();
    }

    void FindField()
    {
        field = null;
        float best = float.PositiveInfinity;
        foreach (var candidate in fields)
        {
            if (!candidate || candidate.disabled || !candidate.CurrentHQ || candidate.CurrentHQ != craft.NetworkHQ)
                continue;
            var runway = candidate.GetLandingRunway();
            if (runway == null || !runway.Start)
                continue;
            var delta = runway.Start.position - craft.transform.position;
            float d = delta.x * delta.x + delta.z * delta.z;
            if (d < best)
            {
                field = candidate;
                best = d;
            }
        }
    }

    void SetMaterial()
    {
        lens.sharedMaterials = powered ? new[]
        {
            native,
            custom
        }

        : new[]
        {
            dark,
            dark
        };
    }

    void LateUpdate()
    {
        canvas?.Idle();
        if (!craft || !craft.rb || !GameManager.IsLocalAircraft(craft) || !lens || !lens.enabled || !lens.gameObject.activeInHierarchy)
            return;
        bool hasPower = craft.Ignition || (craft.GetPowerSupply()?.GetChargeKJ() ?? 0) > 1;
        if (hasPower != powered)
        {
            powered = hasPower;
            SetMaterial();
            nextDraw = 0;
        }

        float now = Time.unscaledTime;
        if (!powered || now < nextDraw)
            return;
        nextDraw = now + .10f;
        if (now >= nextField)
        {
            nextField = now + 2;
            FindField();
        }

        for (int i = 0; i < gear.Length; i++)
            folds[i] = ReadLeg(gear[i], craft.gearState);
        pages.Draw(craft, jets, field, fields, folds, brake && brake.isActiveAndEnabled ? BrakeTravel(brake) : float.NaN,clock?clock.text:null);
        Frames++;
    }

    static float ReadLeg(LandingGear leg, LandingGear.GearState state)
    {
        var support = leg ? GearSupport(leg) : null;
        if (!support || support.IsDetached())
            return float.NaN;
        // Unity parks healthy retracted legs. The ship publishes the end locks;
        // the hinge fraction is useful during travel and can overshoot at rest.
        if (state == LandingGear.GearState.LockedExtended)
            return 0;
        if (state == LandingGear.GearState.LockedRetracted)
            return 1;
        return Mathf.Clamp01(GearFold(leg));
    }

    void Disabled(Unit unit) => StopPages();
    void OnDestroy() => StopPages();
    void StopPages()
    {
        enabled = false;
        if (craft)
        {
            craft.onDisableUnit -= Disabled;
            craft.onEject -= StopPages;
        }

        craft = null;
        if (lens && dark)
            lens.sharedMaterials = new[]
            {
                dark,
                dark
            };
        if (custom)
            Destroy(custom);
        if (native)
            Destroy(native);
        pages?.Dispose();
        canvas?.Dispose();
        canvas = null;
        pages = null;
    }
}
