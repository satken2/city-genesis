using System.Collections.Generic;
using UnityEngine;

/// <summary>The built ground floor of one building, placed over the opening in the building's mesh. Destroys what it owns along with itself.</summary>
public sealed class GroundFloorView : MonoBehaviour
{
    private readonly List<Object> owned = new();
    private readonly List<RenderTexture> painted = new();

    public static GroundFloorView Create(Transform parent, int buildingId)
    {
        var view = new GameObject($"GroundFloor_{buildingId}").AddComponent<GroundFloorView>();
        view.transform.SetParent(parent, false);
        // Only an object that has been active receives OnDestroy, so hide it after creation.
        view.gameObject.SetActive(false);
        return view;
    }

    public void Own(Object item)
    {
        owned.Add(item);
        if (item is RenderTexture texture) painted.Add(texture);
    }

    /// <summary>Whether the graphics device dropped the painted signs.</summary>
    public bool Lost
    {
        get
        {
            foreach (var texture in painted) if (!texture.IsCreated()) return true;
            return false;
        }
    }

    private void OnDestroy()
    {
        foreach (var texture in painted) texture.Release();
        foreach (var item in owned) Destroy(item);
    }
}
