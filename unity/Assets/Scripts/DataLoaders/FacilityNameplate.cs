using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 公共施設と駅舎の銘板。同じ施設の複数の入口や切替中の新旧の描画物へ、形状の版とは独立に名前を反映する。
/// </summary>
internal sealed class FacilityNameplate : MonoBehaviour
{
    private const int Capacity = 12; // ミップ込みで合計4MiB。接写の新旧が重なる間も表示中の画像は追い出さない。
    private static readonly Dictionary<(bool station, int id), List<FacilityNameplate>> active = new();
    private static readonly LinkedList<FacilityNameplate> pending = new();
    private static readonly Dictionary<(Texture atlas, int slot, string name, bool raised), Face> faces = new();
    private static readonly List<Vector2> uvs = new();

    static FacilityNameplate() => AssetPackStore.CityChanging += Clear;

    private sealed class Face
    {
        public RenderTexture image;
        public readonly HashSet<FacilityNameplate> users = new();
        public int lastUsed;
        public AirportLetters letters;
        public bool reading;

        public bool InView()
        {
            foreach (var sign in users)
                if (sign.building.isVisible) return true;
            return false;
        }

        public void Release()
        {
            if (users.Count > 0)
                foreach (var sign in new List<FacilityNameplate>(users)) sign.ResetFace();
            if (image == null) return;
            if (!reading) Destroy(image);
            image = null;
        }
    }

    private (bool station, int id) ownerKey;
    private int slot;
    private string label;
    private MeshRenderer building;
    private Material original, plate;
    private Face face;
    private LinkedListNode<FacilityNameplate> ticket;
    private AirportSign airport;

    // BD_LABEL_ATLAS は左上から2列×16段。玄関の銘板だけを対象にし、搭乗口や救急入口の案内は残す。
    private static int Slot(Vector2 uv)
    {
        int index = Mathf.FloorToInt((1 - uv.y) * 16) * 2 + Mathf.FloorToInt(uv.x * 2);
        return index is 1 or 4 or 5 or 14 or 15 or 19 or SignFacePainter.AirportSlot or 25 or 26 or 27 or SignFacePainter.StationSlot ? index : -1;
    }

    // 結合後の建物メッシュで処理するので、玄関の後退・棟の回転・同じ校舎の反復にも追従する。
    // 材質の差し替えは VisualModeObject が元材質を記憶する前に済ませる。
    internal static void Attach(MeshRenderer renderer, BuildingMeshResult result, BuildingSummary data)
    {
        if (!data.public_facility || result?.Materials == null || result.Mesh == null) return;
        int sub = System.Array.FindIndex(result.Materials, m => m != null && m.name == "BD_LABEL_ATLAS");
        if (sub < 0) return;
        Mesh mesh = result.Mesh;
        var materials = renderer.sharedMaterials;
        var source = materials[sub];
        if (source == null || source.mainTexture == null) return;
        mesh.GetUVs(0, uvs);
        if (uvs.Count != mesh.vertexCount) return;
        var indices = mesh.GetTriangles(sub);
        var selected = new List<int>();
        var rest = new List<int>();
        int slot = -1;
        for (int i = 0; i < indices.Length; i += 3)
        {
            int a = indices[i], b = indices[i+1], c = indices[i+2];
            int cell = Slot(uvs[a]);
            if (cell != Slot(uvs[b]) || cell != Slot(uvs[c])) cell = -1;
            if (slot < 0) slot = cell;
            var group = cell >= 0 && cell == slot ? selected : rest;
            group.Add(a); group.Add(b); group.Add(c);
        }
        if (selected.Count == 0) return;
        var sign = renderer.gameObject.AddComponent<FacilityNameplate>();
        sign.building = renderer;
        sign.ownerKey = (false, data.agent_id);
        sign.slot = slot;
        sign.label = data.name;
        sign.original = source;
        sign.plate = new Material(source);
        if (slot == SignFacePainter.AirportSlot && BackgroundWork.SupportsThreads && SystemInfo.supportsAsyncGPUReadback)
            sign.airport = AirportSign.Detach(renderer, result, data, selected, uvs, sign.plate);
        if (rest.Count > 0 || sign.airport != null)
            mesh.SetTriangles(rest, sub, false);
        if (sign.airport == null)
        {
            if (rest.Count > 0)
            {
                sub = mesh.subMeshCount;
                mesh.subMeshCount++;
                mesh.SetTriangles(selected, sub, false);
                System.Array.Resize(ref materials, sub + 1);
            }
            materials[sub] = sign.plate;
            renderer.sharedMaterials = materials;
        }
        if (sign.isActiveAndEnabled) sign.Register();
    }

