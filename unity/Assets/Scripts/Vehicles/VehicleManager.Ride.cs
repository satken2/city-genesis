using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Cars, vans, and trucks for <see cref="VehicleRide"/>. A private car gets the citizen sampled for its road and drives that citizen's trip,
/// because normal traffic picks turns by traffic volume and would not reach the destination shown in the panel.
/// Vans and trucks keep driving as normal traffic; the core has no destination for each of them. The trip ends when the player starts driving.
/// </summary>
public partial class VehicleManager
{
    public RideTarget CreateRideTarget(Vehicle v) => new RoadTarget(this, v);

    private sealed class RoadTarget : RideTarget
    {
        private readonly VehicleManager cars;
        private readonly Vehicle vehicle;
        private bool selected;
        private bool manual;
        private CitizenPickResult pick;
        private Vector3? arrival;

        public RoadTarget(VehicleManager cars, Vehicle vehicle) { this.cars = cars; this.vehicle = vehicle; }

        public override bool Alive => cars != null && cars.IsActive(vehicle);
        public override bool HasSeats => vehicle.vehicleType != Constants.VEHICLE_TRUCK;
        public override string ControlKind => "path";
        public override bool IsManual => manual && cars != null && cars.DrivenVehicle == vehicle;
        private bool Ridden => cars != null && cars.RiddenVehicle == vehicle;
        public override bool CanSignal => true;
        public override int Signal { get => IsManual ? cars.Signal : 0; set { if (IsManual) cars.SetSignal(value); } }
        public override string RideCaption => IsManual ? cars.ManualDriveCaption : "";
        private bool Following => pick != null && cars.FollowedVehicle == vehicle;

        public override void Selected()
        {
            selected = true;
            if (vehicle.vehicleType != Constants.VEHICLE_STANDARD) return;
            CitizenFollow.Ensure().RequestPick(vehicle, result =>
            {
                if (!selected || cars == null) return;
                // The sampled trip has no building coordinates, so take the destination from the citizen's itinerary.
                cars.StartCoroutine(ApiClient.Get<CitizenItinerary>($"/citizens/{result.citizen_id}/itinerary", itinerary =>
                {
                    if (!selected || cars == null) return;
                    int visit = itinerary?.visits?.FindIndex(item => item.agent_id == result.to_agent_id) ?? -1;
                    if (CitizenFollow.TryVisitPoint(itinerary, visit, out var point)) arrival = point;
                    pick = result;
                    FollowTrip();
                }));
            });
        }

        public override void Deselected()
        {
            selected = false;
            if (Following && !CitizenFollow.IsFollowing) cars.StopFollow();
        }

        public override bool Board() { FollowTrip(); cars.BeginRide(vehicle); return true; }

        public override void Leave()
        {
            manual = false;
            if (Ridden) cars.EndRide();
        }

        public override void SetManual(bool enabled)
        {
            if (cars == null) return;
            if (enabled)
            {
                if (Ridden && cars.BeginManualDrive()) manual = true;
            }
            else if (manual)
            {
                manual = false;
                if (cars.DrivenVehicle == vehicle) cars.EndManualDrive();
            }
        }

        public override void UpdateManual(float dt, Camera viewCamera)
        {
            if (!IsManual) return;
            cars.UpdateManualInput(dt);
        }

        /// <summary>Put the car on the sampled trip from its current road. Citizen following has priority because only one car can be designated.</summary>
        private void FollowTrip()
        {
            if (!Alive || manual || CitizenFollow.IsFollowing || Following || pick?.trip?.steps == null || pick.step_index == null) return;
            int start = pick.trip.steps.FindIndex(pick.step_index.Value, step => step.path_id == vehicle.pathId && step.forward == vehicle.forward);
            if (start >= 0) cars.AdoptFollow(vehicle, FollowRun.ForCar(pick.trip, start, arrival));
        }

        public override bool TryGetPose(out Vector3 position, out Quaternion rotation)
        {
            position = default; rotation = Quaternion.identity;
            if (!Alive) return false;
            vehicle.Sample(out position, out var direction);
            rotation = Quaternion.LookRotation(direction, Vector3.up);
            return true;
        }

        public override bool TryGetEye(RideView view, out Vector3 eye) => TryGetEyeOutside(vehicle.go, view, out eye);

        public override void Describe(Dictionary<string, object> state)
        {
            state["kind"] = "road";
            state["vehicle_type"] = vehicle.vehicleType;
            state["variant"] = vehicle.variantId;
            state["citizen_id"] = pick?.citizen_id;
            state["destination_id"] = !IsManual && Following ? pick.to_agent_id : (int?)null;
        }
    }
}
