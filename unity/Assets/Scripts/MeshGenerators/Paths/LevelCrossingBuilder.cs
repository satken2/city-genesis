using System;
using System.Collections.Generic;
using Dreamteck.Splines;
using UnityEngine;

/// <summary>交差点単位で警報機と遮断機を結合し、敷板は軌道ごとのスプラインに沿わせる。</summary>
public sealed class LevelCrossingBuilder : MonoBehaviour
{
    private const string Equipment = "LevelCrossing";
    private const string Props = "Models/Props/level_crossing_jp_";
    private LODGroup group;
    private Renderer[] close, normal, far;
    private float cull;
    private readonly List<(Transform pivot, Quaternion up, float sign)> arms = new();
    private readonly List<(Renderer lens, int side)> lenses = new();
    private Material lit, dark;
    private int activeLamp = -1;
    private float angle;
    private float direction;

    public static void Apply(GameObject node, LevelCrossingLayout crossing)
    {
        Transform old = node.transform.Find(Equipment);
        if (old != null)
        {
            old.name += "(replaced)";
            old.gameObject.SetActive(false);
            Destroy(old.gameObject);
        }
        if (crossing == null || crossing.Placements.Count == 0 || ModelManager.Instance == null) return;
        var parent = new GameObject(Equipment);
        parent.transform.SetParent(node.transform, false);
        var motion = parent.AddComponent<LevelCrossingBuilder>();
        motion.direction = CityInfoStore.TrafficHand == Constants.TRAFFIC_HAND_LEFT ? 1 : -1;

        GameObject Build(string suffix)
        {
            var warning = new List<IntersectionEquipmentMesh.Part>();
            var gate = new List<IntersectionEquipmentMesh.Part>();
            var arm = new List<IntersectionEquipmentMesh.Part>();
            var lens = new List<IntersectionEquipmentMesh.Part>();
            if (!IntersectionEquipmentMesh.Extract(Props + "warning" + suffix, warning)
                || !IntersectionEquipmentMesh.Extract(Props + "arm" + suffix, arm)
                || !IntersectionEquipmentMesh.Extract(Props + "lens" + suffix, lens)
                || !IntersectionEquipmentMesh.Extract(Props + "gate" + suffix, gate)) return null;
            var batch = new IntersectionEquipmentMesh();
            var lamps = new[] { new IntersectionEquipmentMesh(), new IntersectionEquipmentMesh() };
            var level = new GameObject(Equipment + suffix);
            level.transform.SetParent(parent.transform, false);
            foreach (var place in crossing.Placements)
            {
                var post = Matrix4x4.TRS(place.warning - node.transform.position, place.rotation, Vector3.one);
                batch.Append(warning, post);
                // 全進入口の同じ側のレンズをまとめ、左右の点灯切替だけで済ませる。
                for (int i = 0; i < 2; i++)
                    lamps[i].Append(lens, post * Matrix4x4.Translate(new Vector3(i == 0 ? .30f : -.30f, 2.81f, .191f)));
                void Barrier(Vector3 foot, float sign)
                {
                    var box = Matrix4x4.TRS(foot - node.transform.position, place.rotation, Vector3.one);
                    batch.Append(gate, box);
                    var pole = new IntersectionEquipmentMesh();
                    pole.Append(arm, Matrix4x4.identity);
                    var pivot = pole.Create(level.transform, "Arm").transform;
                    pivot.localPosition = box.MultiplyPoint3x4(new Vector3(0, .9f, -.27f));
                    pivot.localRotation = place.rotation;
                    pivot.localScale = new Vector3(1, place.reach / 4.56f, 1);
                    motion.arms.Add((pivot, place.rotation, sign));
                }
                Barrier(place.gate, 1);
                if (place.opposite.HasValue) Barrier(place.opposite.Value, -1);
            }
            batch.Create(level.transform, "Posts");
            for (int i = 0; i < 2; i++)
                motion.lenses.Add((lamps[i].Create(level.transform, "Lens" + i), i));
            return level;
        }
        if (Configure(parent, Build, .008f)) crossing.Equipment = motion;
    }

