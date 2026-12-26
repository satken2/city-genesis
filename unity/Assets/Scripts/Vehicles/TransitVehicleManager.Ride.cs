using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Trains, buses, and ferries for <see cref="VehicleRide"/>. The load comes from the crowding of the section being traveled;
/// riding shares the watched-train path of drive mode.
/// </summary>
public sealed partial class TransitVehicleManager
{
    public RideTarget CreateRideTarget(int lineId, int train) => new TransitTarget(this, lineId, train);

    private sealed class TransitTarget : RideTarget
    {
        private readonly TransitVehicleManager trains;
        private readonly int lineId, train;

        public TransitTarget(TransitVehicleManager trains, int lineId, int train) { this.trains = trains; this.lineId = lineId; this.train = train; }

        private bool TryGetLine(out Line line)
        {
            line = null;
            return trains != null && trains.lineById.TryGetValue(lineId, out line) && train < Trains(line);
        }

        public override bool Alive => TryGetLine(out _);
        public override bool HasSeats => TryGetLine(out var line) && line.type != Constants.VEHICLE_FREIGHT_TRAIN;
        public override string ControlKind => "path";
        public override bool IsManual => trains != null && trains.IsManualDriving(lineId, train);
        public override string RideCaption => IsManual ? trains.ManualDriveCaption : "";

        public override void SetManual(bool enabled)
        {
            if (trains == null) return;
            if (enabled) trains.BeginManualDrive(lineId, train);
            else if (trains.IsManualDriving(lineId, train)) trains.EndManualDrive();
        }

        public override void UpdateManual(float dt, Camera viewCamera)
        {
            if (IsManual) trains.UpdateManualInput(dt);
        }

        public override bool Board()
        {
            if (!TryGetLine(out var line) || trains.paths == null) return false;
            // The train may have left the loaded area while the panel stayed open, so load the route around it before sampling its pose.
            var step = line.motion.Steps[Locate(line, out _, out _)];
            if (trains.paths.TryGetPathPolyline(step.path_id, out var points, false) && points.Count > 1)
            {
                var path = new VehiclePolyline(points);
                path.Sample(path.Length * (step.from_fraction + step.to_fraction) * .5f, true, out var near, out _);
                trains.RefreshGeometry(near);
            }
            return trains.Watch(lineId, train);
        }

        public override void Leave() { if (trains != null) trains.StopDrive(); }

        public override bool TryGetPose(out Vector3 position, out Quaternion rotation)
        {
            position = default; rotation = Quaternion.identity;
            if (trains == null || trains.DrivenLineId != lineId) return false;
            position = trains.DrivePosition;
            rotation = Quaternion.LookRotation(trains.DriveDirection, Vector3.up);
            return true;
        }

        public override GameObject Body => trains.DriveBody;
        public override string Cabin => TryGetLine(out var line) ? line.type.ToString() : null;
        public override bool TryGetEye(RideView view, out Vector3 eye) => TryGetEyeOutside(trains.DriveBody, view, out eye);

        /// <summary>Step on the circuit clock, whether the train is standing at that step's stop, and circuits completed since the clock started.</summary>
        private int Locate(Line line, out bool stopped, out int lap)
        {
            int count = Trains(line);
            double headway = Headway(line, count), cycle = headway * count, time = trains.TrainTime(line, train, headway);
            lap = (int)Math.Floor(time / cycle);
            return line.motion.AtTime(line.motion.Schedule(time, cycle), out _, out stopped);
        }

        /// <summary>
        /// People (tonnes for freight) on board and the train's capacity. Passengers change while the train stands at a stop, so a standing
        /// train already carries the load of the next section. False before the section's crowding is known.
        /// </summary>
        private bool TryGetLoad(Line line, out int load, out int capacity, out int lap)
        {
            load = capacity = 0;
            int journey = line.motion.JourneyIndices[Locate(line, out bool stopped, out lap)];
            int section = line.data.journeys[(journey + (stopped ? 1 : 0)) % line.data.journeys.Count].transport_path_id;
            var master = VehicleModelConfig.GetTransitMaster(line.data.path_variant);
            // A freight train includes one locomotive, which carries nothing.
            int cars = Math.Max(1, line.data.cars_per_train) - (master?.freight == true ? 1 : 0);
            if (master?.vehicle_capacity == null || cars <= 0 || CityDataCache.Instance == null || !CityDataCache.Instance.TryGetPath(section, out var path)) return false;
            capacity = Mathf.RoundToInt(cars * master.vehicle_capacity.Value);
            load = RunLoad(path.utilization * capacity, capacity, lineId, train, lap, section);
            return true;
        }

        public override void GetCrowding(out float crowding, out int seed)
        {
            crowding = 0; seed = 0;
            if (!TryGetLine(out var line) || !TryGetLoad(line, out int load, out int capacity, out int lap) || capacity <= 0) return;
            crowding = load / (float)capacity;
            seed = unchecked((lineId * 397 + train) * 397 + lap);
        }

        public override void Describe(Dictionary<string, object> state)
        {
            state["kind"] = "transit";
            state["line_id"] = lineId;
            if (!TryGetLine(out var line)) return;
            int journey = line.motion.JourneyIndices[Locate(line, out bool stopped, out _)];
            var journeys = line.data.journeys;
            bool known = TryGetLoad(line, out int load, out int capacity, out _);
            state["load"] = known ? load : null;
            state["capacity"] = known ? capacity : null;
            state["stopped"] = stopped;
            state["next_stop_id"] = journeys[journey].to_stop_id;
            state["terminal_stop_id"] = null;
            // The terminal is the next stop where the train reverses. While standing at a stop, look past that stop's own reversal.
            for (int i = stopped ? 2 : 1; i <= journeys.Count + 1; i++)
            {
                var next = journeys[(journey + i) % journeys.Count];
                if (!next.turnback) continue;
                state["terminal_stop_id"] = next.from_stop_id;
                break;
            }
        }
    }
}
