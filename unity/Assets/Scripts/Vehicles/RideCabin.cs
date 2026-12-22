using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Cabin model Models/Interiors/vehicle/{name} shown around the rider in place of the opaque body, sharing the body's origin (+Z forward).
/// Its empties cabin_eye_driver and cabin_eye_right give the eyes; the left seat mirrors the right one.
/// </summary>
internal sealed class RideCabin
{
    private const float LampSpacing = 5f, LampRange = 6.5f, LampIntensity = 3f;

    private readonly GameObject root;
    private readonly CabinPassengers passengers;
    private readonly Vector3 driverEye, rightEye;
    private bool visible;

    /// <summary>null when the vehicle has no cabin model.</summary>
    public static RideCabin Create(string name)
    {
        var prefab = ModelManager.Instance != null ? ModelManager.Instance.GetModel("Models/Interiors/vehicle/" + name, true) : null;
        return prefab != null ? new RideCabin(prefab) : null;
    }

    private RideCabin(GameObject prefab)
    {
        root = Object.Instantiate(prefab);
        root.name = "RideCabin";
        root.SetActive(false);
        var bounds = VehicleModelResolver.ModelBounds(root.transform);
        foreach (var node in root.GetComponentsInChildren<Transform>(true))
        {
            if (node.name.StartsWith("cabin_eye_driver")) driverEye = root.transform.InverseTransformPoint(node.position);
            else if (node.name.StartsWith("cabin_eye_right")) rightEye = root.transform.InverseTransformPoint(node.position);
        }
        // Lit only by its own lamps and the ambient light; the sun would shine through the roof wherever its shadows are off or coarse.
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true)) renderer.renderingLayerMask = InteriorMode.InteriorLightLayer;
        for (float z = bounds.min.z + LampSpacing * .5f; z < bounds.max.z - LampSpacing * .5f; z += LampSpacing)
            InteriorMode.CreateRoomPointLight(root.transform, "Lamp", new Vector3(0, bounds.max.y - .5f, z), new Color(1f, .97f, .92f), LampIntensity, LampRange)
                .GetUniversalAdditionalLightData().renderingLayers = InteriorMode.InteriorLightLayer;
        passengers = new CabinPassengers(root.transform);
    }

    public bool Visible
    {
        get => visible;
        set
        {
            if (visible == value) return;
            visible = value;
            root.SetActive(value);
            if (value) OutdoorSunIsolation.Begin(); else OutdoorSunIsolation.End();
        }
    }

    public Vector3 Eye(RideView view) => view == RideView.Driver ? driverEye : view == RideView.Right ? rightEye : new Vector3(-rightEye.x, rightEye.y, rightEye.z);

    /// <summary>Follow the body. length is its scale along the car, which fits models to the nominal car length.</summary>
    public void Place(Vector3 position, Quaternion rotation, float length)
    {
        root.transform.SetPositionAndRotation(position, rotation);
        root.transform.localScale = new Vector3(1, 1, length);
    }

    public void ShowPassengers(float crowding, int seed) => passengers.Show(crowding, seed);

    public void Dispose()
    {
        Visible = false;
        passengers.Dispose();
        Object.Destroy(root);
    }
}
