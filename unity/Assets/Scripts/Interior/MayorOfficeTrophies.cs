using System;
using System.Collections.Generic;
using UnityEngine;

internal sealed class MayorOfficeTrophies : IDisposable
{
    // 座標は現行内装の机・棚板・石壁に合わせた箱の中心と寸法。解除順にかかわらず各実績の位置を固定する。
    private static readonly (string Id, Vector3 Center, Vector3 Size)[] Slots =
    {
        ("FIRST_BUILDING", new Vector3(1.08f, .83f, .17f), new Vector3(.18f, .14f, .18f)),
        ("FIRST_OFFSHORE", new Vector3(.91f, .82f, .35f), new Vector3(.14f, .12f, .14f)),

        ("RAIL_LINES_1", new Vector3(-3.395f, .919f, 1.825f), new Vector3(.18f, .21f, .15f)),
        ("BUS_LINES_1", new Vector3(-3.395f, .919f, 2.025f), new Vector3(.18f, .21f, .15f)),
        ("MONORAIL_LINES_1", new Vector3(-3.395f, .919f, 2.225f), new Vector3(.18f, .21f, .15f)),
        ("LRT_LINES_1", new Vector3(-3.395f, .919f, 2.425f), new Vector3(.18f, .21f, .15f)),
        ("RAIL_LINES_20", new Vector3(-3.395f, 1.568f, 1.825f), new Vector3(.18f, .29f, .16f)),
        ("BUS_LINES_20", new Vector3(-3.395f, 1.568f, 2.025f), new Vector3(.18f, .29f, .16f)),
        ("MONORAIL_LINES_20", new Vector3(-3.395f, 1.568f, 2.225f), new Vector3(.18f, .29f, .16f)),
        ("LRT_LINES_20", new Vector3(-3.395f, 1.568f, 2.425f), new Vector3(.18f, .29f, .16f)),
        ("INDUSTRY_PHARMACEUTICAL", new Vector3(-3.395f, 2.147f, 1.825f), new Vector3(.18f, .23f, .15f)),
        ("INDUSTRY_SEMICONDUCTOR", new Vector3(-3.395f, 2.147f, 2.025f), new Vector3(.18f, .23f, .15f)),
        ("INDUSTRY_PRECISION", new Vector3(-3.395f, 2.147f, 2.225f), new Vector3(.18f, .23f, .15f)),
        ("INDUSTRY_SOFTWARE", new Vector3(-3.395f, 2.147f, 2.425f), new Vector3(.18f, .23f, .15f)),

        ("FLOORS_5", new Vector3(-3.192f, 1.40f, -1.26f), new Vector3(.06f, .28f, .33f)),
        ("FLOORS_10", new Vector3(-3.192f, 1.40f, -.68f), new Vector3(.06f, .32f, .33f)),
        ("FLOORS_20", new Vector3(-3.192f, 1.96f, -1.26f), new Vector3(.06f, .37f, .33f)),
        ("FLOORS_40", new Vector3(-3.192f, 1.96f, -.68f), new Vector3(.06f, .43f, .33f)),
        ("YEARS_10", new Vector3(-3.192f, 1.40f, -2.83f), new Vector3(.06f, .28f, .30f)),
        ("YEARS_100", new Vector3(-3.192f, 1.40f, -2.39f), new Vector3(.06f, .30f, .32f)),
        ("YEARS_500", new Vector3(-3.192f, 1.40f, -1.95f), new Vector3(.06f, .34f, .34f)),
        ("YEARS_1000", new Vector3(-3.192f, 1.96f, -2.64f), new Vector3(.06f, .36f, .36f)),
        ("YEARS_10000", new Vector3(-3.192f, 1.96f, -2.12f), new Vector3(.06f, .42f, .42f)),

        ("TOURISTS_1", new Vector3(3.722f, 1.67f, -.21f), new Vector3(.06f, .25f, .29f)),
        ("TOURISTS_1K", new Vector3(3.722f, 1.67f, -.68f), new Vector3(.06f, .30f, .34f)),
        ("TOURISTS_10K", new Vector3(3.722f, 1.67f, -1.15f), new Vector3(.06f, .35f, .37f)),
        ("POPULATION_10K", new Vector3(3.722f, 1.22f, .51f), new Vector3(.06f, .26f, .30f)),
        ("POPULATION_100K", new Vector3(3.722f, 1.68f, .51f), new Vector3(.06f, .32f, .36f)),
        ("POPULATION_500K", new Vector3(3.722f, 2.16f, .51f), new Vector3(.06f, .39f, .43f)),
        ("POPULATION_1M", new Vector3(3.43f, .425f, 1.02f), new Vector3(.45f, .85f, .45f)),
    };

    private readonly bool showAll = Debug.isDebugBuild;
    private readonly SteamService steam;
    private readonly InteriorHotspot[] spots;
    private readonly Material material;

    public Transform Root { get; }

    public MayorOfficeTrophies(Transform parent, InteriorEnterRequest request, List<InteriorHotspot> hotspots)
    {
        steam = SteamService.Instance;
        if (!showAll && (steam == null || !steam.Initialized)) return;

        Root = new GameObject("AchievementTrophies").transform;
        Root.SetParent(parent, false);
        material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "Achievement Trophy" };
        material.SetColor("_BaseColor", new Color(.76f, .55f, .29f));
        material.SetFloat("_Smoothness", .35f);

        spots = new InteriorHotspot[Slots.Length];
        for (int i = 0; i < Slots.Length; i++)
        {
            var slot = Slots[i];
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = slot.Id;
            box.transform.SetParent(Root, false);
            box.transform.localPosition = slot.Center;
            box.transform.localScale = slot.Size;
            box.GetComponent<Renderer>().sharedMaterial = material;

            var spot = box.AddComponent<InteriorHotspot>();
            spot.Configure(slot.Id, request.GetLabel(slot.Id, slot.Id),
                interactable: false, highlightWhenNotInteractable: true);
            spots[i] = spot;
            hotspots.Add(spot);
        }

        Refresh();
        if (!showAll) steam.AchievementsChanged += Refresh;
    }

    public void ApplyLabels(InteriorEnterRequest request)
    {
        if (spots == null) return;
        foreach (var spot in spots)
            spot.TooltipLabel = request.GetLabel(spot.HotspotId, spot.TooltipLabel);
    }

    public void Refresh()
    {
        if (spots == null) return;
        foreach (var spot in spots)
            spot.gameObject.SetActive(showAll || steam.IsAchievementUnlocked(spot.HotspotId));
    }

    public void Dispose()
    {
        if (steam != null) steam.AchievementsChanged -= Refresh;
        HoverMaterials.Release(material);
        if (material != null) UnityEngine.Object.Destroy(material);
    }
}
