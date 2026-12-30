using System.Linq;
using UnityEngine;

namespace Vortex.StrikeCrew
{
    // Test the actual instrument triangles, without adding physics colliders or
    // mutating shared meshes. Cache geometry only for the local occupied seat.
    internal sealed class Fs20WsoPointer
    {
        private readonly Transform cockpit;
        private readonly Fs20WsoMfdNavigation navigation;
        private readonly Vector3[] vertices;
        private readonly Vector2[] uv;
        private readonly int[][] surfaces;
        private readonly Vector3 origin;
        private int hover = -1;
        private bool active, visible;
        private CursorLockMode priorLock;
        private Vector2 mouse;
        private Camera view;
        private static readonly string[] Hints = {
            "Left / Flight", "Left / Tactical", "Left / Stores", "Left / Systems",
            "Right / Flight", "Right / Tactical", "Right / Stores", "Right / Systems"
        };

        internal Fs20WsoPointer(Transform tub, Vector3 eye, Fs20WsoMfdNavigation nav)
        {
            cockpit = tub;
            navigation = nav;
            origin = eye;
            var filter = tub.GetComponentsInChildren<MeshFilter>(true).Single(f => f.name == Fs20WsoDisplay.PanelName);
            var mesh = filter.sharedMesh;
            vertices = mesh.vertices;
            uv = mesh.uv;
            surfaces = new[] {mesh.GetTriangles(0), mesh.GetTriangles(1)};
            var relative = Matrix4x4.identity;
            for (var t = filter.transform; t && t != tub; t = t.parent)
                relative = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * relative;
            for (int i = 0; i < vertices.Length; ++i) vertices[i] = relative.MultiplyPoint3x4(vertices[i]);
            // The overview, both MFDs and their central bezel form one visual field.
            Vector2 lo = Vector2.positiveInfinity, hi = Vector2.negativeInfinity;
            foreach (int index in mesh.triangles)
            {
                Vector3 offset = vertices[index] - origin;
                if (offset.z <= .001f) continue;
                var point = new Vector2(offset.x/offset.z, offset.y/offset.z);
                lo = Vector2.Min(lo,point);
                hi = Vector2.Max(hi,point);
            }
            gazeBounds = Rect.MinMaxRect(lo.x-.015f,lo.y-.015f,hi.x+.015f,hi.y+.015f);
        }

        internal bool Update(Camera camera, bool available)
        {
            bool alt = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt);
            return Sample(camera, available && Application.isFocused && alt, Input.mousePosition,
                Input.GetMouseButtonDown(0), Input.GetMouseButtonDown(1), Input.mouseScrollDelta.y);
        }

        private bool Sample(Camera camera, bool enabled, Vector2 position, bool left, bool right, float wheel)
        {
            if (!enabled || !camera || !cockpit)
            {
                Release();
                return false;
            }
            if (!active)
            {
                priorLock = Cursor.lockState;
                visible = Cursor.visible;
                active = true;
            }
            if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
            if (!Cursor.visible) Cursor.visible = true;
            view = camera;
            mouse = position;
            // Use the rendered eye orientation, avoiding subtraction of large world positions.
            var dir = camera.ScreenPointToRay(mouse).direction;
            hover = Hit(cockpit.worldToLocalMatrix.MultiplyVector(dir).normalized);
            if (right) navigation.Handle(Fs20WsoMfdKey.Back);
            else if(left && hover<0 && hitSide>=0) navigation.Activate(hitSide,hitPixel);
            else if (hover >= 0)
            {
                if (wheel != 0) navigation.Step(hover / 4, wheel < 0 ? -1 : 1);
                else if (left) navigation.Select(hover / 4, hover % 4);
            }
            return true;
        }

        private Rect gazeBounds;
        internal bool LookingAt(Vector3 dir)
        {
            var local = cockpit.worldToLocalMatrix.MultiplyVector(dir);
            return local.z > .001f && gazeBounds.Contains(new Vector2(local.x/local.z, local.y/local.z));
        }
        private int hitSide; private Vector2Int hitPixel;
        private int Hit(Vector3 direction)
        {
            hitSide=-1; for (int side = 0; side < surfaces.Length; ++side)
            {
                var indices = surfaces[side];
                for (int i = 0; i < indices.Length; i += 3)
                {
                    int a = indices[i], b = indices[i+1], c = indices[i+2];
                    Vector3 u = vertices[b] - vertices[a], v = vertices[c] - vertices[a];
                    var h = Vector3.Cross(direction, v);
                    float d = Vector3.Dot(u, h);
                    if (Mathf.Abs(d) < 1e-10f) continue;
                    var o = origin - vertices[a];
                    float x = Vector3.Dot(o, h) / d;
                    if (x < 0 || x > 1) continue;
                    var q = Vector3.Cross(o, u);
                    float y = Vector3.Dot(direction, q) / d;
                    if (y < 0 || x + y > 1 || Vector3.Dot(v, q) / d <= 0) continue;
                    Vector2 at = uv[a] + (uv[b]-uv[a])*x + (uv[c]-uv[a])*y;
                    var rect = RearMfdCanvas.Apertures[side];
                    float px = (at.x*RearMfdCanvas.Width - rect.x) * RearMfdCanvas.PageWidth / rect.width;
                    float py = ((1f-at.y)*RearMfdCanvas.Height - rect.y) * RearMfdCanvas.PageHeight / rect.height;
                    var pixel = new Vector2Int(Mathf.FloorToInt(px), Mathf.FloorToInt(py));
                    hitSide=side; hitPixel=pixel; for (int tab = 0; tab < 4; ++tab)
                        if (Fs20WsoDisplay.TabRect(tab).Contains(pixel)) return side * 4 + tab;
                    return -1;
                }
            }
            return -1;
        }

        internal void Draw()
        {
            if (!active || hover<0 || !view || !cockpit || Event.current.type!=EventType.Repaint) return;
            float x = Mathf.Clamp(mouse.x+16,0,Screen.width-180);
            float y = Mathf.Clamp(Screen.height-mouse.y+16,0,Screen.height-28);
            var old = GUI.color;
            GUI.color = new Color(.035f,.065f,.08f,.96f);
            GUI.DrawTexture(new Rect(x,y,176,25),Texture2D.whiteTexture);
            GUI.color = new Color(.5f,1f,.84f);
            GUI.DrawTexture(new Rect(x,y,3,25),Texture2D.whiteTexture);
            GUI.Label(new Rect(x+10,y+2,165,22),Hints[hover]);
            GUI.color = old;
        }

        internal void Release()
        {
            if (!active) return;
            active = false;
            view = null;
            hover = -1;
            Cursor.lockState = priorLock;
            Cursor.visible = visible;
        }

        internal void Dispose() => Release();
    }
}
