/**
 * Tauri のコマンドの実装。`src-tauri/src/lib.rs` の invoke_handler に並ぶコマンドを、同じ名前・引数・戻り値で受ける。
 * 引数の名前は Tauri と同じく JS 側の camelCase。失敗は共通のコードとパラメータで iframe へ返す。
 */
import { finishHudGuide, openWindowHelp, reportHudGuideTarget, setWindowHelp, type GuideRect } from "./hudGuide";
import { advanceOpening, getOpeningCaptionState, getOpeningStage, isMenuActive } from "./opening";
import { emit } from "./events";
import { sendUiAction } from "./ipc";
import { requestAppExit } from "./process";
import {
  closeTipsAndReveal,
  createSession,
  endSession,
  finishParameterSetup,
  requireBackend,
  startLoadGame,
  wakeSessionPoll,
} from "./session";
import { loadSettings, saveSettings } from "./settings";
import { state, toContext } from "./state";
import { loadTerrainEditorData, prepareScenarioTerrainEditor, saveScenarioTerrain } from "./terrainEditor";
import { coreInfo, getFrontendStatus } from "./version";
import {
  closeParameterSetupWindow,
  closeWindowByLabel,
  closeWindowsByType,
  dismissNotification,
  enqueueNotification,
  finishEpochPresentation,
  getConnectionStatus,
  normalizeEntity,
  normalizeOpenParams,
  openParameterSetupWindow,
  openWindow,
  popupRendered,
  resetWindowGeometries,
  resizeCitizenVoice,
  resizeCockpit,
  resizeDisplayTray,
  resizeEpochResultCard,
  resizeIconPanel,
  resizeNotificationWindow,
  resizeSystemTray,
  setEpochEditing,
  unlockEpoch,
} from "./windows";

type Args = Record<string, unknown>;
type Command = (caller: string, args: Args) => unknown;

function stringArg(args: Args, key: string, command: string): string {
  const value = args[key];
  if (typeof value !== "string") throw `invalid args \`${key}\` for command \`${command}\``;
  return value;
}

function optionalString(args: Args, key: string, command: string): string | null {
  const value = args[key];
  if (value === null || value === undefined) return null;
  if (typeof value !== "string") throw `invalid args \`${key}\` for command \`${command}\``;
  return value;
}

/** 実行中の演出の段階を Unity へ送る。古い実行IDや Unity の不在では送らずに false を返す。 */
function sendEpochStage(id: string, event: string): boolean {
  if (state.epochPresentationId !== id) return false;
  const connected = state.graphicConnected;
  if (connected) sendUiAction("", null, event, { id });
  return connected;
}

