using System;
using System.Collections.Generic;

/// <summary>One business renting floors in a building. The core defines only the building, not the floor or the position.</summary>
public sealed class Tenant
{
    public int id, variant, status;
    public float area;
    public string name;
}

/// <summary>One unit of the ground-floor front, measured from the left end seen from the street. tenant is null for a vacant unit.</summary>
public readonly struct FrontUnit
{
    public readonly float x, width;
    public readonly Tenant tenant;

    public FrontUnit(float x, float width, Tenant tenant)
    {
        this.x = x;
        this.width = width;
        this.tenant = tenant;
    }

    public float Center => x + width * .5f;
}

/// <summary>
/// Which tenants face the street and how the front is divided among them. The result depends only on the tenants and the front,
/// so a street looks the same whenever it is drawn and nothing is saved.
/// Order: trades that live on foot traffic first, then one shop of each trade before the second of any, then larger floors, then older shops.
/// The front takes the shops that fit at about one per Pitch; the others count as upstairs, in the same order from the second floor.
/// </summary>
public sealed class TenantPlan
{
    private const float Pitch = 3.3f, MinWidth = 2.7f, MaxWidth = 6.5f;
    private const float VacantArea = 49f;    // Floor area (m²) a vacant unit counts as when widths are shared.

    public readonly List<FrontUnit> units = new();
    /// <summary>Most prominent shop of each floor from the second up.</summary>
    public readonly List<(int floor, Tenant tenant)> upstairs = new();
    /// <summary>Left end of the building entrance; meaningful only when doorWidth is above 0.</summary>
    public float doorX, doorWidth;

    /// <param name="length">Length of the front (m).</param>
    /// <param name="door">Width of the entrance to the upper floors, or 0 when the whole front is shops.</param>
    /// <param name="capacity">Rentable shop area of the building (m²).</param>
    public static TenantPlan Create(IReadOnlyList<Tenant> tenants, Func<int, bool> needsFootTraffic, float length, float door, int floors, float capacity)
    {
        var plan = new TenantPlan();
        var queue = Rank(tenants, needsFootTraffic);
        float rented = 0f;
        foreach (var tenant in queue) rented += tenant.area;
        bool vacant = capacity - rented > 40f;
        int next = 0;
        if (door <= 0f) plan.Fill(0f, length, queue, ref next, vacant);
        else
        {
            plan.doorWidth = Math.Min(door, length);
            float side = (length - plan.doorWidth) * .5f;
            if (side >= MinWidth)
            {
                plan.doorX = side;
                plan.Fill(0f, side, queue, ref next, vacant);
                plan.Fill(side + plan.doorWidth, side, queue, ref next, vacant);
            }
            else
            {
                // Too narrow for a shop on both sides: one shop and the entrance at the end.
                plan.doorX = length - plan.doorWidth;
                if (plan.doorX > 1.5f) plan.Fill(0f, plan.doorX, queue, ref next, vacant);
            }
        }

        if (floors < 2) return plan;
        float perFloor = Math.Max(1f, capacity / floors), used = perFloor;
        int floor = 1;
        for (int i = next; i < queue.Count && floor <= floors; i++)
        {
            if (used >= perFloor)
            {
                floor += Math.Max(1, (int)(used / perFloor));
                used = 0f;
                if (floor > floors) break;
                plan.upstairs.Add((floor, queue[i]));
            }
            used += queue[i].area;
        }
        return plan;
    }

    private static List<Tenant> Rank(IReadOnlyList<Tenant> tenants, Func<int, bool> needsFootTraffic)
    {
        var ranked = new List<Tenant>(tenants);
        ranked.Sort((a, b) => a.area != b.area ? b.area.CompareTo(a.area) : a.id.CompareTo(b.id));
        var seen = new Dictionary<int, int>();
        var order = new Dictionary<Tenant, int>();
        for (int i = 0; i < ranked.Count; i++)
        {
            var tenant = ranked[i];
            seen.TryGetValue(tenant.variant, out int nth);
            seen[tenant.variant] = nth + 1;
            order[tenant] = ((needsFootTraffic(tenant.variant) ? 0 : 1) * 1000 + Math.Min(nth, 999)) * 1000 + Math.Min(i, 999);
        }
        ranked.Sort((a, b) => order[a].CompareTo(order[b]));
        return ranked;
    }

    private void Fill(float start, float length, List<Tenant> queue, ref int next, bool vacant)
    {
        int count = Math.Max(1, (int)Math.Round(length / Pitch, MidpointRounding.AwayFromZero));
        var shops = new List<Tenant>();
        while (shops.Count < count && next < queue.Count) shops.Add(queue[next++]);
        // In order of ID, so that a change of rank rarely swaps the shops on the street.
        shops.Sort((a, b) => a.id.CompareTo(b.id));
        if (shops.Count == 0 || (vacant && shops.Count < count && length / shops.Count > MaxWidth)) shops.Add(null);
        float x = start;
        float[] widths = Widths(length, shops);
        for (int i = 0; i < shops.Count; i++)
        {
            units.Add(new FrontUnit(x, widths[i], shops[i]));
            x += widths[i];
        }
    }

    /// <summary>Share the length in proportion to the square root of the floor area. Shops below MinWidth are widened at the others' expense.</summary>
    private static float[] Widths(float length, List<Tenant> shops)
    {
        int count = shops.Count;
        var weights = new float[count];
        var widths = new float[count];
        for (int i = 0; i < count; i++) weights[i] = (float)Math.Sqrt(Math.Max(1f, shops[i]?.area ?? VacantArea));
        float floor = Math.Min(MinWidth, length / count);
        var widened = new bool[count];
        for (bool changed = true; changed;)
        {
            changed = false;
            float rest = length, sum = 0f;
            for (int i = 0; i < count; i++)
                if (widened[i]) rest -= floor;
                else sum += weights[i];
            for (int i = 0; i < count; i++)
            {
                widths[i] = widened[i] ? floor : weights[i] * rest / sum;
                if (widened[i] || widths[i] >= floor - 1e-4f) continue;
                widened[i] = changed = true;
            }
        }
        return widths;
    }
}
