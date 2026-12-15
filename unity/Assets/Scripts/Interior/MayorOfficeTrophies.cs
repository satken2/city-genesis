using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed class MayorOfficeTrophies : IDisposable
{
    // 棚板の高さは build_mayor_office.py の trophy_shelf と揃える。段と列は下・窓から遠い側を 0 とする。
    private const float ShelfBaseY = .814f;
    private const float ShelfPitchY = (2.641f - ShelfBaseY) / 4f;
    private const float LeftPlateX = -3.22f;
    private const float RightPlateX = 3.75f;
    private const float LowerPlateY = 1.40f;
    private const float UpperPlateY = 1.92f;

    // 解除順にかかわらず各実績の位置を固定する。棚は左から節目・交通・産業の列に揃える。
    // 右壁のプレートは中央の石の面を地図に譲り、扉側の石の面に3列で並べる。
    private static readonly (string Id, Vector3 Center, Vector3 Size, Pose? Mount)[] Slots =
    {
        OnDesk("POPULATION_10K", -.43f, .13f, new Vector3(.16f, .135f, .15f)),
        OnDesk("FLOORS_5", .215f, .145f, new Vector3(.12f, .18f, .12f)),
        OnDesk("FIRST_BUILDING", 1.08f, .17f, new Vector3(.18f, .14f, .18f)),
        OnDesk("FIRST_OFFSHORE", 1.43f, .16f, new Vector3(.14f, .12f, .14f)),

        OnShelf("POPULATION_1M", row: 3, column: 0, height: .31f),
        OnShelf("RAIL_LINES_20", row: 3, column: 1, height: .21f),
        OnShelf("INDUSTRY_PHARMACEUTICAL", row: 3, column: 2, height: .23f),
        OnShelf("FLOORS_40", row: 2, column: 0, height: .30f),
        OnShelf("BUS_LINES_20", row: 2, column: 1, height: .21f),
        OnShelf("INDUSTRY_SEMICONDUCTOR", row: 2, column: 2, height: .23f),
        OnShelf("TOURISTS_10K", row: 1, column: 0, height: .26f),
        OnShelf("MONORAIL_LINES_20", row: 1, column: 1, height: .21f),
        OnShelf("INDUSTRY_PRECISION", row: 1, column: 2, height: .23f),
        OnShelf("YEARS_500", row: 0, column: 0, height: .25f),
        OnShelf("LRT_LINES_20", row: 0, column: 1, height: .21f),
        OnShelf("INDUSTRY_SOFTWARE", row: 0, column: 2, height: .23f),

        OnWall("RAIL_LINES_1", LeftPlateX, LowerPlateY, -2.68f),
        OnWall("BUS_LINES_1", LeftPlateX, UpperPlateY, -2.68f),
        OnWall("MONORAIL_LINES_1", LeftPlateX, LowerPlateY, -2.14f),
        OnWall("LRT_LINES_1", LeftPlateX, UpperPlateY, -2.14f),
        OnWall("FLOORS_10", LeftPlateX, LowerPlateY, -1.60f),
        OnWall("FLOORS_20", LeftPlateX, UpperPlateY, -1.60f),

        OnWall("YEARS_10", RightPlateX, LowerPlateY, -2.66f),
        OnWall("YEARS_100", RightPlateX, UpperPlateY, -2.66f),
        OnWall("TOURISTS_1", RightPlateX, LowerPlateY, -2.26f),
        OnWall("TOURISTS_1K", RightPlateX, UpperPlateY, -2.26f),
        OnWall("POPULATION_100K", RightPlateX, LowerPlateY, -1.86f),
        OnWall("POPULATION_500K", RightPlateX, UpperPlateY, -1.86f),

        ("YEARS_1000", new Vector3(3.45f, .87f, .86f), new Vector3(.34f, 1.74f, .28f), null),
    };

    // 置き物は台座の底、壁掛けは背板の中心を取付原点とし、どちらも模型の正面は −Z。
    // 代替の箱だけは部屋座標の中心と寸法で置く。
    private static (string, Vector3, Vector3, Pose?) OnDesk(string id, float x, float z, Vector3 size)
    {
        var mount = new Pose(new Vector3(x, .76f, z), Quaternion.identity);
        return (id, mount.position + Vector3.up * (size.y * .5f), size, mount);
    }

    private static (string, Vector3, Vector3, Pose?) OnShelf(string id, int row, int column, float height)
    {
        var foot = new Vector3(-3.395f, ShelfBaseY + row * ShelfPitchY, 1.84f + column * .285f);
        var mount = new Pose(foot, Quaternion.Euler(0f, -90f, 0f));
        return (id, foot + Vector3.up * (height * .5f), new Vector3(.18f, height, .19f), mount);
    }

    private static (string, Vector3, Vector3, Pose?) OnWall(string id, float x, float y, float z)
    {
        var mount = new Pose(new Vector3(x, y, z), Quaternion.Euler(0f, Mathf.Sign(x) * 90f, 0f));
        var size = new Vector3(.06f, .29f, .34f);
        return (id, mount.position - mount.forward * (size.x * .5f), size, mount);
    }

    private readonly SteamService steam;
    private readonly InteriorHotspot[] spots;
    private readonly Material material;
    private readonly Material preview;
    private bool showAll;

    public Transform Root { get; }

    public MayorOfficeTrophies(Transform parent, InteriorEnterRequest request, List<InteriorHotspot> hotspots, Shader transitionShader)
    {
        steam = SteamService.Instance;

        Root = new GameObject("AchievementTrophies").transform;
        Root.SetParent(parent, false);
        material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Achievement Trophy" };
        material.SetColor("_BaseColor", new Color(.76f, .55f, .29f));
        material.SetFloat("_Smoothness", .35f);
        // 室内演出用シェーダーは最前面だけを透かすため、複数の部品が重なる模型も同じ濃さになる。
        preview = new Material(transitionShader) { name = "Locked Achievement Preview" };
        preview.SetColor("_BaseColor", new Color(1f, .81f, .49f));
        preview.SetFloat("_TransitionOpacity", .28f);
        preview.SetColor("_TransitionGlow", new Color(.25f, .16f, .07f));

        spots = new InteriorHotspot[Slots.Length];
        for (int i = 0; i < Slots.Length; i++)
        {
            var slot = Slots[i];
            var trophy = slot.Mount is Pose mount ? MayorOfficeBuilder.InstantiatePart(
                "award_" + slot.Id.ToLowerInvariant(), Root, mount.position, mount.rotation) : null;
            if (trophy == null)
            {
                trophy = GameObject.CreatePrimitive(PrimitiveType.Cube);
                trophy.transform.SetParent(Root, false);
                trophy.transform.localPosition = slot.Center;
                trophy.transform.localScale = slot.Size;
                var renderer = trophy.GetComponent<Renderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            trophy.name = slot.Id;

            var spot = trophy.AddComponent<InteriorHotspot>();
            spot.Configure(slot.Id, request.GetLabel(slot.Id, slot.Id),
                interactable: false, highlightWhenNotInteractable: true);
            spots[i] = spot;
            hotspots.Add(spot);
        }

        Refresh();
        if (steam != null) steam.AchievementsChanged += Refresh;
    }

    public void ApplyLabels(InteriorEnterRequest request)
    {
        foreach (var spot in spots)
            spot.TooltipLabel = request.GetLabel(spot.HotspotId, spot.TooltipLabel);
    }

    public void Refresh()
    {
        foreach (var spot in spots)
            spot.SetHoverPreview(showAll || (steam != null && steam.IsAchievementUnlocked(spot.HotspotId)) ? null : preview);
    }

    // 初回起動の導入の映像では、未解除のものも含めてすべての展示を解除済みと同じ見た目で並べる。
    public void ShowAll(bool show)
    {
        showAll = show;
        Refresh();
    }

    public void Dispose()
    {
        if (steam != null) steam.AchievementsChanged -= Refresh;
        HoverMaterials.Release(material);
        if (material != null) UnityEngine.Object.Destroy(material);
        if (preview != null) UnityEngine.Object.Destroy(preview);
    }
}
