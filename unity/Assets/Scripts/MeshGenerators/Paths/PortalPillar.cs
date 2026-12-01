using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Piers assembled from independent posts and a beam where an ordinary pier would stand in a roadway/track.
/// The beam model the variant has decides the shape:
///   pillar_crossbeam — portal: posts on both sides carry a beam that replaces the cap.
///   pillar_arm — ㄱ shape: one post beside the path carries an arm over the cap, and the cap hangs from the arm.
/// Only ground-contact posts need interference tests; beams and arms may span above passage space.
/// </summary>
public sealed class PortalPillar
{
    // Rendering limit. Avoid unlimited beams across intersections or wide passage bands.
    public const float MaxSpan = 40f;
    // Arm length from the pier position to the post's outer edge. Reaches the shoulder of a 6-lane motorway crossed at a right angle.
    public const float MaxArm = 12f;
    private readonly GameObject legPrefab, beamPrefab;
    private readonly Bounds legBounds, beamBounds;
    private readonly float pathHalfWidth;

    /// <summary>ㄱ shape: the cap stays in place and hangs from the arm instead of being replaced.</summary>
    public bool HangsCap { get; }

    private PortalPillar(GameObject leg, GameObject beam, Bounds legBox, Bounds beamBox, bool hangsCap, float pathHalfWidth)
    {
        legPrefab = leg;
        beamPrefab = beam;
        legBounds = legBox;
        beamBounds = beamBox;
        HangsCap = hangsCap;
        this.pathHalfWidth = pathHalfWidth;
    }

    public static PortalPillar Load(string variantBase, string typeBase, float pathWidth)
    {
        var models = ModelManager.Instance;
        if (models == null) return null;
        GameObject Find(string part) => models.GetModel(variantBase + "/" + part, suppressWarning: true)
            ?? models.GetModel(typeBase + "/" + part, suppressWarning: true);
        var leg = Find("pillar_leg");
        var arm = Find("pillar_arm");
        var beam = arm ?? Find("pillar_crossbeam");
        var legBox = PillarClearance.GetPrefabBounds(leg);
        var beamBox = PillarClearance.GetPrefabBounds(beam);
        if (!legBox.HasValue || !beamBox.HasValue || legBox.Value.size.y <= 0f || beamBox.Value.size.x <= 0f) return null;
        return new PortalPillar(leg, beam, legBox.Value, beamBox.Value, arm != null, pathWidth * 0.5f);
    }

    /// <summary>supportTop/supportBottom are the top and bottom heights of the cap the ordinary pier would carry.</summary>
    public bool TryPlace(GameObject container, Vector3 position, Quaternion rotation, float supportTop, float supportBottom,
        float supportHalfWidth, List<PillarClearance.Corridor> obstacles)
    {
        Vector3 legScale = legPrefab.transform.localScale;
        float beamHeight = beamBounds.size.y * beamPrefab.transform.localScale.y;
        // The portal beam takes the cap's top height; the arm rests on the cap's top so the path passes beneath it.
        float beamTop = HangsCap ? supportTop + beamHeight : supportTop;
        float legTop = beamTop - beamHeight;
        float ground = Utils.GetGroundHeight(position);
        if (legTop - ground <= 0.1f) return false;
        // A cap reaching the ground is itself in the passage space, so hanging it does not help.
        if (HangsCap && supportBottom - ground <= 0.1f) return false;
        float halfLegWidth = legBounds.extents.x * legScale.x;
        // Final interference tests also use rotated world-bounds circumcircles, matching post-clearance approximation.
        var horizontalBounds = Utils.TransformBounds(legBounds, Matrix4x4.TRS(Vector3.zero, rotation,
            new Vector3(legScale.x, 1f, legScale.z)));
        float legRadius = new Vector2(horizontalBounds.extents.x, horizontalBounds.extents.z).magnitude;
        Vector3 right = rotation * Vector3.right;
        // The ㄱ post rises past the path itself (cabins hanging from a ropeway), so it stands outside the path width and the cap.
        float minimumHalfSpan = HangsCap
            ? Mathf.Max(pathHalfWidth, supportHalfWidth) + halfLegWidth
            : Mathf.Max(halfLegWidth, supportHalfWidth - halfLegWidth);
        PillarClearance.FindPortalOffsets(position, right, ground, legTop, legRadius,
            minimumHalfSpan, obstacles, out float left, out float rightOffset);

        if (HangsCap)
        {
            // Try the side with the shorter arm first.
            float near = -left < rightOffset ? left : rightOffset;
            float far = near == left ? rightOffset : left;
            return TryPlaceArm(container, position, rotation, right, beamTop, supportBottom, halfLegWidth, near, obstacles)
                || TryPlaceArm(container, position, rotation, right, beamTop, supportBottom, halfLegWidth, far, obstacles);
        }

        if (rightOffset - left + 2f * halfLegWidth > MaxSpan) return false;
        if (!TryLeg(position + right * left, legTop, rotation, obstacles, out Vector3 leftPosition, out Vector3 leftScale)
            || !TryLeg(position + right * rightOffset, legTop, rotation, obstacles, out Vector3 rightPosition, out Vector3 rightScale)) return false;
        PlaceBeam(container, position, rotation, right, beamTop, left, rightOffset, halfLegWidth);
        InstantiatePart(legPrefab, container, leftPosition, rotation, leftScale);
        InstantiatePart(legPrefab, container, rightPosition, rotation, rightScale);
        return true;
    }

