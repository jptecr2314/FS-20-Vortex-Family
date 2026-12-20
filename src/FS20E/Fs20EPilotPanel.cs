using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

// Fixed front instruments. Shared native tactical graphics keep their own
// live data source; the local atlas supplies two permanent lower MFDs.
public sealed class Fs20EPilotPanel : MonoBehaviour
{
    static readonly AccessTools.FieldRef<LandingGear,float> GearFold=AccessTools.FieldRefAccess<LandingGear,float>("foldAmount");
    static readonly AccessTools.FieldRef<LandingGear,AeroPart> GearSupport=AccessTools.FieldRefAccess<LandingGear,AeroPart>("attachedPart");
    static readonly AccessTools.FieldRef<Airbrake,float> BrakeTravel=AccessTools.FieldRefAccess<Airbrake,float>("openAmount");
    // UV bounds of the tactical tile in the front glass, within the stock screen texture.
    static readonly Rect TacticalTile = new Rect(91f / 1024f, 154f / 512f, 360f / 1024f, 358f / 512f);
    static readonly AccessTools.FieldRef<TacScreen, GameObject> TargetDisplay =
        AccessTools.FieldRefAccess<TacScreen, GameObject>("targetCamDisplay");
    static readonly AccessTools.FieldRef<TacScreen, GameObject> LandingDisplay =
        AccessTools.FieldRefAccess<TacScreen, GameObject>("landingCamDisplay");
    static readonly AccessTools.FieldRef<TacScreen, Camera> DisplayCamera =
        AccessTools.FieldRefAccess<TacScreen, Camera>("cam");
    static readonly AccessTools.FieldRef<TacScreen, Canvas> DisplayCanvas =
        AccessTools.FieldRefAccess<TacScreen, Canvas>("canvas");
    static readonly AccessTools.FieldRef<Aircraft, TargetCam> TargetSensor =
        AccessTools.FieldRefAccess<Aircraft, TargetCam>("targetCam");
    static readonly AccessTools.FieldRef<TargetCam, UnitPart> CameraPart =
        AccessTools.FieldRefAccess<TargetCam, UnitPart>("attachedPart");
    static readonly AccessTools.FieldRef<TargetCam, Camera> SensorCamera =
        AccessTools.FieldRefAccess<TargetCam, Camera>("cam");
    static readonly AccessTools.FieldRef<TargetCam, Camera> SensorOverlay =
        AccessTools.FieldRefAccess<TargetCam, Camera>("UICam");
    static Fs20EPilotPanel activeDisplay;
    TacScreen tacticalScreen;
    Fs20ETacticalAtlas tacticalAtlas;
    bool singleRenderRequested = true;
    [SerializeField] Mesh stockLens, singleLens, failureLens;
    [SerializeField] UnitPart datalinkPart;
    [SerializeField] Rect[] nativeTiles, atlasTiles;
    RenderTexture targetViewport;
    TargetViewportBinding targetBinding;
    [SerializeField] MeshRenderer lens;
    [SerializeField] Material dark;
    Aircraft craft;
    Fs20EPilotCanvas canvas;
    Fs20EPilotPages pages;
    Fs20EStartup startup;
    internal float VisorTime => startup != null && startup.Active ? startup.VisorTime : float.PositiveInfinity;
    bool bootGlass;
    int bindFrame;
    CanvasGroup waking;
    float wakeUntil;

