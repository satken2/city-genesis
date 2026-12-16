using System;
using System.Collections;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;
using UnityEngine.Rendering;
using static HouseholdRoomLayout;
using Object = UnityEngine.Object;

/// <summary>住民世帯のリビング。経済データを読むのは入室時だけで、都市に室内の状態を保存しない。</summary>
internal sealed class HouseholdRoomBuilder : IInteriorRoomBuilder
{
    public const string Kind = "household";
    public const string ExitDoor = "household_door";
    internal bool Powered { get; private set; }
    private readonly Dictionary<(Material, Color), Material> tinted = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Register() => InteriorMode.RegisterBuilder(Kind, () => new HouseholdRoomBuilder());

    internal static IEnumerator LoadHousehold(InteriorEnterRequest request)
    {
        if (!int.TryParse(request.GetPayloadString("household_id"), out int id) || id <= 0 ||
            !(request.BuildingId > 0)) yield break;
        yield return ApiClient.Get<AgentResponse>($"/agents/{id}", response =>
        {
            var agent = response?.economic_agent;
            // 確認ダイアログを開いている間に転居・退去した場合は以前の家に案内しない。
            if (agent?.agent_id == id && agent.variant == Constants.VARIANT_HOUSEHOLD &&
                agent.building_agent_id == request.BuildingId)
                request.Household = agent;
        }, error => Debug.LogWarning($"世帯 {id} の取得に失敗しました。{error}"));
    }

    private static readonly Color32[] Walls = {
        new(255,252,242,255), new(221,230,251,255), new(246,214,187,255), new(177,221,248,255),
        new(186,226,206,255), new(241,210,216,255), new(212,196,235,255), new(249,232,180,255)
    };
    private static readonly Color32[] Woods = {
        new(255,250,237,255), new(175,133,109,255), new(229,191,166,255), new(184,186,188,255)
    };
    private static readonly Color32[] Fabrics = {
        new(112,165,179,255), new(222,142,97,255), new(156,172,119,255),
        new(134,142,164,255), new(191,113,124,255), new(244,219,166,255)
    };

    public void Build(Transform root, InteriorEnterRequest request, InteriorPlacementResult placement,
        List<InteriorHotspot> hotspots, out InteriorViewConfig viewConfig)
    {
        var building = placement.Building;
        int id = request.Household.agent_id;
        var room = Size(id, building, MasterDataStore.Instance?.GetAgentMaster(building.variant));
        var goods = new HouseholdRoomFurnishing(request.Household, CityInfoStore.SimulationDays);
        Powered = goods.Power;
        Color Choose(Detail key, Color32[] colors, int slot = 0) => colors[Pick(id, key, colors.Length, slot)];
        // 建物モデルと同じ名前のフォルダ(高級コンドミニアムなら a2019)にある部品を、同名の標準部品より優先する。
        string folder = BuildingMeshUtils.GetGlbPrefix1(building);

        Transform Part(string name, Transform parent, Vector3 position, float yaw = 0, int slot = 0)
        {
            var prefab = ModelManager.Instance.GetModel($"Models/Interiors/household/{folder}/{name}", true)
                ?? ModelManager.Instance.GetModel("Models/Interiors/household/" + name);
            if (prefab == null) throw new InvalidOperationException($"住宅の部品がありません。{name}");
            var go = Object.Instantiate(prefab, parent);
            go.name = name;
            go.transform.SetLocalPositionAndRotation(position, Quaternion.Euler(0, yaw, 0));
            go.transform.localScale = Vector3.one;
            foreach (Renderer renderer in go.GetComponentsInChildren<Renderer>())
            {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    var mat = materials[i];
                    if (mat == null) continue;
                    if (name == "tv_small" || name == "tv_large")
                    {
                        materials[i] = ScreenMaterial(mat, goods.Power);
                        continue;
                    }
                    // 天井や巾木には照明を焼き込んだ市長室の材質を共用している。
                    if (!goods.Power && mat.IsKeywordEnabled("_EMISSION"))
                    {
                        materials[i] = Tint(mat, mat.color);
                        materials[i].DisableKeyword("_EMISSION");
                        continue;
                    }
                    materials[i] = mat.name switch
                    {
                        "MAT_DISPLAY_GLASS" when name == Shell(room) => WindowGlass(mat),
                        "MAT_PLASTER_CREAM" => Tint(mat, Choose(Detail.Wallpaper, Walls)),
                        "MAT_WOOD_BLIND" => Tint(mat, Choose(Detail.Floor, Woods)),
                        "MAT_WOOD_OAK" when parent == root => Tint(mat, Choose(Detail.Wood, Woods)),
                        "MAT_CHAMPAGNE_DRAPE" => Tint(mat, Choose(name == "sofa" || name == "table" ? Detail.Fabric : Detail.Curtain, Fabrics)),
                        "MAT_PAPER_IVORY" when name == "shirt" || name == "coat" => Tint(mat, Choose(Detail.Clothing, Fabrics, slot)),
                        _ => mat
                    };
                }
                renderer.sharedMaterials = materials;
            }
            return go.transform;
        }

