/**
 * IPC utilities for MemoryMappedFile communication with graphics (Unity). Pass through Tauri invoke to Rust's
 * send_window_action, then send through the shared memory to Unity. Event names are colon-separated (e.g.
 * `view:change_view`). Sending function comments and received-event constant comments here define event
 * meanings/payloads. Public docs programs/IPC連携の整理.md define transport, Envelope, and synchronization
 * principles.
 */

import { invoke } from "@tauri-apps/api/core";
import type { GraphicsSettings, TurnSky } from "./settings";

/** 案内の変更・再接続時に全体を置き換える。カメラは lookUp で仰角を指定し、accidentPath の道路に事故車があればその車体を注視する。 */
export async function sendTutorialGuide(state: import("../tutorial/model").Snapshot): Promise<void> {
  await invoke("send_window_action", { windowType: "tutorial", entity: null, action: "tutorial:apply", params: state });
}

export const IPC_EVENT_WEATHER_STATE = "weather:state";
/**
 * Remaining seconds until the next epoch. The UI counts down locally only while `running` is true.
 * Unity sends this only when state departs from the UI's local count (cycle start, stop/resume, world pause,
 * cycle length change, or cycle end). `world_paused` is true while Unity's global pause (top-left button or
 * system menu) holds all animations, weather, daytime, and Unity audio; the cockpit disables timer controls then.
 */
export type ClockState = { remaining_seconds: number; running: boolean; world_paused?: boolean };
export const IPC_EVENT_CLOCK_STATE = "clock:state";
/** 周期が終わり、編集中でもないとき Unity が1回送る。UI は開始ボタンと同じ手順でエポックを始める。 */
export const IPC_EVENT_EPOCH_DUE = "epoch:due";
/**
 * 周期の長さ・時間を止めているか・空(計算中もその終わりの位置で待つ)・UI のウィンドウで編集中か(3Dの編集と同じく、
 * 周期が終わっても編集の終わりを待つ)を Unity の時計へ渡す。変わったときと Unity の再起動時だけ送る。Unity は clock:state で応える。
 */
export async function sendClockSettings(cycleSeconds: number, stopped: boolean, sky: TurnSky, editing: boolean): Promise<void> {
  await invoke("send_window_action", {
    windowType: "cockpit", entity: null, action: "clock:set", params: { cycle_seconds: cycleSeconds, stopped, sky, editing },
  });
}
/**
 * 今の周期の残り時間を seconds 秒延ばす。編集中で周期の終わりを過ぎて待っているときも延びる。Unity は正午を過ぎた太陽を
 * 正午へ戻し、次の朝から元の速さへ戻す。エポックの実行中は何もしない。Unity は clock:state で応える。
 */
export async function sendClockExtension(seconds: number): Promise<void> {
  await invoke("send_window_action", { windowType: "cockpit", entity: null, action: "clock:extend", params: { seconds } });
}
/**
 * appearances: the variant's appearance numbers, ascending, in the open city's pack or standard assets (standard itself is not listed).
 * bundled: the models are the standard assets, so data/pathAppearances.json names their numbers.
 */
export type PathAppearances = { variant: number; appearances: number[]; bundled: boolean };
export const IPC_EVENT_PATH_APPEARANCES = "path:appearances";
/** Ask Unity which appearances the variant has; only Unity knows the models. Unity replies with `path:appearances`. */
export async function queryPathAppearances(windowType: string, variant: number): Promise<void> {
  await invoke("send_window_action", { windowType, entity: null, action: "path:query_appearances", params: { variant } });
}
/** Asset manager tabs: rows are variants for buildings/paths, vehicle types for vehicles, and types for props. */
export type AssetManagerCategory = "buildings" | "paths" | "vehicles" | "props";
/** Per-row source (standard or pack ID), unit (null without a model), and models. weight is the standard weight; null for paths/props. */
export type AssetManagerModels = {
  request_id: string;
  rows: { row: number; source: string; unit: string | null; models: { id: number; weight: number | null }[] }[];
};
/** file is a filename within the user folder's cache/asset_thumbnails/, or null if capture failed. */
export type AssetManagerThumbnail = { request_id: string; row: number; model: number; file: string | null };
/** file is a filename within the user folder's cache/asset_thumbnails/, or null if preview capture failed. */
export type AssetManagerPreview = { request_id: string; file: string | null };
export const IPC_EVENT_ASSET_MANAGER_MODELS = "asset_manager:models";
export const IPC_EVENT_ASSET_MANAGER_THUMBNAIL = "asset_manager:thumbnail";
export const IPC_EVENT_ASSET_MANAGER_PREVIEW = "asset_manager:preview";
/**
 * Asset manager rendering request. Only while no city is open, Unity opens packId, returns row models via
 * `asset_manager:models`, then writes thumbnails individually to the user folder and announces them through
 * `asset_manager:thumbnail`. Identify responses by requestId. A new request cancels the previous capture
 * sequence.
 */
export async function requestAssetManagerRender(requestId: string, packId: string, category: AssetManagerCategory, rows: number[]): Promise<void> {
  await invoke("send_window_action", {
    windowType: "asset_manager", entity: null, action: "asset_manager:render",
    params: { request_id: requestId, pack_id: packId, category, rows },
  });
}
/**
 * Request one interactive building preview frame from Unity. Unity caches the generated building on an isolated
 * stage so orbit (yaw/pitch in degrees) and zoom changes only move the camera and announce the written file via
 * `asset_manager:preview`.
 */
export async function requestAssetManagerPreview(params: {
  requestId: string;
  packId: string;
  row: number;
  model: number;
  yaw: number;
  pitch: number;
  zoom: number;
  width: number;
  height: number;
}): Promise<void> {
  await invoke("send_window_action", {
    windowType: "asset_manager",
    entity: null,
    action: "asset_manager:preview",
    params: {
      request_id: params.requestId,
      pack_id: params.packId,
      row: params.row,
      model: params.model,
      yaw: params.yaw,
      pitch: params.pitch,
      zoom: params.zoom,
      width: params.width,
      height: params.height,
    },
  });
}
/** Release the cached preview building in Unity when the interactive preview popup closes. */
export async function closeAssetManagerPreview(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "asset_manager", entity: null, action: "asset_manager:preview_close", params: {},
  });
}
/** Shots finished out of all shots while Unity captures the aerial photo. */
export type AerialProgress = { done: number; total: number };
/** Reply to `requestAerialCapture`, always sent: save_id is the save whose aerial folder was written. */
export type AerialFinished = { result: "done" | "cancelled" | "failed"; save_id: string };
export const IPC_EVENT_AERIAL_PROGRESS = "aerial:progress";
export const IPC_EVENT_AERIAL_FINISHED = "aerial:finished";
/**
 * Ask Unity to render the whole city top-down into the aerial tile pyramid of saveId (read with `read_aerial_manifest` and
 * `read_aerial_tile`). Unity covers the screen meanwhile and reports `aerial:progress`; closing the aerial_capture window cancels.
 */
export async function requestAerialCapture(saveId: string): Promise<void> {
  await invoke("send_window_action", {
    windowType: "aerial_capture", entity: null, action: "aerial:capture", params: { save_id: saveId },
  });
}
export type VehicleView = "driver" | "left" | "right" | "outside";
export type VehicleControlKind = "path" | "air" | "sea";
/**
 * Vehicle clicked in the 3D view. Unity sends the whole state on every change and in reply to `queryVehicle`.
 * alive turns false when the vehicle leaves the scene; view is the current ride view, null while not riding.
 */
export type VehicleState = {
  alive: boolean;
  /** Whether it has passenger seats (left/right views). Cargo vehicles only offer the driver's view. */
  seats?: boolean;
  view?: VehicleView | null;
  /** Whether player manual driving/flying is active while riding. */
  manual?: boolean;
  /** Control scheme shown while driving manually ("path" for cars/transit, "air" for aircraft, "sea" for ships). */
  control_kind?: VehicleControlKind;
} & (
  | { kind?: undefined }
  /** Private car, van, or truck. destination_id is set only while the car actually drives to it. */
  | { kind: "road"; vehicle_type: number; variant: number; citizen_id: number | null; destination_id: number | null }
  /**
   * Train, bus, or ferry. stopped means standing at next_stop_id. terminal_stop_id is null on loop lines.
   * load is people, or tonnes on freight lines, out of capacity; both are null before the core has the crowding of the section.
   */
  | {
      kind: "transit"; line_id: number; stopped: boolean; next_stop_id: number; terminal_stop_id: number | null;
      load: number | null; capacity: number | null;
    }
  /**
   * Aircraft or ship. facility_id is the port or terminal being visited; scenery vehicles have neither facility nor phase.
   * load is the people on board, set only for airliners arriving or departing.
   */
  | { kind: "ambient"; model: string; facility_id: number | null; phase: "arriving" | "stopped" | "departing" | null; load: number | null }
);
export const IPC_EVENT_VEHICLE_STATE = "vehicle:state";
/** Ask Unity to repeat `vehicle:state` for a panel that has just started listening. */
export async function queryVehicle(): Promise<void> {
  await invoke("send_window_action", { windowType: "vehicle_detail", entity: null, action: "vehicle:query", params: {} });
}
/** Board the clicked vehicle, or switch views while riding. Unity hides every window except the vehicle panel meanwhile. */
export async function rideVehicle(view: VehicleView): Promise<void> {
  await invoke("send_window_action", { windowType: "vehicle_detail", entity: null, action: "vehicle:ride", params: { view } });
}
export async function leaveVehicle(): Promise<void> {
  await invoke("send_window_action", { windowType: "vehicle_detail", entity: null, action: "vehicle:leave", params: {} });
}
/** Switch the boarded vehicle between automatic watching and player manual control. */
export async function setVehicleManual(manual: boolean): Promise<void> {
  await invoke("send_window_action", { windowType: "vehicle_detail", entity: null, action: "vehicle:manual", params: { manual } });
}
/**
 * Platforms and exits reachable from the station gate where the walker stands. Unity sends it on arrival, on changes, and in reply to
 * `queryStation`, and closes the window when the walker leaves the gate. stop_id is where a train at that platform heads: its terminal, or
 * the next stop on lines that never reverse.
 */
