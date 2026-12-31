using System.Collections.Generic;
using System;
using UnityEngine;

[Serializable]
public class RoadMotionData
{
    public int path_id;
    public float free_seconds, total_seconds, length_m;
    public bool Valid => free_seconds > 0 && total_seconds >= free_seconds && length_m > 0 && !float.IsInfinity(total_seconds) && !float.IsNaN(total_seconds);
    public float MeanSpeed => length_m/total_seconds;
    public float FreeSpeed => length_m/free_seconds;
}
[Serializable]
public class RoadMotionResponse { public List<RoadMotionData> paths; public float active_hours; }

/// <summary>
/// Speed control for ordinary cars. Delays in the core's travel time lower the running speed along the whole road instead of adding stops,
/// and a car that lost time to others runs faster, up to free flow, until it has caught up. Travel times match the core only on average.
/// </summary>
public static class RoadMotionControl
{
    public const float CarLength = 4.5f;   // Standard vehicle length.
    public const float StopMargin = 2f;   // Gap retained to the car ahead when stopped.
    private const float Braking = 3f, Acceleration = 1.5f;   // m/s2
    private const float SlowestCruise = 15f / 3.6f;   // An open road never crawls: beyond this, the core's delay is left unmatched.

    /// <summary>Speed that covers the distance in the remaining time, between the slowest cruise and free flow.</summary>
    public static float CruiseSpeed(float distance,float remainingSeconds,float freeSpeed)
        => remainingSeconds <= 0 ? freeSpeed : Mathf.Clamp(distance/remainingSeconds,Mathf.Min(SlowestCruise,freeSpeed),freeSpeed);
    public static float StoppingDistance(float speed) => speed*speed/(2*Braking);
    /// <summary>Highest speed from which a car can still slow to the given speed over the distance, braking gently.</summary>
    public static float ApproachSpeed(float speed,float distance) => Mathf.Sqrt(speed*speed+2*Acceleration*Mathf.Max(0,distance));
    /// <summary>Seconds to cover a distance from the current speed, picking up speed to at least that of ordinary city driving.</summary>
    public static float TravelTime(float distance,float speed)
    {
        const float City = 8f;
        if (distance <= 0) return 0;
        float gained = Mathf.Max(0,City*City-speed*speed)/(2*Acceleration);
        return distance < gained ? (Mathf.Sqrt(speed*speed+2*Acceleration*distance)-speed)/Acceleration
            : (gained > 0 ? (City-speed)/Acceleration : 0)+(distance-gained)/Mathf.Max(City,speed);
    }
    public static float FollowingSpeed(float desired,float current,float gap,float dt)
    {
        float safe = Mathf.Max(0,gap-StopMargin);
        float stoppingSpeed = Mathf.Sqrt(2*Braking*safe);
        float target = Mathf.Min(desired,stoppingSpeed);
        float next = Mathf.MoveTowards(current,target,(target<current?Braking:Acceleration)*dt);
        return Mathf.Min(next,safe/Mathf.Max(.0001f,dt));
    }
}