        Transform Furniture(string name)
        {
            var pose = AlongWall(id, room, name);
            return Part(name, root, pose.position, pose.rotation.eulerAngles.y);
        }

        // 調達実績で描き分けた小物に、UI が商品ごとに作った購入量と注文量のツールチップを出す。
        void Goods(Transform item, int product)
        {
            string key = "product_" + product;
            string label = request.GetLabel(key);
            if (string.IsNullOrEmpty(label)) return;
            var spot = item.gameObject.AddComponent<InteriorHotspot>();
            spot.Configure(key, label, interactable: false);
            hotspots.Add(spot);
        }

        float halfDepth = room.z * .5f;
        float halfWidth = room.x * .5f;
        int side = Side(id);
        // 殻は側面の窓とバルコニーを +X に作り、部屋を置いた角の側へ左右反転する。
        var shell = Part(Shell(room), root, Vector3.zero);
        shell.localScale = new Vector3(side, 1f, 1f);
        Bounds outline = VehicleModelResolver.ModelBounds(shell);
        float front = outline.max.z;
        Rect Area(float x0, float x1, float z0, float z1) =>
            side > 0 ? Rect.MinMaxRect(x0, z0, x1, z1) : Rect.MinMaxRect(-x1, z0, -x0, z1);
        // 建具は背面の壁と一体のメッシュなので、扉の幅と高さにだけ判定を置く。
        var door = new GameObject(ExitDoor);
        door.transform.SetParent(root, false);
        door.transform.localPosition = new Vector3(0f, 1.07f, -halfDepth + .075f);
        door.AddComponent<BoxCollider>().size = new Vector3(.99f, 2.14f, .15f);
        var exit = door.AddComponent<InteriorHotspot>();
        exit.Configure(ExitDoor, request.GetLabel(ExitDoor, "Leave room (hold)"), holdDuration: InteriorHotspot.ExitHoldDuration);
        hotspots.Add(exit);

        var sofa = Furniture("sofa");
        Part("shelf", sofa, new Vector3(0, 1.49f, -.298f));
        var stand = Furniture("console");
        if (goods.Television != null) Goods(Part(goods.Television, stand, new Vector3(0, .52f, 0)), Constants.PRODUCT_HOME_APPLIANCES_RETAIL);
        var rack = Furniture("rack");
        for (int slot = 0; slot < 8; slot++)
        {
            if (slot >= goods.Shirts && slot < 8 - goods.Coats) continue;
            bool shirt = slot < 6;
            Goods(Part(shirt ? "shirt" : "coat", rack, new Vector3((slot - 3.5f) * .118f, 0, 0), 12, slot),
                shirt ? Constants.PRODUCT_CLOTHING_RETAIL : Constants.PRODUCT_LUXURY_CLOTHING);
        }
        var table = Furniture("table");
        if (goods.Food >= 1) Goods(Part("bread", table, new Vector3(-.292f,.75f,-.116f)), Constants.PRODUCT_FOOD_RETAIL);
        if (goods.Food >= 2) Goods(Part("fruit", table, new Vector3(0,.754f,.124f)), Constants.PRODUCT_FOOD_RETAIL);
        if (goods.Food >= 3) Goods(Part("bag", table, new Vector3(.359f,.75f,-.145f)), Constants.PRODUCT_FOOD_RETAIL);
        if (goods.Snacks) Goods(Part("snack", table, new Vector3(0,.754f,-.164f)), Constants.PRODUCT_PROCESSED_FOOD);
        if (goods.Drinks >= 1) Goods(Part("bottle", table, new Vector3(-.49f,.75f,.19f)), Constants.PRODUCT_ALCOHOL_RETAIL);
        if (goods.Drinks >= 2) Goods(Part("can", table, new Vector3(-.49f,.75f,.066f)), Constants.PRODUCT_ALCOHOL_RETAIL);

