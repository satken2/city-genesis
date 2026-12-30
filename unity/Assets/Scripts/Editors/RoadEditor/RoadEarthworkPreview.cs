using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>Gets track elevations and earthwork cells after earthworks without changing Terrain or committed paths.</summary>
public sealed class RoadEarthworkPreview : MonoBehaviour
{
    public sealed class Result
    {
        // Centerline [x, absolute elevation, z] for each line being laid. Ground roads/tracks use the post-earthworks surface; elevated lines use the design profile. Empty for types without terrain changes.
        public List<List<List<float>>> path_profiles;
        // 盛土・切土が生じる地形セル。各セルは4隅 [x, z, 元標高, 造成後標高]。
        public List<List<List<float>>> cells;
    }

    // 盛土は造成後の土手面を土色の半透明＋簡易陰影で立体表示し、切土は元地形に隠れないよう地表へ青灰で重ねる。
    private static readonly Color FillColor = new Color(0.76f, 0.55f, 0.30f, 0.62f);
    private static readonly Color CutColor = new Color(0.28f, 0.58f, 0.82f, 0.45f);
    private static readonly Vector3 LightDir = new Vector3(0.4f, 0.85f, 0.35f).normalized;
    private const float MinCellDelta = 0.05f;
    private const float FadeHeight = 0.4f;
    private const float FillSurfaceSink = 0.02f;
    private const float FillGroundLift = 0.02f;
    private const float CutGroundLift = 0.04f;

    string desired, sent;
    object payload;
    float changedAt;
    bool busy;
    OverlayMeshRenderer earthworkOverlay;
    internal OverlayMeshRenderer Overlay => earthworkOverlay;
    readonly List<Vector3> meshVerts = new List<Vector3>();
    readonly List<Color> meshColors = new List<Color>();

    public List<List<Vector3>> PathProfiles { get; private set; }
    public event System.Action Changed;

    public void Request(object value)
    {
        string key = JsonConvert.SerializeObject(value);
        if (key == desired) return;
        desired = key;
        payload = value;
        changedAt = Time.unscaledTime;
        ClearProfiles();
    }

    public void Clear()
    {
        desired = sent = null;
        payload = null;
        ClearProfiles();
    }

    void Update()
    {
        if (!busy && desired != null && desired != sent && Time.unscaledTime-changedAt >= .25f)
            StartCoroutine(Fetch(desired, payload));
    }

    IEnumerator Fetch(string key, object value)
    {
        busy = true;
        sent = key;
        try
        {
            yield return ApiClient.Post<Result>("/paths/earthwork-preview", value, response =>
            {
                // Do not display results requested before an operation change or edit end.
                if (desired == key && isActiveAndEnabled) ApplyProfiles(response);
            }, (code, message) =>
            {
                if (desired == key) Debug.LogWarning($"造成後の線路標高を取得できませんでした: {code} {message}");
            });
        }
        finally { busy = false; }
    }

    void ApplyProfiles(Result response)
    {
        ClearProfiles();
        if (response == null) return;
        if (response.path_profiles != null)
        {
            PathProfiles = new List<List<Vector3>>();
            foreach (var line in response.path_profiles)
            {
                var points = new List<Vector3>();
                foreach (var p in line) points.Add(new Vector3(p[0], p[1], p[2]));
                PathProfiles.Add(points);
            }
        }
        UpdateEarthworkMesh(response.cells);
        Changed?.Invoke();
    }

    void UpdateEarthworkMesh(List<List<List<float>>> cells)
    {
        if (cells == null || cells.Count == 0)
        {
            earthworkOverlay?.ClearMesh();
            return;
        }
        meshVerts.Clear();
        meshColors.Clear();
        var corners = new Vector3[4];
        var deltas = new float[4];
        foreach (var cell in cells)
        {
            if (cell == null || cell.Count < 4) continue;
            float maxFill = 0f, maxCut = 0f;
            bool valid = true;
            for (int i = 0; i < 4; i++)
            {
                var c = cell[i];
                if (c == null || c.Count < 4) { valid = false; break; }
                float delta = c[3] - c[2];
                deltas[i] = delta;
                if (delta > maxFill) maxFill = delta;
                if (-delta > maxCut) maxCut = -delta;
            }
            if (!valid || (maxFill < MinCellDelta && maxCut < MinCellDelta)) continue;

            bool isFill = maxFill >= maxCut;
            for (int i = 0; i < 4; i++)
            {
                var c = cell[i];
                float y = isFill
                    ? Mathf.Max(c[3] - FillSurfaceSink, c[2] + FillGroundLift)
                    : c[2] + CutGroundLift;
                corners[i] = new Vector3(c[0], y, c[1]);
            }
            AppendTriangle(corners, deltas, 0, 1, 2, isFill);
            AppendTriangle(corners, deltas, 0, 2, 3, isFill);
        }

        if (meshVerts.Count == 0)
        {
            earthworkOverlay?.ClearMesh();
            return;
        }
        if (earthworkOverlay == null)
        {
            earthworkOverlay = OverlayMeshRenderer.Create("RoadEarthworkPreviewOverlay", alwaysOnTop: false, parent: transform);
            // 接続案内を使わない通常描画でも、ほかの半透明の案内より先に合成する。
            if (earthworkOverlay.Material != null)
                earthworkOverlay.Material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 10;
        }
        Camera cam = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();
        earthworkOverlay.BeginFrame();
        earthworkOverlay.AddPreTriangulated(meshVerts, meshColors);
        earthworkOverlay.EndFrame(cam);
    }

    void AppendTriangle(Vector3[] corners, float[] deltas, int i0, int i1, int i2, bool isFill)
    {
        Vector3 v0 = corners[i0], v1 = corners[i1], v2 = corners[i2];
        float shade = 1f;
        if (isFill)
        {
            Vector3 normal = Vector3.Cross(v1 - v0, v2 - v0);
            if (normal.y < 0f) normal = -normal;
            if (normal.sqrMagnitude > 1e-8f)
            {
                normal.Normalize();
                shade = Mathf.Lerp(0.62f, 1.08f, Vector3.Dot(normal, LightDir) * 0.5f + 0.5f);
            }
        }
        Color baseColor = isFill ? FillColor : CutColor;
        Color VertexColor(int idx)
        {
            float amount = isFill ? Mathf.Max(0f, deltas[idx]) : Mathf.Max(0f, -deltas[idx]);
            float alpha = baseColor.a * Mathf.Clamp01(amount / FadeHeight);
            return new Color(Mathf.Clamp01(baseColor.r * shade), Mathf.Clamp01(baseColor.g * shade), Mathf.Clamp01(baseColor.b * shade), alpha);
        }
        meshVerts.Add(v0); meshColors.Add(VertexColor(i0));
        meshVerts.Add(v1); meshColors.Add(VertexColor(i1));
        meshVerts.Add(v2); meshColors.Add(VertexColor(i2));
    }

    void ClearProfiles()
    {
        PathProfiles = null;
        earthworkOverlay?.ClearMesh();
    }

    void OnDisable() { Clear(); }
    void OnDestroy()
    {
        Clear();
        if (earthworkOverlay != null) Destroy(earthworkOverlay.gameObject);
    }
}