    // 駅舎の銘板は専用のサブメッシュ。プレハブのメッシュはほかの駅と共有するので、材質だけを分ける。
    internal static void AttachStation(MeshRenderer renderer, PathSummary path)
    {
        var materials = renderer.sharedMaterials;
        int sub = System.Array.FindIndex(materials, m => m != null && m.name == "BD_LABEL_ATLAS");
        if (sub < 0 || materials[sub].mainTexture == null) return;
        var mesh = renderer.GetComponent<MeshFilter>()?.sharedMesh;
        if (mesh == null || !mesh.isReadable || sub >= mesh.subMeshCount || mesh.GetIndexCount(sub) != 6) return;
        mesh.GetUVs(0, uvs);
        if (uvs.Count != mesh.vertexCount) return;
        foreach (int i in mesh.GetTriangles(sub))
            if (Slot(uvs[i]) != SignFacePainter.StationSlot) return;
        var sign = renderer.gameObject.AddComponent<FacilityNameplate>();
        sign.ownerKey = (true, path.path_id);
        sign.label = path.name;
        sign.slot = SignFacePainter.StationSlot;
        sign.building = renderer;
        sign.original = materials[sub];
        materials[sub] = sign.plate = new Material(sign.original);
        renderer.sharedMaterials = materials;
        NightLights.Illuminate(sign.plate, sign.original.mainTexture);
        if (sign.isActiveAndEnabled) sign.Register();
    }

    private void OnEnable() { if (plate != null) Register(); }

    // 画面外でも接写のまま残る棟がある。圧迫時だけ画像を返し、再び見えたときに取り直す。
    private void OnBecameInvisible()
    {
        if (face != null) face.lastUsed = Time.frameCount;
        if (ownerKey.station && ticket != null) ResetFace();
    }
    private void OnBecameVisible() { if (isActiveAndEnabled && plate != null && face == null) Request(); }

    private void Register()
    {
        if (!active.TryGetValue(ownerKey, out var signs)) active[ownerKey] = signs = new();
        signs.Add(this);
        var city = CityDataCache.Instance;
        if (city != null)
        {
            if (ownerKey.station && city.TryGetPath(ownerKey.id, out var path)) label = path.name;
            if (!ownerKey.station && city.TryGetBuilding(ownerKey.id, out var latest)) label = latest.name;
        }
        Request();
    }

    private void OnDisable()
    {
        ResetFace();
        if (active.TryGetValue(ownerKey, out var signs) && signs.Remove(this) && signs.Count == 0) active.Remove(ownerKey);
    }

    private void OnDestroy()
    {
        if (ownerKey.station) NightLights.Forget(plate);
        Destroy(plate);
        airport?.Dispose();
    }

    internal static void Refresh(BuildingSummary data) => Refresh((false, data.agent_id), data.name);

    internal static void RefreshStation(PathSummary path) => Refresh((true, path.path_id), path.name);

    private static void Refresh((bool station, int id) key, string name)
    {
        if (!active.TryGetValue(key, out var signs)) return;
        foreach (var sign in signs)
        {
            if (sign.label == name) continue;
            sign.label = name;
            sign.ResetFace();
            sign.Request();
        }
    }

    private void Request()
    {
        if (ownerKey.station && !building.isVisible) return;
        if (GraphicsConfig.SignText && !string.IsNullOrWhiteSpace(label) && ticket == null)
            ticket = pending.AddLast(this);
    }