    public void Animate(float closed, int lamp)
    {
        if (angle != closed)
        {
            angle = closed;
            foreach (var arm in arms)
                arm.pivot.localRotation = arm.up * Quaternion.AngleAxis(direction * arm.sign * closed * 90f, Vector3.forward);
        }
        if (activeLamp == lamp || lenses.Count == 0) return;
        activeLamp = lamp;
        if (lit == null)
        {
            // 赤い消灯材は交差点の信号機とも共有する。発光はこの踏切の複製だけに設定する。
            dark = lenses[0].lens.sharedMaterial;
            lit = new Material(dark);
            lit.EnableKeyword("_EMISSION");
            var red = new Color(1f, .018f, .005f);
            if (lit.HasProperty("_BaseColor")) lit.SetColor("_BaseColor", red);
            if (lit.HasProperty("_Color")) lit.SetColor("_Color", red);
            if (lit.HasProperty("_EmissionColor")) lit.SetColor("_EmissionColor", red * 2.5f);
        }
        foreach (var light in lenses) light.lens.sharedMaterial = light.side == lamp ? lit : dark;
    }

    private void OnDestroy()
    {
        if (lit == null) return;
        if (Application.isPlaying) Destroy(lit);
        else DestroyImmediate(lit);
    }

    public static bool TryBuildDeck(GameObject connector, SplineComputer spline, RailConnectorSpec spec)
    {
        const string part = "/level_crossing";
        string path = spec.PrefabFolder + part;
        var manager = ModelManager.Instance;
        if (manager.GetModel(path, true) == null) path = $"Models/Paths/p{spec.FallbackType}" + part;
        if (manager.GetModel(path, true) == null) return false;

        var parent = new GameObject("CrossingDeck");
        parent.transform.SetParent(connector.transform, false);
        GameObject Build(string suffix) => manager.GetModel(path + suffix, true) == null ? null :
            RoadPath.CreateSplineMesh(parent, spline, path + suffix, 1, 0, 0, stretchToWidth: false,
                maxTileLength: 0, sectionLod: false);
        return Configure(parent, Build, 0f);
    }

    private static bool Configure(GameObject parent, Func<string, GameObject> build, float cull)
    {
        GameObject standard = build("");
        if (standard == null)
        {
            Destroy(parent);
            return false;
        }
        var lod = parent.GetComponent<LevelCrossingBuilder>() ?? parent.AddComponent<LevelCrossingBuilder>();
        lod.group = parent.AddComponent<LODGroup>();
        lod.normal = standard.GetComponentsInChildren<Renderer>();
        lod.close = build("_close")?.GetComponentsInChildren<Renderer>();
        lod.far = build("_far")?.GetComponentsInChildren<Renderer>();
        lod.cull = cull;
        lod.Refresh();
        // 道幅で警報機の切替距離が変わらないよう、設備1組の高さで画面占有率を測る。
        lod.group.RecalculateBounds();
        lod.group.size = 5.46f;
        return true;
    }

    private void OnEnable()
    {
        GraphicsConfig.DistancesChanged += Refresh;
        if (group != null) Refresh();
    }

    private void OnDisable() => GraphicsConfig.DistancesChanged -= Refresh;

    private void Refresh()
    {
        bool showNormal = GraphicsConfig.DetailModels || far == null;
        bool showClose = close != null && GraphicsConfig.CloseModels && GraphicsConfig.DetailModels;
        var lods = new List<LOD>(3);
        if (showClose) lods.Add(new LOD(.16f, close));
        if (showNormal) lods.Add(new LOD(far == null ? cull : .035f, normal));
        if (far != null) lods.Add(new LOD(cull, far));
        group.SetLODs(lods.ToArray());
        if (close != null) foreach (var renderer in close) renderer.gameObject.SetActive(showClose);
        foreach (var renderer in normal) renderer.gameObject.SetActive(showNormal);
    }
}
