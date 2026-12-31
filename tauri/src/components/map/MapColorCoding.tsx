/**
 * Color coding controls for buildings and roads on the city map.
 *
 * Each has one row on the bottom edge of the map, starting with a checkbox. While checked, the row shows the current choice
 * and legend in one line, and opens its settings above the line only while the pointer is on it (or keyboard focus is
 * inside). Choices are kept while unchecked.
 *
 * Settings use buttons because the list of a native select opens outside the row, which would end the hover. The kind
 * buttons sit next to the line, below the options, so they stay under the pointer when a kind without options is chosen.
 */

import { useMemo, useState, type ReactNode } from "react";
import { useTranslation } from "react-i18next";
import "./CityMapWindow.css";
import "./MapColorCoding.css";
import {
  PUBLIC_FACILITY_COLOR, SPEED_FULL_SCALE, type BuildingColoring, type RoadColoring,
} from "./featureColors";
import { FLOOR_TYPES } from "../display/displayConstants";
import {
  SPACE_FACTORY, SPACE_LODGING, SPACE_OFFICE, SPACE_OTHER, SPACE_RESIDENCE, SPACE_RETAIL,
} from "../../constants";
import { INDICATOR_COLORS } from "../../utils/indicatorScale";

const SPACE_BITS: Record<string, number> = {
  SPACE_RESIDENCE, SPACE_RETAIL, SPACE_FACTORY, SPACE_OFFICE, SPACE_LODGING, SPACE_OTHER,
};

type BuildingKind = BuildingColoring["mode"];
type TrafficKind = Extract<RoadColoring, "traffic" | "rail" | "pedestrian">;
type RoadKind = "traffic" | Exclude<RoadColoring, TrafficKind>;

const BUILDING_KINDS: { id: BuildingKind; labelKey: string }[] = [
  { id: "floor", labelKey: "cityMap.coloring.floor" },
  { id: "durability", labelKey: "building.durability" },
  { id: "zone", labelKey: "path.zoneName" },
  { id: "public", labelKey: "display.subBdPublic" },
];

const ROAD_KINDS: { id: RoadKind; labelKey: string }[] = [
  { id: "traffic", labelKey: "road.traffic.metric.traffic" },
  { id: "speed", labelKey: "path.baseSpeed" },
  { id: "durability", labelKey: "path.durability" },
  { id: "accidentRisk", labelKey: "cityMap.coloring.accidentRisk" },
  { id: "zone", labelKey: "path.zoneName" },
];

const TRAFFIC_KINDS: { id: TrafficKind; labelKey: string }[] = [
  { id: "traffic", labelKey: "display.subRoad" },
  { id: "rail", labelKey: "display.subRail" },
  { id: "pedestrian", labelKey: "display.subPedestrian" },
];

type Choice<T extends string> = { id: T; label: string; color?: string };

export function MapColorSwatch({ color }: { color: string }) {
  return <span className="map-color-swatch" style={{ backgroundColor: color }} />;
}

/** Gradient legend from the low to the high end of an item. goodAt is the end where the value is favorable. */
function GoodnessLegend({ low, high, goodAt }: { low: string; high: string; goodAt: "low" | "high" }) {
  const colors = goodAt === "high" ? [...INDICATOR_COLORS] : [...INDICATOR_COLORS].reverse();
  return (
    <>
      <span>{low}</span>
      <span className="map-color-row__gradient" style={{ background: `linear-gradient(to right in srgb, ${colors.join(", ")})` }} />
      <span>{high}</span>
    </>
  );
}

function ChoiceButtons<T extends string>({ choices, value, onChange }: {
  choices: Choice<T>[]; value: T; onChange: (value: T) => void;
}) {
  return (
    <div className="map-color-row__choices">
      {choices.map(({ id, label, color }) => (
        <button
          key={id}
          type="button"
          className={`map-color-row__choice ${id === value ? "map-color-row__choice--on" : ""}`}
          aria-pressed={id === value}
          onClick={() => onChange(id)}
        >
          {color && <MapColorSwatch color={color} />}
          {label}
        </button>
      ))}
    </div>
  );
}

