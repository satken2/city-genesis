using System;
using UnityEngine;

/// <summary>路面と標識板で字形を共有する。文字単位のオブジェクトを作らず、各面の塗装にまとめる。</summary>
internal static class RunwayLettering
{
    // 地図の北(+Z)を36とし、敷設を逆にしても同じ端に同じ番号を置く。
    internal static string Number(Vector3 heading)
    {
        int n = Mathf.FloorToInt(Mathf.Atan2(heading.x, heading.z) * Mathf.Rad2Deg / 10f + .5f);
        return ((n + 35) % 36 + 1).ToString("D2");
    }

    // 左下を原点とする6×10の筆順。折れ線を切る位置は別の列に分ける。
    static readonly (int x, int y)[][][] glyphs =
    {
        new[] { new[] { (1,2),(1,8),(2,9),(4,9),(5,8),(5,2),(4,1),(2,1),(1,2) } },
        new[] { new[] { (1,7),(3,9),(3,1) }, new[] { (1,1),(5,1) } },
        new[] { new[] { (1,8),(2,9),(4,9),(5,8),(5,6),(1,3),(1,1),(5,1) } },
        new[] { new[] { (1,9),(5,9),(3,5),(4,5),(5,4),(5,2),(4,1),(2,1),(1,2) } },
        new[] { new[] { (4,1),(4,9),(1,4),(5,4) } },
        new[] { new[] { (5,9),(1,9),(1,5),(4,5),(5,4),(5,2),(4,1),(2,1),(1,2) } },
        new[] { new[] { (5,9),(3,9),(1,6),(1,2),(2,1),(4,1),(5,2),(5,4),(4,5),(1,5) } },
        new[] { new[] { (1,9),(5,9),(2,1) } },
        new[] { new[] { (2,5),(1,6),(1,8),(2,9),(4,9),(5,8),(5,6),(4,5),(2,5),(1,4),(1,2),(2,1),(4,1),(5,2),(5,4),(4,5) } },
        new[] { new[] { (1,1),(3,1),(5,4),(5,8),(4,9),(2,9),(1,8),(1,6),(2,5),(5,5) } },
        new[] { new[] { (1,1),(3,9),(5,1) }, new[] { (2,4),(4,4) } },
        new[] { new[] { (1,5),(5,5) } },
        new[] { new[] { (4,8),(1,5),(4,2) }, new[] { (1,5),(5,5) } },
        new[] { new[] { (2,8),(5,5),(2,2) }, new[] { (1,5),(5,5) } },
    };

    internal static void Write(string text, Func<float, float, Vector3> point, Action<Vector3, Vector3, Vector3, Vector3> face)
    {
        for (int i = 0; i < text.Length; i++)
        {
            int index = "0123456789A-<>".IndexOf(text[i]);
            if (index < 0) continue;
            Vector3 Map(Vector2 p) => point((7 * i + p.x) / (7 * text.Length - 1), p.y / 10f);
            foreach (var stroke in glyphs[index])
            {
                Vector2 At(int k) => new(stroke[k].x, stroke[k].y);
                // 折れ線の外側の角で筆の縁が交わる長さだけ伸ばす。鋭角の先端は字枠内に収める。
                float Join(int k)
                {
                    if (k == 0 || k == stroke.Length - 1)
                    {
                        if (stroke[0] != stroke[^1]) return .75f;
                        k = 0;
                    }
                    Vector2 incoming = At(k) - At(k > 0 ? k - 1 : stroke.Length - 2);
                    Vector2 outgoing = At(k + 1) - At(k);
                    float dot = Vector2.Dot(incoming.normalized, outgoing.normalized);
                    return Mathf.Sqrt((1 - Mathf.Abs(dot)) / (1 + Mathf.Abs(dot)));
                }
                for (int j = 1; j < stroke.Length; j++)
                {
                    var a = At(j - 1);
                    var b = At(j);
                    Vector2 d = (b - a).normalized * .64f;
                    Vector2 r = new(d.y, -d.x);
                    a -= d * Join(j - 1);
                    b += d * Join(j);
                    face(Map(a - r), Map(b - r), Map(b + r), Map(a + r));
                }
            }
        }
    }
}
