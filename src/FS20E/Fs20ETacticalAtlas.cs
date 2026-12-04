using System;
using System.Collections.Generic;
using Japensou.NuclearOption.VortexConventional;
using UnityEngine;
using UnityEngine.UI;

// Keep the native radar and stores controllers alive. Their graphics are drawn by
// the instrument camera while the front panel is visible.
internal sealed class Fs20ETacticalAtlas : IDisposable
{
    sealed class Placement
    {
        readonly RectTransform rect;
        readonly Transform parent;
        readonly int sibling;
        readonly Vector2 minimum, maximum, size, resolvedSize, pivot;
        readonly Vector3 position, scale;
        readonly Quaternion rotation;
        readonly Vector3 projectedPivot;
        readonly Vector2 projectedSize;

        internal Placement(RectTransform rect, Camera stock)
        {
            this.rect = rect;
            parent = rect.parent;
            sibling = rect.GetSiblingIndex();
            minimum = rect.anchorMin;
            maximum = rect.anchorMax;
            size = rect.sizeDelta;
            resolvedSize = rect.rect.size;
            pivot = rect.pivot;
            position = rect.anchoredPosition3D;
            scale = rect.localScale;
            rotation = rect.localRotation;

            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            var lo = stock.WorldToViewportPoint(corners[0]);
            var hi = stock.WorldToViewportPoint(corners[2]);
            projectedPivot = stock.WorldToViewportPoint(rect.position);
            projectedSize = hi - lo;
        }

        internal void Place(RectTransform target, RectTransform clip, Rect source)
        {
            var destination = clip.rect.size;
            target.SetParent(clip, false);
            target.anchorMin = target.anchorMax = new Vector2(0, 1);
            target.pivot = pivot;
            target.sizeDelta = resolvedSize;
            target.localRotation = Quaternion.identity;
            target.localScale = new Vector3(
                destination.x * projectedSize.x / (source.width * resolvedSize.x),
                destination.y * projectedSize.y / (source.height * resolvedSize.y), 1);
            target.anchoredPosition3D = new Vector3(
                destination.x * (projectedPivot.x - source.xMin) / source.width,
                destination.y * (projectedPivot.y - source.yMax) / source.height, 0);
            target.SetAsLastSibling();
        }

        internal void Move(RectTransform clip, Rect source) => Place(rect, clip, source);

        internal void Restore()
        {
            if (!rect || !parent) return;
            rect.SetParent(parent, false);
            rect.SetSiblingIndex(sibling);
            rect.anchorMin = minimum;
            rect.anchorMax = maximum;
            rect.pivot = pivot;
            rect.sizeDelta = size;
            rect.localRotation = rotation;
            rect.localScale = scale;
            rect.anchoredPosition3D = position;
        }
    }

    readonly Fs20EPilotCanvas instruments;
    readonly Camera stockCamera;
    readonly bool stockEnabled;
    readonly RectTransform overlay;
    readonly List<Placement> mounted = new List<Placement>();
    internal Camera Camera => instruments.RenderCamera;
    internal readonly Rect RadarViewport;

    Fs20ETacticalAtlas(Fs20EPilotCanvas instruments, Camera stockCamera, int layer, Rect radar)
    {
        this.instruments = instruments;
        this.stockCamera = stockCamera;
        stockEnabled = stockCamera.enabled;
        RadarViewport = radar;
        overlay = instruments.AddTacticalOverlay(layer);
    }