    internal void BindStartup(BootHandler boot, TMP_Text title, TMP_Text console, RawImage video, List<GameObject> groups)
    {
        if (!craft || canvas == null || !tacticalScreen || !boot || !title || !console || !video ||
            !boot.transform.IsChildOf(tacticalScreen.transform)) return;
        startup = new Fs20EStartup(boot, title, console, video, groups, craft);
        nextDraw = 0;
    }
    Material custom,native;
    Airbase[] fields;
    Airbase field;
    Turbojet[] jets;
    LandingGear[] gear;
    Airbrake brake;
    readonly float[] folds=new float[3];
    float nextDraw,nextField;
    bool powered, confirmedNoseLoss;
    Material failurePage;
    bool ShowingFailure => failurePage;
    internal Material PoweredFailureMaterial => failurePage;
    internal Material PoweredAtlas => powered ? custom : null;
    [SerializeField] internal Mesh rearFailureLens;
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
    static void AlignStoresArtwork(Geometry glass)
    {
        // The FPG2 tile contains the native silhouette, selection squares and gun status.
        // Sample its interior and draw its border with the same width as the stores grid.
        var source = new Rect(590f / 1024f, 380f / 512f, 434f / 1024f, 132f / 512f);
        var content = new Rect(596f / 1024f, 388f / 512f, 419f / 1024f, 112f / 512f);
        var art = Enumerable.Range(0, glass.uv.Length).Where(i =>
            glass.uv[i].x >= source.xMin && glass.uv[i].y >= source.yMin).ToArray();
        if (art.Length != 4)
            throw new InvalidDataException("FS-20E stores artwork tile");
        float center = (art.Min(i => glass.vertices[i].x) + art.Max(i => glass.vertices[i].x)) * .5f;
        float widthScale = (content.width / content.height) / (source.width / source.height);
        foreach (int i in art)
        {
            var uv = glass.uv[i];
            var vertex = glass.vertices[i];
            vertex.x = center + (vertex.x - center) * widthScale;
            glass.vertices[i] = vertex;
            glass.uv[i] = content.min + Vector2.Scale(new Vector2((uv.x - source.xMin) / source.width, (uv.y - source.yMin) / source.height), content.size);
        }
    }

    static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    static Vector2 ProjectOntoAtlas(Vector3 point, Geometry atlas)
    {
        float nearest = float.PositiveInfinity;
        Vector2 uv = default;
        for (int i = 0; i < atlas.triangles.Length; i += 3)
        {
            int a = atlas.triangles[i], b = atlas.triangles[i + 1], c = atlas.triangles[i + 2];
            Vector3 origin = atlas.vertices[a], ab = atlas.vertices[b] - origin, ac = atlas.vertices[c] - origin;
            float det = Cross(ab, ac);
            if (Mathf.Abs(det) < 1e-10f) continue;
            var offset = point - origin;
            float v = Cross(offset, ac) / det, w = Cross(ab, offset) / det, u = 1f - v - w;
            if (Mathf.Min(u, Mathf.Min(v, w)) < -1e-4f) continue;
            float depth = Mathf.Abs(origin.z + v * ab.z + w * ac.z - point.z);
            if (depth >= nearest) continue;
            nearest = depth;
            uv = u * atlas.uv[a] + v * atlas.uv[b] + w * atlas.uv[c];
        }
        if (!float.IsFinite(nearest)) throw new InvalidDataException("Native display tile misses the instrument glass");
        return uv;
    }

    static Rect UvBounds(IEnumerable<Vector2> corners)
    {
        var points = corners.ToArray();
        return Rect.MinMaxRect(points.Min(p => p.x), points.Min(p => p.y),
            points.Max(p => p.x), points.Max(p => p.y));
    }

    static void RemapNativeTiles(Geometry native, Geometry atlas, out Rect[] stock, out Rect[] merged)
    {
        // The three existing quads are TSD, stores artwork and stores cards.
        if (native.triangles.Length != 18 || native.vertices.Length != 12)
            throw new InvalidDataException("Unexpected FS-20E tactical glass");
        stock = new Rect[3];
        merged = new Rect[3];
        for (int i = 0; i < stock.Length; i++)
        {
            var indices = native.triangles.Skip(i * 6).Take(6).Distinct().ToArray();
            stock[i] = UvBounds(indices.Select(index => native.uv[index]));
            foreach (int index in indices) native.uv[index] = ProjectOntoAtlas(native.vertices[index], atlas);
            merged[i] = UvBounds(indices.Select(index => native.uv[index]));
        }
    }