    private void ResetFace()
    {
        if (ticket != null) pending.Remove(ticket);
        ticket = null;
        if (face == null) return;
        face.users.Remove(this);
        face.lastUsed = Time.frameCount;
        face = null;
        if (plate != null && original != null)
        {
            plate.mainTexture = original.mainTexture;
            plate.mainTextureScale = original.mainTextureScale;
            plate.mainTextureOffset = original.mainTextureOffset;
            if (ownerKey.station) NightLights.Illuminate(plate, plate.mainTexture);
        }
        airport?.Restore();
    }

    internal static void Clear()
    {
        foreach (var signs in active.Values)
            foreach (var sign in signs) sign.ResetFace();
        foreach (var item in faces.Values) item.Release();
        faces.Clear();
    }

    internal static void EnableText()
    {
        foreach (var signs in active.Values)
            foreach (var sign in signs) sign.Request();
    }

    private static bool MakeRoom()
    {
        if (faces.Count < Capacity) return true;
        (Texture, int, string, bool) oldest = default;
        int frame = int.MaxValue;
        foreach (var pair in faces)
        {
            if (pair.Value.lastUsed >= frame || pair.Value.InView()) continue;
            oldest = pair.Key;
            frame = pair.Value.lastUsed;
        }
        if (frame == int.MaxValue) return false;
        faces[oldest].Release();
        faces.Remove(oldest);
        return true;
    }

    // 最下位の描画予算で最大1枚/フレーム。作れない文字列も記憶し、再表示のたびにフォントを調べない。
    internal static IEnumerator Work(MonoBehaviour owner)
    {
        while (true)
        {
            if (pending.First == null) { yield return null; continue; }
            var sign = pending.First.Value;
            var atlas = sign.original.mainTexture;
            var key = (atlas, sign.slot, sign.label, sign.airport != null);
            if (!faces.TryGetValue(key, out var face))
            {
                if (!MakeRoom())
                {
                    // 表示中の銘板で満杯でも、同じ駅の反対側など既存の画像を使える要求は通す。
                    pending.RemoveFirst();
                    pending.AddLast(sign.ticket);
                    yield return null;
                    continue;
                }
                face = new Face { lastUsed = Time.frameCount };
                faces.Add(key, face);
                face.image = SignFacePainter.PaintPlate(atlas, sign.slot, sign.label);
                if (face.image != null && sign.airport != null)
                    RenderWorkScheduler.Start(owner, RaiseLetters(face), "AirportLetters", () => false, RenderWorkPriority.Low);
            }
            pending.RemoveFirst();
            sign.ticket = null;
            if (face.image != null)
            {
                face.users.Add(sign);
                sign.face = face;
                sign.plate.mainTexture = face.image;
                sign.plate.mainTextureScale = new Vector2(2, 16);
                sign.plate.mainTextureOffset = new Vector2(-(sign.slot % 2), sign.slot / 2 - 15);
                if (sign.ownerKey.station) NightLights.Illuminate(sign.plate, face.image);
                if (face.letters != null) sign.airport.Show(face.letters);
            }
            yield return null;
        }
    }

    private static IEnumerator RaiseLetters(Face face)
    {
        if (face.image == null) yield break;
        // 読み戻し結果は1フレームしか有効でないため、予算待ちのコルーチンではなく完了時に写す。
        Color32[] pixels = null;
        bool done = false;
        var source = face.image;
        face.reading = true;
        AsyncGPUReadback.Request(source, 0, TextureFormat.RGBA32, request =>
        {
            face.reading = false;
            if (face.image == null) Destroy(source);
            else if (!request.hasError) pixels = request.GetData<Color32>().ToArray();
            done = true;
        });
        while (!done && face.image != null) yield return null;
        if (pixels == null || face.image == null) yield break;
        var task = BackgroundWork.Run(() => AirportLetters.Build(pixels));
        while (!task.IsCompleted && face.image != null) yield return null;
        if (task.IsFaulted)
        {
            var error = task.Exception.GetBaseException();
            UnityLog.If(LocalConstants.UNITY_LOG_BUILDING, () => $"Airport letters: {error.Message}");
            yield break;
        }
        if (face.image == null || task.Result == null) yield break;
        face.letters = task.Result;
        foreach (var sign in face.users) sign.airport.Show(face.letters);
    }
}
