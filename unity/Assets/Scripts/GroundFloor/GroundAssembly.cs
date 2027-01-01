using System.Collections.Generic;
using UnityEngine;

/// <summary>Root of the meshes built for one building or road, hidden until shown. Destroys what it owns along with itself.</summary>
public sealed class GroundAssembly : MonoBehaviour
{
    private readonly List<Object> owned = new();
    private readonly List<RenderTexture> painted = new();

    public static GroundAssembly Create(Transform parent, string name)
    {
        var view = new GameObject(name).AddComponent<GroundAssembly>();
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
