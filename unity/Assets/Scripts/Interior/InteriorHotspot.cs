using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Interactive object inside an interior room (e.g. nameplate, city flag, mayor chair).
/// Highlights its renderers via HoverMaterials on pointer hover and carries a localized tooltip label.
/// </summary>
public sealed class InteriorHotspot : MonoBehaviour
{
    public string HotspotId { get; private set; }
    public string TooltipLabel { get; set; }
    public bool Interactable { get; set; } = true;

    private readonly List<RendererEntry> entries = new List<RendererEntry>();
    private bool hovered;

    private sealed class RendererEntry
    {
        public Renderer Renderer;
        public Material[] Originals;
    }

    public void Configure(string hotspotId, string tooltipLabel, bool interactable = true)
    {
        HotspotId = hotspotId;
        TooltipLabel = tooltipLabel;
        Interactable = interactable;
        CaptureOriginals();
        EnsureColliders();
    }

    /// <summary>Recapture base materials after dynamic slot swaps (such as flag or nameplate texture updates).</summary>
    public void RefreshOriginalMaterials()
    {
        bool wasHovered = hovered;
        if (wasHovered) SetHovered(false);
        CaptureOriginals();
        if (wasHovered) SetHovered(true);
    }

    public void SetHovered(bool value)
    {
        bool next = value && Interactable;
        if (hovered == next) return;
        hovered = next;
        for (int i = 0; i < entries.Count; i++)
        {
            RendererEntry entry = entries[i];
            if (entry.Renderer == null) continue;
            if (!hovered)
            {
                entry.Renderer.sharedMaterials = entry.Originals;
                continue;
            }
            var highlighted = new Material[entry.Originals.Length];
            for (int m = 0; m < entry.Originals.Length; m++)
            {
                highlighted[m] = HoverMaterials.Get(entry.Originals[m]) ?? entry.Originals[m];
            }
            entry.Renderer.sharedMaterials = highlighted;
        }
    }

    private void CaptureOriginals()
    {
        entries.Clear();
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
        {
            if (r == null) continue;
            entries.Add(new RendererEntry { Renderer = r, Originals = r.sharedMaterials });
        }
    }

    private void EnsureColliders()
    {
        if (GetComponentInChildren<Collider>(true) != null) return;
        foreach (MeshFilter mf in GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf == null || mf.sharedMesh == null) continue;
            var box = mf.gameObject.AddComponent<BoxCollider>();
            Bounds b = mf.sharedMesh.bounds;
            box.center = b.center;
            // Enforce a minimum thickness so thin plaques or flags remain easy to click.
            box.size = new Vector3(
                Mathf.Max(b.size.x, 0.12f),
                Mathf.Max(b.size.y, 0.12f),
                Mathf.Max(b.size.z, 0.12f));
        }
    }

    private void OnDisable() => SetHovered(false);
}