export type StationState = {
  name: string | null;
  gates: {
    id: string;
    kind: "platform" | "exit";
    number: number;
    services: { line_id: number; stop_id: number }[];
  }[];
};
export const IPC_EVENT_STATION_STATE = "station:state";
/** Ask Unity to repeat `station:state` for signs that have just started listening. */
export async function queryStation(): Promise<void> {
  await invoke("send_window_action", { windowType: "station_signs", entity: null, action: "station:query", params: {} });
}
/** Walk to a platform or exit of the station. */
export async function goToStationGate(gate: string): Promise<void> {
  await invoke("send_window_action", { windowType: "station_signs", entity: null, action: "station:go", params: { gate } });
}
/** Interior mode lifecycle notification from Unity (`interior:state`). */
export type InteriorStateEvent = {
  active: boolean;
  kind: string;
  building_id: number | null;
  reason: "entered" | "leaving" | "exited" | "replaced" | "failed" | "disconnected" | string;
  /** 世帯への入室完了時だけ、実際に描画した世帯と照明の状態が入る。 */
  household_id?: number;
  powered?: boolean;
  is_menu?: boolean;
  /** Gameplay interior visits keep Tauri's HUD and non-edit popups visible once entered. */
  allow_gameplay_ui?: boolean;
  steam_persona_name?: string | null;
};
export const IPC_EVENT_INTERIOR_STATE = "interior:state";
/** 市長室の扉はメニューで quit_game、都市で return_to_top を通知し、UI が確認する。
 * mayor_chair は長押し完了時に通知する。住宅の扉は Unity 内で退出まで行う。 */
export type InteriorHotspotEvent = { kind: string; hotspot: string };
export const IPC_EVENT_INTERIOR_HOTSPOT_CLICKED = "interior:hotspot_clicked";
/**
 * Enter a rendering-only interior room in Unity (`interior:enter`).
 * `buildingId=null` uses the isolated off-map stage (e.g. windowless mayor's office before city hall placement);
 * 建物IDがある場合は指定階の窓から実際の街並みを見せる。
 * Optional payload flags: `use_loading_overlay` covers the viewport with the shared LoadingOverlay while moving
 * from an arbitrary gameplay camera and waiting for cells around the target building to stream in; `allow_escape_exit`
 * allows Esc to leave even when the room has a hold-to-exit seat hotspot; `allow_gameplay_ui` keeps the HUD and
 * non-edit popups visible after entry instead of cloaking them.
 * household は入居先の buildingId と payload.household_id を対で送る。階は Unity が実際の建物から決める。
 */
export async function sendInteriorEnter(params: {
  windowType: string;
  kind: string;
  buildingId: number | null;
  variant?: string;
  floor?: string | number;
  keepWindowTypes?: string[];
  labels?: Record<string, string>;
  payload?: Record<string, unknown>;
}): Promise<void> {
  await invoke("send_window_action", {
    windowType: params.windowType,
    entity: null,
    action: "interior:enter",
    params: {
      kind: params.kind,
      building_id: params.buildingId,
      variant: params.variant ?? "",
      floor: params.floor != null ? String(params.floor) : "top",
      keep_window_types: params.keepWindowTypes ?? [],
      labels: params.labels ?? {},
      payload: params.payload ?? {},
    },
  });
}
/**
 * `interior:exit` の演出は pullout_overlook / fade_to_default / restore / immediate / take_office。
 * take_office は椅子の長押し後に着席して退出する。省略時は部屋の標準演出を使う。
 * kind を指定すると、一致する種別の室内だけを終了する(別室へ切り替えた直後の遅れた終了要求で誤退出しない)。
 */
export async function sendInteriorExit(windowType: string, transition?: string, kind?: string): Promise<void> {
  await invoke("send_window_action", {
    windowType,
    entity: null,
    action: "interior:exit",
    params: kind ? { transition: transition ?? "", kind } : { transition: transition ?? "" },
  });
}
/** Push incremental visual or label updates into the open interior room (`interior:update`). */
export async function sendInteriorUpdate(
  windowType: string,
  payload: Record<string, unknown>,
  labels?: Record<string, string>,
): Promise<void> {
  await invoke("send_window_action", {
    windowType,
    entity: null,
    action: "interior:update",
    params: labels ? { payload, labels } : { payload },
  });
}
/**
 * Start following a citizen in Unity. Unity creates the designated vehicle/pedestrian and route from the core's
 * estimated itinerary and follows by camera. Start/end notifications return via `citizen:follow_state`,
 * including endings caused by Esc or entering editing mode in Unity.
 */
export async function sendCitizenFollow(windowType: string, citizenId: number): Promise<void> {
  await invoke("send_window_action", { windowType, entity: null, action: "citizen:follow", params: { citizen_id: citizenId } });
}
/** Stop following. Even if not following, Unity repeats the end notification for citizen_id to restore buttons stuck after a missed notification. */
export async function sendCitizenUnfollow(windowType: string, citizenId: number): Promise<void> {
  await invoke("send_window_action", { windowType, entity: null, action: "citizen:unfollow", params: { citizen_id: citizenId } });
}
export const IPC_EVENT_CITIZEN_FOLLOW_STATE = "citizen:follow_state";
export const IPC_EVENT_CITIZEN_PICK_FAILED = "citizen:pick_failed";
/** Volume for Unity sound effects/ambient audio. volume = master volume × effects volume (0–1). */
export async function sendAmbienceVolume(volume: number): Promise<void> {
  await invoke("send_window_action", { windowType: "cockpit", entity: null, action: "ambience:volume", params: { volume } });
}

/** 3D 描画設定を Unity (`GraphicsConfig`) へ送る。初回読み込み・設定変更・Unity 再接続時だけ送る。 */
export async function sendGraphicsSettings(graphics: GraphicsSettings): Promise<void> {
  await invoke("send_window_action", { windowType: "cockpit", entity: null, action: "graphics:set", params: graphics });
}

/** rain/snow range from 0=none to 3=heavy. weight is occurrence percentage under current climate/season; even zero-weight weather can be selected manually. */
export type WeatherState = {
  id: string;
  locked: boolean;
  night?: boolean;
  night_brightness?: number;
  rain: number;
  snow: number;
  presets: { id: string; weight: number; rain: number; snow: number }[];
};

/** 夜景は時計・天気の固定と独立し、現在の指定は Unity の weather:state で受け取る。 */
export async function setNightView(enabled: boolean, brightness?: number): Promise<void> {
  await invoke("send_window_action", { windowType: "cockpit", entity: null, action: "weather:night", params: { enabled, brightness } });
}

export async function queryWeather(): Promise<void> {
  await invoke("send_window_action", { windowType: "cockpit", entity: null, action: "weather:query", params: {} });
}

/** id=null releases the override. Unity's response owns weather state; do not randomly select weather in the UI. */
export async function setWeather(id: string | null): Promise<void> {
  await invoke("send_window_action", { windowType: "cockpit", entity: null, action: "weather:set", params: { id } });
}

/**
 * Move the 3D (Unity) window to an adjacent display: direction=1 next, -1 previous. UI and Unity enumerate
 * displays differently, so send no index; Unity selects the adjacent display and remembers its destination.
 */
export async function sendMoveGraphicDisplay(direction: 1 | -1): Promise<void> {
  await invoke("send_window_action", { windowType: "settings", entity: null, action: "system:move_display", params: { direction } });
}

/**
 * `system:menu_state` ({ open: boolean }) is sent directly by Rust (`window.rs`) and the Web shell (`windows.ts`)
 * whenever the `save_load` system menu opens, hides, or reconnects. Unity pauses the 3D world and blurs the
 * 3D view while `open` is true, independent of the user's manual pause toggle.
 */

/**
 * Graphics program state types.
 * @see city-genesis/docs/ja/programs/IPC連携の整理.md
 */
export type GraphicState =
  | "STATE_NORMAL"
  | "STATE_EDIT_PATH"
  | "STATE_EDIT_BUILDING"
  | "STATE_EDIT_ZONE"
  | "STATE_EDIT_PARCEL"
  | "STATE_EDIT_PARCEL_SHAPE"
  | "STATE_SET_GRID"
  | "STATE_EDIT_RESOURCE"
  | "STATE_EDIT_TRANSIT"
  | "STATE_EDIT_PROP"
  | "STATE_EDIT_CONNECTOR"
  | "STATE_REMOVE_OBJECTS"
  | "STATE_MERGE_PATH"
  | "STATE_SPLIT_PATH"
  | "STATE_EDIT_ROAD_MEMBERS"
  | "STATE_EDIT_GRADING"
  | "STATE_EDIT_SUBURB";