    static void RemapFailureDisplays(Geometry glass, Texture page)
    {
        // The atlas contains the upper glass and two separate lower displays.
        // Crop the blue margin to fit each aperture without stretching the text.
        float pageAspect = page ? (float)page.width / page.height : 2f;
        var displays = Enumerable.Range(0, glass.uv.Length).GroupBy(i =>
            glass.uv[i].y > .5f ? 0 : glass.uv[i].x < .5f ? 1 : 2);
        foreach (var indices in displays)
        {
            var bounds = UvBounds(indices.Select(i => glass.uv[i]));
            var points = indices.Select(i => glass.vertices[i]).ToArray();
            float width = points.Max(p => p.x) - points.Min(p => p.x);
            float height = new Vector2(points.Max(p => p.y) - points.Min(p => p.y),
                points.Max(p => p.z) - points.Min(p => p.z)).magnitude;
            float relativeAspect = (width / height) / pageAspect;
            var sample = new Vector2(Mathf.Min(1, relativeAspect), Mathf.Min(1, 1 / relativeAspect));
            // The labels sit above the texture's center. Bias the vertical crop upward
            // so the first line and the lower button all stay on the glass.
            var origin = Vector2.Min(Vector2.one - sample,
                Vector2.Max(Vector2.zero, new Vector2(.5f, .58f) - sample * .5f));
            foreach (int i in indices)
                glass.uv[i] = origin + Vector2.Scale(sample, new Vector2(
                    Mathf.InverseLerp(bounds.xMin, bounds.xMax, glass.uv[i].x),
                    Mathf.InverseLerp(bounds.yMin, bounds.yMax, glass.uv[i].y)));
        }
    }

