/**
 * Display option layer/mode definitions and icon resolution
 */

// ---- Icon resolution ----

const visualModules = import.meta.glob<{ default: string }>(
  "../../assets/images/visual/*.png",
  { eager: true },
);

const trafficModules = import.meta.glob<{ default: string }>(
  "../../assets/images/traffics/*.png",
  { eager: true },
);

const pathModules = import.meta.glob<{ default: string }>(
  "../../assets/images/paths/*.png",
  { eager: true },
);

const spaceModules = import.meta.glob<{ default: string }>(
  "../../assets/images/spaces/*.{png,svg}",
  { eager: true },
);

const buildingModules = import.meta.glob<{ default: string }>(
  "../../assets/images/buildings/*.png",
  { eager: true },
);

const alertModules = import.meta.glob<{ default: string }>(
  "../../assets/images/alerts/*.{png,svg}",
  { eager: true },
);

// Vehicle icons used for the public transport tab and line type buttons.
const transportModules = import.meta.glob<{ default: string }>(
  "../../assets/images/transport/*.png",
  { eager: true },
);

const ALL_MODULES: Record<string, { default: string }> = {
  ...visualModules,
  ...trafficModules,
  ...pathModules,
  ...spaceModules,
  ...buildingModules,
  ...alertModules,
  ...transportModules,
};

export function resolveDisplayIcon(iconPath: string): string {
  const key = `../../assets/images/${iconPath}`;
  return ALL_MODULES[key]?.default ?? "";
}

// ---- Types ----

export type DisplaySubMode = {
  id: string;
  tooltipKey: string;
  icon: string;
};

export type DisplayMode = {
  id: string;
  tooltipKey: string;
  icon: string;
  subModes?: DisplaySubMode[];
  defaultSubMode?: string;
};

export const FLOOR_TYPES = [
  { id: "SPACE_RESIDENCE", tooltipKey: "display.subSpaceResidence", icon: "spaces/space_1.png", color: "#4caf50" },
  { id: "SPACE_RETAIL", tooltipKey: "display.subSpaceRetail", icon: "spaces/space_2.png", color: "#2196f3" },
  { id: "SPACE_FACTORY", tooltipKey: "display.subSpaceFactory", icon: "spaces/space_3.png", color: "#fbc02d" },
  { id: "SPACE_OFFICE", tooltipKey: "display.subSpaceOffice", icon: "spaces/space_4.png", color: "#9c27b0" },
  { id: "SPACE_LODGING", tooltipKey: "display.subSpaceLodging", icon: "spaces/lodging.svg", color: "#e91e63" },
  { id: "SPACE_OTHER", tooltipKey: "display.subSpaceOther", icon: "spaces/space_0.png", color: "#9e9e9e" },
];

/** Building categories for "where can this be built" colors. */
export const BUILDABLE_TYPES = [
  { id: "BUILDING_APARTMENT", tooltipKey: "display.subBdApartment", icon: "buildings/bd_1.png", color: "#2e7d32" },
  { id: "BUILDING_HOUSE", tooltipKey: "display.subBdHouse", icon: "buildings/bd_2.png", color: "#a5d6a7" },
  { id: "BUILDING_RETAIL", tooltipKey: "display.subBdRetail", icon: "buildings/bd_4.png", color: "#2196f3" },
  { id: "BUILDING_FACTORY", tooltipKey: "display.subBdFactory", icon: "buildings/bd_8.png", color: "#fbc02d" },
  { id: "BUILDING_OFFICE", tooltipKey: "display.subBdOffice", icon: "buildings/bd_16.png", color: "#9c27b0" },
  { id: "BUILDING_FARM", tooltipKey: "display.subBdFarm", icon: "buildings/bd_32.png", color: "#795548" },
  { id: "BUILDING_MINE", tooltipKey: "display.subBdMine", icon: "buildings/bd_64.png", color: "#ff9800" },
  { id: "BUILDING_PORT", tooltipKey: "display.subBdPort", icon: "buildings/bd_128.png", color: "#00bcd4" },
  { id: "BUILDING_OTHER", tooltipKey: "display.subBdOther", icon: "buildings/bd_256.png", color: "#9e9e9e" },
  { id: "BUILDING_PUBLIC", tooltipKey: "display.subBdPublic", icon: "buildings/bd_512.png", color: "#f44336" },
];

