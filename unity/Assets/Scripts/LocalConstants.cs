using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Microsoft.VisualBasic;
using UnityEngine;

/// <summary>
/// Defines constants used throughout the game.
/// </summary>
public static class LocalConstants
{
    public static readonly Dictionary<int, Color> SPACE_TYPE_COLOR_MAP = new Dictionary<int, Color>
    {
        { Constants.SPACE_RESIDENCE, new Color(0.25f, 0.8f, 0.25f) },
        { Constants.SPACE_RETAIL, new Color(0.25f, 0.5f, 0.95f) },
        { Constants.SPACE_FACTORY, new Color(0.95f, 0.85f, 0.2f) },
        { Constants.SPACE_OFFICE, new Color(0.6f, 0.4f, 0.9f) },
        { Constants.SPACE_OTHER, new Color(0.7f, 0.7f, 0.7f) },
        { Constants.SPACE_LODGING, new Color(0.91f, 0.12f, 0.39f) },
    };
    /// <summary>
    /// Fallback height per floor (m).
    /// Used only when height_per_floor is unavailable in master data.
    /// The world uses 1 Unity unit = 1m, matching the master default of 4.0.
    /// </summary>
    public const float FLOOR_HEIGHT = 4f;

    // ------------------------------------------------------------------
    // Combined rendering of nearby tracks to make double track visible.
    // There is no internal double-track unit; two one-way single tracks represent double track.
    // Nearby parallel tracks share combined trackbeds, noise barriers, catenary poles, and beams
    // (TrackAdjacency / TrackPath; rendering only, with no backend effect).
    // ------------------------------------------------------------------

    /// <summary>
    /// Maximum XZ gap between trackbed edges for merging (m).
    /// Connect neighboring tracks into one corridor when the gap between their trackbed edges is at or below this value.
    /// This is not centerline distance, so variants of different widths join consistently.
    /// </summary>
    public const float TRACK_MERGE_MAX_EDGE_GAP = 4.0f;

    /// <summary>
    /// Maximum Y difference for merging (m), compared using terrain-following rendered polylines,
    /// so tracks on different levels, such as elevated/ground or ground/underground, do not merge.
    /// </summary>
    public const float TRACK_MERGE_MAX_DY = 1.0f;

    /// <summary>
    /// Maximum tangent-angle difference for merging (degrees). Use the absolute tangent dot product
    /// so tracks laid in opposite directions for inbound/outbound service can still merge.
    /// </summary>
    public const float TRACK_MERGE_MAX_ANGLE_DEG = 20.0f;

    /// <summary>
    /// Maximum angle difference for merging tracks converging at a merge or branch (degrees).
    /// Only when trackbed edge gaps are at most TRACK_MERGE_MAX_EDGE_GAP,
    /// allow merging into one corridor up to this angle, even above TRACK_MERGE_MAX_ANGLE_DEG.
    /// Waiting for tangents to align within 20 degrees would delay merging double-track beds until they overlap,
    /// letting the noise barrier between tracks intrude into the other track.
    /// The value matches node turn constraint RAIL_MAX_TURN_ANGLE_DEG,
    /// the maximum entry angle that can form a merge.
    /// </summary>
    public const float TRACK_MERGE_MAX_CONVERGE_ANGLE_DEG = 45.0f;

    // ------------------------------------------------------------------
    // Track joints: TrackEndTransition S-curves and straight connections without an intersection slab.
    // ------------------------------------------------------------------

    public const float TRACK_TRANSITION_DEFAULT_RADIUS = 100f; // S-curve radius for tracks without a master-data minimum curve radius (m).
    public const float TRACK_JOIN_MAX_BEND_DEG = 2.0f; // Allowed centerline bend at nodes joining tracks without an intersection slab (degrees), following ROAD_MERGE_MAX_MAIN_BEND_DEG for motorways.
    public const float TRACK_JOIN_LATERAL_TOLERANCE = 0.01f; // Tolerance for matching lateral track position and width at two ends joined without a slab (m).
    public const float PROVISIONAL_TRACK_WELD_HEIGHT = 0.5f; // Maximum absolute-elevation difference for connecting node-less planned, under-construction, or preview track ends (m), matching the core's welding on completion.

