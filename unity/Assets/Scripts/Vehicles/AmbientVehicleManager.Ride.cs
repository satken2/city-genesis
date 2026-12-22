using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

/// <summary>
/// Clicking and riding aircraft and ships. They have no GameObject, so hits are tested against the oriented model box.
/// A ridden ship or airliner survives the epoch change that replaces the others, and its port or terminal skips that draw.
/// </summary>
public sealed partial class AmbientVehicleManager
{
    /// <summary>
    /// Eyes just outside the cockpit or bridge windows and the passenger windows, in model space [m]. seat is the right side, mirrored for the left;
    /// ships without passengers have none.
    /// </summary>
    private static readonly Dictionary<string, (Vector3 driver, Vector3? seat)> Eyes = new()
    {
        ["ambient_airliner"] = (new Vector3(0, 4.6f, 16.3f), new Vector3(2.4f, 3.7f, 5f)),
        ["ambient_propeller"] = (new Vector3(0, 2.25f, 2.9f), new Vector3(.9f, 1.95f, 1f)),
        ["ambient_helicopter"] = (new Vector3(0, 1.8f, 5.1f), new Vector3(1.1f, 1.95f, 1.8f)),
        ["ambient_container_ship"] = (new Vector3(0, 25.2f, -53f), null),
        ["ambient_tanker"] = (new Vector3(0, 25.5f, -51.6f), null),
        ["ambient_bulk_carrier"] = (new Vector3(0, 25.3f, -54.6f), null),
        ["ambient_cruise_ship"] = (new Vector3(0, 21.5f, 48f), new Vector3(13.5f, 18.5f, 0)),
        ["ambient_fishing_boat"] = (new Vector3(0, 6f, 6.3f), null),
    };

    private Vehicle ridden;

    /// <summary>Nearest rendered aircraft or ship hit by the ray. The caller checks occlusion.</summary>
    public bool TryPick(Ray ray, out RideTarget target, out float distance)
    {
        target = null; distance = float.PositiveInfinity;
        Vehicle best = null;
        Vector3 camera = CameraSavedPosition();
        foreach (var v in vehicles)
        {
            if ((v.position - camera).sqrMagnitude > DrawDistance * DrawDistance) continue;
            var inverse = Quaternion.Inverse(v.Rotation);
            var local = new Ray(inverse * (ray.origin - v.position - Offset), inverse * ray.direction);
            if (v.model.bounds.IntersectRay(local, out float d) && d >= 0 && d < distance) { distance = d; best = v; }
        }
        if (best != null) target = new AmbientTarget(this, best);
        return best != null;
    }

    private sealed class AmbientTarget : RideTarget
    {
        private readonly AmbientVehicleManager manager;
        private readonly Vehicle vehicle;

        public AmbientTarget(AmbientVehicleManager manager, Vehicle vehicle) { this.manager = manager; this.vehicle = vehicle; }

        public override bool Alive => manager != null && manager.vehicles.Contains(vehicle);
        public override bool HasSeats => Eyes[vehicle.spec.model].seat.HasValue;
        public override bool Board() { manager.ridden = vehicle; return true; }
        public override void Leave() { if (manager != null) manager.ridden = null; }

        public override bool TryGetPose(out Vector3 position, out Quaternion rotation)
        {
            position = vehicle.position + manager.Offset;
            rotation = vehicle.Rotation;
            return true;
        }

        public override bool TryGetEye(RideView view, out Vector3 eye)
        {
            var (driver, seat) = Eyes[vehicle.spec.model];
            eye = view == RideView.Driver ? driver : Vector3.Scale(seat ?? driver, new Vector3(view == RideView.Left ? -1 : 1, 1, 1));
            return true;
        }

        public override void Describe(Dictionary<string, object> state)
        {
            state["kind"] = "ambient";
            state["model"] = vehicle.spec.model;
            // Port and airport visits are the only ones with a place to go; the rest cross the scenery.
            var flight = vehicle.flight;
            var call = vehicle.call;
            state["facility_id"] = flight?.agentId ?? call?.agentId;
            state["phase"] = flight != null ? (flight.s < flight.along[flight.parkIndex] ? "arriving"
                    : TrafficClock.Time < flight.parkedUntil || flight.parkedUntil < 0 ? "stopped" : "departing")
                : call != null ? (call.s < call.total ? "arriving" : "stopped") : null;
            // The core counts a fixed number of trips per flight; those leaving are not those who arrived.
            bool landing = flight != null && flight.s < flight.along[flight.parkIndex];
            state["load"] = flight != null && !Equals(state["phase"], "stopped")
                ? RunLoad(Constants.RUNWAY_TRAVEL_PER_FLIGHT, float.PositiveInfinity, RuntimeHelpers.GetHashCode(vehicle), landing ? 0 : 1) : null;
        }
    }
}