/* ---- ui -> graphic sends ---- */

/**
 * `view.change_view`
 * 表示オプションで選んだモードを Unity へ送る。flags は色モードと独立したトグルIDの配列をCSVにする。
 * "plan" は計画中の実体、"navigation_guides" は完成後も含む航路の案内線、"public" は公共施設の強調、
 * "speed_limit" は制限速度標識。flags の省略は現在値の保持、空配列はすべてのトグルの無効化を表す。
 */
export async function sendChangeDisplay(
  layer: string,
  mode: string,
  subMode?: string | null,
  flags?: string[] | null,
): Promise<void> {
  await invoke("send_window_action", {
    windowType: "display_options",
    entity: null,
    action: "view:change_view",
    params: {
      layer,
      mode,
      sub_mode: subMode ?? null,
      flags: flags != null ? flags.join(",") : null,
    },
  });
}

/**
 * `world.change_state`
 * Switch graphics state (normal, building construction, etc.). Additional extra parameters merge into params for
 * sending. For example, { path_type: 1, path_variant: 212 } in road placement mode updates Unity's
 * RoadPlanManager. windowType identifies the source window; defaults to "path_build".
 */
export async function sendChangeState(
  state: GraphicState,
  extra?: Record<string, unknown>,
  windowType: string = "path_build",
): Promise<void> {
  await invoke("send_window_action", {
    windowType,
    entity: null,
    action: "world:change_state",
    params: { state, ...extra },
  });
}

/**
 * `edit_path.change_node`
 * Change node elevation (relative height) during path placement. Unity's radial menu owns curve/straight and
 * snapping modes, but elevation/embankment need numeric fine-tuning of existing nodes; both panel steppers (this
 * function) and Unity keys can edit them. nodeIndex=-1 refers to the next node to place.
 */
export async function sendEditPathChangeNode(nodeIndex: number, height: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_build",
    entity: null,
    action: "edit_path:change_node",
    params: { node_index: nodeIndex, height },
  });
}

/**
 * `edit_path.change_embankment`
 * Change node embankment offset (-5 to +5m) during path placement. Available for all road types, including
 * streets that cannot be elevated. nodeIndex=-1 means the next node to place.
 */
export async function sendEditPathChangeEmbankment(nodeIndex: number, embankmentHeight: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_build",
    entity: null,
    action: "edit_path:change_embankment",
    params: { node_index: nodeIndex, embankment_height: embankmentHeight },
  });
}

/**
 * `edit_building.update_shape`
 * Change the building footprint during construction mode. Apply backend preview geometry to Unity's 3D preview.
 * center_point and height are required for preview mesh placement and scale. berth_line is the backend's quay line
 * of the parcel (same format as the building's berth_line); Unity cuts the preview port along it like the built one.
 */
export async function sendEditBuildingUpdateShape(
  polygon: number[][],
  floors: number,
  centerPoint?: number[],
  height?: number,
  placementRevision?: number,
  berthLine?: number[] | null,
): Promise<void> {
  await invoke("send_window_action", {
    windowType: "building_construction",
    entity: null,
    action: "edit_building:update_shape",
    params: {
      polygon,
      floors,
      center_point: centerPoint ?? null,
      height: height ?? null,
      placement_revision: placementRevision ?? null,
      berth_line: berthLine ?? null,
    },
  });
}

/**
 * `edit_building:placement_state`. Unity owns placement; panels only reflect it without echoing. position is the
 * fixed [x, 0, z] position (null if unfixed); parcel_id=-1 means no parcel selected. request_id echoes the
 * dimension-change request value; panels cannot confirm until the latest request's response arrives.
 */
export type BuildingPlacementState = {
  variant: number;
  revision: number;
  mode: "parcel" | "free" | "roadside";
  position: number[] | null;
  width: number;
  depth: number;
  angle: number;
  parcel_id: number;
  request_id?: string | null;
};

/** Send only placement setting differences; receive corrected position/dimensions through placement_state. */
export async function sendBuildingPlacementCommand(variant: number, command: {
  width?: number; depth?: number; angle?: number; reset?: boolean; labels?: Record<string, string>; request_id?: string;
} = {}): Promise<void> {
  await invoke("send_window_action", {
    windowType: "building_construction",
    entity: null,
    action: "edit_building:placement_command",
    params: { command: { variant, ...command } },
  });
}

export const IPC_EVENT_BUILDING_PLACEMENT_STATE = "edit_building:placement_state";

/**
 * `edit_building.update_floors`
 * Change building floor count during construction mode.
 */
export async function sendEditBuildingUpdateFloors(floors: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "building_construction",
    entity: null,
    action: "edit_building:update_floors",
    params: { floors },
  });
}

/**
 * `edit_building.update_landmark`
 * Change landmark type in building construction mode (landmarks master ID; 0=not a landmark). Unity switches to
 * the landmark-specific model (Resources/Models/Buildings/landmark-{model_prefix}) and regenerates the preview
 * mesh.
 */
export async function sendEditBuildingUpdateLandmark(landmark: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "building_construction",
    entity: null,
    action: "edit_building:update_landmark",
    params: { landmark },
  });
}

/**
 * `edit_building.update_appearance`
 * Appearance the construction panel will confirm: visual_variant1/2/3 and the colors ("#rrggbb"). Unity redraws the
 * preview from its cached footprint, so the preview matches the building after confirmation.
 */
export async function sendEditBuildingUpdateAppearance(appearance: {
  visual_variant: number;
  visual_variant2: number;
  visual_variant3: number;
  color1: string;
  color2: string;
}): Promise<void> {
  await invoke("send_window_action", {
    windowType: "building_construction",
    entity: null,
    action: "edit_building:update_appearance",
    params: appearance,
  });
}

/**
 * `building_construction:pick_source`
 * Start source-building selection in Unity for copy construction. Unity allows only building clicks
 * (MODE_PICK_BUILDING) and returns `building_construction:copy_source` when selected.
 *
 * This is generic existing-building selection; the scenario-mode agent creation panel uses it to select a host
 * building too. windowType identifies the sender without changing Unity behavior. Windows sharing this channel
 * are mutually exclusive in window-mutex-groups.json to prevent multiple panels receiving one notification.
 */
export async function sendPickCopySource(windowType: string = "building_construction"): Promise<void> {
  await invoke("send_window_action", {
    windowType,
    entity: null,
    action: "building_construction:pick_source",
    params: {},
  });
}

/**
 * Infrastructure supply facility coverage region shape.
 * - Circle: {type:"circle", center:[x,z], radius}
 * - Arbitrary: {type:"polygon", polygons:[{exterior:[[x,z],...], holes:[[[x,z],...],...]}]}
 * Matches the coverage region format returned by the core API.
 */
export type EffectRangeRegion =
  | { type: "circle"; center: number[]; radius: number }
  | {
      type: "polygon";
      polygons: { exterior: number[][]; holes: number[][][] }[];
    };

/**
 * `edit_building.update_effect_range`
 * Visualize coverage in Unity's 3D view during building construction, carrying two region types:
 * - region: preview coverage if the selected infrastructure facility is built, determined after site selection.
 * - existing: coverage of existing facilities supplying the same service goods, always shown during variant
 * selection.
 * Clear coverage when both region and existing are null/empty (a variant has no coverage, selection clears, or
 * the panel closes).
 */
export async function sendEditBuildingUpdateEffectRange(
  region: EffectRangeRegion | null,
  existing: EffectRangeRegion[] | null = null,
): Promise<void> {
  await invoke("send_window_action", {
    windowType: "building_construction",
    entity: null,
    action: "edit_building:update_effect_range",
    params: {
      region,
      existing,
    },
  });
}

/**
 * `edit_parcel:update_preview`
 * Draw preview shapes on Unity's 2D overlay in parcel creation mode. After fetching a backend preview, the UI
 * sends polygons to Unity. Bulk creation includes hundreds of parcels; round coordinates to 1cm precision to
 * limit MMF use (overlay-only values; the backend handles confirmation).
 *
 * @param mode Creation mode (empty_area / along_path / split_rectangle, etc.).
 * @param previewPolygons Preview parcel polygons [ [ [x,y,z], ... ], ... ].
 * @param originalPolygon Original parcel polygon for split mode. Optional.
 */
export async function sendEditParcelUpdatePreview(
  mode: string,
  previewPolygons: number[][][],
  originalPolygon?: number[][] | null,
): Promise<void> {
  const roundPoint = (point: number[]) => point.map((v) => Math.round(v * 100) / 100);
  await invoke("send_window_action", {
    windowType: "parcel_creation",
    entity: null,
    action: "edit_parcel:update_preview",
    params: {
      mode,
      preview_polygons: previewPolygons.map((polygon) => polygon.map(roundPoint)),
      original_polygon: originalPolygon ? originalPolygon.map(roundPoint) : null,
    },
  });
}