    internal static Fs20ETacticalAtlas TryMount(Fs20EPilotCanvas instruments, Camera stockCamera, Canvas stockCanvas,
        GameObject target, GameObject landing, Rect[] sources, Rect[] destinations)
    {
        if (!stockCamera || !stockCanvas || !target || !landing || sources.Length != 3 || destinations.Length != 3)
            return null;
        var root = stockCanvas.transform;
        var radar = root.Find("Radar") as RectTransform;
        var right = root.Find("RightPanel") as RectTransform;
        var weapons = right ? right.Find("WeaponPanel") as RectTransform : null;
        var cards = weapons ? weapons.Find("lowerWeaponsPanel") as RectTransform : null;
        var stores = weapons ? weapons.GetComponent<Fs20StoresMfd>() : null;
        if (!radar || !cards || !stores || !stores.enabled) return null;

        Canvas.ForceUpdateCanvases();
        var radarPlacement = new Placement(radar, stockCamera);
        var targetPlacement = new Placement((RectTransform)target.transform, stockCamera);
        var landingPlacement = new Placement((RectTransform)landing.transform, stockCamera);
        var weaponsPlacement = new Placement(weapons, stockCamera);
        var cardsPlacement = new Placement(cards, stockCamera);
        var binding = new Fs20ETacticalAtlas(instruments, stockCamera, stockCanvas.gameObject.layer, destinations[0]);
        try
        {
            var radarTile = binding.AddTile("Radar and target video", destinations[0]);
            var diagramTile = binding.AddTile("STORES profile", destinations[1]);
            var cardsTile = binding.AddTile("STORES stations", destinations[2]);
            var backdrop = root.Find("Image") as RectTransform;
            var border = root.Find("border") as RectTransform;

            binding.CopyImage(backdrop, radarTile, sources[0]);
            binding.CopyImage(backdrop, diagramTile, sources[1]);
            binding.CopyImage(backdrop, cardsTile, sources[2]);
            binding.CopyImage(right, diagramTile, sources[1]);
            binding.CopyImage(right, cardsTile, sources[2]);
            binding.CopyImage(weapons, cardsTile, sources[2]);
            binding.Move(radarPlacement, radarTile, sources[0]);
            binding.CopyImage(root.Find("divider (3)") as RectTransform, radarTile, sources[0]);
            binding.CopyImage(border, radarTile, sources[0]);
            binding.Move(targetPlacement, radarTile, sources[0]);
            binding.Move(landingPlacement, radarTile, sources[0]);
            binding.Move(weaponsPlacement, diagramTile, sources[1]);
            binding.Move(cardsPlacement, cardsTile, sources[2]);
            stockCamera.enabled = false;
            return binding;
        }
        catch
        {
            binding.Dispose();
            throw;
        }
    }

    RectTransform AddTile(string name, Rect uv)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(RectMask2D));
        go.layer = overlay.gameObject.layer;
        var rect = (RectTransform)go.transform;
        rect.SetParent(overlay, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(uv.xMin * Fs20EPilotCanvas.W, (uv.yMax - 1f) * Fs20EPilotCanvas.H);
        rect.sizeDelta = new Vector2(uv.width * Fs20EPilotCanvas.W, uv.height * Fs20EPilotCanvas.H);
        return rect;
    }

    void Move(Placement placement, RectTransform clip, Rect source)
    {
        mounted.Add(placement);
        placement.Move(clip, source);
    }

    void CopyImage(RectTransform original, RectTransform clip, Rect source)
    {
        var image = original ? original.GetComponent<Image>() : null;
        if (!image || !image.enabled || !image.gameObject.activeInHierarchy) return;
        var go = new GameObject(image.name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.layer = original.gameObject.layer;
        var copy = go.GetComponent<Image>();
        copy.sprite = image.overrideSprite;
        copy.material = image.material;
        copy.color = image.color;
        copy.type = image.type;
        copy.preserveAspect = image.preserveAspect;
        copy.fillCenter = image.fillCenter;
        copy.pixelsPerUnitMultiplier = image.pixelsPerUnitMultiplier;
        copy.raycastTarget = false;
        new Placement(original, stockCamera).Place(copy.rectTransform, clip, source);
    }

    public void Dispose()
    {
        for (int i = mounted.Count - 1; i >= 0; i--) mounted[i].Restore();
        if (stockCamera) stockCamera.enabled = stockEnabled;
        instruments.RemoveTacticalOverlay();
    }
}