    public const float ROAD_MERGE_MAX_EDGE_GAP = 2.0f; // Join motorway main-line and ramp surfaces when their edges are within this gap (m).
    public const float ROAD_MERGE_MAX_ANGLE_DEG = 30.0f; // Maximum angle difference for merging or incorporating a main line and ramp (degrees).
    public const float ROAD_MERGE_MAX_DY = 1.0f; // Maximum height difference for merging adjacent sections whose road surfaces do not overlap (m).
    public const float ROAD_MERGE_OVERLAP_MAX_DY = 4.0f; // Maximum height difference for bringing a ramp to main-line height where surfaces overlap (m).
    public const float ROAD_MERGE_SINK = 0.02f; // Lower the merged ramp surface below the main line by this amount to prevent Z-fighting (m).
    public const float ROAD_MERGE_MAX_ADDED_GRADE = 0.04f; // Maximum added grade while transitioning the adjusted ramp height back to its original vertical alignment.
    public const float ROAD_MERGE_MIN_TRANSITION = 20f; // Minimum length of the ramp-height transition (m).
    public const float ROAD_MERGE_MAX_TRANSITION = 120f; // Maximum length of the ramp-height transition (m).
    public const float ROAD_MERGE_MAX_MAIN_BEND_DEG = 2.0f; // Allowed main-line bend at nodes joining main lines without an intersection slab (degrees).
    public const float INTERSECTION_SURFACE_VERTEX_SPACING = 2.0f; // Spacing of interior intersection-surface vertices (m). Fine triangles follow grade curvature without bending across a diagonal.

    // ------------------------------------------------------------------
    // 3D rendering during construction (STATUS_CONSTRUCTING).
    // Buildings: dirt mound covering the site, then what the site's kind stands on it (ConstructionSiteStage).
    // Paths: dirt strip covering the route + elevated pillars only + tunnel portals only.
    // ------------------------------------------------------------------

    /// <summary>Share of the construction progress spent on earthworks before anything stands (every kind of site).</summary>
    public const float CONSTRUCTION_GROUNDWORK_SHARE = 0.3f;

    /// <summary>
    /// Footprint area (m²) per pile driver during the earthworks (one at least), and the most one site gets. A footprint of this area
    /// gets the modeled size; a smaller one gets a machine scaled down with its side length, to CONSTRUCTION_PILE_DRIVER_MIN_SCALE at least.
    /// </summary>
    public const float CONSTRUCTION_PILE_DRIVER_AREA = 1000f;
    public const int CONSTRUCTION_PILE_DRIVER_MAX = 4;
    public const float CONSTRUCTION_PILE_DRIVER_MIN_SCALE = 0.5f;

    /// <summary>Share of the progress at the end during which a building stands finished on bare ground, without scaffolding or cranes.</summary>
    public const float CONSTRUCTION_FINISHING_SHARE = 0.2f;

    /// <summary>Minimum floor count for a tower crane on a building. Lower-rise construction sites do not get one.</summary>
    public const int CONSTRUCTION_CRANE_MIN_FLOORS = 6;

    /// <summary>
    /// Scale of the crane on a building with CONSTRUCTION_CRANE_MIN_FLOORS. It grows with the floor count to the modeled size,
    /// reached at CONSTRUCTION_TOWER_MIN_FLOORS, as small buildings get small cranes.
    /// </summary>
    public const float CONSTRUCTION_CRANE_MIN_SCALE = 0.5f;

    /// <summary>Minimum floor count built as a tower: scaffolding only around the floors under work, above the finished floors.</summary>
    public const int CONSTRUCTION_TOWER_MIN_FLOORS = 20;

    /// <summary>Floors a tower's scaffolding covers below the steel frame.</summary>
    public const int CONSTRUCTION_TOWER_SCAFFOLD_FLOORS = 10;

    /// <summary>Floors of bare steel frame a tower's structure leads its scaffolding by.</summary>
    public const int CONSTRUCTION_TOWER_FRAME_FLOORS = 2;

