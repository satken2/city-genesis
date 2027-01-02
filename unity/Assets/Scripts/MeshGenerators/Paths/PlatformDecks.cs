using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// Platform surfaces of one drawn path, published by its generator for cameras on foot (<see cref="CameraController"/>) and for the signs on them
/// (<see cref="PlatformSigns"/>). Platforms have no collider of their own: the picking strip of the track runs below their surface. The decks live and
/// die with the path's objects, so a path that is not drawn has none.
/// </summary>
public sealed class PlatformDecks : MonoBehaviour
{
    private const float EdgeInset = .3f;      // Half a body, so the camera never cuts into a train passing along the edge.
    private const float EndSlack = .5f;       // Platforms continuing from one path to the next may leave a small gap.

    /// <summary>
    /// A board whose two faces are painted with city data. The pose is its center, and the size is along its axes. The faces look along X when sideways,
    /// otherwise along Z.
    /// </summary>
    public readonly struct Sign
    {
        public readonly string face;
        public readonly Vector3 center, size;
        public readonly Quaternion rotation;
        public readonly bool sideways;

        public Sign(string face, Vector3 center, Quaternion rotation, Vector3 size, bool sideways)
        {
            this.face = face;
            this.center = center;
            this.rotation = rotation;
            this.size = size;
            this.sideways = sideways;
        }

        /// <summary>A board given as a marker of a model. Its faces are across its thinner side.</summary>
        public Sign(string face, Vector3 center, Quaternion rotation, Vector3 size) : this(face, center, rotation, size, size.x < size.z) { }
    }

    /// <summary>One continuous platform surface around its center line. Every array has one entry per point of that line.</summary>
    public sealed class Deck
    {
        public int path;
        public Vector3[] middle;              // On the surface.
        public Vector3[] across;              // Horizontal unit vectors.
        public float[] half;                  // Half the width.
        public readonly List<Sign> signs = new();

        /// <summary>
        /// Nearest point a person can stand on. outside is how far p lies beyond the walkable width and beyond the ends, and along the direction of
        /// the platform there.
        /// </summary>
        public Vector3 Nearest(Vector3 p, out float outside, out float beyond, out Vector3 along)
        {
            Vector3 best = middle[0];
            float nearest = float.PositiveInfinity;
            outside = beyond = 0f;
            along = Vector3.forward;
            for (int i = 1; i < middle.Length; i++)
            {
                Vector3 a = middle[i - 1], d = middle[i] - a;
                float length = d.x * d.x + d.z * d.z;
                if (length < 1e-6f) continue;
                float t = Mathf.Clamp01(((p.x - a.x) * d.x + (p.z - a.z) * d.z) / length);
                Vector3 center = a + d * t, side = Vector3.Lerp(across[i - 1], across[i], t).normalized;
                float reach = Mathf.Max(0f, Mathf.Lerp(half[i - 1], half[i], t) - EdgeInset);
                float lateral = (p.x - center.x) * side.x + (p.z - center.z) * side.z;
                Vector3 point = center + side * Mathf.Clamp(lateral, -reach, reach);
                float distance = Utils.XZDistanceSquared(p, point);
                if (distance >= nearest) continue;
                nearest = distance;
                best = point;
                along = new Vector3(d.x, 0f, d.z).normalized;
                outside = Mathf.Max(0f, Mathf.Abs(lateral) - reach);
                beyond = Mathf.Abs((p.x - center.x) * along.x + (p.z - center.z) * along.z);
            }
            return best;
        }
    }

    private static readonly List<PlatformDecks> shown = new();
    private readonly List<Deck> decks = new();

    private void OnEnable() => shown.Add(this);
    private void OnDisable() => shown.Remove(this);

    /// <summary>
    /// Publish a deck given by its center line, called while generating. Null for previews and unfinished paths, which have nothing to stand on.
    /// </summary>
    public static Deck Add(GameObject container, PathSummary path, Vector3[] middle, Vector3[] across, float[] half)
    {
        if (!PathDrawContext.BatchedDrawing || path.status != Constants.STATUS_ACTIVE || middle.Length < 2) return null;
        if (!container.TryGetComponent(out PlatformDecks owner)) owner = container.AddComponent<PlatformDecks>();
        var deck = new Deck { path = path.path_id, middle = middle, across = across, half = half };
        owner.decks.Add(deck);
        return deck;
    }

    /// <summary>Publish a furnished platform face, whose surface lies above the track's rendering points.</summary>
    public static Deck Add(GameObject container, PathSummary path, PlatformFace face, float surface)
    {
        int count = face.End - face.Start + 1;
        var middle = new Vector3[count];
        var across = new Vector3[count];
        var half = new float[count];
        for (int i = 0; i < count; i++)
        {
            across[i] = face.RightDir[face.Start + i];
            middle[i] = face.Points[face.Start + i] + across[i] * ((face.Near[i] + face.Far[i]) * .5f) + Vector3.up * surface;
            half[i] = Mathf.Abs(face.Far[i] - face.Near[i]) * .5f;
        }
        return Add(container, path, middle, across, half);
    }

    public static IEnumerable<Deck> All()
    {
        foreach (var owner in shown)
            foreach (var deck in owner.decks) yield return deck;
    }

    public static bool IsShown(int path)
    {
        foreach (var deck in All()) if (deck.path == path) return true;
        return false;
    }

    /// <summary>The highest platform surface under someone, at most above over and below under their feet.</summary>
    public static bool TryStand(Vector3 feet, float above, float below, out Deck deck, out float surface, out Vector3 along)
    {
        deck = null;
        surface = float.NegativeInfinity;
        along = default;
        foreach (var candidate in All())
        {
            Vector3 point = candidate.Nearest(feet, out float outside, out float beyond, out Vector3 direction);
            if (outside > 1e-3f || beyond > EndSlack || point.y > feet.y + above || point.y < feet.y - below || point.y <= surface) continue;
            deck = candidate;
            surface = point.y;
            along = direction;
        }
        return deck != null;
    }

    /// <summary>The place to stand on a platform nearest to a point, within radius of it.</summary>
    public static bool TryNearest(Vector3 from, float radius, out Deck deck, out Vector3 point)
    {
        deck = null;
        point = default;
        float nearest = radius;
        foreach (var candidate in All())
        {
            Vector3 place = candidate.Nearest(from, out _, out _, out _);
            float distance = Vector3.Distance(from, place);
            if (distance > nearest) continue;
            nearest = distance;
            deck = candidate;
            point = place;
        }
        return deck != null;
    }
}