/**
 * `edit_parcel:reset_selection`
 * Clear only the 3D selection/preview while retaining parcel creation mode. Send immediately after confirmation
 * or when Clear is pressed. **Confirmation does not leave the mode**, allowing continued 3D clicks to create the
 * next parcel without returning to the panel (Unity's Ctrl radial menu switches creation modes).
 */
export async function sendEditParcelResetSelection(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "parcel_creation",
    entity: null,
    action: "edit_parcel:reset_selection",
    params: {},
  });
}

/**
 * `edit_parcel:set_rect_params`
 * Send rectangle width/depth to Unity during parcel creation. Used only to match the local rectangle preview
 * drawn in 3D while dragging its angle after selecting a point. Backend preview (`edit_parcel:update_preview`)
 * remains authoritative for confirmed geometry.
 */
export async function sendEditParcelSetRectParams(width: number, height: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "parcel_creation",
    entity: null,
    action: "edit_parcel:set_rect_params",
    params: { width, height },
  });
}

/**
 * `edit_parcel:start_shape_edit`
 * Start parcel shape editing. Unity enters a state allowing vertex editing for the specified parcel.
 */
export async function sendEditParcelStartShapeEdit(
  parcelId: number,
  polygon: number[][],
): Promise<void> {
  await invoke("send_window_action", {
    windowType: "parcel_detail",
    entity: null,
    action: "edit_parcel:start_shape_edit",
    params: { parcel_id: parcelId, polygon },
  });
}

/**
 * `edit_parcel:cancel_shape_edit`
 * Cancel parcel shape editing.
 */
export async function sendEditParcelCancelShapeEdit(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "parcel_detail",
    entity: null,
    action: "edit_parcel:cancel_shape_edit",
    params: {},
  });
}

/**
 * `edit_parcel:finish_shape_edit`
 * Finish parcel shape editing. Send after the UI successfully saves the polygon via PATCH /api/v1/parcels/{id};
 * Unity resets editing state and reloads data (same role as `edit_path:finish`).
 */
export async function sendEditParcelFinishShapeEdit(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "parcel_detail",
    entity: null,
    action: "edit_parcel:finish_shape_edit",
    params: {},
  });
}

/**
 * `parcel:show_front_path`
 * While parcel details are open, ask Unity to visualize the selected parcel's road access (front_path) with a
 * blue arrow crossing the road-facing boundary. Unity fetches front_path_id / facade_edge_index / polygon from
 * parcel_id and draws it.
 */
export async function sendShowParcelFrontPath(parcelId: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "parcel_detail",
    entity: null,
    action: "parcel:show_front_path",
    params: { parcel_id: parcelId },
  });
}

/**
 * `parcel:hide_front_path`
 * Clear road access arrows when the parcel detail panel closes.
 */
export async function sendHideParcelFrontPath(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "parcel_detail",
    entity: null,
    action: "parcel:hide_front_path",
    params: {},
  });
}

/**
 * Path interference highlight payload, matching backend `compute_path_interference` / `GET|POST
 * /api/v1/paths/interference` and `POST /api/v1/paths/validate`. Parcels have four construction eligibility
 * classes; buildings are agent_ids on those parcels; paths are existing path_ids at grade-separated crossings;
 * rivers are string IDs of rivers crossed at ground level; airspace_building_ids / airspace_terrain_cells are
 * buildings and aggregated world terrain cells `[center_x, max_y, center_z]` exceeding a runway's obstacle
 * limitation surface.
 */
export type PathInterferenceHighlight = {
  parcels: {
    blocking: number[];
    removable: number[];
    shavable: number[];
    exempt: number[];
  };
  building_ids: number[];
  colliding_path_ids: number[];
  colliding_river_ids?: string[];
  airspace_building_ids?: number[];
  airspace_terrain_cells?: number[][];
};

/**
 * `world:highlight_objects`
 * Highlight parcels, buildings, existing paths, and runway airspace obstacles affected by a planned path in
 * Unity's 3D view. Parcel colors: blocking=red / removable=orange / shavable=yellow / exempt=none.
 * Buildings/paths/airspace obstacles use warning colors. Send both when placement geometry is finalized or
 * confirmed (windowType="path_build") and when opening pre-construction path details (windowType="path_detail").
 */
export async function sendHighlightObjects(
  interference: PathInterferenceHighlight,
  windowType: string = "path_build",
): Promise<void> {
  await invoke("send_window_action", {
    windowType,
    entity: null,
    action: "world:highlight_objects",
    params: {
      // Highlight source. Unity retains independent layers per
      // source so clearing one window's highlights cannot erase another's.
      source: windowType,
      parcels: interference.parcels,
      building_ids: interference.building_ids,
      colliding_path_ids: interference.colliding_path_ids,
      colliding_river_ids: interference.colliding_river_ids ?? [],
      airspace_building_ids: interference.airspace_building_ids ?? [],
      airspace_terrain_cells: interference.airspace_terrain_cells ?? [],
    },
  });
}

/**
 * `path_rebuild:preview`
 * While the rebuild window is open, ask Unity to draw the road as the chosen variant and rebuilt centerline
 * (`geometry` from the rebuild interference check) in the road-preview look, junctions included.
 */
export async function sendPathRebuildPreview(
  pathId: number,
  variant: number,
  geometry: {
    start_point: number[];
    end_point: number[];
    start_control: number[] | null;
    end_control: number[] | null;
    waypoints: Array<{
      position: number[];
      control_in?: number[] | null;
      control_out?: number[] | null;
    }>;
  },
): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_rebuild",
    entity: null,
    action: "path_rebuild:preview",
    params: { path_id: pathId, path_variant: variant, geometry },
  });
}

/**
 * `path_rebuild:clear_preview`
 * Put the previewed road back. The window's close handler (Rust) also sends this, since hidden windows do not unmount.
 */
export async function sendPathRebuildClearPreview(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_rebuild",
    entity: null,
    action: "path_rebuild:clear_preview",
    params: {},
  });
}

/**
 * `world:clear_highlights`
 * Clear only this source's (windowType) interference highlights created by `world:highlight_objects`. Send when
 * placement ends or details close.
 */
export async function sendClearHighlights(
  windowType: string = "path_build",
): Promise<void> {
  await invoke("send_window_action", {
    windowType,
    entity: null,
    action: "world:clear_highlights",
    params: { source: windowType },
  });
}

/**
 * `edit_connector:show`
 * While AgentDetailPanel is open, ask Unity to show read-only colored markers for facility terminal nodes
 * (infra_node_id for infrastructure, depot_node_id for the running network). Show only one marker for shared
 * nodes (infra_node_id == depot_node_id).
 */
export async function sendEditConnectorShow(
  agentId: number,
  infraNodeId: number,
  depotNodeId: number,
): Promise<void> {
  await invoke("send_window_action", {
    windowType: "agent_detail",
    entity: null,
    action: "edit_connector:show",
    params: { agent_id: agentId, infra_node_id: infraNodeId, depot_node_id: depotNodeId },
  });
}

/**
 * `edit_connector:hide`
 * Clear terminal highlights when the panel closes or switches agents. Unity returns to normal only from
 * connector editing (`STATE_EDIT_CONNECTOR`); in other states, only clear highlights.
 */
export async function sendEditConnectorHide(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "agent_detail",
    entity: null,
    action: "edit_connector:hide",
    params: {},
  });
}

/**
 * `edit_resource:finish`
 * End resource editing, reset Unity editing state, and reload data. Tauri UI sends POST /api/v1/resources
 * directly; this event only cleans up after success (clear editing state/session reload). Same role as road
 * construction's `edit_path:finish`.
 */
export async function sendEditResourceFinish(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "resource_edit",
    entity: null,
    action: "edit_resource:finish",
    params: {},
  });
}

/**
 * `edit_transit:finish`
 * End public transport line placement, reset Unity's stop gizmos, and reload data. Tauri UI sends POST
 * /api/v1/transit/lines directly; this event only cleans up after success (clear editing state/session reload).
 * Same role as `edit_path:finish` and `edit_resource:finish`.
 */
export async function sendEditTransitFinish(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "transit_creation",
    entity: null,
    action: "edit_transit:finish",
    params: {},
  });
}

/**
 * `edit_grading:finish`
 * End earthworks area drawing. The UI sends POST /api/v1/grading directly, so this only cleans up after a
 * successful order. Unity handles drawing cleanup → normal state → data refetch in this single event; panels
 * must not separately send `STATE_NORMAL`. Closing after confirmation also makes Rust's close_window_by_label
 * send `STATE_NORMAL`; Unity is already normal, so it only reapplies display/input without cancelling the
 * refetch (redundant but harmless).
 */
export async function sendEditGradingFinish(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "grading",
    entity: null,
    action: "edit_grading:finish",
    params: {},
  });
}

/**
 * `edit_grading:preview_height`
 * Height (m above sea level) at which Unity draws the reclamation preview plane over the drawn area. null hides
 * the plane (land grading, or no estimate yet). The plane follows Unity's vertices; only the height comes from
 * the panel.
 */
export async function sendEditGradingPreviewHeight(height: number | null): Promise<void> {
  await invoke("send_window_action", {
    windowType: "grading",
    entity: null,
    action: "edit_grading:preview_height",
    params: { height },
  });
}

/**
 * `edit_suburb:finish`
 * End suburban block polygon drawing after successful creation. Unity cleans up overlay geometry,
 * returns to STATE_NORMAL, and reloads city data.
 */
