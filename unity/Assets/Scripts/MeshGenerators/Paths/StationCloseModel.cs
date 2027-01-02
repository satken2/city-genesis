using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Shows the finer model of a station part (the `_close` beside it) in its place while a camera at street level is near: a building that can be seen into,
/// stairs, or the way down to an underground station. Seen from above, the plain part stays, which has no inside.
/// A model that leads down has a box named `cut`, where the terrain is not drawn while it is shown.
/// </summary>
public sealed class StationCloseModel : MonoBehaviour
{
    private const float Range = 70f, RangeKept = 80f, Interval = .25f;
    private const string Suffix = "_close", CutMarker = "cut";

    private PathSummary station;
    private string resource;
    private MeshRenderer plain;
    private GameObject shown;
    private float nextCheck;

    /// <param name="part">The plain part as placed.</param>
    /// <param name="resource">Its model.</param>
    public static void Attach(GameObject part, string resource, PathSummary station)
    {
        if (!PathDrawContext.BatchedDrawing || station.status != Constants.STATUS_ACTIVE || !ModelManager.Instance.HasModel(resource + Suffix)) return;
        var close = part.AddComponent<StationCloseModel>();
        close.station = station;
        close.resource = resource + Suffix;
        close.plain = part.GetComponentInChildren<MeshRenderer>();
    }

    /// <summary>Where the terrain is cut for a model, as its center and size in the axes of the model. Null for one that stays above the ground.</summary>
    public static (Vector3 at, Vector3 size)? Cut(string resource)
        => GroundModels.Model(resource + Suffix) is { } model && model.markers.TryGetValue(CutMarker, out var cut) ? cut : null;

    // After the camera has moved. A part drawn again is checked before it is first seen.
    private void LateUpdate()
    {
        if (Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + Interval;
        bool near = plain.enabled && GraphicsConfig.DetailModels && GraphicsConfig.CloseModels && LodCamera.Street && Camera.main != null
            && Distance(Camera.main) <= (shown != null ? RangeKept : Range);
        if (near == (shown != null)) return;
        if (near) Show();
        else Hide();
    }

    private float Distance(Camera camera)
    {
        // On the way down, prepare the surroundings of the place to be stood on.
        Vector3 eye = CameraController.TryGetWalkCenter(out Vector3 feet) ? feet + Vector3.up * CameraController.EyeHeight : camera.transform.position;
        return Mathf.Sqrt(plain.bounds.SqrDistance(eye));
    }

    private void Show()
    {
        shown = Instantiate(ModelManager.Instance.GetModel(resource, true), transform);
        shown.name = "Close";
        // Models lie in their library beside one another.
        shown.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        shown.transform.localScale = Vector3.one;
        RoadPath.ApplyRoadMaterials(shown);
        StationFaces.Attach(shown, resource, station);
        if (GroundModels.Model(resource).markers.TryGetValue(CutMarker, out var cut))
        {
            Matrix4x4 box = shown.transform.localToWorldMatrix * Matrix4x4.TRS(cut.at, Quaternion.identity, cut.size * .5f);
            shown.AddComponent<TunnelCutVolume>().Configure(box.inverse, box.GetColumn(3), cut.size.magnitude * .5f);
        }
        shown.SetActive(true);
        plain.forceRenderingOff = true;
    }

    private void Hide()
    {
        Destroy(shown);
        shown = null;
        plain.forceRenderingOff = false;
    }
}
