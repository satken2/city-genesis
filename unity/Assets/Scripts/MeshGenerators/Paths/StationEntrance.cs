using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Where someone on foot enters or leaves a station, one per end of a station-house path that has an exit: in front of the building, at the foot of the
/// stairs, or at the mouth of an underground entrance. Placed on the ground, with +Z leading away from the station.
/// </summary>
public sealed class StationEntrance : MonoBehaviour
{
    public static readonly List<StationEntrance> Shown = new();

    public int Path { get; private set; }
    public bool AtEnd { get; private set; }

    private void OnEnable() => Shown.Add(this);
    private void OnDisable() => Shown.Remove(this);

    public static void Create(Transform parent, PathSummary path, bool atEnd, Vector3 position, Vector3 outward)
    {
        if (!PathDrawContext.BatchedDrawing || path.status != Constants.STATUS_ACTIVE) return;
        var entrance = new GameObject("Entrance").AddComponent<StationEntrance>();
        entrance.Path = path.path_id;
        entrance.AtEnd = atEnd;
        entrance.transform.SetParent(parent, false);
        outward.y = 0f;
        entrance.transform.SetLocalPositionAndRotation(position,
            outward.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(outward, Vector3.up) : Quaternion.identity);
    }
}