const commands: Record<string, Command> = {
  get_window_context: (caller) => state.openWindows.get(caller)?.hidden ? null : toContext(caller),
  popup_rendered: (caller, args) => popupRendered(caller, Number(args.openSeq)),
  close_current_window: (caller) => closeWindowByLabel(caller),
  send_window_action: (_caller, args) => {
    requireBackend();
    sendUiAction(stringArg(args, "windowType", "send_window_action"), normalizeEntity(args.entity), stringArg(args, "action", "send_window_action"), args.params ?? null);
  },
  begin_epoch_presentation: (_caller, args) => {
    requireBackend();
    const id = stringArg(args, "id", "begin_epoch_presentation");
    if (state.isLoading || state.epochPresentationId !== null) throw "EPOCH_ALREADY_RUNNING";
    state.epochPresentationId = id;
    state.epochEditing = state.epochUnlocked = false;
    const connected = state.graphicConnected;
    if (connected) {
      try {
        sendUiAction("", null, "epoch:prepare", { id });
      } catch (error) {
        finishEpochPresentation(id);
        throw error;
      }
    }
    emit("epoch:executing", { executing: true });
    return connected;
  },
  is_world_editing: () => state.graphicConnected && state.worldEditing,
  set_epoch_editing: (_caller, args) => setEpochEditing(args.editing === true),
  request_epoch_redraw: (_caller, args) => {
    const connected = state.graphicConnected;
    if (connected) sendUiAction("", null, "epoch:redraw", { id: stringArg(args, "id", "request_epoch_redraw"), reload: args.reload === true });
    return connected;
  },
  unlock_epoch: (_caller, args) => {
    unlockEpoch(stringArg(args, "id", "unlock_epoch"));
    wakeSessionPoll();
  },
  notify_epoch_completed: (_caller, args) => sendEpochStage(stringArg(args, "id", "notify_epoch_completed"), "epoch:completed"),
  begin_epoch_fireworks: (_caller, args) => sendEpochStage(stringArg(args, "id", "begin_epoch_fireworks"), "epoch:fireworks"),
  finish_epoch_presentation: (_caller, args) => finishEpochPresentation(stringArg(args, "id", "finish_epoch_presentation")),
  is_epoch_presentation_current: (_caller, args) => state.epochPresentationId === stringArg(args, "id", "is_epoch_presentation_current"),
  request_thumbnail_capture: (_caller, args) => {
    if (!state.graphicConnected) return false;
    sendUiAction("", null, "camera:capture_thumbnail", { id: stringArg(args, "id", "request_thumbnail_capture") });
    return true;
  },
  get_connection_status: () => getConnectionStatus(),
  resize_icon_panel: (_caller, args) => resizeIconPanel(Number(args.height)),
  resize_system_tray: (_caller, args) => resizeSystemTray(Number(args.width), Number(args.height)),
  resize_cockpit: (_caller, args) => resizeCockpit(Number(args.width), Number(args.height)),
  resize_citizen_voice: (_caller, args) => resizeCitizenVoice(Number(args.width), Number(args.height)),
  resize_epoch_result_card: (_caller, args) => resizeEpochResultCard(Number(args.width), Number(args.height)),
  resize_display_tray: (_caller, args) => resizeDisplayTray(Number(args.width), Number(args.height)),
  get_opening_caption_state: getOpeningCaptionState,
  advance_opening: (_caller, args) => advanceOpening(Number(args.stage), args.skip === true),
  get_topmenu_state: () => ({ apiBaseUrl: state.apiBaseUrl, active: isMenuActive(), openingStage: getOpeningStage(), graphicConnected: state.graphicConnected }),
  switch_monitor: () => ({ monitorIndex: 0 }), // モニターは表示領域1枚なので、モニター1台の exe と同じ結果になる
  set_multi_display: (_caller, args) => {
    state.multiDisplay = args.enabled === true;
    saveSettings({ ...loadSettings(), multi_display: state.multiDisplay });
  },
  switch_popup_monitor: () => {
    state.popupMonitorIndex = 0;
    saveSettings({ ...loadSettings(), popup_monitor_index: 0 });
  },
  load_app_settings: () => loadSettings(),
  save_app_settings: (_caller, args) => saveSettings(args.settings),
  open_registered_window: async (_caller, args) => {
    const entityId = optionalString(args, "entityId", "open_registered_window");
    await openWindow({
      window_type: stringArg(args, "windowType", "open_registered_window"),
      entity: entityId === null ? null : { type: null, id: entityId },
      params: normalizeOpenParams(args.params),
    });
  },
  close_registered_window: (_caller, args) => closeWindowsByType(stringArg(args, "windowType", "close_registered_window")),
  start_load_game: (_caller, args) =>
    startLoadGame({ saveId: stringArg(args, "saveId", "start_load_game"), acceptBalanceChange: args.acceptBalanceChange as boolean | null }),
  get_frontend_status: () => getFrontendStatus(),
  get_core_version: () => coreInfo(),
  get_steam_persona_name: () => null,
  create_session: (_caller, args) => createSession(args),
  end_session: () => endSession(),
  exit_app: () => {
    setTimeout(requestAppExit, 0);
  },
  show_notification: (_caller, args) =>
    enqueueNotification({
      message: stringArg(args, "message", "show_notification"),
      icon_path: optionalString(args, "iconPath", "show_notification") ?? "",
      duration_ms: typeof args.durationMs === "number" ? args.durationMs : null,
      ...(args.silent === true ? { silent: true } : {}),
    }),
  dismiss_notification: () => dismissNotification(),
  resize_notification_window: (_caller, args) => resizeNotificationWindow(Number(args.height)),
  finish_parameter_setup: () => finishParameterSetup(),
  hud_guide_active: () => state.hudGuide === "showing",
  finish_hud_guide: () => finishHudGuide(),
  report_hud_guide_target: (caller, args) => reportHudGuideTarget(caller, Number(args.page), (args.rect ?? null) as GuideRect | null),
  window_help_target: () => state.windowHelp,
  open_window_help: (caller, args) => openWindowHelp(caller, stringArg(args, "target", "open_window_help")),
  close_window_help: () => setWindowHelp(null),
  open_parameter_edit_window: () => openParameterSetupWindow(true),
  get_parameter_setup_mode: () => state.parameterSetupEditMode,
  close_parameter_setup_window: () => closeParameterSetupWindow(),
  close_tips_window: () => closeTipsAndReveal(),
  get_initial_loading_ready: () => state.graphicLoadReady,
  reset_window_geometries: () => resetWindowGeometries(),
  prepare_scenario_terrain_editor: (_caller, args) =>
    prepareScenarioTerrainEditor({ scenarioId: stringArg(args, "scenarioId", "prepare_scenario_terrain_editor") }),
  load_terrain_editor_data: (_caller, args) => loadTerrainEditorData({ editorId: stringArg(args, "editorId", "load_terrain_editor_data") }),
  save_scenario_terrain: (_caller, args) =>
    saveScenarioTerrain({
      editorId: stringArg(args, "editorId", "save_scenario_terrain"),
      nearBase64: optionalString(args, "nearBase64", "save_scenario_terrain"),
      waterSurfaces: args.waterSurfaces,
      rivers: args.rivers,
      resources: args.resources,
      props: args.props,
      camera: args.camera,
      groundCover: Number(args.groundCover),
      climate: args.climate,
    }),
  open_save_directory: () => {
    throw "Opening the save directory is not supported in the web build"; // セーブはコアの PC にあり、ブラウザからはそのフォルダを開けない
  },
  // ユーザーフォルダが無いので、重みは標準のまま見せ、保存とサムネイルは断る(Unity もサムネイルを書かない)。
  load_asset_weights: () => ({}),
  save_asset_weights: () => {
    throw "Saving asset weights is not supported in the web build";
  },
  read_asset_thumbnail: () => {
    throw "Reading asset thumbnails is not supported in the web build";
  },
  // 航空写真も Unity がユーザーフォルダへ書くものなので、どの都市も写真が無いものとして見せる。
  read_aerial_manifest: () => null,
  read_aerial_tile: () => {
    throw "Reading aerial photos is not supported in the web build";
  },
  log_frontend_error: (_caller, args) => console.error(`[frontend] ${String(args.message)}`),
  log_frontend_info: (_caller, args) => console.info(`[frontend] ${String(args.message)}`),
  sync_steam_achievements: () => null, // ブラウザ版は Steam と連携しない
  get_client_system_stats: () => ({ // ブラウザでは測れないので、Rust が非対応の環境で返す形にする
    memory: { system_total_bytes: null, used_bytes: null, graphic: null },
    vram: null,
    environment: { cpu_name: null, gpu_name: null, gpu_memory_bytes: null },
  }),
};

export async function runCommand(caller: string, command: string, args: Args): Promise<unknown> {
  const handler = commands[command];
  if (!handler) throw `command ${command} not found`;
  return await handler(caller, args);
}