function ColorRow({ title, on, onToggle, kind, legend, options, kinds }: {
  title: string; on: boolean; onToggle: (on: boolean) => void;
  kind: string; legend: ReactNode; options: ReactNode; kinds: ReactNode;
}) {
  return (
    <div className="city-map-window__plate map-color-row" role="group" aria-label={title}>
      <label className="map-color-row__toggle">
        <input type="checkbox" checked={on} onChange={(e) => onToggle(e.target.checked)} />
        {title}
      </label>
      {on && (
        <>
          <span>{kind}</span>
          {legend}
          <div className="map-color-row__panel">
            {options}
            {kinds}
          </div>
        </>
      )}
    </div>
  );
}

export type MapColorCoding = {
  /** Pass to CityMapCanvas's buildingColoring and roadColoring. */
  buildingColoring: BuildingColoring | null;
  roadColoring: RoadColoring | null;
  rows: ReactNode;
};

export function useMapColorCoding(): MapColorCoding {
  const { t } = useTranslation();
  const [buildingsOn, setBuildingsOn] = useState(false);
  const [buildingKind, setBuildingKind] = useState<BuildingKind>("floor");
  const [floorId, setFloorId] = useState(FLOOR_TYPES[0].id);
  const [roadsOn, setRoadsOn] = useState(false);
  const [roadKind, setRoadKind] = useState<RoadKind>("traffic");
  const [trafficKind, setTrafficKind] = useState<TrafficKind>("traffic");

  const floor = FLOOR_TYPES.find(({ id }) => id === floorId)!;
  const buildingColoring = useMemo<BuildingColoring | null>(() => {
    if (!buildingsOn) return null;
    return buildingKind === "floor"
      ? { mode: "floor", space: SPACE_BITS[floor.id], color: floor.color }
      : { mode: buildingKind };
  }, [buildingsOn, buildingKind, floor]);
  const roadColoring = !roadsOn ? null : roadKind === "traffic" ? trafficKind : roadKind;

  const labeled = <T extends string>(items: { id: T; labelKey: string }[]): Choice<T>[] =>
    items.map(({ id, labelKey }) => ({ id, label: t(labelKey) }));
  const buildingKinds = labeled(BUILDING_KINDS);
  const roadKinds = labeled(ROAD_KINDS);
  const trafficKinds = labeled(TRAFFIC_KINDS);
  const floors = FLOOR_TYPES.map(({ id, tooltipKey, color }) => ({ id, label: t(tooltipKey), color }));
  const labelOf = <T extends string>(choices: Choice<T>[], id: T) => choices.find((choice) => choice.id === id)?.label ?? "";

  const low = t("cityMap.coloring.low");
  const high = t("cityMap.coloring.high");
  const durabilityLegend = <GoodnessLegend low={low} high={high} goodAt="high" />;
  const buildingLegends: Record<BuildingKind, ReactNode> = {
    floor: <><MapColorSwatch color={floor.color} /><span>{t(floor.tooltipKey)}</span></>,
    durability: durabilityLegend,
    zone: null,
    public: <MapColorSwatch color={PUBLIC_FACILITY_COLOR} />,
  };
  const roadLegends: Record<RoadKind, ReactNode> = {
    traffic: (
      <>
        <span>{labelOf(trafficKinds, trafficKind)}</span>
        <GoodnessLegend low={t("cityMap.coloring.few")} high={t("cityMap.coloring.many")} goodAt="low" />
      </>
    ),
    speed: <GoodnessLegend low="0" high={`${SPEED_FULL_SCALE} km/h`} goodAt="high" />,
    durability: durabilityLegend,
    accidentRisk: <GoodnessLegend low={low} high={high} goodAt="low" />,
    zone: null,
  };

  return {
    buildingColoring,
    roadColoring,
    rows: (
      <>
        <ColorRow
          title={t("display.layerBuilding")}
          on={buildingsOn}
          onToggle={setBuildingsOn}
          kind={labelOf(buildingKinds, buildingKind)}
          legend={buildingLegends[buildingKind]}
          options={buildingKind === "floor" && <ChoiceButtons choices={floors} value={floorId} onChange={setFloorId} />}
          kinds={<ChoiceButtons choices={buildingKinds} value={buildingKind} onChange={setBuildingKind} />}
        />
        <ColorRow
          title={t("display.layerRoad")}
          on={roadsOn}
          onToggle={setRoadsOn}
          kind={labelOf(roadKinds, roadKind)}
          legend={roadLegends[roadKind]}
          options={roadKind === "traffic" && <ChoiceButtons choices={trafficKinds} value={trafficKind} onChange={setTrafficKind} />}
          kinds={<ChoiceButtons choices={roadKinds} value={roadKind} onChange={setRoadKind} />}
        />
      </>
    ),
  };
}
