using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// 敷地の始端からの距離と、敷設方向の右への距離を使う。離着陸の向きを逆にしても誘導路の側は変えない。
/// 地上走行と舗装は同じ折れ線をたどり、進入灯と制限空域は同じ離着陸軸を使う。
/// </summary>
internal sealed class RunwayLayout
{
    internal static float Axis(int variant) => variant == Constants.RUNWAY_WITH_TAXIWAY ? -Constants.RUNWAY_AXIS_LEFT_M : 0f;
    internal readonly float Length, Half, Runway, Taxi, Turn;
    internal readonly bool Parallel;
    internal readonly List<Vector2> Spine = new();
    internal readonly List<Vector2> Exit = new();

    internal RunwayLayout(int variant, float width, float length)
    {
        Half = width / 2;
        Length = length;
        Runway = Axis(variant);
        Parallel = variant == Constants.RUNWAY_WITH_TAXIWAY;
        Taxi = Parallel ? Constants.RUNWAY_TAXIWAY_RIGHT_M : Runway;
        if (!Parallel) return;

        // 短い敷設プレビューでは両端が交差しないよう半径を縮め、斜めの出口は直線部分に収まるときだけ作る。
        Turn = Mathf.Min(35f, length * .22f);
        float r = Mathf.Min(30f, Turn);
        Spine.Add(new Vector2(Turn, Runway));
        Arc(Spine, new Vector2(Turn, Taxi), new Vector2(Turn + r, Taxi), r);
        Arc(Spine, new Vector2(length - Turn, Taxi), new Vector2(length - Turn, Taxi - r), r);
        Spine.Add(new Vector2(length - Turn, Runway));
        float start = length * .60f;
        float end = start + (Taxi - Runway) * 1.5f;
        if (end + 50f > length - Turn - r) return;
        Exit.Add(new Vector2(start - 38, Runway));
        Arc(Exit, new Vector2(start, Runway), new Vector2(end, Taxi), 38f);
        Arc(Exit, new Vector2(end, Taxi), new Vector2(end + 38, Taxi), 38f);
    }

    private static void Arc(List<Vector2> points, Vector2 corner, Vector2 next, float radius)
    {
        Vector2 a = corner + (points[^1] - corner).normalized * radius;
        Vector2 b = corner + (next - corner).normalized * radius;
        for (int i = points[^1] == a ? 1 : 0; i <= 10; i++)
        {
            float t = i / 10f;
            points.Add(Vector2.Lerp(Vector2.Lerp(a, corner, t), Vector2.Lerp(corner, b, t), t));
        }
    }

    internal Vector2 Mirror(Vector2 point) => new(Length - point.x, point.y);

    // 舗装メッシュと地表の草の除外に同じ中心線と横断を使う。曲がり角とエプロンへの接続部も揃える。
    internal IEnumerable<IList<Vector2>> Taxiways(List<Gate> gates)
    {
        if (Parallel && Length > Constants.RUNWAY_TAXIWAY_WIDTH_M * 3)
        {
            yield return Spine;
            if (Exit.Count > 0)
            {
                yield return Exit;
                yield return Exit.ConvertAll(Mirror);
            }
        }
        foreach (var gate in gates)
        {
            if (gate.Centre > Length) continue;
            Vector2 end = Boundary(gate);
            // 区画の縁との接触判定で許す隙間まで舗装を延ばす。
            end.y += gate.Side * Constants.RUNWAY_FACE_TOLERANCE;
            yield return new[] { Junction(gate), end };
        }
    }

    internal static Vector2 EdgeOffset(IList<Vector2> axis, int index, float width)
    {
        var d = (axis[Mathf.Min(axis.Count - 1, index + 1)] - axis[Mathf.Max(0, index - 1)]).normalized;
        return new Vector2(-d.y, d.x) * (width * .5f);
    }

    internal readonly struct Gate
    {
        internal readonly int Agent, Side;
        internal readonly float From, To;
        internal float Centre => (From + To) * .5f;
        internal Gate(int agent, int side, float from, float to) => (Agent, Side, From, To) = (agent, side, from, to);
    }

    // 端の丸みより外に面する小区画でも、取付部の中心は誘導路の上に置く。
    internal Vector2 Junction(Gate gate)
    {
        float inset = Turn + Mathf.Min(30f, Turn);
        return new Vector2(Mathf.Clamp(gate.Centre, inset, Length - inset), Taxi);
    }
    internal Vector2 Boundary(Gate gate) => new(gate.Centre, Half * gate.Side);

    internal static bool TryFrame(PathSummary path, out Vector2 a, out Vector2 b)
    {
        a = b = default;
        if (path.start_point == null || path.end_point == null) return false;
        var p = path.GetStartPointList();
        var q = path.GetEndPointList();
        if (p.Count < 2 || q.Count < 2) return false;
        a = new Vector2(p[0], p[^1]);
        b = new Vector2(q[0], q[^1]);
        return (b - a).sqrMagnitude > .01f;
    }

    internal bool Contact(float[][] ring, Vector2 origin, Vector2 axis, int agent, out Gate gate)
    {
        gate = default;
        if (ring == null || ring.Length < 3) return false;
        Vector2 right = new(axis.y, -axis.x);
        Vector2 Local(float[] p)
        {
            Vector2 d = new Vector2(p[0], p[^1]) - origin;
            return new Vector2(Vector2.Dot(d, axis), Vector2.Dot(d, right));
        }
        var spans = new List<(float from, float to)>();
        for (int side = 1; side >= (Parallel ? 1 : -1); side -= 2)
        {
            spans.Clear();
            float low = side * Half - Constants.RUNWAY_FACE_TOLERANCE;
            float high = side * Half + Constants.RUNWAY_FACE_TOLERANCE;
            Vector2 p = Local(ring[^1]);
            foreach (var pt in ring)
            {
                Vector2 q = Local(pt);
                // 斜めの辺は許容帯で切り取ってから、長辺に沿った長さを測る。
                Vector2 a = p, b = q;
                if (a.y > b.y) (a, b) = (b, a);
                if (b.y >= low && a.y <= high)
                {
                    if (a.y < low || b.y > high)
                    {
                        float slope = (b.x - a.x) / (b.y - a.y);
                        a.x += Mathf.Max(0f, low - a.y) * slope;
                        b.x -= Mathf.Max(0f, b.y - high) * slope;
                    }
                    float from = Mathf.Max(0, Mathf.Min(a.x, b.x));
                    float to = Mathf.Min(Length, Mathf.Max(a.x, b.x));
                    if (to > from) spans.Add((from, to));
                }
                p = q;
            }
            // コアの frontage_side と同様に、連続した間口だけをまとめる。接続路は最も広い間口に置く。
            spans.Sort();
            float start = -1, end = -1;
            foreach (var span in spans)
            {
                if (span.from > end + .01f) start = span.from;
                end = Mathf.Max(end, span.to);
                if (end - start >= Constants.RUNWAY_FACE_MIN_LENGTH - .01f && end - start > gate.To - gate.From)
                    gate = new Gate(agent, side, start, end);
            }
        }
        return gate.To > gate.From;
    }
}