    internal static void Configure(Aircraft plane)
    {
        var meshes=plane.GetComponentsInChildren<MeshFilter>(true);
        var decks=meshes.Where(f=>f.sharedMesh&&f.sharedMesh.name=="FS-20E FS-20E | pilot panel and controls").ToArray();
        var front=meshes.Single(f=>f.name=="tacScreen"&&f.sharedMesh);
        if(decks.Length!=2)throw new InvalidDataException("Missing FS-20E front cockpit layers");
        var source=decks.Single(f=>!f.name.StartsWith("FS-20E cockpit camera ",StringComparison.Ordinal));
        var original=source.GetComponent<MeshRenderer>().sharedMaterial;
        Mesh singleGlass, failureGlass = null, rearFailure = null;
        UnitPart cameraPart = null;
        if (Fs20EPlugin.IsEFamily(plane.definition.jsonKey))
        {
            var sensor = plane.GetComponentInChildren<TargetCam>(true);
            if (sensor) cameraPart = CameraPart(sensor);
        }
        Rect[] stockTiles, singleTiles;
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
            AlignStoresArtwork(nativeLens);
            var map = front.transform.worldToLocalMatrix * plane.transform.localToWorldMatrix;
            front.sharedMesh = Build("FS-20E pilot glass / fixed displays", map, new[]{nativeLens,telemetryLens});
            RemapNativeTiles(nativeLens, telemetryLens, out stockTiles, out singleTiles);
            singleGlass = Build("FS-20E pilot glass / single atlas", map, new[]{nativeLens,telemetryLens});
            var rearMap = source.transform.worldToLocalMatrix * plane.transform.localToWorldMatrix;
            Vortex.StrikeCrew.Fs20WsoCockpitGeometry.Fit(plane, source,
                Build("FS-20E rear glass / operator atlas", rearMap, new[]{telemetryLens}));
            if (cameraPart)
            {
                var bsod = GameAssets.i ? GameAssets.i.BSOD : null;
                var page = bsod && bsod.HasProperty("_EmissionMap") ? bsod.GetTexture("_EmissionMap") : null;
                RemapFailureDisplays(telemetryLens, page);
                rearFailure = Build("FS-20E rear glass / datalink failure", rearMap, new[]{telemetryLens});
                failureGlass = Build("FS-20E family pilot glass / datalink failure", map, new[]{telemetryLens});
            }
            if(stream.Position!=stream.Length)throw new InvalidDataException("Trailing FS-20E display data");
        }
        var controller=plane.gameObject.AddComponent<Fs20EPilotPanel>();controller.enabled=false;
        controller.lens=front.GetComponent<MeshRenderer>();
        controller.stockLens = front.sharedMesh;
        controller.singleLens = singleGlass;
        controller.failureLens = failureGlass;
        controller.rearFailureLens = rearFailure;
        controller.datalinkPart = cameraPart;
        controller.nativeTiles = stockTiles;
        controller.atlasTiles = singleTiles;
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
        self.StartPages(plane, label.font, screen, feed);
        self.clock=label;
    }

    internal static void ReleaseDisplay(TacScreen __instance)
    {
        if (activeDisplay && activeDisplay.tacticalScreen == __instance)
            activeDisplay.StopPages();
    }

    void SetSingleRender(bool enabled)
    {
        if (enabled == (tacticalAtlas != null) || !tacticalScreen) return;
        var target = TargetDisplay(tacticalScreen);
        bool targetVisible = target && target.activeSelf;
        CloseTargetViewport();
        if (enabled)
        {
            var stockCamera = DisplayCamera(tacticalScreen);
            var stockCanvas = DisplayCanvas(tacticalScreen);
            if (stockCamera && stockCanvas)
            {
                try
                {
                    tacticalAtlas = Fs20ETacticalAtlas.TryMount(canvas, stockCamera, stockCanvas.rootCanvas,
                        TargetDisplay(tacticalScreen), LandingDisplay(tacticalScreen), nativeTiles, atlasTiles);
                }
                catch (Exception e)
                {
                    singleRenderRequested = false;
                    Japensou.NuclearOption.VortexConventional.VortexConventionalPlugin.ReportAssetState("FS-20E single render unavailable: " + e.Message);
                }
            }
        }
        else
        {
            tacticalAtlas.Dispose();
            tacticalAtlas = null;
        }

        SetMaterial();
        if (targetVisible && !ShowingFailure && !bootGlass) ShowTargetViewport(tacticalScreen, TargetSensor(craft));
        nextDraw = 0;
    }

    sealed class TargetViewportBinding
    {
        readonly Camera optics, overlay;
        readonly RawImage image;
        readonly RenderTexture stock;
        readonly float stockAspect;
        readonly Vector3 stockScale, stockPosition;
        readonly bool sharedOverlayTarget;

        internal TargetViewportBinding(Camera optics, Camera overlay, RawImage image, RenderTexture stock)
        {
            this.optics = optics;
            this.overlay = overlay;
            this.image = image;
            this.stock = stock;
            stockAspect = optics.aspect;
            stockScale = image.rectTransform.localScale;
            stockPosition = image.rectTransform.localPosition;
            sharedOverlayTarget = overlay && overlay.targetTexture == stock;
        }

        internal void Show(RenderTexture viewport, Vector3 center, Vector2 scale)
        {
            optics.targetTexture = viewport;
            optics.aspect = (float)viewport.width / viewport.height;
            if (sharedOverlayTarget)
                overlay.targetTexture = viewport;

            image.texture = viewport;
            var frame = image.rectTransform;
            frame.localScale = Vector3.Scale(stockScale, new Vector3(scale.x, scale.y, 1f));
            frame.position += center - frame.TransformPoint(frame.rect.center);
        }

        internal void Restore()
        {
            if (optics)
            {
                optics.targetTexture = stock;
                optics.aspect = stockAspect;
            }
            if (overlay && sharedOverlayTarget)
                overlay.targetTexture = stock;
            if (image)
            {
                image.texture = stock;
                image.rectTransform.localScale = stockScale;
                image.rectTransform.localPosition = stockPosition;
            }
        }
    }

    internal static void FrameTargetCamera(TacScreen __instance, Aircraft ___aircraft, TargetCam.OnCamToggle __0)
    {
        var panel = ___aircraft ? ___aircraft.GetComponent<Fs20EPilotPanel>() : null;
        if (!panel || panel.craft != ___aircraft)
            return;

        if (__0.enabled && !panel.bootGlass && !panel.ShowingFailure && __0.camMode != TargetCam.CamMode.landingMode)
            panel.ShowTargetViewport(__instance, TargetSensor(___aircraft));
        else
            panel.CloseTargetViewport();
        panel.nextDraw = 0;
    }

    void ShowTargetViewport(TacScreen screen, TargetCam sensor)
    {
        if (targetBinding != null || !sensor)
            return;

        var nativeCamera = DisplayCamera(screen);
        var displayCamera = tacticalAtlas?.Camera ?? nativeCamera;
        var slotBounds = tacticalAtlas?.RadarViewport ?? TacticalTile;
        var display = TargetDisplay(screen);
        var image = display ? display.GetComponent<RawImage>() : null;
        var optics = SensorCamera(sensor);
        var stock = optics ? optics.targetTexture : null;
        if (!displayCamera || !displayCamera.targetTexture || !image || !stock || image.texture != stock)
            return;

        var frame = image.rectTransform;
        var corners = new Vector3[4];
        frame.GetWorldCorners(corners);
        var lower = displayCamera.WorldToViewportPoint(corners[0]);
        var upper = displayCamera.WorldToViewportPoint(corners[2]);
        var size = (Vector2)(upper - lower);
        if (size.x <= 0 || size.y <= 0 || lower.z <= 0)
            return;

        if (!targetViewport)
        {
            var descriptor = stock.descriptor;
            // The video feed keeps its stock budget while the HUD text is supersampled.
            var tacticalReference = nativeCamera.targetTexture;
            descriptor.width = Mathf.RoundToInt(TacticalTile.width * tacticalReference.width);
            descriptor.height = Mathf.RoundToInt(TacticalTile.height * tacticalReference.height);
            targetViewport = new RenderTexture(descriptor)
            {
                name = "FS-20E target camera for TSD",
                filterMode = stock.filterMode,
                wrapMode = TextureWrapMode.Clamp
            };
            if (!targetViewport.Create())
            {
                Destroy(targetViewport);
                targetViewport = null;
                return;
            }
        }

        var depth = displayCamera.WorldToViewportPoint(frame.TransformPoint(frame.rect.center)).z;
        var slot = slotBounds.center;
        var center = displayCamera.ViewportToWorldPoint(new Vector3(slot.x, slot.y, depth));
        var scale = new Vector2(slotBounds.width / size.x, slotBounds.height / size.y);
        targetBinding = new TargetViewportBinding(optics, SensorOverlay(sensor), image, stock);
        targetBinding.Show(targetViewport, center, scale);
    }

    void CloseTargetViewport()
    {
        targetBinding?.Restore();
        targetBinding = null;
    }

    void StartPages(Aircraft owner, TMP_FontAsset font, TacScreen screen, RenderTexture feed)
    {
        StopPages();
        craft = owner;
        bindFrame = Time.frameCount;
        canvas = new Fs20EPilotCanvas(font, DisplayCanvas(screen).gameObject.layer);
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
        tacticalScreen = screen;
        activeDisplay = this;
        native.SetTexture("_BaseMap", feed);
        native.SetTexture("_EmissionMap", feed);
        native.SetTextureScale("_BaseMap", Vector2.one);
        native.SetTextureOffset("_BaseMap", Vector2.zero);
        native.SetTextureScale("_EmissionMap", Vector2.one);
        native.SetTextureOffset("_EmissionMap", Vector2.zero);
        fields = FindObjectsOfType<Airbase>();
        // Recover the physical part if the camera or its reference isn't available on rebind.
        if (failureLens && !datalinkPart)
            datalinkPart = owner.GetAllParts().FirstOrDefault(part => part && part.name == "nose");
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
        var failure = PoweredFailureMaterial;
        bool merged = bootGlass || tacticalAtlas != null;
        lens.GetComponent<MeshFilter>().sharedMesh = failure ? failureLens : merged ? singleLens : stockLens;
        lens.sharedMaterials = failure ? new[]{failure} : powered ? new[]
        {
            merged ? custom : native,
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
        if (craft && CombatHUD.i && CombatHUD.i.aircraft != craft)
        {
            StopPages();
            return;
        }
        if (startup != null && startup.Advance()) nextDraw = 0;
        if (!craft || !craft.rb || !GameManager.IsLocalAircraft(craft) || !lens || !lens.enabled || !lens.gameObject.activeInHierarchy)
        {
            SetSingleRender(false);
            return;
        }
        // Cockpit.Initialize can precede BootHandler.Start by one frame.
        if (startup == null && Time.frameCount == bindFrame) return;
        bool hasPower = craft.Ignition || (craft.GetPowerSupply()?.GetChargeKJ() ?? 0) > 1;
        // A missing reference supplies no damage evidence. Keep a confirmed
        // loss if the detached part is later removed from the scene.
        if (datalinkPart)
            confirmedNoseLoss = datalinkPart.IsDetached();
        var page = hasPower && confirmedNoseLoss && failureLens && GameAssets.i ? GameAssets.i.BSOD : null;
        // Wait on this seat's handler. A running aircraft, other player or another
        // aircraft's boot must never blank our panel. A real nose loss wins.
        // The donor powers its waiting terminal before the main bus comes up.
        // Reserve this exception for an intact cockpit at the initial prompt.
        if (!confirmedNoseLoss && startup != null && startup.Waiting) hasPower = true;
        bool showBoot = hasPower && !page && startup != null && startup.Active;
        if (startup != null && !startup.Active)
        {
            waking = startup.Reveal;
            wakeUntil = Time.time + 1;
            startup.Release(canvas);
            startup = null;
        }
        if (hasPower != powered || page != failurePage || bootGlass != showBoot)
        {
            powered = hasPower;
            failurePage = page;
            bootGlass = showBoot;
            if (ShowingFailure || bootGlass) SetSingleRender(false);
            SetMaterial();
            nextDraw = 0;
        }
        if (ShowingFailure) return;

        // The stock canvas groups pulse after BootHandler disables itself.
        // Mirror that real pulse on the custom glass, then stop sampling it.
        if (wakeUntil > 0)
        {
            bool done = !waking || Time.time >= wakeUntil;
            float gain = done ? 1 : Mathf.Clamp01(waking.alpha);
            custom.SetColor("_EmissionColor", Color.white * gain);
            if (done) { waking = null; wakeUntil = 0; }
        }
        float now = Time.unscaledTime;
        if (now < nextDraw)
            return;
        if (bootGlass)
        {
            nextDraw = now + startup.Draw(canvas, craft, jets);
            return;
        }
        SetSingleRender(powered && singleRenderRequested);
        if (!powered) return;
        nextDraw = now + .10f;
        if (now >= nextField)
        {
            nextField = now + 2;
            FindField();
        }

        for (int i = 0; i < gear.Length; i++)
            folds[i] = ReadLeg(gear[i], craft.gearState);
        var sensor = targetBinding != null ? TargetSensor(craft) : null;
        string targetMode = sensor ? (sensor.UsingIR() ? "IR" : "EO") : null;
        pages.Draw(craft, jets, field, fields, folds, brake && brake.isActiveAndEnabled ? BrakeTravel(brake) : float.NaN,clock?clock.text:null, targetMode);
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
        failurePage = null;
        startup = null;
        waking = null;
        wakeUntil = 0;
        bootGlass = false;
        CloseTargetViewport();
        tacticalAtlas?.Dispose();
        tacticalAtlas = null;
        tacticalScreen = null;
        if (lens && stockLens) lens.GetComponent<MeshFilter>().sharedMesh = stockLens;
        if (activeDisplay == this) activeDisplay = null;
        if (targetViewport)
        {
            targetViewport.Release();
            Destroy(targetViewport);
            targetViewport = null;
        }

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