export async function sendEditSuburbFinish(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "suburb_edit",
    entity: null,
    action: "edit_suburb:finish",
    params: {},
  });
}

/**
 * `edit_suburb:set_tool`
 * Switch Unity's SuburbBlockEditManager between polygon vertex drawing ("polygon") and perimeter
 * entrance node placement ("entrances").
 */
export async function sendEditSuburbSetTool(tool: "polygon" | "entrances"): Promise<void> {
  await invoke("send_window_action", {
    windowType: "suburb_edit",
    entity: null,
    action: "edit_suburb:set_tool",
    params: { tool },
  });
}

export type SuburbPreviewPayload = {
  road_width?: number;
  streets: number[][][];
  houses: { polygon: number[][]; variant: number; floors?: number }[];
};

/**
 * `edit_suburb:preview`
 * Send generated street polylines and house footprints from POST /api/v1/suburbs/preview to Unity
 * so SuburbBlockEditManager renders a 3D preview on the terrain. Passing null hides the preview.
 */
export async function sendEditSuburbPreview(preview: SuburbPreviewPayload | null): Promise<void> {
  await invoke("send_window_action", {
    windowType: "suburb_edit",
    entity: null,
    action: "edit_suburb:preview",
    params: preview ?? { road_width: 6, streets: [], houses: [] },
  });
}

/**
 * `edit_prop:change_settings`
 * Change numeric settings outside dropdowns (rotation, scale, height, density, edge_fade_width, seed) during prop placement. Unity
 * immediately applies them to ghost/scatter previews, like `edit_path:change_curved` for road previews.
 * Individual mode uses rotation / scale / height (ground-relative m); area mode uses density / edge_fade_width / seed.
 */
export async function sendEditPropChangeSettings(params: {
  height?: number;
  rotation?: number;
  scale?: number;
  density?: number;
  edge_fade_width?: number;
  seed?: number;
}): Promise<void> {
  await invoke("send_window_action", {
    windowType: "prop_placement",
    entity: null,
    action: "edit_prop:change_settings",
    params,
  });
}

/**
 * `remove_object:confirm_result`
 * Return a dialog answer for Unity's bulldozer confirmation request (`remove_object:request_confirm`, for
 * started/completed buildings or paths and area-placed props in scenario authoring mode). accepted=true makes
 * Unity DELETE and reload differences. Unity never deletes before receiving an answer. Cancellation only closes
 * the dialog, but always return false to release Unity's pending confirmation.
 */
export async function sendRemoveObjectConfirmResult(
  objectType: string,
  id: number,
  accepted: boolean,
): Promise<void> {
  await invoke("send_window_action", {
    windowType: "bulldozer",
    entity: null,
    action: "remove_object:confirm_result",
    params: { object_type: objectType, id, accepted: accepted ? 1 : 0 },
  });
}

/**
 * `edit_prop:finish`
 * End prop placement, reset Unity placement state (ghost/scatter previews), and reload data. Tauri UI sends POST
 * /api/v1/props/... directly; this event only cleans up after success. Same role as `edit_path:finish` and
 * `edit_transit:finish`.
 */
export async function sendEditPropFinish(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "prop_placement",
    entity: null,
    action: "edit_prop:finish",
    params: {},
  });
}

/**
 * `edit_prop:reset`
 * Clear all placed instances/vertices and tentative confirmation state during prop placement.
 */
export async function sendEditPropReset(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "prop_placement",
    entity: null,
    action: "edit_prop:reset",
    params: {},
  });
}

/**
 * `session.reset`
 * Clear all current 3D object and terrain data.
 */
export async function sendSessionReset(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "session:reset",
    params: {},
  });
}

/**
 * `session.reload`
 * Fetch backend data and redraw 3D.
 */
export async function sendSessionReload(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "session:reload",
    params: {},
  });
}

/**
 * `world.objects_committed`
 * Notify graphics that the UI committed a building or parcels to the backend. Graphics draws the listed objects
 * first, then synchronizes the rest of the city without refetching city-level data.
 *
 * @param parcelIds Parcels the commit created or changed (for a building, its site).
 * @param agentId Building the commit created or changed. Omit when only parcels were committed.
 */
export async function sendObjectsCommitted(parcelIds: number[], agentId?: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "world:objects_committed",
    params: { parcel_ids: parcelIds, agent_id: agentId ?? 0 },
  });
}

/** What the core created for a placement. All omitted when it refused. */
export type PlacedIds = { parcelIds?: number[]; agentId?: number; pathIds?: number[] };

/**
 * `world.placement_sent`
 * New roads or a building were sent to the core. Graphics ends the placement of the roads and draws them (or the building
 * in the placement preview) as planned until `world.placement_answered` with the same ID. Send through `utils/placements`.
 *
 * @param paths Entries sent to POST /paths, or null for the previewed building.
 */
export async function sendPlacementSent(id: string, paths: Record<string, unknown>[] | null): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "world:placement_sent",
    params: { id, paths },
  });
}

/**
 * `world.placement_answered`
 * The core answered a placement. Graphics replaces what it drew with the created objects, then synchronizes the rest of the city.
 */
export async function sendPlacementAnswered(id: string, placed: PlacedIds): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "world:placement_answered",
    params: { id, parcel_ids: placed.parcelIds ?? [], agent_id: placed.agentId ?? 0, path_ids: placed.pathIds ?? [] },
  });
}

/**
 * `world.turn_passed`
 * A turn passed in the background. Graphics redraws what it changed, with no night, sunrise, or interruption.
 */
export async function sendTurnPassed(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "world:turn_passed",
    params: {},
  });
}

/** 改名は建物の形状を変えないので、対象の名称だけを同期する。 */
export async function sendBuildingRenamed(agentId: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "agent_detail",
    entity: null,
    action: "building:renamed",
    params: { agent_id: agentId },
  });
}

/** 駅名はホームではなく、両端の入口を持つ駅舎パスに属する。 */
export async function sendStationRenamed(pathId: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_detail",
    entity: null,
    action: "station:renamed",
    params: { path_id: pathId },
  });
}

/** After the demolition-by-explosion API succeeds, ask Unity to refetch the building, switch to rubble, and play a one-shot effect. */
export async function sendBuildingExploded(agentId: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "building:exploded",
    params: { agent_id: agentId },
  });
}

/**
 * `session.force_reload`
 * Remove all 3D objects, fetch backend data, and redraw. Use when explicitly rebuilding every object, such as
 * the Redraw 3D button in the system statistics window.
 */
export async function sendSessionForceReload(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "session:force_reload",
    params: {},
  });
}

/**
 * `zone.updated`
 * Notify graphics that the UI updated district information (name, building regulations, etc.). Graphics
 * refetches the district from the backend and updates its cache.
 */
export async function sendZoneUpdated(zoneId: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "zone:updated",
    params: { zone_id: zoneId },
  });
}

/**
 * `transit.lines_changed`
 * Notify graphics that the UI changed line settings (fare, headway, cars, color, vehicle appearance) or closed a
 * line. Graphics refetches the line list without touching display settings. Route placement uses
 * `edit_transit:finish` instead.
 */
export async function sendTransitLinesChanged(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "transit:lines_changed",
    params: {},
  });
}

/**
 * `edit_path.finish`
 * End the shape edit of existing paths; Unity resets editing state, draws the changed paths first, then synchronizes the rest
 * of the city. Call after Tauri submits directly to the backend. New paths use `world.placement_sent` instead.
 *
 * @param pathIds Paths the commit changed.
 */
export async function sendEditPathFinish(pathIds: number[]): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_build",
    entity: null,
    action: "edit_path:finish",
    params: { path_ids: pathIds },
  });
}

/** Apply the exits at both ends of a station building (STATION_EXIT_*) to the placement preview. Initial values come from STATE_EDIT_PATH start_exit / end_exit. */
export async function sendSetStationExits(startExit: string, endExit: string): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_build", entity: null,
    action: "edit_path:change_station_exits", params: { start_exit: startExit, end_exit: endExit },
  });
}

/**
 * `edit_path.change_platform_side`
 * Change station path platform side (PLATFORM_SIDE_OUTSIDE/INSIDE/BOTH). Unity immediately switches preview
 * platform extents, as with curve mode preview updates. Send only for station variants allowing side selection
 * (single-track stations with platform_width>0; railBuild.hasPlatformSideChoice). Integrated double-track
 * stations define side/island positions by variant, so do not send for them.
 */
export async function sendSetPlatformSide(platformSide: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_build",
    entity: null,
    action: "edit_path:change_platform_side",
    params: { platform_side: platformSide },
  });
}

/**
 * `edit_path.change_lateral_offsets`
 * Change combined path (multiple tracks) lateral offsets in m (positive right in placement direction) and travel
 * directions (DIR_*). Arrays have equal length and matching indices. Unity immediately redraws parallel preview
 * paths at each offset; changing track count preserves the node sequence. Directions resolve station platform
 * extents (TrackPath.ResolvePlatformExtents) and draw direction arrows. Empty arrays restore a single centerline
 * preview. Initial values arrive via STATE_EDIT_PATH lateral_offsets / travel_directions params.
 */
