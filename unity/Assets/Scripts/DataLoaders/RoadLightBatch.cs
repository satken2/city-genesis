using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 街灯・建物の敷地の街灯・投光器は光だまりと光点、スタジアム・車・クレーン・屋上の赤色灯・滑走路の灯火は光点だけをまとめて描く。
/// 位置と寸法は配置行列に収め、灯りごとに Light や Renderer を作らない。
/// </summary>
internal sealed class RoadLightBatch : System.IDisposable
{
    internal enum Kind { None, Street, Park, Floodlight, Stadium, Headlights, WorkLight, Crane, Rooftop, SiteLamp,
        RunwayEdge, RunwayThreshold, RunwayEnd, RunwayApproach, ApronCenter, ApronEdge, ApronStop,
        ObstructionFlash, WingtipFlash, RunwayFlash, DeckLight, RunwayCenter, RunwayTouchdown, TaxiwayCenter, TaxiwayEdge,
        BeaconRed, BeaconBlue, WorksWhite, WorksAmber, WorksMast }
    private readonly Kind kind;
    private Mesh mesh;
    private Material material;
    public RoadLightBatch(Kind kind) => this.kind = kind;

    // White flashes of wind turbines and bridge towers, by day too.
    private const float FlashPeriod = 1.65f, FlashDuration = .4f;
    private const uint BlinkSalt = 20;
    private readonly List<Matrix4x4> flashing = new();

    /// <summary>
    /// Pose of a blinking obstruction lamp (ObstructionFlash, Crane, Rooftop). Lamps of one owner blink together: owner is the building ID,
    /// or one path ID for a whole suspension bridge. These lamps take no size from the matrix, so its scale carries the phase,
    /// which RoadLights.shader reads for the red lamps.
    /// </summary>
    internal static Matrix4x4 BlinkPose(Vector3 position, int owner) =>
        Matrix4x4.TRS(position, Quaternion.identity, Vector3.one * (1f + BuildingAnimation.Sample(owner, 0, BlinkSalt)));

    internal static InstancedPartRenderer.Instance ObstructionFlash(Vector3 position, int owner) =>
        new() { lamp = Kind.ObstructionFlash, local = BlinkPose(position, owner) };

    // Lamps in the dark part of their cycle are not submitted. Flashing stops while traffic is paused.
    private List<Matrix4x4> Flashing(List<Matrix4x4> poses)
    {
        flashing.Clear();
        float cycle = TrafficClock.Time / FlashPeriod;
        foreach (var pose in poses)
            if ((cycle + pose.GetColumn(0).magnitude) % 1f < FlashDuration / FlashPeriod) flashing.Add(pose);
        return flashing;
    }

    private bool Lit => kind switch
    {
        Kind.ObstructionFlash => GraphicsConfig.BuildingAnimations,
        Kind.WingtipFlash => GraphicsConfig.Vehicles && TrafficClock.Time % 1.15f < .1f,
        // Emergency vehicles flash by day too. IncidentSceneManager passes only the lamps that are on.
        Kind.BeaconRed or Kind.BeaconBlue => true,
        _ => NightLights.Level > 0f,
    };

    // Lamps of plants and ports (WorksLights). Their light falls on every surface around the lamp, not on the ground alone.
    private static bool Works(Kind kind) => kind is Kind.WorksWhite or Kind.WorksAmber or Kind.WorksMast;

    /// <summary>Lamps drawn as far away as their owner is, so a plant or a port can be told by its lights from across the city.</summary>
    internal static bool SeenFromAfar(Kind kind) => kind == Kind.ObstructionFlash || Works(kind);

