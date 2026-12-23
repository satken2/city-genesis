using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// People riding in a cabin model. They only change at stops, so the road pedestrian models (Models/Props/pedestrian_{n}) are posed on the CPU from
/// the joint data the Pedestrian shader walks them with, and merged into one mesh that moves with the cabin and takes its lighting.
/// Places come from the cabin model's empties: cabin_sit (floor under the hips), cabin_hold (lower end of a strap to hold), cabin_stand (feet).
/// </summary>
internal sealed class CabinPassengers
{
    private const int MaxModels = 16;
    private const float HoldReach = .42f;      // Horizontal distance from the shoulders to the strap being held [m].

    private enum Kind { Sit, Hold, Stand }

    private readonly struct Place
    {
        public readonly Kind Kind;
        public readonly Vector3 Position;
        public readonly bool Forward;
        public Place(Kind kind, Vector3 position, bool forward) { Kind = kind; Position = position; Forward = forward; }
    }

    /// <summary>Joint angles of one limb from base to tip (rad), positive swinging the part below forward, as in the shader.</summary>
    private struct Limb { public float Base, Middle; }

    /// <summary>One pedestrian model with its joint data in model space (+Y up, +Z forward).</summary>
    private sealed class Figure
    {
        public readonly List<(Material material, int[] triangles)> Parts = new();
        public Vector3[] Positions, Normals;
        public readonly List<Vector2> BaseJoint = new(), LowerJoints = new(), Weights = new(), TipLimb = new();
        public float Hip, Knee, Shoulder, Elbow, Palm;
        public float ArmSide;    // Lateral position of the arm that holds a strap.
    }

    private readonly GameObject root;
    private readonly Mesh mesh = new() { name = "CabinPassengers", indexFormat = IndexFormat.UInt32 };
    private readonly List<Place> places = new();
    private readonly List<Figure> figures = new();
    private readonly float floor;
    private int shownCount = -1, shownSeed;

    public CabinPassengers(Transform cabin)
    {
        foreach (var node in cabin.GetComponentsInChildren<Transform>(true))
        {
            Kind? kind = node.name.StartsWith("cabin_sit") ? Kind.Sit : node.name.StartsWith("cabin_hold") ? Kind.Hold
                : node.name.StartsWith("cabin_stand") ? Kind.Stand : null;
            if (kind.HasValue) places.Add(new Place(kind.Value, cabin.InverseTransformPoint(node.position), node.name.StartsWith("cabin_sit_forward")));
        }
        foreach (var place in places) if (place.Kind != Kind.Hold) { floor = place.Position.y; break; }
        root = new GameObject("Passengers", typeof(MeshFilter), typeof(MeshRenderer));
        root.transform.SetParent(cabin, false);
        root.GetComponent<MeshFilter>().sharedMesh = mesh;
        root.GetComponent<MeshRenderer>().renderingLayerMask = InteriorMode.InteriorLightLayer;
    }

    public void Dispose() => Object.Destroy(mesh);

    /// <summary>Fill the share of places given by the crowding (0-1), seats first. The same seed keeps everyone in place, so a change only adds or removes some.</summary>
    public void Show(float crowding, int seed)
    {
        int count = GraphicsConfig.Pedestrians ? Mathf.RoundToInt(Mathf.Clamp01(crowding) * places.Count) : 0;
        if (count == shownCount && seed == shownSeed) return;
        shownCount = count; shownSeed = seed;
        mesh.Clear();
        if (count == 0 || !LoadFigures()) return;

        var random = new System.Random(seed);
        var order = new List<(float rank, int variant, float turn, Place place)>();
        foreach (var place in places)
            order.Add(((float)random.NextDouble() + (place.Kind == Kind.Sit ? 0 : 1), random.Next(), (float)random.NextDouble() * 360f, place));
        order.Sort((a, b) => a.rank.CompareTo(b.rank));

        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var parts = new Dictionary<string, (Material material, List<int> triangles)>();
        for (int i = 0; i < count; i++)
            AddPerson(figures[order[i].variant % figures.Count], order[i].place, order[i].turn, positions, normals, parts);

        mesh.SetVertices(positions);
        mesh.SetNormals(normals);
        mesh.subMeshCount = parts.Count;
        var materials = new Material[parts.Count];
        int submesh = 0;
        foreach (var part in parts.Values)
        {
            materials[submesh] = part.material;
            mesh.SetTriangles(part.triangles, submesh++, false);
        }
        mesh.RecalculateBounds();
        root.GetComponent<MeshRenderer>().sharedMaterials = materials;
    }

