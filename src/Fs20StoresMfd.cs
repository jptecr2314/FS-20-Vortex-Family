using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using NuclearOption.UIStyleSystem;

namespace JpT.NuclearOption.VortexConventional
{
    // Adapt the actual native screen; do not rebuild its artwork, typography or borders.
    public sealed class Fs20StoresMfd : MonoBehaviour
    {
        private Aircraft aircraft;
        private readonly List<Entry> entries = new List<Entry>();
        private float refreshAt;
        private WeaponStation displayedStation;
        private int? fullBayHardpoint;
        private static readonly FieldInfo Station = AccessTools.Field(typeof(Weapon), "weaponStation");
        private sealed class Ink
        {
            internal Graphic Graphic;
            internal float Alpha, Saturation;
        }
        private sealed class Entry
        {
            internal Hardpoint Point;
            internal TextMeshProUGUI Title, Weapon, Status;
            internal Ink[] Ink;
            internal Image Marker;
            internal bool Gun;
            internal int BaySide;
        }

        internal static Texture2D TwinProfile => FrontProfile.Get().Sprite.texture;

        private sealed class FrontProfile
        {
            private static FrontProfile cached;
            internal readonly Sprite Sprite;
            private readonly float worldWidth, centerHeight;

            private FrontProfile(Sprite sprite, float worldWidth, float centerHeight)
            {
                Sprite = sprite;
                this.worldWidth = worldWidth;
                this.centerHeight = centerHeight;
            }

            internal static FrontProfile Get()
            {
                if (cached != null) return cached;
                using (var stream = typeof(Fs20StoresMfd).Assembly.GetManifestResourceStream("Fs20EStoresFront.bin"))
                using (var zip = new GZipStream(stream ?? throw new InvalidDataException("Missing FS-20E stores profile"), CompressionMode.Decompress))
                using (var reader = new BinaryReader(zip))
                {
                    if (reader.ReadUInt32() != 0x31465345)
                        throw new InvalidDataException("Invalid FS-20E stores profile");
                    int width = reader.ReadUInt16(), height = reader.ReadUInt16();
                    float worldWidth = reader.ReadSingle(), centerHeight = reader.ReadSingle();
                    if (width == 0 || width > 2048 || height == 0 || height > 2048 ||
                        !float.IsFinite(worldWidth) || worldWidth <= 0 || !float.IsFinite(centerHeight))
                        throw new InvalidDataException("Invalid FS-20E stores profile dimensions");
                    var alpha = reader.ReadBytes(width * height);
                    if (alpha.Length != width * height) throw new EndOfStreamException("FS-20E stores profile");
                    var pixels = alpha.Select(value => new Color32(255, 255, 255, value)).ToArray();
                    const string name = "FS-20E actual front profile";
                    var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
                    {
                        name = name,
                        wrapMode = TextureWrapMode.Clamp,
                        filterMode = FilterMode.Bilinear
                    };
                    texture.SetPixels32(pixels);
                    texture.Apply(true, true);
                    var sprite = Sprite.Create(texture, new Rect(0, 0, width, height), Vector2.one * .5f,
                        100f, 0, SpriteMeshType.FullRect);
                    sprite.name = name;
                    cached = new FrontProfile(sprite, worldWidth, centerHeight);
                    return cached;
                }
            }

            internal Vector2 Position(Rect rect, Vector3 localStation)
            {
                float fittedWidth = Mathf.Min(rect.width, rect.height * Sprite.rect.width / Sprite.rect.height);
                float scale = fittedWidth / worldWidth;
                return new Vector2(-localStation.x, localStation.y - centerHeight) * scale;
            }
        }