    /// <summary>Footprint area (m²) per crane on a building's top, and the most cranes one building gets.</summary>
    public const float CONSTRUCTION_BUILDING_CRANE_AREA = 1500f;
    public const int CONSTRUCTION_BUILDING_CRANE_MAX = 3;

    /// <summary>Site area (m²) per tower crane on a facility's site (smaller sites get none), the most one site gets, and the mast height (m).</summary>
    public const float CONSTRUCTION_FACILITY_CRANE_AREA = 5000f;
    public const int CONSTRUCTION_FACILITY_CRANE_MAX = 4;
    public const float CONSTRUCTION_FACILITY_CRANE_HEIGHT = 40f;

    /// <summary>Base dirt-mound thickness (m). Site and road dirt rises this far above the ground.</summary>
    public const float CONSTRUCTION_DIRT_THICKNESS = 0.4f;

    /// <summary>Noise bump amplitude on the dirt mound's top (m). Uses multi-octave fbm (ConstructionMeshUtil.DirtNoise).</summary>
    public const float CONSTRUCTION_DIRT_BUMP_AMPLITUDE = 0.35f;

    /// <summary>World frequency of the base dirt-noise octave (1/m). Multiply coordinates by this value (wavelength about 6.7m); higher octaves use 2.7x and 6.1x.</summary>
    public const float CONSTRUCTION_DIRT_NOISE_SCALE = 0.15f;

    /// <summary>Maximum edge length of provisional floor meshes before terrain tiles load (m). Unused after loading, when clipping follows the terrain grid.</summary>
    public const float SITE_FLOOR_MAX_EDGE = 6f;

    /// <summary>Allowed screen-space error for Terrain rendering LOD, limiting shape differences from covering floors and roads.</summary>
    public const float TERRAIN_HEIGHTMAP_PIXEL_ERROR = 1f;

    /// <summary>Extra width added to road width for under-construction path dirt strips (m).</summary>
    public const float CONSTRUCTION_PATH_DIRT_EXTRA_WIDTH = 1.0f;

    /// <summary>
    /// Prefix folder for standard parts shared by all buildings.
    /// scaffold/crane parts fall back from variant (a{variant}) to building type (b{bd_type}) to this folder
    /// (Models/Buildings/common/). Since common has no appearance models,
    /// parts go directly in it without a suffix folder.
    /// </summary>
    public const string CONSTRUCTION_COMMON_PREFIX = "common";

    public const float VEHICLE_TIME_EXAGGERATION = 60f; // Time-compression factor for car rendering. 1 means physically accurate simultaneous vehicle counts, almost always 0.
    public const float PEDESTRIAN_SIDEWALK_SURFACE = 0.2f; // Modeled sidewalk height from part bottom to top (m), using the standard sidewalk prefab's value.
    public const float PATH_GRADE_SMOOTH_MIN_M = 10f; // Elevation moving-average distance before grade evaluation (m). Keep equal to backend geo_path_alignment's _MIN_GRADE_SMOOTH_M.

    public const bool UNITY_LOG_BUILDING = false; // BuildingMeshBuilder and others.
    public const bool UNITY_LOG_ROAD = false;     // RoadPath and others.
    public const bool UNITY_LOG_LOADER = false;   // Loading progress logs from CellDataLoader and each Manager.
    public const bool UNITY_LOG_TIMING = false; // [TIMING] measurement logs.
}

/// <summary>
/// Debug.Log wrapper used with LocalConstants.UNITY_LOG_*.
/// A batch emits dozens of timing lines, so use NoStacktrace to avoid collecting a stack trace for each line.
/// </summary>
public static class UnityLog
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void If(bool enabled, object message)
    {
        if (enabled) Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", message);
    }

    /// <summary>The callback is not invoked when disabled, avoiding expensive interpolation when needed.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void If(bool enabled, Func<object> message)
    {
        if (enabled) Debug.LogFormat(LogType.Log, LogOption.NoStacktrace, null, "{0}", message());
    }
}