    private void AddPerson(Figure figure, Place place, float turn, List<Vector3> positions, List<Vector3> normals,
        Dictionary<string, (Material material, List<int> triangles)> parts)
    {
        float side = Mathf.Sign(place.Position.x);
        var rotation = place.Kind switch
        {
            Kind.Stand => Quaternion.Euler(0, turn, 0),
            Kind.Hold => Quaternion.LookRotation(Vector3.right * side),
            Kind.Sit when place.Forward => Quaternion.identity,
            _ => Quaternion.LookRotation(Vector3.left * side)
        };
        Limb leg = default, arm = new() { Base = .06f, Middle = .2f }, holding = arm;
        Vector3 feet = place.Position;
        if (place.Kind == Kind.Sit)
        {
            // Thighs level and shins upright: the hips come down to knee height.
            leg = new Limb { Base = Mathf.PI / 2, Middle = -Mathf.PI / 2 };
            arm = holding = new Limb { Base = .3f, Middle = .95f };
            feet.y -= figure.Hip - figure.Knee;
        }
        else if (place.Kind == Kind.Hold)
        {
            holding = Reach(figure, place.Position.y - floor);
            feet -= rotation * new Vector3(figure.ArmSide, 0, HoldReach);
            feet.y = floor;
        }

        int first = positions.Count;
        for (int i = 0; i < figure.Positions.Length; i++)
        {
            float kind = figure.TipLimb[i].y;
            Limb limb = Mathf.Abs(kind) < .5f ? default : Mathf.Abs(kind) < 1.5f ? leg : kind > 0 ? holding : arm;
            float upper = limb.Base * figure.Weights[i].x, lower = limb.Middle * figure.Weights[i].y, axis = figure.BaseJoint[i].y;
            Vector3 p = Swing(figure.Positions[i], figure.LowerJoints[i].x, axis, lower);
            p = Swing(p, figure.BaseJoint[i].x, axis, upper);
            positions.Add(feet + rotation * p);
            normals.Add(rotation * Swing(figure.Normals[i], 0, 0, upper + lower));
        }
        foreach (var (material, triangles) in figure.Parts)
        {
            if (!parts.TryGetValue(material.name, out var part)) parts[material.name] = part = (material, new List<int>());
            foreach (int index in triangles) part.triangles.Add(first + index);
        }
    }

    /// <summary>Shoulder and elbow angles putting the palm at a height above the floor, HoldReach in front of the shoulder, with the elbow below.</summary>
    private static Limb Reach(Figure figure, float height)
    {
        float upper = figure.Shoulder - figure.Elbow, fore = figure.Elbow - figure.Palm, rise = height - figure.Shoulder;
        float distance = Mathf.Clamp(Mathf.Sqrt(HoldReach * HoldReach + rise * rise), Mathf.Abs(upper - fore) + .001f, (upper + fore) * .999f);
        float toHand = Mathf.Atan2(HoldReach, -rise);
        float shoulder = Mathf.Acos(Mathf.Clamp((upper * upper + distance * distance - fore * fore) / (2 * upper * distance), -1, 1));
        float elbow = Mathf.Acos(Mathf.Clamp((upper * upper + fore * fore - distance * distance) / (2 * upper * fore), -1, 1));
        return new Limb { Base = toHand - shoulder, Middle = Mathf.PI - elbow };
    }

    /// <summary>Rotate around the X axis through (height, axis), positive moving points below it forward. Matches Swing in the Pedestrian shader.</summary>
    private static Vector3 Swing(Vector3 p, float height, float axis, float angle)
    {
        float s = Mathf.Sin(angle), c = Mathf.Cos(angle), y = p.y - height, z = p.z - axis;
        return new Vector3(p.x, height + y * c + z * s, axis + z * c - y * s);
    }

    private bool LoadFigures()
    {
        for (int i = figures.Count; figures.Count == i && i < MaxModels; i++)
        {
            var prefab = ModelManager.Instance != null ? ModelManager.Instance.GetModel($"Models/Props/pedestrian_{i}", true) : null;
            var filter = prefab != null ? prefab.GetComponentInChildren<MeshFilter>(true) : null;
            if (filter != null && filter.sharedMesh != null && filter.sharedMesh.isReadable) figures.Add(ReadFigure(prefab.transform, filter));
        }
        return figures.Count > 0;
    }

    private static Figure ReadFigure(Transform prefab, MeshFilter filter)
    {
        var source = filter.sharedMesh;
        var local = prefab.worldToLocalMatrix * filter.transform.localToWorldMatrix;
        var figure = new Figure { Positions = source.vertices, Normals = source.normals };
        for (int i = 0; i < figure.Positions.Length; i++)
        {
            figure.Positions[i] = local.MultiplyPoint3x4(figure.Positions[i]);
            figure.Normals[i] = local.MultiplyVector(figure.Normals[i]).normalized;
        }
        source.GetUVs(0, figure.BaseJoint); source.GetUVs(1, figure.LowerJoints); source.GetUVs(2, figure.Weights); source.GetUVs(3, figure.TipLimb);
        var materials = filter.GetComponent<MeshRenderer>().sharedMaterials;
        for (int i = 0; i < source.subMeshCount && i < materials.Length; i++)
            if (materials[i] != null) figure.Parts.Add((materials[i], source.GetTriangles(i)));

        float left = float.PositiveInfinity, right = float.NegativeInfinity, tip = float.PositiveInfinity;
        for (int i = 0; i < figure.TipLimb.Count; i++)
        {
            float kind = figure.TipLimb[i].y;
            if (Mathf.Abs(kind) is > .5f and < 1.5f) { figure.Hip = figure.BaseJoint[i].x; figure.Knee = figure.LowerJoints[i].x; }
            else if (kind > 1.5f)
            {
                figure.Shoulder = figure.BaseJoint[i].x; figure.Elbow = figure.LowerJoints[i].x;
                left = Mathf.Min(left, figure.Positions[i].x); right = Mathf.Max(right, figure.Positions[i].x);
                tip = Mathf.Min(tip, figure.Positions[i].y);
            }
        }
        if (right >= left) { figure.ArmSide = (left + right) * .5f; figure.Palm = tip + .06f; }
        return figure;
    }
}
