using System.Collections.Generic;

/// <summary>
/// Which company of a factory works in the hall behind the gate, and the floors the directory gives. The core defines only the building, not the floor,
/// so floors are filled from the ground up, the largest company first. The result depends only on the tenants and the building.
/// </summary>
public sealed class WorksPlan
{
    /// <summary>The company in the hall on the ground floor, or null when the building is vacant.</summary>
    public readonly Tenant first;
    public readonly List<(int floor, string name)> directory = new();

    /// <param name="floorArea">Floor area of one story (m²).</param>
    public WorksPlan(IReadOnlyList<Tenant> tenants, int floors, float floorArea)
    {
        var ranked = new List<Tenant>(tenants);
        ranked.Sort((a, b) => a.area != b.area ? b.area.CompareTo(a.area) : a.id.CompareTo(b.id));
        float used = 0f;
        foreach (var tenant in ranked)
        {
            first ??= tenant;
            directory.Add((System.Math.Min(floors, 1 + (int)(used / System.Math.Max(1f, floorArea))), tenant.name));
            used += tenant.area;
        }
    }
}
