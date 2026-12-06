using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Japensou.NuclearOption.Fs20E
{
    internal sealed class Fs20EPresentation : MonoBehaviour
    {
        [SerializeField] private Sprite outline;
        [SerializeField] private UnitPart[] owners;
        [SerializeField] private Sprite[] masks;

        private static Fs20EStatusLifetime lastDisplay;

        internal static void Install(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(StatusDisplay), "Initialize"),
                prefix: new HarmonyMethod(typeof(Fs20EPresentation), nameof(RetirePrevious)),
                postfix: new HarmonyMethod(typeof(Fs20EPresentation), nameof(ApplyDiagram)));
            var weight = new HarmonyMethod(typeof(Fs20EPresentation), nameof(ApplySelectorWeight));
            harmony.Patch(AccessTools.Method(typeof(AircraftSelectionMenu), "SpawnPreview"), postfix: weight);
            harmony.Patch(AccessTools.Method(typeof(AircraftSelectionMenu), "UpdateReadouts"), prefix: weight);
        }

        private static void ApplySelectorWeight(Aircraft ___previewAircraft, ref AircraftInfo ___aircraftInfo)
        {
            if (!___previewAircraft || !___previewAircraft.definition || ___aircraftInfo == null) return;
            float maximum;
            switch (___previewAircraft.definition.jsonKey)
            {
                case Fs20EPlugin.Key: maximum = 21000f; break;
                case Fs20EPlugin.ExKey: maximum = 22000f; break;
                case Fs20EEscort.Ef20gTanks.AircraftKey: maximum = 23000f; break;
                default: return;
            }
            if (___aircraftInfo.maxWeight == maximum) return;

            // Native landing and runway guidance also read definition.aircraftInfo.
            // Give this preview its own readout data so the AI keeps its reference.
            ___aircraftInfo = new AircraftInfo
            {
                emptyWeight = ___aircraftInfo.emptyWeight,
                maxSpeed = ___aircraftInfo.maxSpeed,
                stallSpeed = ___aircraftInfo.stallSpeed,
                maneuverability = ___aircraftInfo.maneuverability,
                maxWeight = maximum
            };
        }

        internal static void Apply(AircraftDefinition definition)
        {
            var root = definition.unitPrefab.transform;
            var display = root.gameObject.AddComponent<Fs20EPresentation>();
            using (var stream = typeof(Fs20EPresentation).Assembly.GetManifestResourceStream("Fs20EDisplay.bin"))
            using (var reader = new BinaryReader(stream))
            {
                if (Encoding.ASCII.GetString(reader.ReadBytes(4)) != "EHUD")
                    throw new InvalidDataException("Unexpected FS-20E display map.");
                int size = reader.ReadUInt16();
                int count = reader.ReadUInt16();
                var resolved = new UnitPart[count + 1];
                for (int i = 1; i <= count; i++)
                {
                    var path = Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadUInt16()));
                    resolved[i] = FindOwner(root, path);
                }
                var alpha = reader.ReadBytes(size * size);
                var groups = reader.ReadBytes(size * size);
                if (groups.Length != size * size || stream.Position != stream.Length)
                    throw new InvalidDataException("Invalid FS-20E display raster.");
                definition.mapIcon = SpriteFrom("FS-20E selector", size, alpha);
                display.owners = resolved.Where(p => p).Distinct().ToArray();
                display.masks = new Sprite[display.owners.Length];
                var border = new byte[groups.Length];
                var samples = groups.Select(g => resolved[g]).ToArray();
                for (int i = 0; i < display.owners.Length; i++)
                {
                    var part = display.owners[i];
                    var coverage = new byte[groups.Length];
                    for (int p = 0; p < groups.Length; p++)
                        if (samples[p] == part) coverage[p] = alpha[p];
                    display.masks[i] = SpriteFrom("FS-20E " + part.name, size, coverage);
                }
                for (int p = size + 1; p < border.Length - size - 1; p++)
                    if (alpha[p] > 0 && (alpha[p-1] == 0 || alpha[p+1] == 0 ||
                        alpha[p-size] == 0 || alpha[p+size] == 0 ||
                        samples[p-1] != samples[p] || samples[p-size] != samples[p]))
                        border[p] = alpha[p];
                display.outline = SpriteFrom("FS-20E damage", size, border);
            }
        }

        private static UnitPart FindOwner(Transform root, string path)
        {
            if (path.StartsWith("FS-20E canard ", StringComparison.Ordinal))
                return root.GetComponentsInChildren<UnitPart>(true).Single(p => p.name == path);
            while (!string.IsNullOrEmpty(path))
            {
                var transform = root.Find(path);
                if (transform)
                {
                    var part = transform.GetComponentInParent<UnitPart>(true);
                    if (part) return part;
                }
                var slash = path.LastIndexOf('/');
                if (slash < 0) break;
                path = path.Substring(0, slash);
            }
            var center = root.Find("liftFan");
            return center ? center.GetComponent<UnitPart>() : root.GetComponent<UnitPart>();
        }

        private static Sprite SpriteFrom(string label, int size, byte[] alpha)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                { name = label, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            texture.SetPixels32(alpha.Select(a => new Color32(255, 255, 255, a)).ToArray());
            texture.Apply(false, true);
            var sprite = Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * .5f,
                100, 0, SpriteMeshType.FullRect);
            sprite.name = label;
            return sprite;
        }

        private static void RetirePrevious(StatusDisplay __instance)
        {
            if (lastDisplay && lastDisplay.gameObject != __instance.gameObject)
                lastDisplay.Retire();
        }

        private static void ApplyDiagram(StatusDisplay __instance, Aircraft __0)
        {
            var display = __0 ? __0.GetComponent<Fs20EPresentation>() : null;
            if (!display || !display.outline) return;
            var background = AccessTools.Field(typeof(StatusDisplay), "aircraftBackground").GetValue(__instance) as Image;
            var entries = AccessTools.Field(typeof(StatusDisplay), "statusDisplays").GetValue(__instance) as List<PartStatusDisplay>;
            if (!background || entries == null) return;
            lastDisplay = __instance.gameObject.AddComponent<Fs20EStatusLifetime>();
            lastDisplay.Bind(__instance, __0);
            background.sprite = display.outline;
            var partField = AccessTools.Field(typeof(PartStatusDisplay), "unitPart");
            var unsubscribe = AccessTools.Method(typeof(PartStatusDisplay), "DamageUnsubscribe");
            var used = new HashSet<UnitPart>();
            entries.RemoveAll(entry =>
            {
                var part = (UnitPart)partField.GetValue(entry);
                if (part && Array.IndexOf(display.owners, part) >= 0 && used.Add(part))
                    return false;
                unsubscribe.Invoke(entry, null);
                if (entry.partImage) entry.partImage.enabled = false;
                return true;
            });
            background.type = Image.Type.Simple;
            background.preserveAspect = true;
            var existing = new HashSet<UnitPart>(entries.Select(s =>
                (UnitPart)AccessTools.Field(typeof(PartStatusDisplay), "unitPart").GetValue(s)));
            foreach (var owner in display.owners.Where(p => p && !existing.Contains(p)))
            {
                var layer = new GameObject(owner.name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
                layer.transform.SetParent(background.rectTransform, false);
                var image = layer.GetComponent<Image>();
                image.color = new Color(1f,1f,0f,0f);
                image.raycastTarget = false;
                var original = entries.FirstOrDefault(s=>s.partImage && s.partImage.name=="engine");
                var entry = new PartStatusDisplay {partImage=image,redStatusThreshold=original?.redStatusThreshold ?? 35f};
                entry.DamageSubscribe(__0,__instance);
                entries.Add(entry);
            }
            foreach (var entry in entries)
            {
                var image = AccessTools.Field(typeof(PartStatusDisplay), "partImage").GetValue(entry) as Image;
                var part = AccessTools.Field(typeof(PartStatusDisplay), "unitPart").GetValue(entry) as UnitPart;
                int index = Array.IndexOf(display.owners, part);
                if (!image || index < 0) continue;
                float condition = part.IsDetached() ? 0f :
                    Mathf.InverseLerp(entry.redStatusThreshold, 100f, part.hitPoints);
                AccessTools.Field(typeof(PartStatusDisplay), "displayCondition").SetValue(entry, condition);
                image.color = new Color(1f, Mathf.Min(2f * condition, 1f), 0f, 1f - condition);
                image.sprite = display.masks[index];
                image.type = Image.Type.Simple;
                image.preserveAspect = true;
                var rect = image.rectTransform;
                var reference = background.rectTransform;
                // Initialize reparents the native display to the shared HUD anchor.
                // Keep every mask inside this display so it retires with its aircraft.
                rect.SetParent(reference, false);
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.pivot = reference.pivot;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;
                rect.localRotation = Quaternion.identity;
                rect.localScale = Vector3.one;
            }
        }
    }
    internal sealed class Fs20EStatusLifetime : MonoBehaviour
    {
        Aircraft owner;
        AudioSource audioSource;
        Action<Unit> disableHandler;

        internal void Bind(StatusDisplay display, Aircraft aircraft)
        {
            owner = aircraft;
            audioSource = (AudioSource)AccessTools.Field(typeof(StatusDisplay), "damageAlertSource").GetValue(display);
            var callback = AccessTools.Method(typeof(StatusDisplay), "StatusDisplay_OnDisable");
            disableHandler = (Action<Unit>)Delegate.CreateDelegate(typeof(Action<Unit>), display, callback);
        }

        void LateUpdate()
        {
            if (!GameManager.GetLocalAircraft(out var local) || local != owner)
                Retire();
        }

        internal void Retire()
        {
            gameObject.SetActive(false);
            Destroy(gameObject);
        }

        void OnDestroy()
        {
            if (owner && disableHandler != null) owner.onDisableUnit -= disableHandler;
            if (audioSource)
            {
                audioSource.Stop();
                Destroy(audioSource);
            }
        }
    }
}