    /// <summary>The arm spans from the pier position to the post; a short post under the arm carries the cap down to its bottom.</summary>
    private bool TryPlaceArm(GameObject container, Vector3 position, Quaternion rotation, Vector3 right, float beamTop,
        float supportBottom, float halfLegWidth, float offset, List<PillarClearance.Corridor> obstacles)
    {
        if (Mathf.Abs(offset) + halfLegWidth > MaxArm) return false;
        float legTop = beamTop - beamBounds.size.y * beamPrefab.transform.localScale.y;
        if (!TryLeg(position + right * offset, legTop, rotation, obstacles, out Vector3 legPosition, out Vector3 legScale)) return false;
        PlaceBeam(container, position, rotation, right, beamTop, Mathf.Min(0f, offset), Mathf.Max(0f, offset), halfLegWidth);
        InstantiatePart(legPrefab, container, legPosition, rotation, legScale);
        LegTransform(position, legTop, supportBottom, rotation, out Vector3 hangerPosition, out Vector3 hangerScale);
        InstantiatePart(legPrefab, container, hangerPosition, rotation, hangerScale);
        return true;
    }

    /// <summary>Stretch the beam across the outer edges of posts centered at left/rightOffset; thickness and depth stay fixed.</summary>
    private void PlaceBeam(GameObject container, Vector3 position, Quaternion rotation, Vector3 right, float top,
        float left, float rightOffset, float halfLegWidth)
    {
        Vector3 scale = beamPrefab.transform.localScale;
        scale.x = (rightOffset - left + 2f * halfLegWidth) / beamBounds.size.x;
        Vector3 beamPosition = position + right * ((left + rightOffset) * 0.5f);
        beamPosition.y = top - beamBounds.max.y * scale.y;
        // Align beam center with midpoint between posts even for models with lateral pivot offsets.
        beamPosition -= rotation * new Vector3(beamBounds.center.x * scale.x, 0f, beamBounds.center.z * scale.z);
        InstantiatePart(beamPrefab, container, beamPosition, rotation, scale);
    }

    private bool TryLeg(Vector3 center, float top, Quaternion rotation, List<PillarClearance.Corridor> obstacles,
        out Vector3 position, out Vector3 scale)
    {
        float bottom = Utils.GetGroundHeight(center);
        LegTransform(center, top, bottom, rotation, out position, out scale);
        if (top - bottom <= 0.1f) return false;
        return !PillarClearance.Intersects(Utils.TransformBounds(legBounds,
            Matrix4x4.TRS(position, rotation, scale)), obstacles);
    }

    /// <summary>Stretch the post vertically between top and bottom; the cross section stays fixed.</summary>
    private void LegTransform(Vector3 center, float top, float bottom, Quaternion rotation, out Vector3 position, out Vector3 scale)
    {
        scale = legPrefab.transform.localScale;
        scale.y = Mathf.Max(0.001f, top - bottom) / legBounds.size.y;
        position = center;
        position.y = top - legBounds.max.y * scale.y;
        position -= rotation * new Vector3(legBounds.center.x * scale.x, 0f, legBounds.center.z * scale.z);
    }

    private static void InstantiatePart(GameObject prefab, GameObject container, Vector3 position, Quaternion rotation, Vector3 scale)
    {
        var part = Object.Instantiate(prefab, container.transform);
        part.transform.position = position;
        part.transform.rotation = rotation;
        part.transform.localScale = scale;
        RoadPath.ApplyRoadMaterials(part);
    }
}