/**
 * Visibility toggles independent of color modes (modes).
 * Send the enabled toggle IDs to Unity as flags (CSV) in view:change_view.
 */
export type DisplayToggle = {
  id: string;
  labelKey: string;
  icon: string;
};

export type DisplayLayer = {
  id: string;
  titleKey: string;
  defaultMode: string;
  /** Initially enabled toggle IDs. All toggles default to off if omitted. */
  defaultFlags?: string[];
  modes: DisplayMode[];
  toggles?: DisplayToggle[];
};

// ---- Section definitions ----

// Show planned buildings and roads by default. Unity's edit presets force them visible during editing whatever the user chose.
export const DISPLAY_LAYERS: DisplayLayer[] = [
  {
    id: "terrain",
    titleKey: "display.layerTerrain",
    defaultMode: "default",
    modes: [
      { id: "default", tooltipKey: "display.modeTerrainDefault", icon: "visual/normal.png" },
      { id: "transparent", tooltipKey: "display.modeTerrainTransparent", icon: "visual/invisible.png" },
      { id: "elevation", tooltipKey: "display.modeTerrainElevation", icon: "visual/heatmap.png" },
    ],
  },
  {
    id: "alert",
    titleKey: "display.layerAlert",
    defaultMode: "default",
    modes: [
      { id: "default", tooltipKey: "display.layerAlert", icon: "alerts/siren.png" },
      { id: "hidden", tooltipKey: "display.modeHidden", icon: "visual/invisible.png" },
    ],
  },
  {
    id: "road",
    titleKey: "display.layerRoad",
    defaultMode: "default",
    defaultFlags: ["plan"],
    modes: [
      { id: "default", tooltipKey: "display.modeRoadDefault", icon: "visual/normal.png" },
      {
        id: "traffic_color",
        tooltipKey: "display.modeRoadTraffic",
        icon: "visual/traffic.png",
        subModes: [
          { id: "TRAFFIC_PEDESTRIAN", tooltipKey: "display.subPedestrian", icon: "traffics/traffic_pedestrian.png" },
          { id: "TRAFFIC_ROAD", tooltipKey: "display.subRoad", icon: "traffics/traffic_road.png" },
          { id: "TRAFFIC_RAIL", tooltipKey: "display.subRail", icon: "traffics/traffic_rail.png" },
        ],
      },
      { id: "speed_color", tooltipKey: "display.modeRoadSpeed", icon: "visual/speed.png" },
      { id: "durability_color", tooltipKey: "display.modeRoadDurability", icon: "visual/durability.png" },
      { id: "accident_risk_color", tooltipKey: "display.modeRoadAccidentRisk", icon: "alerts/car-accident.png" },
      { id: "zone_color", tooltipKey: "display.modeRoadZone", icon: "visual/region.png" },
      { id: "hidden", tooltipKey: "display.modeHidden", icon: "visual/invisible.png" },
    ],
    toggles: [
      { id: "plan", labelKey: "display.toggleShowPlanRoad", icon: "visual/plan.png" },
      { id: "navigation_guides", labelKey: "display.toggleShowNavigationGuides", icon: "paths/path_7.png" },
      { id: "speed_limit", labelKey: "display.toggleSpeedLimitSigns", icon: "visual/speed.png" },
    ],
  },
  {
    id: "building",
    titleKey: "display.layerBuilding",
    defaultMode: "default",
    defaultFlags: ["plan"],
    modes: [
      { id: "default", tooltipKey: "display.modeBuildingDefault", icon: "visual/normal.png" },
      {
        id: "floor_color",
        tooltipKey: "display.modeBuildingFloor",
        icon: "visual/spaces.png",
        defaultSubMode: FLOOR_TYPES[0].id,
        subModes: FLOOR_TYPES,
      },
      { id: "zone_color", tooltipKey: "display.modeBuildingZone", icon: "visual/region.png" },
      { id: "durability_color", tooltipKey: "display.modeBuildingDurability", icon: "visual/durability.png" },
      { id: "hidden", tooltipKey: "display.modeHidden", icon: "visual/invisible.png" },
    ],
    toggles: [
      { id: "plan", labelKey: "display.toggleShowPlanBuilding", icon: "visual/plan.png" },
      { id: "public", labelKey: "display.toggleHighlightPublic", icon: "buildings/bd_512.png" },
    ],
  },
  {
    id: "parcel",
    titleKey: "display.layerParcel",
    defaultMode: "hidden",
    modes: [
      { id: "hidden", tooltipKey: "display.modeHidden", icon: "visual/invisible.png" },
      { id: "border", tooltipKey: "display.modeParcelBorder", icon: "visual/frame.png" },
      { id: "land_price_color", tooltipKey: "display.modeParcelLandPrice", icon: "visual/price.png" },
      { id: "zone_color", tooltipKey: "display.modeParcelZone", icon: "visual/region.png" },
      { id: "noise_color", tooltipKey: "display.modeParcelNoise", icon: "visual/heatmap.png" },
      { id: "air_pollution_color", tooltipKey: "display.modeParcelAirPollution", icon: "visual/heatmap.png" },
      { id: "crime_color", tooltipKey: "display.modeParcelCrime", icon: "visual/heatmap.png" },
      { id: "sunshine_color", tooltipKey: "display.modeParcelSunshine", icon: "visual/heatmap.png" },
      { id: "nature_color", tooltipKey: "display.modeParcelNature", icon: "visual/heatmap.png" },
      { id: "area_image_color", tooltipKey: "display.modeParcelAreaImage", icon: "visual/heatmap.png" },
      {
        id: "buildable_color",
        tooltipKey: "display.modeParcelBuildable",
        icon: "visual/zoning.png",
        subModes: BUILDABLE_TYPES,
      },
    ],
  },
  {
    id: "district",
    titleKey: "display.layerDistrict",
    defaultMode: "hidden",
    modes: [
      { id: "hidden", tooltipKey: "display.modeHidden", icon: "visual/invisible.png" },
      { id: "border_icon", tooltipKey: "display.modeDistrictBorderIcon", icon: "visual/normal.png" },
    ],
  },
  {
    id: "resource",
    titleKey: "display.layerResource",
    defaultMode: "hidden",
    modes: [
      { id: "hidden", tooltipKey: "display.modeHidden", icon: "visual/invisible.png" },
      { id: "visible", tooltipKey: "display.modeResourceVisible", icon: "visual/normal.png" },
    ],
  },
  {
    // 公共交通レイヤー。表示/非表示は mode(hidden/default) で切り替え、
    // 路線種別ごとの表示は DisplayOptionsPanel の TransitSection が subMode(有効な transit_path_id の CSV) で管理する。
    id: "transit",
    titleKey: "display.layerTransit",
    defaultMode: "hidden",
    modes: [
      { id: "hidden", tooltipKey: "display.modeHidden", icon: "visual/invisible.png" },
      { id: "default", tooltipKey: "display.modeTransitDefault", icon: "visual/normal.png" },
    ],
  },
  {
    // Coverage layer. DisplayOptionsPanel's CoverageSection manages the selected service good through
    // subMode (product ID). Only one good can be selected, since buildings are colored by whether they are in range.
    id: "coverage",
    titleKey: "display.layerCoverage",
    defaultMode: "hidden",
    modes: [
      { id: "hidden", tooltipKey: "display.modeHidden", icon: "visual/invisible.png" },
      { id: "default", tooltipKey: "display.modeCoverageDefault", icon: "alerts/electricity.png" },
    ],
  },
  {
    id: "prop",
    titleKey: "display.layerProp",
    defaultMode: "visible",
    modes: [
      { id: "visible", tooltipKey: "display.modePropVisible", icon: "visual/normal.png" },
      { id: "hidden", tooltipKey: "display.modeHidden", icon: "visual/invisible.png" },
    ],
  },
];