export async function sendEditPathChangeLateralOffsets(
  lateralOffsets: number[],
  travelDirections: number[],
): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_build",
    entity: null,
    action: "edit_path:change_lateral_offsets",
    params: { lateral_offsets: lateralOffsets, travel_directions: travelDirections },
  });
}

/**
 * `edit_path.change_grid_divisions`
 * Change rectangle subdivisions for grid placement ([first side (point 1→2), second side (point 2→3)]). Unity
 * redraws the temporary grid. Initial value comes from STATE_EDIT_PATH grid_divisions.
 */
export async function sendEditPathChangeGridDivisions(gridDivisions: [number, number]): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_build",
    entity: null,
    action: "edit_path:change_grid_divisions",
    params: { grid_divisions: gridDivisions },
  });
}

/**
 * Geometry operations from the 2D path shape editor (path_shape_editor) and core results returned by the
 * construction panel. Fields depend on op.
 * - apply_layout: JSON sequence of [start, end] pairs from placement layout expansion (POST /paths/layout);
 * accepted only for the matching source editing generation.
 * - apply_lots: JSON list of roadside parcel outlines [[x, z], ...] from POST /paths/lot-preview; accepted only for
 * the matching editing generation. Unity drops them when the shape changes, and an empty list clears them.
 * - select_node: index.
 * - move_node: index, x, z (XZ only; Unity preserves ground-relative height).
 * - move_control: index, which("in"|"out"), x, z (Unity preserves absolute control elevation).
 * - insert_node: edge_index (edge from points[i] to points[i+1]), x, z.
 * - remove_node: index.
 */
export type PathShapeCommand =
  | { op: "apply_alignment"; revision: string; alignment_json: string; junction_json: string }
  | { op: "apply_route"; route_json: string }
  | { op: "apply_layout"; revision: string; layout_json: string }
  | { op: "apply_lots"; revision: string; lots_json: string }
  | { op: "select_node"; index: number }
  | { op: "move_node"; index: number; x: number; z: number }
  | { op: "move_control"; index: number; which: "in" | "out"; x: number; z: number }
  | { op: "insert_node"; edge_index: number; x: number; z: number }
  | { op: "remove_node"; index: number };

/**
 * `edit_path.shape_command`
 * Send 2D editor node/control operations to Unity. Unity's RoadPlanManager retains geometry ownership, applying
 * existing move/insert/delete logic without snapping and returning the full state via `edit_path:update_shape`.
 * Send once on drag end, never during dragging. Unity ignores requests outside Editing or during a 3D drag.
 */
export async function sendEditPathShapeCommand(command: PathShapeCommand): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_shape_editor",
    entity: null,
    action: "edit_path:shape_command",
    params: command,
  });
}

/** Callout shown at a 3D world position by Unity. Text is already translated by Tauri. */
export type PathJunctionLabel = { position: number[]; text: string };

/** Share full-line construction validation (alignment and track connection violation callouts) with the Unity editing generation used for validation. */
export async function sendEditPathAlignment(revision: string, alignments: unknown, junctions: PathJunctionLabel[] = []): Promise<void> {
  await sendEditPathShapeCommand({
    op: "apply_alignment",
    revision,
    alignment_json: JSON.stringify(alignments ?? null),
    junction_json: JSON.stringify(junctions),
  });
}

/** Share roadside parcel outlines with the Unity editing generation they were computed for. Display-only, so rounded to 1 cm. */
export async function sendEditPathLots(revision: string, lots: number[][][]): Promise<void> {
  const round = (v: number) => Math.round(v * 100) / 100;
  await sendEditPathShapeCommand({
    op: "apply_lots",
    revision,
    lots_json: JSON.stringify(lots.map((lot) => lot.map((point) => point.map(round)))),
  });
}

/**
 * `edit_path.query_shape`
 * Query the current placement shape; Unity replies once with `edit_path:update_shape`. Since update_shape is
 * otherwise sent only on changes, the 2D editor remounted on each opening uses this for initial state (same
 * request/response pattern as `camera:query_state`).
 */
export async function sendEditPathQueryShape(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_shape_editor",
    entity: null,
    action: "edit_path:query_shape",
    params: {},
  });
}

/**
 * `edit_path.set_follow_terrain`
 * Change per-path terrain following during placement (-1=unset [variant default] / 0=off / 1=on). Unity
 * immediately switches preview terrain following/tunnel visualization and remains authoritative. The updated
 * follow_terrain returns in edit_path:update_shape and is included in confirmation. Ignored for variants without
 * height_editable.
 */
export async function sendEditPathSetFollowTerrain(value: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_build",
    entity: null,
    action: "edit_path:set_follow_terrain",
    params: { value },
  });
}

/**
 * `world.change_state` (STATE_MERGE_PATH)
 * Start merge-target selection. Unity colors candidate paths connected to the specified path at shared nodes and
 * returns the clicked one through `edit_path:select_merge_target`. pathId is the survivor currently open in path
 * details.
 */
export async function sendStartPathMerge(pathId: number): Promise<void> {
  await sendChangeState("STATE_MERGE_PATH", { path_id: pathId }, "path_detail");
}

/**
 * `world.change_state` (STATE_SPLIT_PATH)
 * Start split-point selection. Unity marks the cursor projection onto the target centerline and returns the
 * clicked point through `edit_path:select_split_point`.
 */
export async function sendStartPathSplit(pathId: number): Promise<void> {
  await sendChangeState("STATE_SPLIT_PATH", { path_id: pathId }, "path_detail");
}

/**
 * `world.change_state` (STATE_NORMAL)
 * Cancel path merge/split selection (cleanup when closing without confirmation). Unity clears candidate colors
 * and split markers, returning to normal. On confirmation, use `sendFinishPathTopologyEdit`, which also redraws.
 */
export async function sendEndPathTopologyEdit(): Promise<void> {
  await sendChangeState("STATE_NORMAL", undefined, "path_detail");
}

/**
 * `edit_path.finish_topology_edit`
 * Notify successful merge/split submission. Unity ends selection, destroys removed paths, returns to normal, and
 * refetches in one handler. Separate `session:reload` and `world:change_state` events can race asynchronous
 * differential reload against state transitions and leave the display stale; use one event like
 * `edit_path:finish`. removedPathId is the absorbed path ID for merges (0 for splits), ensuring immediate 3D
 * removal without waiting for differential reload deletion detection.
 */
export async function sendFinishPathTopologyEdit(removedPathId: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_detail",
    entity: null,
    action: "edit_path:finish_topology_edit",
    params: { removed_path_id: removedPathId },
  });
}

/* ---- Roads (named roads) ---- */

/**
 * `world.set_road_focus`
 * Highlight sections of the road open in details using a band in its road color. Draw above other content along
 * section centerlines, as with public transport highlights. Each send replaces the previous highlight.
 */
export async function sendRoadFocus(roadId: number, color: string, pathIds: number[]): Promise<void> {
  await invoke("send_window_action", {
    windowType: "road_detail",
    entity: null,
    action: "world:set_road_focus",
    params: { road_id: roadId, color, path_ids: pathIds },
  });
}

/**
 * `world.clear_road_focus` clears road highlights (Rust also sends on panel close). With roadId, Unity clears
 * only if it matches the highlighted road, preserving another detail panel's highlights.
 */
export async function sendClearRoadFocus(roadId?: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "road_detail",
    entity: null,
    action: "world:clear_road_focus",
    params: roadId != null ? { road_id: roadId } : {},
  });
}

/** 都市に保存した夜景設定を Unity が /city/ から読み直す。都市全体の再ロードは行わない。 */
export async function sendRefreshCitySettings(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "city_regulation",
    entity: null,
    action: "world:refresh_city_settings",
    params: {},
  });
}

/**
 * `world.refresh_roads`
 * Send after road creation/rename/membership changes/deletion to make Unity refetch GET /api/v1/roads/. Rebuild
 * 3D road name labels only when the list version changes.
 */
export async function sendRefreshRoads(windowType: string = "road_detail"): Promise<void> {
  await invoke("send_window_action", {
    windowType,
    entity: null,
    action: "world:refresh_roads",
    params: {},
  });
}

/**
 * `world.change_state` (STATE_EDIT_ROAD_MEMBERS)
 * Start road section editing. Unity colors current members and returns `edit_road:toggle_path` on
 * street/motorway section clicks; the UI updates membership through APIs. sessionId is a positive integer
 * assigned for each panel editing session, echoed by Unity in edit_road:ended. Panels compare it to prevent
 * delayed completion notifications from clearing newer edits.
 */
export async function sendStartRoadMemberEdit(
  roadId: number,
  color: string,
  pathIds: number[],
  sessionId: number,
): Promise<void> {
  await sendChangeState(
    "STATE_EDIT_ROAD_MEMBERS",
    { road_id: roadId, color, path_ids: pathIds, session_id: sessionId },
    "road_detail",
  );
}

/**
 * `edit_road.set_members`
 * During section editing, send the full membership set and candidate sections for automatic straight-ahead
 * extension. Always send the full set rather than a diff. previewPathIds are faintly drawn unconfirmed
 * candidates.
 */
export async function sendRoadEditSetMembers(
  roadId: number,
  pathIds: number[],
  previewPathIds: number[] = [],
): Promise<void> {
  await invoke("send_window_action", {
    windowType: "road_detail",
    entity: null,
    action: "edit_road:set_members",
    params: { road_id: roadId, path_ids: pathIds, preview_path_ids: previewPathIds },
  });
}

