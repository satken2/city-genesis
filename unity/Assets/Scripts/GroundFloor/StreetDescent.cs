using UnityEngine;

/// <summary>A camera without roll: yaw is clockwise from +Z and pitch is positive looking down, in degrees.</summary>
public readonly struct CameraPose
{
    public readonly Vector3 position;
    public readonly float yaw, pitch;

    public CameraPose(Vector3 position, float yaw, float pitch)
    {
        this.position = position;
        this.yaw = yaw;
        this.pitch = pitch;
    }
}

/// <summary>
/// The way the camera moves between the overhead view and the eyes of someone standing in the street.
/// Going down has two parts: a swing around the chosen place that lowers the camera and turns it level, which the wheel moves back and forth,
/// and a drop to the ground. Coming up is a single move.
/// </summary>
public sealed class StreetDescent
{
    private const float FocusAhead = 3f;                          // The swing centers on what will be in front of the eyes.
    private const float SwingCloser = .6f, SwingLower = .5f;      // Distance and elevation left at the end of the swing.
    private const float SwingLowest = 20f;                        // Elevation (degrees) the swing does not go below.
    private const float SwingTurn = .35f;                         // Share of the turn toward the final heading made in the swing.

    public readonly CameraPose start, landing;
    private readonly Vector3 focus;
    private readonly float distance, elevation, lowElevation, azimuth, endAzimuth;

    /// <param name="eye">Where the eyes will be.</param>
    /// <param name="heading">Direction they will look (yaw).</param>
    public StreetDescent(CameraPose start, Vector3 eye, float heading)
    {
        this.start = start;
        landing = new CameraPose(eye, heading, 0f);
        focus = eye + Direction(heading, 0f) * FocusAhead;
        Vector3 offset = start.position - focus;
        distance = offset.magnitude;
        elevation = Mathf.Asin(Mathf.Clamp(offset.y / Mathf.Max(.01f, distance), -1f, 1f)) * Mathf.Rad2Deg;
        lowElevation = Mathf.Min(elevation, Mathf.Max(SwingLowest, elevation * SwingLower));
        // Directly above, only the view itself tells which way is behind.
        azimuth = offset.x * offset.x + offset.z * offset.z < 1e-4f ? start.yaw + 180f : Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
        endAzimuth = Mathf.LerpAngle(azimuth, heading + 180f, SwingTurn);
    }

    /// <summary>Unit vector of a view.</summary>
    public static Vector3 Direction(float yaw, float pitch)
    {
        float y = yaw * Mathf.Deg2Rad, p = pitch * Mathf.Deg2Rad;
        return new Vector3(Mathf.Sin(y) * Mathf.Cos(p), -Mathf.Sin(p), Mathf.Cos(y) * Mathf.Cos(p));
    }

    /// <param name="t">0 at the overhead view, 1 at the end of the swing.</param>
    public CameraPose Swing(float t)
    {
        t = Mathf.SmoothStep(0f, 1f, t);
        Vector3 away = -Direction(Mathf.LerpAngle(azimuth, endAzimuth, t) + 180f, Mathf.Lerp(elevation, lowElevation, t));
        Vector3 position = focus + away * (distance * Mathf.Lerp(1f, SwingCloser, t));
        Vector3 look = (focus - position).normalized;
        float yaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg, pitch = -Mathf.Asin(Mathf.Clamp(look.y, -1f, 1f)) * Mathf.Rad2Deg;
        return new CameraPose(position, Mathf.LerpAngle(start.yaw, yaw, t), Mathf.Lerp(start.pitch, pitch, t));
    }

    /// <summary>
    /// Between a high and a low pose. Most of the horizontal way is made while high, so that the camera passes over the surrounding buildings
    /// rather than through them.
    /// </summary>
    /// <param name="t">0 at the high pose, 1 at the low one.</param>
    public static CameraPose Between(CameraPose high, CameraPose low, float t)
    {
        float across = 1f - (1f - t) * (1f - t) * (1f - t), down = t * t * (3f - 2f * t), turn = Mathf.SmoothStep(0f, 1f, t);
        return new CameraPose(
            new Vector3(Mathf.Lerp(high.position.x, low.position.x, across), Mathf.Lerp(high.position.y, low.position.y, down),
                Mathf.Lerp(high.position.z, low.position.z, across)),
            Mathf.LerpAngle(high.yaw, low.yaw, turn), Mathf.Lerp(high.pitch, low.pitch, turn));
    }
}