    // 光点の色と半径(m)。光だまりの色は路面や芝の色が残るように抑える。
    private void SetLight(Material target)
    {
        Vector4 glow = kind switch
        {
            Kind.Park => new Vector4(1f, .35f, .065f, 1.45f),
            Kind.SiteLamp => new Vector4(.95f, .98f, 1.04f, 1.1f),
            Kind.Floodlight => new Vector4(.93f, .98f, 1.05f, .94f),
            Kind.WorkLight => new Vector4(1.25f, 1.31f, 1.38f, 1.15f),
            Kind.DeckLight => new Vector4(.65f, .69f, .74f, .86f),
            Kind.Crane or Kind.Rooftop => new Vector4(1.65f, .018f, .009f, 1.55f),
            Kind.ObstructionFlash => new Vector4(4f, 4f, 4f, 1.35f),
            Kind.WingtipFlash => new Vector4(2.4f, 2.55f, 2.8f, 1.05f),
            Kind.BeaconRed => new Vector4(4.4f, .09f, .05f, 1.25f),
            Kind.BeaconBlue => new Vector4(.07f, .42f, 4.8f, 1.25f),
            Kind.Stadium => new Vector4(1.45f, 1.52f, 1.6f, 4.2f),
            Kind.Headlights => new Vector4(.88f, .95f, 1f, .49f),
            Kind.RunwayEdge => new Vector4(2.45f, 1.85f, 1.18f, 1.55f),
            Kind.RunwayCenter => new Vector4(1.75f, 1.78f, 1.85f, 1.14f),
            Kind.RunwayTouchdown => new Vector4(1.9f, 1.7f, 1.32f, 1f),
            Kind.RunwayThreshold => new Vector4(.035f, 2.25f, .39f, 1.32f),
            Kind.RunwayEnd => new Vector4(2.75f, .012f, .006f, 1.15f),
            Kind.RunwayApproach => new Vector4(1.85f, 1.78f, 1.55f, 1.08f),
            Kind.TaxiwayCenter => new Vector4(.015f, 1.35f, .32f, .82f),
            Kind.TaxiwayEdge => new Vector4(.045f, .20f, 2.2f, .94f),
            Kind.RunwayFlash => new Vector4(3.4f, 4.3f, 5.6f, 3.2f),
            Kind.ApronCenter => new Vector4(.045f, 1.62f, .53f, .86f),
            Kind.ApronEdge => new Vector4(.06f, .34f, 2.15f, 1.08f),
            Kind.ApronStop => new Vector4(1.82f, .64f, .035f, .84f),
            Kind.WorksWhite => new Vector4(1.05f, 1.12f, 1.18f, .9f),
            Kind.WorksAmber => new Vector4(1.35f, .66f, .21f, .9f),
            Kind.WorksMast => new Vector4(1.5f, 1.56f, 1.6f, 3.2f),
            _ => new Vector4(1f, .74f, .43f, 1.1f),
        };
        Vector3 pool = kind switch
        {
            Kind.Park => new Vector3(.23f, .095f, .019f),
            Kind.SiteLamp => new Vector3(.1f, .104f, .112f),
            Kind.WorkLight => new Vector3(.27f, .17f, .105f),
            Kind.DeckLight => new Vector3(.09f, .095f, .105f),
            Kind.Floodlight => new Vector3(.115f, .128f, .145f),
            _ => new Vector3(.135f, .093f, .051f),
        };
        // 工事灯の光源は白色。地面側には土の反射色を使い、未舗装路と同じ小石の傾きと明暗を読む。
        if (kind == Kind.WorkLight)
            target.SetTexture("_DirtDetailMap", Resources.Load<Texture2D>("Textures/path-dirt-detail"));
        target.SetVector("_Glow", glow);
        if (Works(kind))
        {
            // rgb is added to the surface, and w brightens the color already on the screen, which keeps the surface's own color and texture.
            target.SetVector("_Works", kind switch
            {
                Kind.WorksAmber => new Vector4(.15f, .075f, .018f, .9f),
                Kind.WorksMast => new Vector4(.08f, .085f, .088f, 3.4f),
                _ => new Vector4(.05f, .056f, .064f, 1.5f),
            });
            target.SetFloat("_DstBlend", (float)BlendMode.SrcAlpha);
        }
        // 道路の街灯だけ、路面の光の一部を近くの壁に返す。
        target.SetVector("_Pool", new Vector4(pool.x, pool.y, pool.z, kind == Kind.Street ? .2f : 0f));
        target.SetVector("_Aim", kind == Kind.Street ? new Vector3(-.17f, 0, 0)
            : kind == Kind.WorkLight ? new Vector3(0, .52f, 1)
            : kind == Kind.Floodlight ? new Vector3(0, .48f, 0) : Vector3.zero);
    }

    // 通常の園灯は笠の下、投光器は前面のレンズ列の中心。部品の実寸と回転に合わせて配光も動かす。
    internal static Matrix4x4 LampPose(Kind kind, Bounds model)
    {
        bool flood = kind is Kind.Floodlight or Kind.WorkLight;
        float height = Mathf.Max(.1f, model.max.y * (Works(kind) ? 1f : flood ? .953f : .912f));
        var origin = new Vector3(model.center.x, 0, flood ? model.center.z + model.extents.z * .56f : model.center.z);
        return LampPose(kind, origin, height);
    }

    // foot は光源の真下の地面、height はそこから光源までの高さ。
    internal static Matrix4x4 LampPose(Kind kind, Vector3 foot, float height)
    {
        if (Works(kind)) return WorksPose(foot + Vector3.up * height, height * WorksLampLayout.HeightRange);
        var scale = height * (kind == Kind.WorkLight ? new Vector3(2.65f, 1f, 3.4f)
            : kind == Kind.Floodlight ? new Vector3(2.5f, 1f, 4.2f) : new Vector3(2f, 1f, 2f));
        return Matrix4x4.TRS(foot, Quaternion.identity, scale);
    }

    /// <summary>Pose of a works lamp: its light fills a sphere of radius range around it. 0 shows the lamp alone.</summary>
    internal static Matrix4x4 WorksPose(Vector3 position, float range) =>
        Matrix4x4.TRS(position, Quaternion.identity, Vector3.one * Mathf.Max(range, .001f));

