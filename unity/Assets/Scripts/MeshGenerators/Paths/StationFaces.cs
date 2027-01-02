using System;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// The boards of a station part that carry city data: the plate with the station's name, and those given by the model as boxes named face_*, which
/// <see cref="PlatformSigns"/> paints around the camera.
/// </summary>
public sealed class StationFaces : MonoBehaviour
{
    public static readonly List<StationFaces> Shown = new();
    private const string Prefix = "face_";

    public int Station { get; private set; }
    public readonly List<PlatformDecks.Sign> signs = new();

    private void OnEnable() => Shown.Add(this);
    private void OnDisable() => Shown.Remove(this);

    public static void Attach(GameObject part, string resource, PathSummary station)
    {
        foreach (var renderer in part.GetComponentsInChildren<MeshRenderer>()) FacilityNameplate.AttachStation(renderer, station);
        StationFaces faces = null;
        foreach (var (name, mark) in GroundModels.Model(resource).markers)
        {
            if (!name.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            if (faces == null) faces = part.AddComponent<StationFaces>();
            faces.Station = station.path_id;
            Transform at = part.transform;
            faces.signs.Add(new PlatformDecks.Sign(name.Substring(Prefix.Length), at.TransformPoint(mark.at), at.rotation, Vector3.Scale(mark.size, at.lossyScale)));
        }
    }
}