        internal static bool IsVariant(Aircraft a)
        {
            if (!a || !a.definition) return false;
            string key = a.definition.jsonKey;
            return (key == "JP_FS20_A" || key == "JP_FS20_AHS" || key == Fq20Airframe.Key || key == AnBay.Key) || (key == "JP_FS20_CTOL" || key == "JP_FS20_CHS") || key == "JP_FS20_T" || key == "JP_FS20_NA" || Fs20EPlugin.IsEFamily(key);
        }
        [HarmonyPatch(typeof(PylonIndicator), "Start", new Type[0])]
        internal static class Initialize
        {
            private static bool Prefix(PylonIndicator __instance)
            {
                Aircraft local;
                if (!GameManager.GetLocalAircraft(out local) || !IsVariant(local)) return true;
                AccessTools.Field(typeof(PylonIndicator), "attachedAircraft").SetValue(__instance, local);
                var ui = __instance.gameObject.AddComponent<Fs20StoresMfd>();
                try { ui.Build(local); }
                catch (Exception e) { ui.enabled = false; VortexConventionalPlugin.ReportAssetState("FS-20 native stores adaptation unavailable: " + e); }
                // The donor's fixed seven-element array cannot address the new IDs.
                return false;
            }
        }
        [HarmonyPatch(typeof(PylonIndicator), "UpdateImages", new Type[0])]
        internal static class NativeUpdate
        {
            private static bool Prefix(PylonIndicator __instance)
            {
                var ui = __instance.GetComponent<Fs20StoresMfd>();
                if (!ui) return true;
                ui.refreshAt = 0; return false;
            }
        }
        private void Build(Aircraft local)
        {
            aircraft = local;
            var profile = transform.Find("frontProfile") as RectTransform;
            var lower = transform.Find("lowerWeaponsPanel") as RectTransform;
            var gunBox = transform.Find("Box_Gun");
            if (!profile || !lower || !gunBox || lower.childCount < 6) throw new InvalidOperationException("Native FS-20 stores hierarchy changed");
            var image = profile.GetComponent<Image>();
            if (!image || !image.sprite) throw new InvalidOperationException("Native FS-20 front-profile sprite missing");
            var template = lower.GetChild(0).gameObject;
            if (!template.transform.Find("Title") || !template.transform.Find("WPN") || !template.transform.Find("Value") || !template.transform.Find("Border"))
                throw new InvalidOperationException("Native station card contract changed");
            var markerTemplate = profile.Find("hardpoint_PylonR");
            if (!markerTemplate || !markerTemplate.GetComponent<Image>()) throw new InvalidOperationException("Native station marker missing");

            bool fs20E = Fs20EPlugin.IsEFamily(local.definition.jsonKey);
            var front = fs20E ? FrontProfile.Get() : null;
            float ratio = Fs20NativeMfdProfile.SpanRatio(local.definition.jsonKey);
            if (front != null)
            {
                image.sprite = front.Sprite;
                image.preserveAspect = true;
            }
            else
            {
                var projection = profile.gameObject.AddComponent<Fs20NativeMfdProfile>();
                projection.Configure(ratio, local.definition.jsonKey == "JP_FS20_NA");
            }
            var points = new Dictionary<int, KeyValuePair<string, Hardpoint>>();
            foreach (var group in local.weaponManager.hardpointSets)
            {
                if (group.name.IndexOf("Hook", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                foreach (var point in group.hardpoints)
                    if (!points.ContainsKey(point.HardpointIndex)) points.Add(point.HardpointIndex, new KeyValuePair<string, Hardpoint>(group.name, point));
            }
            var stores = points.Values.Where(p => p.Key != "Internal Cannon")
                .OrderByDescending(p => local.transform.InverseTransformPoint(p.Value.transform.position).x).ToList();
            bool pairedRows = stores.Count > 0;
            // In the two-row view, align the same station class on both wings:
            // bay -> inner -> center -> outer -> tip, right row above left row.
            if (pairedRows) stores = stores
                .OrderByDescending(p => local.transform.InverseTransformPoint(p.Value.transform.position).x > 0f)
                .ThenBy(p => Mathf.Abs(local.transform.InverseTransformPoint(p.Value.transform.position).x))
                .ThenBy(p => p.Value.HardpointIndex).ToList();
            bool strategic = local.definition.jsonKey == AnBay.Key;
            if(strategic)
            {
                var center = stores.Single(s=>s.Key=="Strategic bay");
                stores.Remove(center);
                stores.Insert(0,center);
            }
            var fullBay = fs20E ? stores.FirstOrDefault(p => p.Key == "Full internal bay") : default;
            if (fullBay.Value != null)
            {
                fullBayHardpoint = fullBay.Value.HardpointIndex;
                stores.Remove(fullBay);
            }
            var originals = new List<GameObject>();
            foreach (Transform child in lower) originals.Add(child.gameObject);
            var layout = lower.GetComponent<HorizontalLayoutGroup>();
            // All family variants use paired right/left rows, aligned from bay to tip,
            // reusing native cards and their sliced borders in the same rectangle.
            if (pairedRows && layout) layout.enabled = false;
            var cards = new List<Transform>();
            for (int i = 0; i < stores.Count; i++)
            {
                var card = i < originals.Count ? originals[i].transform : Instantiate(template, lower, false).transform;
                card.gameObject.SetActive(true); cards.Add(card);
            }
            for (int i = stores.Count; i < originals.Count; i++) originals[i].SetActive(false);
            foreach (Transform marker in profile) if (marker.GetComponent<Image>()) marker.gameObject.SetActive(false);
            int columns = (stores.Count + 1) / 2;
            float spacing = layout ? layout.spacing : 2f;
            if (pairedRows)
            {
                float width = (lower.rect.width - spacing * (columns - 1)) / columns;
                float height = (lower.rect.height - spacing) / 2;
                for (int i = 0; i < cards.Count; i++)
                {
                    var rect = (RectTransform)cards[i];
                    rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
                    rect.localScale = Vector3.one; rect.localRotation = Quaternion.identity;
                    bool combined = strategic && i==0;
                    int cell = strategic && i>=columns ? i+1 : i;
                    rect.sizeDelta = new Vector2(width, combined ? lower.rect.height : height);
                    rect.anchoredPosition = new Vector2((cell % columns - (columns - 1) * .5f) * (width + spacing),
                        (combined ? 0 : i < columns ? 1 : -1) * (height + spacing) * .5f);
                    foreach (var text in rect.GetComponentsInChildren<TextMeshProUGUI>(true))
                    {
                        // Keep the donor's 40 pt font, face, material and weight. Only
                        // adapt its existing transform scale to the smaller card height.
                        text.rectTransform.localScale *= .8f;
                        text.rectTransform.sizeDelta = new Vector2((width - 6f) / text.rectTransform.localScale.x, text.rectTransform.sizeDelta.y);
                        var p = text.rectTransform.anchoredPosition;
                        p.y = text.name == "Title" ? 15.5f : text.name == "Value" ? -15.5f : 0f;
                        text.rectTransform.anchoredPosition = p;
                    }
                }
            }
            for (int i = 0; i < stores.Count; i++)
            {
                var pair = stores[i]; var marker = Instantiate(markerTemplate, profile, false);
                marker.name = "FS20 station marker " + pair.Value.HardpointIndex;
                marker.gameObject.SetActive(true);
                var p = local.transform.InverseTransformPoint(pair.Value.transform.position);
                bool bay = pair.Key.IndexOf("Bay", StringComparison.OrdinalIgnoreCase) >= 0;
                float y = bay ? -32.6f : -15.7f;
                float x = -p.x * profile.rect.width / (2f * Fs20NativeMfdProfile.NativeHalfSpan) / ratio;
                ((RectTransform)marker).anchoredPosition = front != null
                    ? front.Position(profile.rect, p)
                    : new Vector2(x, y / ratio);
                Bind(cards[i], marker, pair.Value, pair.Key=="Strategic bay" ? "BAY" : Label(pair.Key, p.x), false, fs20E && bay ? Math.Sign(p.x) : 0);
            }
            var cannon = points.Values.FirstOrDefault(p => p.Key == "Internal Cannon");
            if (cannon.Value != null)
            {
                var marker = profile.Find("hardpoint_Gun"); marker.gameObject.SetActive(true);
                var position = local.transform.InverseTransformPoint(cannon.Value.transform.position);
                var rect = (RectTransform)marker;
                rect.anchoredPosition = front != null ? front.Position(profile.rect, position) : rect.anchoredPosition / ratio;
                Bind(gunBox, marker, cannon.Value, null, true);
            }
            Refresh();
        }
        private void Bind(Transform box, Transform marker, Hardpoint point, string label, bool gun, int baySide = 0)
        {
            var title = box.Find("Title").GetComponent<TextMeshProUGUI>();
            if (label != null) title.text = label;
            var weapon = gun ? null : box.Find("WPN").GetComponent<TextMeshProUGUI>();
            var status = box.Find("Value").GetComponent<TextMeshProUGUI>();
            if (Fs20EPlugin.IsEFamily(aircraft.definition.jsonKey))
            {
                PrepareLabel(title);
                if (weapon) PrepareLabel(weapon, 1.2f);
                PrepareLabel(status, gun ? 1f : 1.15f);
            }
            var graphics = box.GetComponentsInChildren<Graphic>(true);
            var inks = new List<Ink>();
            foreach (var graphic in graphics)
            {
                float h, s, v; Color.RGBToHSV(graphic.color, out h, out s, out v);
                inks.Add(new Ink { Graphic = graphic, Alpha = graphic.color.a, Saturation = s });
            }
            entries.Add(new Entry { Point = point, Title = title, Weapon = weapon, Status = status, Ink = inks.ToArray(), Marker = marker.GetComponent<Image>(), Gun = gun, BaySide = baySide });
        }
        private static void PrepareLabel(TMP_Text text, float fontScale = 1f)
        {
            var rect = text.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            text.margin = Vector4.zero;
            text.enableWordWrapping = false;
            text.fontSizeMin = text.fontSize * .65f;
            text.fontSizeMax = text.fontSize * fontScale;
            text.enableAutoSizing = true;
            text.overflowMode = TextOverflowModes.Ellipsis;
        }
        private static void PlaceLabel(TMP_Text text, float x, float y, float width, float height,
            TextAlignmentOptions alignment = TextAlignmentOptions.Midline)
        {
            var rect = text.rectTransform;
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width / rect.localScale.x, height / rect.localScale.y);
            text.alignment = alignment;
        }
        private static void AlignLabels(Entry entry)
        {
            var card = ((RectTransform)entry.Title.transform.parent).rect;
            float width = card.width - 8f, height = card.height - 4f;
            if (entry.Gun)
            {
                float labelWidth = width * .34f;
                const float gap = 3f;
                float valueWidth = width - labelWidth - gap;
                PlaceLabel(entry.Title, (labelWidth - width) * .5f, 0, labelWidth, height, TextAlignmentOptions.MidlineLeft);
                PlaceLabel(entry.Status, (width - valueWidth) * .5f, 0, valueWidth, height, TextAlignmentOptions.MidlineRight);
                return;
            }

            bool hasWeapon = !string.IsNullOrEmpty(entry.Weapon.text);
            bool hasStatus = !string.IsNullOrEmpty(entry.Status.text);
            float rowHeight = height / (1 + (hasWeapon ? 1 : 0) + (hasStatus ? 1 : 0));
            float y = (height - rowHeight) * .5f;
            PlaceLabel(entry.Title, 0, y, width, rowHeight);
            if (hasWeapon)
            {
                y -= rowHeight;
                PlaceLabel(entry.Weapon, 0, y, width, rowHeight);
            }
            if (hasStatus) PlaceLabel(entry.Status, 0, y - rowHeight, width, rowHeight);
        }
        internal static string Label(string group, float x)
        {
            string side = x > 0 ? "R." : "L.";
            if (group.IndexOf("Bay", StringComparison.OrdinalIgnoreCase) >= 0) return side + "BAY";
            if (group.IndexOf("tip", StringComparison.OrdinalIgnoreCase) >= 0) return side + "TIP";
            if (group.IndexOf("Middle", StringComparison.OrdinalIgnoreCase) >= 0) return side + "CENTER";
            if (group.IndexOf("Inner", StringComparison.OrdinalIgnoreCase) >= 0) return side + "INNER";
            if (group.IndexOf("Outer", StringComparison.OrdinalIgnoreCase) >= 0) return side + "OUTER";
            return side + group;
        }
        private void Update()
        {
            if (!aircraft || !aircraft.weaponManager) return;
            // Selection changes update on the next UI frame, without adding a native hook.
            if (ReferenceEquals(displayedStation, aircraft.weaponManager.currentWeaponStation) && Time.unscaledTime < refreshAt) return;
            refreshAt = Time.unscaledTime + .25f; Refresh();
        }
        private void Refresh()
        {
            if (!aircraft || !aircraft.weaponManager) return;
            var colors = ThemeManager.Active.ColorTheme;
            bool fs20E = Fs20EPlugin.IsEFamily(aircraft.definition.jsonKey);
            var selectedStation = aircraft.weaponManager.currentWeaponStation;
            displayedStation = selectedStation;
            List<Weapon> fullBayWeapons = null;
            if (fullBayHardpoint.HasValue)
                aircraft.weaponManager.HardpointsIndexes.TryGetValue(fullBayHardpoint.Value, out fullBayWeapons);
            foreach (var entry in entries)
            {
                List<Weapon> weapons;
                aircraft.weaponManager.HardpointsIndexes.TryGetValue(entry.Point.HardpointIndex, out weapons);
                bool useFullBay = entry.BaySide != 0 && fullBayWeapons != null && (weapons == null || !weapons.Any(weapon => weapon));
                if (useFullBay) weapons = fullBayWeapons;
                int ammo = 0; bool loaded = false, safe = true, selected = false; string name = "";
                if (weapons != null) foreach (var weapon in weapons)
                {
                    if (!weapon || (useFullBay && (!weapon.TryGetComponent<Fs20EFullBayRound>(out var round) || round.Side != entry.BaySide)))
                        continue;
                    loaded = true; ammo += Math.Max(0, weapon.ammo);
                    if (weapon.info && name.Length == 0) name = weapon.info.shortName;
                    var station = Station.GetValue(weapon) as WeaponStation;
                    if (selectedStation != null && ReferenceEquals(station, selectedStation) && weapon.ammo > 0) selected = true;
                    if (weapon.ammo > 0 && !weapon.Safety && (station == null || !station.SafetyIsOn(aircraft))) safe = false;
                }
                bool detached = !entry.Point.part || entry.Point.part.IsDetached() || entry.Point.part.hitPoints <= 0;
                string status = Status(detached, loaded, ammo, safe);
                Color color = detached || (loaded && ammo == 0) ? colors.Alert : !loaded || safe ? Color.gray : colors.AllClear;
                string statusText = !entry.Gun && (status == "ARMED" || status == "SAFE") ? ammo + " " + status : status;
                if (loaded && (name=="500KT" || name=="10KT") && aircraft.TryGetComponent<AnBay>(out var an))
                    statusText = an.CardText(safe);
                if (fs20E && !entry.Gun && status == "EMPTY")
                    statusText = "";
                if (entry.Weapon)
                {
                    string weaponText = detached ? "" : loaded ? name : "EMPTY";
                    if (entry.Weapon.text != weaponText) entry.Weapon.text = weaponText;
                }
                if (entry.Status.text != statusText) entry.Status.text = statusText;
                if (fs20E) AlignLabels(entry);
                float h, s, v; Color.RGBToHSV(color, out h, out s, out v);
                foreach (var ink in entry.Ink)
                {
                    float brightness = fs20E && color == Color.gray && ink.Graphic is TMP_Text ? .73f : v;
                    float saturation = s * ink.Saturation;
                    if (fs20E && !entry.Gun && !detached && loaded && ammo > 0)
                    {
                        if (ink.Graphic == entry.Weapon || ink.Graphic == entry.Status)
                        {
                            brightness = Mathf.Max(.94f, brightness);
                            saturation *= .48f;
                        }
                        else if (ink.Graphic.name == "Border") brightness *= .66f;
                    }
                    var tint = Color.HSVToRGB(h, saturation, brightness, true);
                    tint.a = ink.Alpha;
                    ink.Graphic.color = tint;
                }
                // Keep attached station locations visible at low intensity, with the
                // selected loaded group at full intensity. State colors stay independent.
                if (entry.Marker)
                {
                    var markerColor = color;
                    markerColor.a = detached ? 0f : selected ? 1f : .25f;
                    entry.Marker.color = markerColor;
                }
            }
        }
        internal static string Status(bool detached, bool loaded, int ammo, bool safe)
        {
            return detached ? "LOST" : !loaded ? "EMPTY" : ammo <= 0 ? "EXPENDED" : safe ? "SAFE" : "ARMED";
        }
    }

