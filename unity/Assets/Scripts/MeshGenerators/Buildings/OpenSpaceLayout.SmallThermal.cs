using System;
using System.Collections.Generic;
using NetTopologySuite.Geometries;
using UnityEngine;

/// <summary>
/// Thermal power plant on a site too small for a turbine hall with its boiler: the diesel station of a small island. The
/// layout of a full plant is in OpenSpaceLayout.Works.cs.
/// </summary>
public static partial class OpenSpaceLayout
{
    const double GensetYard = 7.5;  // Depth of the yard between the gate and the first engine house, and between two rows of them (m).

    /// <summary>
    /// Behind the gate, a yard with the main transformer on one side of the way in and the fuel tank on the other; then the
    /// engine house, one bay to a generating set, the bays meeting edge to edge across the site. Deeper sites repeat the
    /// house behind a yard of the same depth. No service roads: trucks reach the doors over the yard.
    /// </summary>
    static void SmallThermal(Plan p, uint seed, IReadOnlyDictionary<string, Vector2> sizes)
    {
        var y = OpenYard(p, seed, sizes, roads: false);
        if (y == null) return;
        y.CarsFollowUse = true;
        if (sizes.TryGetValue("site_genset", out var bay))
        {
            int bays = (int)Math.Floor((y.Env.Width + 1e-6) / bay.x);
            double left = y.Env.MinX + (y.Env.Width - bays * bay.x) * .5;
            // A site barely deeper than the house gives up part of the yard rather than the house.
            double t = y.Env.MinY + Math.Max(0, Math.Min(GensetYard, y.Env.Height - bay.y));
            for (; t + bay.y <= y.Env.MaxY + 1e-6; t += bay.y + GensetYard)
                for (int i = 0; i < bays; i++) y.Put("site_genset", left + (i + .5) * bay.x, t + bay.y * .5, 0, -1);
        }
        y.Take(Rect(y.GateS - FacilityGateWidth * .5, y.Env.MinY - y.Edge, y.GateS + FacilityGateWidth * .5, y.Env.MinY + GensetYard));
        // Both stand side-on, so that they fit beside the way in on the narrowest site.
        foreach (var (part, side) in new[] { ("site_transformer", -1), ("site_daytank", 1) })
            if (sizes.TryGetValue(part, out var size))
                y.Put(part, y.GateS + side * (FacilityGateWidth * .5 + .3 + size.y * .5), y.Env.MinY + size.x * .5, -side, 0);
        Lawn(y, seed, 3);
        y.Close();
    }
}