/**
 * `edit_road.cancel`
 * End section editing only if Unity is editing this road, returning to normal. Do nothing in another mode or
 * when editing another road. Do not send STATE_NORMAL, which could cancel another Unity mode (such as road
 * placement) entered without UI knowledge. Rust sends the same `edit_road:cancel` on panel close.
 */
export async function sendEndRoadMemberEdit(roadId: number): Promise<void> {
  await invoke("send_window_action", {
    windowType: "road_detail",
    entity: null,
    action: "edit_road:cancel",
    params: { road_id: roadId },
  });
}

/**
 * A section was clicked in section editing mode (Unity → UI). Payload: { path_id, path_name, path_type, shift }.
 * shift=true means Shift+click, adding all sections reached by following straight ahead from this section.
 */
export const IPC_EVENT_ROAD_TOGGLE_PATH = "edit_road:toggle_path";

export type RoadTogglePathPayload = {
  path_id: number;
  path_name: string;
  path_type: number;
  shift: boolean;
};

/**
 * Unity exited section editing (Unity → UI), regardless of cause: Done, Esc, another mode, edit_road:cancel from
 * a closed panel, session reset, etc. session_id echoes the starting STATE_EDIT_ROAD_MEMBERS value (absent if
 * Unity does not return it).
 */
export const IPC_EVENT_ROAD_EDIT_ENDED = "edit_road:ended";

export type RoadEditEndedPayload = {
  road_id: number;
  session_id?: number;
};

/**
 * `view.set_grid`
 * Notify graphics of grid visibility/settings. Dot display mode has been removed.
 */
export async function sendSetGrid(
  mode: "off" | "line",
  size?: number,
  angle?: number,
  originX?: number,
  originZ?: number,
): Promise<void> {
  await invoke("send_window_action", {
    windowType: "path_build",
    entity: null,
    action: "view:set_grid",
    params: {
      mode,
      ...(size !== undefined ? { size } : {}),
      ...(angle !== undefined ? { angle } : {}),
      ...(originX !== undefined ? { origin_x: originX } : {}),
      ...(originZ !== undefined ? { origin_z: originZ } : {}),
    },
  });
}

/**
 * `game.start`
 * Notify graphics that the game started. Send when the backend creates a session and current_save_id becomes
 * non-null.
 */
export async function sendGameStart(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "game:start",
    params: {},
  });
}

/**
 * `game.end`
 * Notify graphics that the game ended. Send when the session is discarded and current_save_id returns to null.
 */
export async function sendGameEnd(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "game:end",
    params: {},
  });
}

/**
 * `system.focus`
 * Bring the graphics (Unity) window to the OS foreground so users can immediately interact with 3D after
 * pressing a UI panel button.
 */
export async function sendFocusGraphic(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "system:focus",
    params: {},
  });
}

/**
 * `system.shutdown`
 * Shut down the graphics program.
 */
export async function sendSystemShutdown(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "",
    entity: null,
    action: "system:shutdown",
    params: {},
  });
}

/**
 * `camera.query_state`
 * Query the current 3D camera position/heading (reply: `camera:state`). Do not continuously follow camera
 * motion, which would waste MMF capacity. Send when opening or reloading the 2D city map and draw that camera
 * position once.
 */
export async function sendCameraQueryState(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "city_map",
    entity: null,
    action: "camera:query_state",
    params: {},
  });
}

/**
 * `camera.focus`
 * Smoothly move the 3D camera, preserving heading, until the bounding rectangle of planar geometry [[x, z], ...]
 * fits on screen. Pass coordinates instead of IDs because Unity has no objects outside its resident area.
 * Ignored while following a citizen or riding in drive mode.
 */
export async function sendCameraFocus(windowType: string, polygon: number[][]): Promise<void> {
  const xs = polygon.map((p) => p[0]);
  const zs = polygon.map((p) => p[1]);
  await invoke("send_window_action", {
    windowType,
    entity: null,
    action: "camera:focus",
    params: { min_x: Math.min(...xs), min_z: Math.min(...zs), max_x: Math.max(...xs), max_z: Math.max(...zs) },
  });
}

/** City map pin. color is "#rrggbb". */
export type MapPin = { x: number; z: number; color: string };

/**
 * `world.set_map_pins`
 * Replace the pins shown in 3D with the city map's list. Unity holds the list for the session (not saved) and clears it
 * on session reset, so the map reads it back with sendQueryMapPins() when it opens.
 */
export async function sendSetMapPins(pins: MapPin[]): Promise<void> {
  await invoke("send_window_action", {
    windowType: "city_map",
    entity: null,
    action: "world:set_map_pins",
    params: { pins },
  });
}

/** `world.query_map_pins` asks Unity for the pins it is showing (reply: `world:map_pins`). */
export async function sendQueryMapPins(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "city_map",
    entity: null,
    action: "world:query_map_pins",
    params: {},
  });
}

/**
 * `view.query_state`
 * Query the graphics program's current display state.
 */
export async function sendViewQueryState(): Promise<void> {
  await invoke("send_window_action", {
    windowType: "display_options",
    entity: null,
    action: "view:query_state",
    params: {},
  });
}

/**
 * Display preset names, which must match Unity's `PRESET_*` in `IpcViewCoordinator`.
 * - Public transport list/creation display: all lines plus planned roads/buildings.
 * - Parcel detail display: parcel boundaries.
 */
export const VIEW_PRESET_TRANSIT = "transit";
export const VIEW_PRESET_PARCEL_DETAIL = "parcel_detail";
// 道路・建物タブの色分けは view:change_view で選び、タブを離れるときと画面を閉じるときに解除する。
export const VIEW_PRESET_DISPLAY_COLORS = "display_colors";

/**
 * `view.apply_preset`
 * Temporarily replace the 3D display while a window is open. Operations with dedicated editing states (STATE_*,
 * such as road placement/district editing) already get state-specific presets from Unity and need not call this.
 * **Only for windows without their own state**; STATE_NORMAL, sent by Rust on close, restores the original
 * display. Unity defines presets; the UI supplies only names. These changes do not enter Unity's remembered
 * normal display; do not use sendChangeDisplay for this, which would overwrite the user's choices.
 */
export async function sendViewApplyPreset(preset: string, windowType: string): Promise<void> {
  await invoke("send_window_action", {
    windowType,
    entity: null,
    action: "view:apply_preset",
    params: { preset },
  });
}

/**
 * `view.restore_preset`
 * Release a window-specific preset and restore the previous display. Used by stateless windows such as details
 * that can coexist with other editing states, safely releasing only their own preset without sending
 * STATE_NORMAL.
 */
export async function sendViewRestorePreset(preset: string, windowType: string): Promise<void> {
  await invoke("send_window_action", {
    windowType,
    entity: null,
    action: "view:restore_preset",
    params: { preset },
  });
}

/**
 * `view.set_object_filter`
 * Send the complete set of individually hidden buildings/roads to graphics. Independent of layer visibility
 * (`view:change_view`); shared by construction project tag toggles and detail panel individual toggles. **Always
 * send the entire currently hidden set, not a diff**, preventing divergence from missed additions/removals.
 * Unity owns state; never send it to the backend.
 */
export async function sendSetObjectFilter(
  hiddenBuildingIds: number[],
  hiddenPathIds: number[],
  windowType: string = "construction_projects",
): Promise<void> {
  await invoke("send_window_action", {
    windowType,
    entity: null,
    action: "view:set_object_filter",
    params: {
      hidden_building_ids: hiddenBuildingIds,
      hidden_path_ids: hiddenPathIds,
    },
  });
}

/**
 * `view.query_object_filter`
 * Query graphics for current per-object visibility filters. Reply: `view:object_filter_state`
 * (`IPC_EVENT_VIEW_OBJECT_FILTER_STATE`).
 */
export async function sendQueryObjectFilter(
  windowType: string = "construction_projects",
): Promise<void> {
  await invoke("send_window_action", {
    windowType,
    entity: null,
    action: "view:query_object_filter",
    params: {},
  });
}

/* ---- graphic -> ui received event names (constants) ---- */
/* Rust uses these event names when forwarding to the frontend through Tauri emit. */

/**
 * An already placed node was selected during path placement (Unity → UI). Payload includes height (relative
 * elevation) and embankment_height, synchronizing panel steppers and the edited node_id. node_id=-1 means
 * next-placement values.
 */
export const IPC_EVENT_EDIT_PATH_SELECT_NODE = "edit_path:select_node";

/**
 * The placement path shape changed (Unity → UI). Broadcast to all WebViews so both placement and 2D shape editor
 * panels receive it. Payload type: PathShapeUpdatePayload in components/path/pathBuildConstants.ts.
 */
export const IPC_EVENT_EDIT_PATH_UPDATE_SHAPE = "edit_path:update_shape";

/**
 * A merge target was selected in STATE_MERGE_PATH (Unity → UI). Payload: { path_id: number; path_name: string }.
 * Path details fetch a merge preview (dry_run), display length, and await confirmation.
 */
export const IPC_EVENT_EDIT_PATH_SELECT_MERGE_TARGET = "edit_path:select_merge_target";

