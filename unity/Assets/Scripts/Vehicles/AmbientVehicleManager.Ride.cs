using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.InputSystem;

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

        private const float ShipTurnRate = 28f;
        private const float ShipAccel = 6f;
        private const float ShipBrake = 12f;
        private const float ShipCoast = 5f;
        private const float ShipMaxReverse = 6f;

        public AmbientTarget(AmbientVehicleManager manager, Vehicle vehicle) { this.manager = manager; this.vehicle = vehicle; }

        private bool Aircraft => IsAircraft(vehicle);

        public override bool Alive => manager != null && manager.vehicles.Contains(vehicle);
        public override bool HasSeats => Eyes[vehicle.spec.model].seat.HasValue;
        public override string ControlKind => Aircraft ? "air" : "sea";
        public override bool IsManual => vehicle.manual;
        public override bool SteersWithLook => Aircraft;
        public override string RideCaption => !vehicle.manual ? ""
            : Aircraft ? "Manual | WASD/RF: fly | Right-drag: look | Esc: leave"
            : "Manual | W/S: throttle/rev | A/D: steer | Right-drag: look | Esc: leave";

        public override bool Board() { manager.ridden = vehicle; return true; }
        public override void Leave()
        {
            SetManual(false);
            if (manager != null && manager.ridden == vehicle) manager.ridden = null;
        }

        public override void SetManual(bool enabled)
        {
            if (manager == null || vehicle.manual == enabled) return;
            if (enabled)
            {
                vehicle.routeLength = float.PositiveInfinity;
                vehicle.expiresAt = float.PositiveInfinity;
                if (Aircraft)
                {
                    vehicle.manualLift = vehicle.flight != null ? vehicle.flight.lift : Mathf.Max(0f, -vehicle.model.bounds.min.y);
                    if (vehicle.flight != null)
                        VehicleAmbience.Remove(VehicleAmbience.Kind.Jet, vehicle.flight.agentId);
                    // Freeze immediately on ground or in the air so manual flight starts cleanly from a hover/stop.
                    vehicle.speed = 0f;
                    vehicle.climb = 0f;
                    vehicle.manualVelocity = 0f;
                }
                else
                {
                    vehicle.manualVelocity = vehicle.speed;
                }
                vehicle.manual = true;
                return;
            }

            vehicle.manual = false;
            vehicle.climb = 0f;
            // Scheduled airport flights and port calls retain their route while manual, so hand them back to it on exit.
            if (vehicle.flight != null)
            {
                vehicle.routeLength = float.PositiveInfinity;
                vehicle.expiresAt = float.PositiveInfinity;
                vehicle.speed = FlightSpeed(vehicle.flight, vehicle.flight.s);
                vehicle.trail?.Clear();
                PlaceFlight(vehicle, 0f, true);
                return;
            }
            if (vehicle.call != null)
            {
                vehicle.routeLength = float.PositiveInfinity;
                vehicle.expiresAt = float.PositiveInfinity;
                vehicle.speed = vehicle.call.s < vehicle.call.total ? PortSpeed(vehicle.call, vehicle.call.s) : 0f;
                vehicle.wake?.Dispose();
                vehicle.wake = null;
                manager.PrewarmWake(vehicle);
                PlacePortShip(vehicle);
                return;
            }
            if (Aircraft)
            {
                Vector3 world = vehicle.position + manager.Offset;
                float surface = Utils.GetPathSurfaceHeight(world) + vehicle.manualLift;
                if (world.y <= surface + 5f)
                {
                    // Ambient aircraft have no ground route; remove if grounded instead of leaving them stopped permanently.
                    manager.RemoveVehicle(vehicle);
                    return;
                }
                float minSpd = vehicle.spec.minSpeed > 0f ? vehicle.spec.minSpeed : 80f;
                float maxSpd = vehicle.spec.maxSpeed > 0f ? vehicle.spec.maxSpeed : 120f;
                vehicle.speed = Mathf.Clamp(vehicle.speed, minSpd, maxSpd);
                vehicle.travelled = 0f;
                vehicle.routeLength = AirRouteHalfLength;
                return;
            }

            if (Clearance(vehicle.position) < vehicle.spec.length * .3f)
            {
                // Remove ambient ships left aground or boxed against shore rather than stranding them.
                manager.RemoveVehicle(vehicle);
                return;
            }
            float minShipSpd = vehicle.spec.minSpeed > 0f ? vehicle.spec.minSpeed : 3.5f;
            float maxShipSpd = vehicle.spec.maxSpeed > 0f ? vehicle.spec.maxSpeed : 6f;
            vehicle.speed = Mathf.Clamp(Mathf.Abs(vehicle.manualVelocity), minShipSpd, maxShipSpd);
            vehicle.targetHeading = vehicle.heading;
            vehicle.decisionTimer = 0f;
            vehicle.expiresAt = TrafficClock.Time + ShipLifetimeMin;
        }

        public override void ApplyManualLookDelta(float deltaYaw)
        {
            if (vehicle.manual && Aircraft)
                vehicle.heading = Mathf.Repeat(vehicle.heading + deltaYaw, 360f);
        }

        public override void UpdateManual(float dt, Camera viewCamera)
        {
            if (!vehicle.manual || manager == null || dt <= 0f) return;
            if (Aircraft)
            {
                if (!Application.isFocused || viewCamera == null || CameraController.Instance == null)
                {
                    vehicle.speed = 0f;
                    return;
                }
                Vector3 world = vehicle.position + manager.Offset;
                Vector3 nextWorld = CameraController.Instance.ComputeFlyMovement(world, viewCamera.transform, dt);
                float minY = Utils.GetPathSurfaceHeight(nextWorld) + vehicle.manualLift;
                if (nextWorld.y < minY) nextWorld.y = minY;
                vehicle.speed = (nextWorld - world).magnitude / Mathf.Max(.0001f, dt);
                vehicle.position = nextWorld - manager.Offset;
                return;
            }

            bool focused = Application.isFocused;
            bool forwardKey = focused && InputUtil.KeyPressed(Key.W);
            bool reverseKey = focused && InputUtil.KeyPressed(Key.S);
            float maxForward = Mathf.Max(14f, (vehicle.spec.maxSpeed > 0f ? vehicle.spec.maxSpeed : 5f) * 3f);
            if (forwardKey && !reverseKey)
            {
                float rate = vehicle.manualVelocity < 0f ? ShipBrake : ShipAccel;
                vehicle.manualVelocity = Mathf.MoveTowards(vehicle.manualVelocity, maxForward, rate * dt);
            }
            else if (reverseKey && !forwardKey)
            {
                float rate = vehicle.manualVelocity > 0f ? ShipBrake : ShipAccel;
                vehicle.manualVelocity = Mathf.MoveTowards(vehicle.manualVelocity, -ShipMaxReverse, rate * dt);
            }
            else
            {
                vehicle.manualVelocity = Mathf.MoveTowards(vehicle.manualVelocity, 0f, ShipCoast * dt);
            }

            if (focused)
            {
                float steer = 0f;
                if (InputUtil.KeyPressed(Key.A) || InputUtil.KeyPressed(Key.LeftArrow)) steer -= 1f;
                if (InputUtil.KeyPressed(Key.D) || InputUtil.KeyPressed(Key.RightArrow)) steer += 1f;
                if (steer != 0f) vehicle.heading = Mathf.Repeat(vehicle.heading + steer * ShipTurnRate * dt, 360f);
            }

            if (Mathf.Abs(vehicle.manualVelocity) > 1e-4f)
            {
                Vector3 nextPos = vehicle.position + vehicle.Direction * (vehicle.manualVelocity * dt);
                nextPos.y = 0f;
                if (manager.IsNavigableSea(nextPos))
                    vehicle.position = nextPos;
                else
                    vehicle.manualVelocity = 0f;
            }
            vehicle.speed = Mathf.Abs(vehicle.manualVelocity);
        }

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
            var flight = vehicle.manual ? null : vehicle.flight;
            var call = vehicle.manual ? null : vehicle.call;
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