        float potX = Pick(id, Detail.Pot, 2) == 0 ? -.65f : .65f;
        Goods(Part(goods.Plant, root, new Vector3(potX, .72f, halfDepth - .18f)), Constants.PRODUCT_WATER_SUPPLY);
        Goods(Part(goods.Power ? "pendant" : "wire", root, Vector3.up * room.y), Constants.PRODUCT_ELECTRICITY);
        // 未通電でも窓からの光とその反射を残し、逆光になる壁際の家具まで見えるようにする。
        InteriorMode.CreateRoomSpotLight(root, "Window", new Vector3(0,2.12f,halfDepth-.12f),
            Quaternion.Euler(27,180,0), new Color(.86f,.93f,1f), goods.Power ? 7f : 3.5f, room.z+2f, 122, 70, GraphicsConfig.SunShadows);
        if (goods.Power)
        {
            InteriorMode.CreateRoomPointLight(root, "Ceiling", new Vector3(0,2.05f,0),
                new Color(1f,.85f,.66f), 3.2f, room.x + 1f);
        }

        // 室内は家具の並ぶ壁際を避け、殻が部屋より張り出した正面と側面(バルコニー)を歩ける範囲に足す。
        float walk = halfWidth - 1.35f, back = -(halfDepth - .44f);
        var areas = new[]
        {
            Area(-walk, walk, back, front - .5f),
            Area(outline.min.x + .5f, outline.max.x - .5f, halfDepth + .5f, front - .5f),
            Area(halfWidth + .5f, outline.max.x - .5f, outline.min.z + .5f, front - .5f),
        };
        viewConfig = new InteriorViewConfig
        {
            RoomSize = room,
            AmbientIntensity = goods.Power ? 1f : .45f,
            EyeLocal = new Vector3(0, WindowHeight, back),
            LookAtLocal = new Vector3(0, 1.06f, halfDepth * .5f),
            HasWindow = true,
            WindowCenterLocal = new Vector3(0, WindowHeight, front),
            MoveAreas = Array.FindAll(areas, area => area.width >= 0f && area.height >= 0f),
            OpeningX = side > 0 ? new Vector2(outline.min.x, outline.max.x) : new Vector2(-outline.max.x, -outline.min.x),
            OpeningBackZ = outline.min.z,
            FieldOfView = 68f,
            NearClipPlane = .045f,
            MaxYawDelta = 180f,
            MinPitch = -70f,
            MaxPitch = 75f,
            AllowEscapeExit = true,
            DefaultExitTransition = "pullout_overlook"
        };
    }

    private Material WindowGlass(Material source)
    {
        // 市長室の展示ケースと共有する材質。住宅の窓は夜景を遮らないよう、室内の映り込みにもガラスのアルファを掛ける。
        var glass = Tint(source, source.color);
        glass.SetFloat("_BlendModePreserveSpecular", 0f);
        glass.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        glass.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        return glass;
    }

    private Material ScreenMaterial(Material source, bool powered)
    {
        Color color;
        switch (source.name)
        {
            case "MAT_COVE_PLASTER": color = new Color32(255, 172, 106, 255); break;
            case "MAT_PAPER_IVORY": color = new Color32(156, 110, 150, 255); break;
            case "MAT_PLASTER_CREAM": color = new Color32(70, 69, 123, 255); break;
            case "MAT_WOOD_BLIND": color = new Color32(82, 135, 173, 255); break;
            case "MAT_OPAL_SHADE": color = new Color32(255, 238, 198, 255); break;
            default: return source;
        }
        var screen = Tint(source, powered ? color : Color.black);
        screen.SetTexture("_BaseMap", null);
        screen.SetColor("_EmissionColor", powered ? color.linear * .8f : Color.black);
        if (powered) screen.EnableKeyword("_EMISSION");
        else screen.DisableKeyword("_EMISSION");
        return screen;
    }

    // 室内の環境光は Renderer ごとのプロパティブロックを使う。色は部屋内で共有する材質の複製に持たせる。
    private Material Tint(Material source, Color color)
    {
        if (tinted.TryGetValue((source, color), out Material mat)) return mat;
        mat = new Material(source) { color = color };
        tinted.Add((source, color), mat);
        return mat;
    }

    public void Dispose()
    {
        foreach (Material material in tinted.Values) Object.Destroy(material);
        tinted.Clear();
    }

    public bool TrySeamlessTransition(Transform root, InteriorEnterRequest request, InteriorPlacementResult placement,
        List<InteriorHotspot> hotspots, MonoBehaviour coroutineHost, Action<GameObject> onSubtreeAdded, out InteriorViewConfig viewConfig)
    {
        viewConfig = default;
        return false;
    }

    public void UpdateRoom(InteriorUpdateRequest update) { }
    public void SetCurtainOpen(float open01) { }
}
