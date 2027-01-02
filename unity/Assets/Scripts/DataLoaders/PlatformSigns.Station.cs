using System;
using System.Collections.Generic;
using GeneratedModels;
using UnityEngine;

/// <summary>
/// The boards in and around station buildings: the platforms over the gates, the next departures of the whole station, a diagram of its lines over the
/// ticket machines, and the lines at the entrances. Platforms and trains are known only as far as they are drawn; the lines are always known.
/// </summary>
public sealed partial class PlatformSigns
{
    private const int HallRows = 4, GateCells = 3, DiagramLines = 2, DiagramStops = 5;

    private readonly Dictionary<StationFaces, View> houses = new();

    private void Show(StationFaces faces, ref bool painted)
    {
        var house = paths.GetPathData(faces.Station);
        if (house == null || house.status != Constants.STATUS_ACTIVE) return;
        if (!houses.TryGetValue(faces, out var view))
        {
            if (painted) return;
            houses[faces] = view = new View();
        }
        view.seen = true;
        var platforms = PlatformsOf(house);
        var gates = Gates(platforms);
        var diagrams = Diagrams(house.path_id);
        long content = ContentOf(faces, gates, diagrams);
        if (view.faces == null || view.faces.Lost || view.content != content)
        {
            if (painted) return;
            painted = true;
            if (view.faces != null) Destroy(view.faces.gameObject);
            view.content = content;
            view.faces = PaintFaces(faces, gates, diagrams);
        }
        var trains = new List<(StationPlatforms.Service, int)>();
        foreach (var platform in platforms)
            foreach (var service in platform.services) trains.Add((service, platform.number));
        Departures(view, faces.signs, trains, HallRows);
    }

    /// <summary>One line of each platform, and then more lines of them while there is room.</summary>
    private static List<(int number, Color color, string line, string bound)> Gates(List<StationPlatforms.Platform> platforms)
    {
        var cells = new List<(int number, Color, string, string)>();
        var listed = new HashSet<(int, int, int)>();
        for (int turn = 0; turn < GateCells; turn++)
            foreach (var platform in platforms)
            {
                var service = platform.services.Find(s => !listed.Contains((platform.number, s.line.line_agent_id, s.bound)));
                if (service == null || cells.Count >= GateCells) continue;
                listed.Add((platform.number, service.line.line_agent_id, service.bound));
                cells.Add((platform.number, ColorOf(service), service.line.name, Bound(service)));
            }
        cells.Sort((a, b) => a.number.CompareTo(b.number));
        return cells;
    }

    /// <summary>The lines that stop here, with the stops on either side.</summary>
    private List<(Color color, string line, IReadOnlyList<string> stops, int here)> Diagrams(int house)
    {
        var diagrams = new List<(Color, string, IReadOnlyList<string>, int)>();
        foreach (var line in TransitDataStore.Ensure().Lines)
        {
            int at = line?.stop_points?.FindIndex(stop => stop.station_path_id is int path && paths.GetPathData(path)?.house_path_id == house) ?? -1;
            if (at < 0) continue;
            int count = Mathf.Min(DiagramStops, line.stop_points.Count), from = Mathf.Clamp(at - DiagramStops / 2, 0, line.stop_points.Count - count);
            var stops = new List<string>();
            for (int i = from; i < from + count; i++) stops.Add(StationPlatforms.StopName(line.stop_points[i].node_id));
            diagrams.Add((ColorOf(line), line.name, stops, at - from));
        }
        return diagrams;
    }

    private static long ContentOf(StationFaces faces, List<(int number, Color color, string line, string bound)> gates,
        List<(Color color, string line, IReadOnlyList<string> stops, int here)> diagrams)
    {
        unchecked
        {
            long hash = 17;
            void Mix(int value) => hash = hash * 1099511628211L + value;
            Mix(CityInfoStore.Language?.GetHashCode() ?? 0);
            foreach (var gate in gates) Mix(gate.GetHashCode());
            foreach (var diagram in diagrams)
            {
                Mix((diagram.color, diagram.line, diagram.here).GetHashCode());
                foreach (string stop in diagram.stops) Mix(stop?.GetHashCode() ?? 1);
            }
            foreach (var sign in faces.signs) Mix(sign.center.GetHashCode());
            return hash;
        }
    }

    private GroundAssembly PaintFaces(StationFaces faces, List<(int number, Color color, string line, string bound)> gates,
        List<(Color color, string line, IReadOnlyList<string> stops, int here)> diagrams)
    {
        var view = GroundAssembly.Create(transform, "StationSigns");
        foreach (var sign in faces.signs)
        {
            Material material = null;
            foreach (var side in Sides(sign))
            {
                int width = Mathf.RoundToInt(side.width * PixelsPerMeter), height = Mathf.RoundToInt(side.height * PixelsPerMeter);
                if (material == null) material = Painted(view, Image(sign, width, height), false);
                if (material == null) break;
                AddQuad(view, side, material);
            }
        }
        view.gameObject.SetActive(true);
        return view;

        RenderTexture Image(PlatformDecks.Sign sign, int width, int height)
        {
            if (sign.face.StartsWith("gates", StringComparison.Ordinal)) return gates.Count > 0 ? SignFacePainter.PaintGates(gates, width, height) : null;
            if (sign.face.StartsWith("lines", StringComparison.Ordinal))
                return diagrams.Count > 0 ? SignFacePainter.PaintLines(diagrams.GetRange(0, Mathf.Min(DiagramLines, diagrams.Count)), width, height) : null;
            if (sign.face.StartsWith("routes", StringComparison.Ordinal))
                return diagrams.Count > 0 ? SignFacePainter.PaintRoutes(diagrams.ConvertAll(diagram => (diagram.color, diagram.line)), width, height) : null;
            return Poster(sign, faces.Station, width, height) is var (_, paint) ? paint() : null;
        }
    }
}
