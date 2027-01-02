using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Selects vehicles and pedestrians, moving or paused. On press, collects oriented boxes for visible instances and ray-tests them
/// (avoids permanent colliders); rejects picks occluded by buildings, etc. Movement of 5px or more yields to camera controls.
/// The press-time candidate is kept even if it moves before release.
/// On release, a vehicle opens the vehicle panel (<see cref="VehicleRide"/>) and a pedestrian opens the panel of the citizen sampled by
/// <see cref="CitizenFollow.RequestPick"/>. Called before physics raycasts.
/// </summary>
public static class MovingObjectSelection
{
    /// <summary>Pressed object: a Pedestrian or a RideTarget.</summary>
    private static object pending;
    private static Vector2 pressed;
    private static bool cancelled;
    private static VehicleManager cars;
    private static PedestrianManager people;
    private static readonly List<Vehicle> carTargets = new();
    private static readonly List<Pedestrian> peopleTargets = new();

    public static void Cancel() { pending = null; cancelled = false; }

    /// <summary>
    /// With citizens false, ignores private cars and pedestrians, whose citizens the core cannot sample while an epoch runs. pedestrians false ignores
    /// only the latter.
    /// </summary>
    public static bool ProcessPointer(Camera cam, bool citizens, bool pedestrians = true)
    {
        var mouse = Mouse.current;
        if (mouse == null) { pending = null; return false; }
        Vector2 point = mouse.position.ReadValue();
        if (mouse.leftButton.wasPressedThisFrame) { cancelled = false; pressed = point; pending = Pick(cam, cam.ScreenPointToRay(point), citizens, citizens && pedestrians); }
        if (pending == null) return false;
        if ((point - pressed).sqrMagnitude >= 25) cancelled = true;
        if (mouse.leftButton.wasReleasedThisFrame)
        {
            var target = pending; pending = null;
            if (cancelled) return true;
            if (target is RideTarget ride) VehicleRide.Ensure().Select(ride);
            else CitizenFollow.Ensure().RequestPick(target, result => CitizenFollow.OpenPanel(result.citizen_id));
        }
        else if (!mouse.leftButton.isPressed) pending = null;
        return true;
    }

    private static object Pick(Camera cam, Ray ray, bool citizens, bool pedestrians)
    {
        if (cars == null) cars = Object.FindAnyObjectByType<VehicleManager>();
        if (people == null) people = Object.FindAnyObjectByType<PedestrianManager>();
        var frustum = GeometryUtility.CalculateFrustumPlanes(cam);
        object best = null;
        float nearest = float.PositiveInfinity;
        carTargets.Clear(); peopleTargets.Clear();
        if (cars != null)
        {
            Vehicle nearestCar = null;
            cars.CollectPickTargets(carTargets, frustum);
            foreach (var v in carTargets)
                if ((citizens || v.vehicleType != Constants.VEHICLE_STANDARD) && cars.RayHit(v, ray, out float d) && d < nearest) { nearest = d; nearestCar = v; }
            if (nearestCar != null) best = cars.CreateRideTarget(nearestCar);
        }
        if (people != null && pedestrians)
        {
            people.CollectPickTargets(peopleTargets, frustum);
            foreach (var p in peopleTargets)
                if (people.RayHit(p, ray, out float d) && d < nearest) { nearest = d; best = p; }
        }
        var trains = TransitVehicleManager.Instance;
        if (trains != null && trains.TryPickTrain(ray, out int line, out int train, out float trainDistance) && trainDistance < nearest)
        { nearest = trainDistance; best = trains.CreateRideTarget(line, train); }
        var ambient = AmbientVehicleManager.Instance;
        if (ambient != null && ambient.TryPick(ray, out var vessel, out float vesselDistance) && vesselDistance < nearest)
        { nearest = vesselDistance; best = vessel; }
        if (best == null) return null;
        if (Physics.Raycast(ray, out _, Mathf.Max(0, nearest - .05f), ~0, QueryTriggerInteraction.Ignore)) return null;
        return best;
    }
}