    internal static Bounds BoundsFor(Kind kind) =>
        new Bounds(Vector3.zero, Vector3.one * (kind == Kind.Stadium ? 10f : 4f));

    public void Draw(Camera camera, List<Matrix4x4> poses)
    {
        if (poses.Count == 0 || camera == null || !Lit || UndergroundView.IsActive || InteriorMode.IsIsolatedStage) return;
        if (kind == Kind.ObstructionFlash) poses = Flashing(poses);
        if (mesh == null)
        {
            var shader = Resources.Load<Shader>("Shaders/RoadLights");
            if (shader == null) return;
            material = new Material(shader) { enableInstancing = true };
            SetLight(material);
            mesh = CreateMesh(kind);
        }
        // RenderTexture を使う撮影でも通常のシーンと同じ灯りを描く。描画先はカメラのレイヤーで絞る。
        var parameters = new RenderParams(material)
        {
            shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
            lightProbeUsage = LightProbeUsage.Off
        };
        const int limit = 511;
        for (int i = 0; i < poses.Count; i += limit)
            Graphics.RenderMeshInstanced(parameters, mesh, 0, poses, Mathf.Min(limit, poses.Count - i), i);
    }

    private static Mesh CreateMesh(Kind kind)
    {
        var vertices = new List<Vector3>();
        var uv = new List<Vector3>();
        var triangles = new List<int>();
        void Glow(Vector3 center)
        {
            int mode = kind switch
            {
                Kind.Headlights => 2,
                Kind.Crane or Kind.Rooftop => 3,
                Kind.ObstructionFlash or Kind.WingtipFlash or Kind.BeaconRed or Kind.BeaconBlue => 4,
                Kind.RunwayFlash => 5,
                Kind.RunwayApproach => 6,
                Kind.RunwayThreshold or Kind.RunwayEnd or Kind.RunwayCenter or Kind.RunwayTouchdown => 7,
                Kind.RunwayEdge or Kind.TaxiwayCenter or Kind.TaxiwayEdge => 8,
                _ => 1,
            };
            int i = vertices.Count;
            for (int j = 0; j < 4; j++)
            {
                vertices.Add(center);
                uv.Add(new Vector3(j < 2 ? -1 : 1, j == 0 || j == 3 ? -1 : 1, mode));
            }
            triangles.AddRange(new[] { i, i+1, i+2, i, i+2, i+3 });
        }
        if (Works(kind))
        {
            // The sphere the light fills, as an icosahedron around it. Reversed to face inward, so the light stays when the camera is inside.
            const float a = .6618f, b = 1.0708f;
            foreach (var corner in new[] {
                new Vector3(-a, b, 0), new Vector3(a, b, 0), new Vector3(-a, -b, 0), new Vector3(a, -b, 0),
                new Vector3(0, -a, b), new Vector3(0, a, b), new Vector3(0, -a, -b), new Vector3(0, a, -b),
                new Vector3(b, 0, -a), new Vector3(b, 0, a), new Vector3(-b, 0, -a), new Vector3(-b, 0, a) })
            {
                vertices.Add(corner);
                uv.Add(Vector3.zero);
            }
            triangles.AddRange(new[] {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1 });
            triangles.Reverse();
            Glow(Vector3.zero);
        }
        else if (kind is Kind.Street or Kind.Park or Kind.Floodlight or Kind.WorkLight or Kind.SiteLamp or Kind.DeckLight)
        {
            // 深度から路面を復元する範囲。内側の面を描き、運転席が範囲内に入っても光を残す。
            for (int i = 0; i < 8; i++)
            {
                vertices.Add(new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -.34f : .34f, (i & 4) == 0 ? -1 : 1));
                uv.Add(Vector3.zero);
            }
            triangles.AddRange(new[] {
                0,3,2, 0,1,3, 4,7,5, 4,6,7, 0,6,4, 0,2,6,
                1,7,3, 1,5,7, 0,5,1, 0,4,5, 2,7,6, 2,3,7 });
            // 投光器は横3列・縦2段。光だまりと同じ行列を使い、レンズの間隔も灯具と一緒に拡縮する。
            if (kind == Kind.Floodlight)
            {
                for (int row = -1; row <= 1; row += 2)
                    for (int col = -1; col <= 1; col++)
                        Glow(new Vector3(col * .022f, 1 + row * .025f, 0));
            }
            else Glow(Vector3.up);
        }
        else if (kind == Kind.Headlights)
        {
            Glow(Vector3.left);
            Glow(Vector3.right);
        }
        else Glow(Vector3.zero);
        var result = new Mesh { name = kind.ToString() };
        result.SetVertices(vertices);
        result.SetUVs(0, uv);
        result.SetTriangles(triangles, 0);
        result.bounds = BoundsFor(kind);
        result.UploadMeshData(true);
        return result;
    }

    public void Dispose()
    {
        if (mesh != null) Object.Destroy(mesh);
        if (material != null) Object.Destroy(material);
    }
}