    // Reuse the installed white wire drawing and its material, without pixel reads,
    // new textures or per-frame geometry work. Piecewise wing projection preserves
    // the native fuselage linework; NA omits the two retired fins in the UV mesh.
    public sealed class Fs20NativeMfdProfile : BaseMeshEffect
    {
        internal const float NativeHalfSpan = 4.6736846f;
        private float ratio = 1f;
        private bool tailless;
        internal static float SpanRatio(string key)
        {
            switch (key)
            {
                case "JP_FS20_CHS":
                case "JP_FS20_CTOL": return 5.6919327f / NativeHalfSpan;
                case "JP_FS20_T": return 5.6899982f / NativeHalfSpan;
                case "JP_FS20_NA": return 5.6904469f / NativeHalfSpan;
                default: return 1f;
            }
        }
        internal void Configure(float extentRatio, bool removeFins)
        {
            ratio = extentRatio; tailless = removeFins; graphic.SetVerticesDirty();
        }
        private static readonly Vector2[] Crown = {
            new Vector2(0,245),new Vector2(280,235),new Vector2(340,215),new Vector2(390,195),
            new Vector2(423,171),new Vector2(445,146),new Vector2(470,124),new Vector2(492,116),
            new Vector2(512,113),new Vector2(532,116),new Vector2(554,124),new Vector2(579,146),
            new Vector2(601,171),new Vector2(634,195),new Vector2(684,215),new Vector2(744,235),new Vector2(1024,245)
        };
        private float Top(float u)
        {
            if (!tailless) return 1f;
            float x = u * 1024f;
            for (int i = 1; i < Crown.Length; i++) if (x <= Crown[i].x)
                return 1f - Mathf.Lerp(Crown[i - 1].y, Crown[i].y, Mathf.InverseLerp(Crown[i - 1].x, Crown[i].x, x)) / 512f;
            return 1f - Crown[Crown.Length - 1].y / 512f;
        }
        private UIVertex Vertex(float u, float v, Vector4 uv, Rect rect)
        {
            float x = 2f * u - 1f, abs = Mathf.Abs(x);
            const float shoulder = .44f;
            float warped = abs <= shoulder ? abs : shoulder + (abs - shoulder) * (ratio - shoulder) / (1f - shoulder);
            var vertex = UIVertex.simpleVert; vertex.color = graphic.color;
            vertex.position = new Vector3(rect.center.x + Mathf.Sign(x) * warped / ratio * rect.width * .5f, rect.center.y + (v - .5f) / ratio * rect.height);
            vertex.uv0 = new Vector2(Mathf.Lerp(uv.x, uv.z, u), Mathf.Lerp(uv.y, uv.w, v));
            return vertex;
        }
        public override void ModifyMesh(VertexHelper helper)
        {
            if (!IsActive()) return;
            var image = graphic as Image; if (!image || !image.sprite) return;
            var rect = graphic.rectTransform.rect;
            var uv = UnityEngine.Sprites.DataUtility.GetOuterUV(image.sprite);
            var cuts = new SortedSet<float>(); for (int i = 0; i <= 64; i++) cuts.Add(i / 64f);
            cuts.Add((1f - .44f) * .5f); cuts.Add((1f + .44f) * .5f);
            if (tailless) foreach (var p in Crown) cuts.Add(p.x / 1024f);
            helper.Clear(); float previous = 0; bool first = true;
            foreach (float current in cuts)
            {
                if (first) { previous = current; first = false; continue; }
                int start = helper.currentVertCount;
                helper.AddVert(Vertex(previous, 0, uv, rect)); helper.AddVert(Vertex(previous, Top(previous), uv, rect));
                helper.AddVert(Vertex(current, Top(current), uv, rect)); helper.AddVert(Vertex(current, 0, uv, rect));
                helper.AddTriangle(start, start + 1, start + 2); helper.AddTriangle(start, start + 2, start + 3); previous = current;
            }
        }
    }
}