/**
 * A split point was selected in STATE_SPLIT_PATH (Unity → UI). Payload: { point: [x, y, z] }, already projected
 * onto the target centerline. Path details fetch a split preview (dry_run) and display both resulting lengths.
 */
export const IPC_EVENT_EDIT_PATH_SELECT_SPLIT_POINT = "edit_path:select_split_point";

/** A parcel was selected in building construction mode. */
export const IPC_EVENT_EDIT_BUILDING_SELECT_PARCEL = "edit_building:select_parcel";

/**
 * A point outside parcels was clicked in direct building placement mode. Payload: { position: [x, y, z] }. The
 * UI requests a backend rectangle footprint preview centered here and enters direct placement mode.
 */
export const IPC_EVENT_EDIT_BUILDING_SELECT_POINT = "edit_building:select_point";

/**
 * A parcel where the selected building cannot stand was clicked in building construction mode. Payload: { parcel_id,
 * reason, water_depth, berth_depth, runway_length, required_runway_length }. reason is the backend's site code
 * ("incompatible_parcel_type", "insufficient_water_depth" or "short_runway"); water_depth / berth_depth (m) are the
 * parcel's depth at the quay and the port's requirement, runway_length / required_runway_length (m) the length of the
 * runway the parcel touches and the terminal's requirement.
 */
export const IPC_EVENT_EDIT_BUILDING_INVALID_PARCEL = "edit_building:invalid_parcel";

/**
 * A source building was selected for copy construction. Payload: { source_agent_id, variant, floors,
 * visual_variant, visual_variant2, visual_variant3 }. The panel uses these as initial values and enters
 * STATE_EDIT_BUILDING parcel selection. The agent_creation panel also receives this through sendPickCopySource,
 * using source_agent_id as its host building and ignoring other fields.
 */
export const IPC_EVENT_BUILDING_CONSTRUCTION_COPY_SOURCE = "building_construction:copy_source";

/**
 * Middle-button drag rotation ended (released) in direct placement mode. Unity reports its finalized angle in
 * degrees; the UI updates rectAngle.
 */
export const IPC_EVENT_EDIT_BUILDING_UPDATE_DIRECT_ANGLE = "edit_building:update_direct_angle";

/** A 3D point was clicked during parcel creation (empty_area). */
export const IPC_EVENT_EDIT_PARCEL_SELECT_POINT = "edit_parcel:select_point";

/**
 * A path was selected during parcel creation (along_path). Payload: { path_id, position }, with position
 * projected onto the path centerline as [x, y, z]. For clicked-point scope, this anchors creation at that
 * location only.
 */
export const IPC_EVENT_EDIT_PARCEL_SELECT_PATH = "edit_parcel:select_path";

/** An existing parcel was selected during parcel creation (split modes). */
export const IPC_EVENT_EDIT_PARCEL_SELECT_PARCEL = "edit_parcel:select_parcel";

/**
 * The 3D radial menu (Ctrl) changed parcel creation mode (Unity → UI). Payload: { mode } (empty_area /
 * along_path / … / split_random). Unity (ParcelEditorManager.CurrentMode) owns creation mode; the panel adjusts
 * inputs/selection accordingly. **Receiving the current mode means reset selection** (Esc in 3D or reselecting
 * the same mode). Clear selection only, retaining width/depth and other inputs.
 */
export const IPC_EVENT_EDIT_PARCEL_SET_MODE = "edit_parcel:set_mode";

/** The rectangle angle changed in 3D during parcel creation (empty_area). */
export const IPC_EVENT_EDIT_PARCEL_UPDATE_ROTATION = "edit_parcel:update_rotation";

/** Response to the display options panel's state query. */
export const IPC_EVENT_VIEW_CURRENT_STATE = "view:current_state";

/**
 * Current per-object visibility filter (Unity → UI). Payload: { hidden_building_ids: number[], hidden_path_ids:
 * number[] }. Sent after sendSetObjectFilter() or in response to sendQueryObjectFilter(). Unity owns visibility;
 * panels use this to stay synchronized.
 */
export const IPC_EVENT_VIEW_OBJECT_FILTER_STATE = "view:object_filter_state";

/**
 * 3D camera state (Unity → UI), replying to sendCameraQueryState(). Payload: { position: [x,y,z], yaw: number },
 * with yaw in clockwise degrees from north (world +Z)=0. The 2D city map overlays the camera marker from this.
 */
export const IPC_EVENT_CAMERA_STATE = "camera:state";

/** Pins shown in 3D (Unity → UI), replying to sendQueryMapPins(). Payload: { pins: MapPin[] }. */
export const IPC_EVENT_MAP_PINS = "world:map_pins";

/** The edited polygon changed in parcel shape editing mode. */
export const IPC_EVENT_EDIT_PARCEL_UPDATE_SHAPE = "edit_parcel:update_shape";

/** An object was selected in the 3D view. */
export const IPC_EVENT_WORLD_SELECT_OBJECT = "world:select_object";

/** Unity にフォーカスがあるときに押された Enter(Unity → UI)。ペイロードなし。 */
export const IPC_EVENT_WORLD_CONFIRM_KEY = "world:confirm_key";

/** Grid angle changed through two-point selection. */
export const IPC_EVENT_VIEW_GRID_ANGLE_CHANGED = "view:grid_angle_changed";

/**
 * Grid visibility toggled in the 3D radial menu (Unity → UI). Payload: { visible: boolean }. Unity links grid
 * visibility and snapping; the road construction panel only follows visibility for its grid settings UI.
 */
export const IPC_EVENT_VIEW_GRID_TOGGLED = "view:grid_toggled";

/** The edited polygon changed in resource editing mode. */
export const IPC_EVENT_EDIT_RESOURCE_UPDATE_SHAPE = "edit_resource:update_shape";

/**
 * The earthworks area polygon changed during drawing (Unity → UI). Payload: { polygon: number[][], finalized:
 * boolean }, with [x, z] vertices. finalized becomes true only after closing the area and entering vertex
 * editing; GradingPanel requests an estimate only then.
 */
export const IPC_EVENT_EDIT_GRADING_UPDATE_SHAPE = "edit_grading:update_shape";

/**
 * The suburban block polygon and perimeter entrances changed during drawing (Unity → UI).
 * Payload: { polygon: number[][], entrances: number[][], finalized: boolean } with [x, z] points.
 */
export const IPC_EVENT_EDIT_SUBURB_UPDATE_SHAPE = "edit_suburb:update_shape";

/**
 * Line tour points (stops/waypoints) changed during public transport placement (Unity → UI). Payload: { points:
 * TransitRoutePoint[], finalized: boolean } with points in traversal order; each point is {kind: "stop" |
 * "waypoint", position: [x, y, z]}. Public transport paths use relative Y=0, so y is zero. finalized becomes true
 * once the player closes the loop by clicking the first stop (route edits start closed). TransitCreationPanel
 * updates point counts and the points sent on confirmation, and enables confirmation only while finalized.
 */
export const IPC_EVENT_EDIT_TRANSIT_UPDATE_POINTS = "edit_transit:update_points";

/**
 * Placed instances changed in individual prop placement (Unity → UI). Payload: { instances: [{prop_type, x, y,
 * z, rotation, scale}] }. y is ground-relative height in m. Includes tentative placements from before a type
 * change. PropPlacementPanel updates the count and POST instance list.
 */
export const IPC_EVENT_EDIT_PROP_UPDATE_INSTANCES = "edit_prop:update_instances";

/**
 * Scatter area polygon changed in area prop placement (Unity → UI). Payload: { polygon: number[][] }, with [x,
 * z] vertices, matching edit_resource:update_shape. PropPlacementPanel updates vertex count and the POST
 * polygon.
 */
export const IPC_EVENT_EDIT_PROP_UPDATE_SHAPE = "edit_prop:update_shape";

/**
 * 3D controls (middle-button rotation or PageUp/PageDown height changes) changed the next ghost's settings in
 * individual prop placement (Unity → UI). Payload: { rotation, height }. PropPlacementPanel only updates
 * steppers without echoing edit_prop:change_settings, as with direct building placement's
 * edit_building:update_direct_angle.
 */
export const IPC_EVENT_EDIT_PROP_PLACEMENT_SETTINGS = "edit_prop:placement_settings";

/**
 * In bulldozer mode, an object requiring confirmation was clicked (Unity → UI, addressed to cockpit). Payload: {
 * object_type, id, prop_type }. Currently only "prop_scatter" (irreversible removal of an entire scatter area
 * such as a forest). The cockpit shows confirmation and replies via sendRemoveObjectConfirmResult.
 */
export const IPC_EVENT_REMOVE_OBJECT_REQUEST_CONFIRM = "remove_object:request_confirm";

export type TipsState = {
  visible: boolean;
  showSeq: number;
  ready: boolean;
};

/** Rust retains Unity's initial rendering completion, independent of Tips subscription order. */
export function getInitialLoadingReady(): Promise<boolean> {
  return invoke<boolean>("get_initial_loading_ready");
}

/** Catch up with the persistent Tips window visibility and generation after mount. */
export function getTipsState(): Promise<TipsState> {
  return invoke<TipsState>("get_tips_state");
}

export function startGameFromTips(): Promise<void> {
  return invoke("close_tips_window");
}
