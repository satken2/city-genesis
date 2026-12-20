using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// 滑走路外の進入灯はパスに付随する描画だけの設備。占有形状や選択用の帯には足さない。
/// 架台の据付面を原点、進入機を向くレンズの正面を +Z とし、光点も同じ姿勢から求める。
/// </summary>
internal static class RunwayApproach
{
    private const int First = 60, Last = 900, Spacing = 30, Crossbar = 300;
    internal const int Stations = (Last - First) / Spacing + 1;
    private const float Leg = 1.32f, WingSpacing = 4.5f;

    // 水面の上では点検通路の桁下を空ける。水底は杭の長さだけに使う。
    private static float SupportLevel(Vector3 at)
    {
        float surface = Utils.GetPathSurfaceHeight(at);
        return surface > Utils.GetGroundHeight(at) ? surface + 1f : surface;
    }

    internal static void Attach(GameObject parent, PathSummary path, List<Vector3> centre, RunwayLights lights)
    {
        var parts = new List<InstancedPartRenderer.Instance>();
        string Part(string name) => RoadEquipmentGenerator.Resolve(path, name, out string resource) != null ? resource : null;
        string bar = Part("approach_bar"), side = Part("approach_side");
        string pile = Part("approach_pile"), walk = Part("approach_walk");

        void Place(string resource, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            if (resource == null) return;
            parts.Add(new InstancedPartRenderer.Instance { path = resource, local = Matrix4x4.TRS(position, rotation, scale) });
        }

        void End(Vector3 threshold, Vector3 outward)
        {
            Quaternion face = Quaternion.LookRotation(outward);
            Vector3 right = face * Vector3.right;
            Vector3 previous = threshold;
            bool raised = false;

            // 片側ずつ末端から外へ登録する。連鎖式閃光灯は RunwayLights がこの順を逆にたどる。
            for (int d = First; d <= Last; d += Spacing)
            {
                Vector3 origin = threshold + outward * d;
                int wings = d == Crossbar ? 3 : 0;
                // クロスバーは片側が斜面に掛かっても横一列にそろえる。
                float top = threshold.y;
                for (int i = -wings; i <= wings; i++)
                {
                    Vector3 at = origin + right * (WingSpacing * i);
                    top = Mathf.Max(top, SupportLevel(at));
                    top = Mathf.Max(top, SupportLevel(at - right * Leg));
                    top = Mathf.Max(top, SupportLevel(at + right * Leg));
                }
                origin.y = top + .12f;
                bool elevated = origin.y - Utils.GetGroundHeight(origin) > .8f;
                if (raised || elevated)
                {
                    Vector3 span = origin - previous;
                    Place(walk, (origin + previous) * .5f, Quaternion.LookRotation(span), new Vector3(1, 1, span.magnitude / Spacing));
                }
                previous = origin;
                raised = elevated;

                for (int i = -wings; i <= wings; i++)
                {
                    Vector3 at = origin + right * (WingSpacing * i);
                    Place(i == 0 ? bar : side, at, face, Vector3.one);
                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        Vector3 foot = at + right * (sign * Leg);
                        Place(pile, foot, face, new Vector3(1, foot.y - Utils.GetGroundHeight(foot) + .5f, 1));
                    }
                    // 中央は1m間隔の5灯、横棒の左右は1.5m間隔の3灯を各3組。閃光灯は中央の梁の下に独立して付く。
                    Matrix4x4 Lens(float x, float y, float z) => Matrix4x4.TRS(at + face * new Vector3(x, y, z), face, Vector3.one);
                    int half = i == 0 ? 2 : 1;
                    for (int k = -half; k <= half; k++)
                        lights.Add(RoadLightBatch.Kind.RunwayApproach, Lens(k * (i == 0 ? 1f : 1.5f), 1.46f, .18f));
                    if (i == 0) lights.Add(RoadLightBatch.Kind.RunwayFlash, Lens(0f, .83f, .225f));
                }
            }
        }
        // 滑走路は直線。端のごく短いサンプル区間の丸め誤差が900m先で拡大しないよう両端から方位を求める。
        Vector3 start = centre[0], finish = centre[centre.Count - 1];
        Vector3 axis = Vector3.ProjectOnPlane(finish - start, Vector3.up).normalized;
        if (axis == Vector3.zero) return;
        End(start, -axis);
        End(finish, axis);
        InstancedPartMember.Add(parent, parts, road: true);
    }
}
