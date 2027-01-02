/**
 * ウィンドウの管理。`src-tauri/src/window.rs` と `lib.rs` のウィンドウ生成・配置の移植で、
 * 寸法・配置の規則・再利用・排他・閉じたときの後始末は exe と同じにする。どちらかを変えたら両方を揃える。
 * モニターはブラウザの表示領域1枚なので、表示先の切り替えに関わる計算は1台のときの結果になる。
 */
import { APP_PAGE } from "./config";
import { emit, emitTo } from "./events";
import * as host from "./host";
import type { Placement } from "./host";
import { LABEL as HUD_GUIDE_LABEL, createHudGuideWindow, startPostIntroGuidesIfDue } from "./hudGuide";
import { sendUiAction } from "./ipc";
import { loadSettings } from "./settings";
import {
  state,
  toContext,
  type EntityRef,
  type NotificationPayload,
  type OpenWindowParams,
  type OpenWindowPayload,
  type WindowDefinition,
  type WindowGeometry,
} from "./state";

export const LABEL_ICON_PANEL = "icon-panel";
export const LABEL_COCKPIT = "cockpit";
export const LABEL_SYSTEM_TRAY = "system-tray";
export const LABEL_DISPLAY_TRAY = "display-tray";
export const LABEL_CITIZEN_VOICE = "citizen-voice";
export const LABEL_EPOCH_RESULT_CARD = "epoch-result-card";

const HUD_MARGIN = 8;
const ICON_PANEL_WIDTH = 58;
const ICON_PANEL_DEFAULT_HEIGHT = 660;
const COCKPIT_WIDTH = 908;
const COCKPIT_HEIGHT = 76;
const SYSTEM_TRAY_WIDTH = 120;
const SYSTEM_TRAY_HEIGHT = 40;
const DISPLAY_TRAY_WIDTH = 307;
const DISPLAY_TRAY_HEIGHT = 40;
const HUD_CARD_EMPTY_SIZE = 1;
const HUD_BOTTOM_RESERVED = COCKPIT_HEIGHT + HUD_MARGIN;
const HUD_LEFT_RESERVED = ICON_PANEL_WIDTH + HUD_MARGIN;

const TOPMENU_WIDTH = 200;
const TOPMENU_HEIGHT = 88;
const HINTBAR_HEIGHT = 68;
/** Height ratio of the cinema subtitle bar (`opening.rs` CINEMA_BAR_RATIO), shared by the opening bottom bar and tutorial top bar. */
const CINEMA_BAR_RATIO = 0.125;
const TIPS_WIDTH = 680;
const TIPS_HEIGHT = 560;
const PARAMETER_SETUP_WIDTH = 800;
const PARAMETER_SETUP_HEIGHT = 680;
const NOTIFICATION_WIDTH = 320;
const NOTIFICATION_MIN_HEIGHT = 56;
const NOTIFICATION_MAX_HEIGHT = 200;

/** 非表示で再利用を待つポップアップの上限(`state.rs` の MAX_HIDDEN_WINDOWS)。 */
const MAX_HIDDEN_WINDOWS = 10;

/** 閉じたときに Unity を通常モードへ戻すウィンドウ(`window.rs` の EDIT_MODE_WINDOW_TYPES)。 */
const EDIT_MODE_WINDOW_TYPES = [
  "parcel_creation",
  "path_build",
  "building_construction",
  "resource_edit",
  "prop_placement",
  "transit_management",
  "transit_creation",
  "agent_creation",
  "grading",
  "suburb_edit",
];

let nextWindowId = 1;

/** 常駐 HUD のウィンドウ。表示・非表示はまとめて切り替える。 */
export interface HudWindowSpec {
  label: string;
  title: string;
  width: number;
  height: number;
  /** iframe が読むページ。省略時は各ウィンドウ共通のページ */
  page?: string;
}

/** exe と同じ HUD の組(`lib.rs` の setup)。 */
export const DESKTOP_HUD: HudWindowSpec[] = [
  { label: LABEL_ICON_PANEL, title: "Genesis Icon Panel", width: ICON_PANEL_WIDTH, height: ICON_PANEL_DEFAULT_HEIGHT },
  { label: LABEL_COCKPIT, title: "Genesis Cockpit", width: COCKPIT_WIDTH, height: COCKPIT_HEIGHT },
  { label: LABEL_SYSTEM_TRAY, title: "Genesis System Tray", width: SYSTEM_TRAY_WIDTH, height: SYSTEM_TRAY_HEIGHT },
  { label: LABEL_DISPLAY_TRAY, title: "Genesis Display Tray", width: DISPLAY_TRAY_WIDTH, height: DISPLAY_TRAY_HEIGHT },
  { label: LABEL_CITIZEN_VOICE, title: "Genesis Citizen Voice", width: HUD_CARD_EMPTY_SIZE, height: HUD_CARD_EMPTY_SIZE },
  { label: LABEL_EPOCH_RESULT_CARD, title: "Genesis Epoch Result Card", width: HUD_CARD_EMPTY_SIZE, height: HUD_CARD_EMPTY_SIZE },
];

let hudLabels: string[] = [];

function appUrl(query = ""): string {
  return `${APP_PAGE}${query}`;
}

function centeredOnMonitor(width: number, height: number): Placement {
  const m = host.monitor();
  return host.fitToViewport({ x: m.x + (m.width - width) / 2, y: m.y + (m.height - height) / 2, width, height }, m);
}

function topmenuPlacement(): Placement {
  const m = host.monitor();
  return host.fitToViewport({ x: m.x + m.width - TOPMENU_WIDTH, y: m.y + m.height - TOPMENU_HEIGHT, width: TOPMENU_WIDTH, height: TOPMENU_HEIGHT }, m);
}

function hintbarPlacement(): Placement {
  const m = host.monitor();
  const width = m.width * 0.55;
  return { x: m.x + (m.width - width) / 2, y: m.y + 4, width, height: HINTBAR_HEIGHT };
}

/** 字幕は Unity が描く下の黒帯に重ねる。帯の高さの比は `opening.rs` の CINEMA_BAR_RATIO と揃える。 */
function openingPlacement(): Placement {
  const m = host.monitor();
  const height = m.height * CINEMA_BAR_RATIO;
  return host.fitToViewport({ x: m.x, y: m.y + m.height - height, width: m.width, height }, m);
}

/** Tutorial subtitle bar along the monitor top edge with the same height ratio as the opening cinema bar. */
function tutorialPlacement(): Placement {
  const m = host.monitor();
  const height = m.height * CINEMA_BAR_RATIO;
  return host.fitToViewport({ x: m.x, y: m.y, width: m.width, height }, m);
}

/** Top height occupied by the tutorial subtitle bar while visible (`tutorial_top_reserved`). */
function hudTopReserved(): number {
  return host.isVisible("tutorial") ? host.monitor().height * CINEMA_BAR_RATIO : 0;
}

/** 右下のシステムトレイが占める高さ(`hud_right_bottom_reserved`)。未認証のラベルで伸びるので、トレイの今の高さを使う。 */
function hudRightBottomReserved(): number {
  const tray = host.rect(LABEL_SYSTEM_TRAY);
  return (tray && tray.height > 1 ? tray.height : SYSTEM_TRAY_HEIGHT) + HUD_MARGIN;
}

function notificationPlacement(height: number): Placement {
  const m = host.monitor();
  const margin = 16;
  return {
    x: m.x + m.width - NOTIFICATION_WIDTH - margin,
    y: m.y + m.height - hudRightBottomReserved() - height - margin,
    width: NOTIFICATION_WIDTH,
    height,
  };
}

/**
 * 起動時に作る常駐ウィンドウ(`lib.rs` の setup)。どれも非表示で作り、必要になったときに表示する。
 * HUD の組と案内の有無はページの入口が決める(開発用の地図ページはコックピットの代わりに上部バーを置き、
 * 3D 画面の操作を案内するヒントバーと、コックピットを説明する初回の案内は置かない)。
 */
export function createStartupWindows(hud: HudWindowSpec[] = DESKTOP_HUD, guides = true): void {
  host.createWindow("topmenu", {
    url: appUrl(),
    placement: topmenuPlacement(),
    visible: false,
    title: "City Genesis",
  });
  if (!loadSettings().first_launch_presented) {
    host.createWindow("opening-caption", { url: appUrl(), placement: openingPlacement(), visible: false, title: "City Genesis" });
  }
  hudLabels = hud.map((spec) => spec.label);
  for (const { label, title, width, height, page } of hud) {
    host.createWindow(label, { url: page ?? appUrl(), placement: { x: 0, y: 0, width, height }, visible: false, title });
  }
  layoutHudWindows(null, null);
  if (guides) host.createWindow("hintbar", { url: appUrl(), placement: hintbarPlacement(), visible: false, title: "Hintbar" });
  host.createWindow("tutorial", { url: appUrl(), placement: tutorialPlacement(), visible: false, title: "Tutorial" });
  host.createWindow("notification", {
    url: appUrl(),
    placement: notificationPlacement(NOTIFICATION_MAX_HEIGHT),
    visible: false,
    title: "Notification",
  });
  if (guides) createHudGuideWindow(appUrl());
}

/** 表示領域の大きさが変わったとき、モニターに合わせて置く固定のウィンドウを置き直す。 */
export function relayoutForViewport(): void {
  if (host.hasWindow("tutorial")) host.place("tutorial", tutorialPlacement());
  layoutHudWindows(null, null);
  if (host.hasWindow("topmenu")) host.place("topmenu", topmenuPlacement());
  if (host.hasWindow("hintbar")) host.place("hintbar", hintbarPlacement());
  if (host.hasWindow("opening-caption")) host.place("opening-caption", openingPlacement());
  if (host.hasWindow(HUD_GUIDE_LABEL)) host.place(HUD_GUIDE_LABEL, host.monitor());
  if (host.hasWindow("tips")) host.place("tips", centeredOnMonitor(TIPS_WIDTH, TIPS_HEIGHT));
  if (host.hasWindow("parameter-setup")) host.place("parameter-setup", centeredOnMonitor(PARAMETER_SETUP_WIDTH, PARAMETER_SETUP_HEIGHT));
  const notification = host.rect("notification");
  if (notification) host.place("notification", notificationPlacement(notification.height));
  host.refitPopups();
}

/**
 * HUD を定位置(左端中央・下部中央・右下・左下・右上・左上)へ置く。引数はReactが実測した寸法で、
 * null なら今の寸法のまま位置だけ取り直す。
 */
export function layoutHudWindows(
  iconPanelHeight: number | null,
  systemTraySize: { width: number; height: number } | null,
  cockpitSize: { width: number; height: number } | null = null,
  citizenVoiceSize: { width: number; height: number } | null = null,
  epochResultCardSize: { width: number; height: number } | null = null,
  displayTraySize: { width: number; height: number } | null = null,
): void {
  const m = host.monitor();
  const topReserved = hudTopReserved();
  const iconPanel = host.rect(LABEL_ICON_PANEL);
  if (iconPanel) {
    const current = state.iconPanelHeight ?? (iconPanel.height > 1 ? iconPanel.height : ICON_PANEL_DEFAULT_HEIGHT);
    const usableH = Math.max(m.height - topReserved, 1);
    const height = clamp(iconPanelHeight ?? current, 1, Math.max(usableH - HUD_MARGIN * 2, 1));
    host.place(LABEL_ICON_PANEL, { x: m.x + HUD_MARGIN, y: m.y + topReserved + (usableH - height) / 2, width: ICON_PANEL_WIDTH, height });
  }
  const cockpit = host.rect(LABEL_COCKPIT);
  if (cockpit) {
    const current = cockpit.width > 1 && cockpit.height > 1
      ? cockpit
      : { width: COCKPIT_WIDTH, height: COCKPIT_HEIGHT };
    const size = cockpitSize ?? current;
    const width = clamp(size.width, 1, m.width - HUD_MARGIN * 2);
    const height = clamp(size.height, 1, m.height - HUD_MARGIN * 2);
    host.place(LABEL_COCKPIT, {
      x: m.x + (m.width - width) / 2,
      y: m.y + m.height - height - HUD_MARGIN,
      width,
      height,
    });
  }
  const systemTray = host.rect(LABEL_SYSTEM_TRAY);
  if (systemTray) {
    const current = systemTray.width > 1 && systemTray.height > 1
      ? systemTray
      : { width: SYSTEM_TRAY_WIDTH, height: SYSTEM_TRAY_HEIGHT };
    const size = systemTraySize ?? current;
    const width = clamp(size.width, 1, m.width - HUD_MARGIN * 2);
    const height = clamp(size.height, 1, m.height - HUD_MARGIN * 2);
    host.place(LABEL_SYSTEM_TRAY, {
      x: m.x + m.width - width - HUD_MARGIN,
      y: m.y + m.height - height - HUD_MARGIN,
      width,
      height,
    });
  }
  const displayTray = host.rect(LABEL_DISPLAY_TRAY);
  if (displayTray) {
    const current = displayTray.width > 1 && displayTray.height > 1
      ? displayTray
      : { width: DISPLAY_TRAY_WIDTH, height: DISPLAY_TRAY_HEIGHT };
    const size = displayTraySize ?? current;
    const width = clamp(size.width, 1, m.width - HUD_MARGIN * 2);
    const height = clamp(size.height, 1, m.height - HUD_MARGIN * 2);
    host.place(LABEL_DISPLAY_TRAY, {
      x: m.x + HUD_MARGIN,
      y: m.y + m.height - height - HUD_MARGIN,
      width,
      height,
    });
  }
  // カード(右上の市民の声・左上のエポック結果)は 1×1 がカードの無い状態なので、ほかのパネルと違って今の寸法をそのまま使う。
  const cardSize = (current: { width: number; height: number }, reported: { width: number; height: number } | null) => {
    const size = reported ?? current;
    return {
      width: clamp(size.width, HUD_CARD_EMPTY_SIZE, m.width - HUD_MARGIN * 2),
      height: clamp(size.height, HUD_CARD_EMPTY_SIZE, m.height - HUD_MARGIN * 2),
    };
  };
  const citizenVoice = host.rect(LABEL_CITIZEN_VOICE);
  if (citizenVoice) {
    const { width, height } = cardSize(citizenVoice, citizenVoiceSize);
    host.place(LABEL_CITIZEN_VOICE, { x: m.x + m.width - width - HUD_MARGIN, y: m.y + topReserved + HUD_MARGIN, width, height });
  }
  const epochResultCard = host.rect(LABEL_EPOCH_RESULT_CARD);
  if (epochResultCard) {
    const { width, height } = cardSize(epochResultCard, epochResultCardSize);
    host.place(LABEL_EPOCH_RESULT_CARD, { x: m.x + HUD_MARGIN, y: m.y + topReserved + HUD_MARGIN, width, height });
  }
}

export function setHudVisible(visible: boolean): void {
  for (const label of hudLabels) {
    if (visible) host.show(label);
    else host.hide(label);
  }
}

/** iframe は常に 3D 画面の上にあるので、最前面の打ち直し(`reassert_topmost`)は要らない。 */
export function reassertTopmost(): void {}

/** プレイヤーが Unity のボタンで UI を隠している間と室内の演出の間、表示状態を変えずに UI を隠す(`set_ui_cloaked`)。keepWindowTypes の種別は除外する。 */
export function setUiCloaked(cloaked: boolean, keepWindowTypes: string[] = []): void {
  state.uiCloaked = cloaked;
  state.uiCloakKeepTypes = cloaked ? keepWindowTypes : [];
  reapplyUiCloak();
  if (!cloaked) startPostIntroGuidesIfDue();
}

export function reapplyUiCloak(): void {
  if (!state.uiCloaked) {
    host.setCloaked(false);
    return;
  }
  const kept = new Set<string>();
  for (const w of state.openWindows.values()) {
    if (!w.hidden && state.uiCloakKeepTypes.includes(w.windowType)) kept.add(w.label);
  }
  for (const label of ["tips", "tutorial"]) {
    if (state.uiCloakKeepTypes.includes(label)) kept.add(label);
  }
  host.setCloaked(true, kept);
}

export function resizeIconPanel(height: number): void {
  state.iconPanelHeight = height;
  layoutHudWindows(height, null);
}

export function resizeSystemTray(width: number, height: number): void {
  layoutHudWindows(null, { width, height });
}

export function resizeCockpit(width: number, height: number): void {
  layoutHudWindows(null, null, { width, height });
}

export function resizeCitizenVoice(width: number, height: number): void {
  layoutHudWindows(null, null, null, { width, height });
}

export function resizeEpochResultCard(width: number, height: number): void {
  layoutHudWindows(null, null, null, null, { width, height });
}

export function resizeDisplayTray(width: number, height: number): void {
  layoutHudWindows(null, null, null, null, null, { width, height });
}

function isDockedLayout(definition: WindowDefinition): boolean {
  return definition.layout !== "default";
}

/**
 * Remember a popup's current position and size by window type (`record_window_geometry`).
 * Docked layouts remember size only. Skip recording while the top tutorial subtitle bar is visible
 * so heights narrowed for the bar never carry over into normal play.
 */
export function recordWindowGeometry(label: string, recordPosition: boolean): void {
  if (host.isVisible("tutorial")) return;
  const window = state.openWindows.get(label);
  if (!window) return;
  const definition = state.registry[window.windowType];
  if (definition?.headless) return;
  const docked = definition ? isDockedLayout(definition) : false;
  if (host.isMaximized(label)) return;
  const rect = host.rect(label);
  if (!rect) return;
  const entry: WindowGeometry = state.savedGeometries.get(window.windowType) ?? { x: rect.x, y: rect.y, width: rect.width, height: rect.height };
  entry.width = rect.width;
  entry.height = rect.height;
  if (recordPosition && !docked) {
    entry.x = rect.x;
    entry.y = rect.y;
  }
  state.savedGeometries.set(window.windowType, entry);
}

/**
 * ポップアップの配置を種別のレイアウトから計算する(`compute_window_geometry`)。
 * 表示先にHUDがあるので、ドック配置は常駐HUD(左のアイコンパネル・下部中央のコックピット・右下のシステムトレイ)を避ける。
 * 右上の市民の声と左下の欠けている施設カードは見え続ける必要が無いので避けず、ドック配置のウィンドウが上に被さる。
 */
function computeWindowGeometry(definition: WindowDefinition, payload: OpenWindowPayload, saved: WindowGeometry | null): Placement {
  const m = host.monitor();
  const [topReserved, leftReserved, bottomReserved, rightBottomReserved] = [
    hudTopReserved(),
    HUD_LEFT_RESERVED,
    HUD_BOTTOM_RESERVED,
    hudRightBottomReserved(),
  ];
  const margin = HUD_MARGIN;
  let placement: Placement;
  switch (definition.layout) {
    case "left_panel":
    case "left_panel_narrow": {
      const defaultRatio = definition.layout === "left_panel_narrow" ? 0.2 : 0.4;
      const widthRatio = definition.width_ratio !== null && definition.width_ratio > 0 ? definition.width_ratio : defaultRatio;
      const computedHeight = Math.max(m.height - topReserved - bottomReserved - margin * 2, 100);
      placement = {
        x: m.x + leftReserved + margin,
        y: m.y + topReserved + margin,
        width: saved?.width ?? Math.round(m.width * widthRatio),
        height: saved ? Math.min(saved.height, computedHeight) : computedHeight,
      };
      break;
    }
    case "right_panel": {
      const width = saved?.width ?? Math.round(m.width * 0.2);
      const computedHeight = Math.max(m.height - topReserved - rightBottomReserved - margin * 2, 100);
      placement = {
        x: m.x + m.width - width - margin,
        y: m.y + topReserved + margin,
        width,
        height: saved ? Math.min(saved.height, computedHeight) : computedHeight,
      };
      break;
    }
    case "bottom_center": {
      const width = saved?.width ?? Math.round(m.width * (definition.width_ratio ?? 0.55));
      const height = saved?.height ?? definition.height;
      placement = { x: m.x + (m.width - width) / 2, y: m.y + m.height - bottomReserved - height - margin, width, height };
      break;
    }
    case "left_top": {
      const maxHeight = Math.max(m.height - topReserved - bottomReserved - margin * 2, 100);
      placement = {
        x: m.x + leftReserved + margin,
        y: m.y + topReserved + margin,
        width: saved?.width ?? definition.width,
        height: Math.min(saved?.height ?? definition.height, maxHeight),
      };
      break;
    }
    case "right_top": {
      const workHeight = Math.max(m.height - topReserved - bottomReserved - margin * 2, 200);
      let defaultWidth = definition.width;
      let defaultHeight = definition.height;
      if (definition.width_ratio !== null && definition.width_ratio > 0) {
        defaultWidth = Math.round(m.width * definition.width_ratio);
        defaultHeight =
          definition.height_ratio !== null && definition.height_ratio > 0
            ? Math.round(workHeight * definition.height_ratio)
            : Math.min(defaultWidth, workHeight);
      }
      const width = saved?.width ?? defaultWidth;
      placement = {
        x: m.x + m.width - width - margin,
        y: m.y + topReserved + margin,
        width,
        height: saved ? Math.min(saved.height, workHeight) : defaultHeight,
      };
      break;
    }
    default: {
      if (saved) {
        placement = { x: saved.x, y: saved.y, width: saved.width, height: saved.height };
        break;
      }
      let width = definition.width;
      let height = definition.height;
      if (definition.width_ratio !== null && definition.width_ratio > 0 && definition.height_ratio !== null && definition.height_ratio > 0) {
        width = Math.round(m.width * definition.width_ratio);
        height = Math.round(Math.max(m.height - topReserved - bottomReserved, 100) * definition.height_ratio);
      }
      const preferred = payload.params?.preferred_position;
      const availHeight = Math.max(m.height - topReserved - bottomReserved, 100);
      const position =
        preferred && preferred.x !== null && preferred.y !== null
          ? { x: preferred.x, y: preferred.y }
          : { x: m.x + (m.width - width) / 2, y: m.y + topReserved + (availHeight - height) / 2 };
      placement = { ...position, width, height };
      break;
    }
  }
  return topReserved > 0
    ? host.fitToViewport(placement, { x: m.x, y: m.y + topReserved, width: m.width, height: Math.max(m.height - topReserved, 1) })
    : placement;
}

/** JSON で届いた開く要求を serde の既定値で埋める(`OpenWindowPayload` の Deserialize に当たる)。 */
export function normalizeOpenWindowPayload(raw: unknown): OpenWindowPayload {
  const value = (raw ?? {}) as Record<string, unknown>;
  if (typeof value.window_type !== "string") throw "missing field `window_type`";
  return {
    window_type: value.window_type,
    entity: normalizeEntity(value.entity),
    params: normalizeOpenParams(value.params),
  };
}

export function normalizeEntity(raw: unknown): EntityRef | null {
  if (raw === null || typeof raw !== "object") return null;
  const value = raw as Record<string, unknown>;
  return {
    type: typeof value.type === "string" ? value.type : null,
    id: typeof value.id === "string" ? value.id : null,
  };
}

export function normalizeOpenParams(raw: unknown): OpenWindowParams | null {
  if (raw === null || typeof raw !== "object") return null;
  const value = raw as Record<string, unknown>;
  const hint = value.preferred_position as Record<string, unknown> | null | undefined;
  return {
    preferred_position:
      hint && typeof hint === "object"
        ? {
            mode: typeof hint.mode === "string" ? hint.mode : null,
            x: typeof hint.x === "number" ? hint.x : null,
            y: typeof hint.y === "number" ? hint.y : null,
          }
        : null,
    extra: value.extra ?? null,
  };
}

/**
 * ポップアップを開く(`open_window`)。同じ instance_key のウィンドウがあれば再表示し、
 * 無ければ再利用待ちのウィンドウを転用し、それも無ければ新しく作る。
 */
export async function openWindow(payload: OpenWindowPayload): Promise<void> {
  const definition = state.registry[payload.window_type];
  if (!definition) throw `unknown window_type: ${payload.window_type}`;
  const instanceKey = makeInstanceKey(payload.window_type, payload.entity);

  const existing = [...state.openWindows.values()].find((window) => window.instanceKey === instanceKey);
  if (existing) {
    const label = existing.label;
    const wasHidden = existing.hidden;
    const hasExtra = payload.params?.extra != null;
    if (wasHidden) {
      state.hiddenLru = state.hiddenLru.filter((hidden) => hidden !== label);
      applyMutexRules(payload.window_type);
      existing.hidden = false;
      existing.awaitingRender = !definition.headless;
    } else if (hasExtra) {
      cleanupEditWindow(payload.window_type);
    }
    if (wasHidden || hasExtra) {
      existing.openSeq += 1;
    }
    existing.entity = payload.entity;
    existing.params = payload.params;
    if (host.hasWindow(label)) {
      if (wasHidden && !definition.headless) {
        const saved = state.savedGeometries.get(payload.window_type) ?? null;
        placePopup(label, computeWindowGeometry(definition, payload, saved), definition.maximized);
      }
      if (!definition.headless && !existing.awaitingRender) {
        host.show(label);
        reapplyUiCloak();
        host.focus(label);
      }
      const context = toContext(label);
      if (context) emitTo(label, "window-context-updated", context);
    }
    syncSystemMenuState(false);
    return;
  }

  applyMutexRules(payload.window_type);
  const saved = state.savedGeometries.get(payload.window_type) ?? null;

  const reuseLabel = state.hiddenLru.pop();
  const label = reuseLabel ?? `popup-${nextWindowId++}`;
  const previous = state.openWindows.get(label);
  state.openWindows.set(label, {
    label,
    instanceKey,
    windowType: payload.window_type,
    title: definition.title,
    entity: payload.entity,
    params: payload.params,
    hidden: false,
    openSeq: previous ? previous.openSeq + 1 : 0,
    awaitingRender: !definition.headless,
  });
  const placement = computeWindowGeometry(definition, payload, saved);
  if (host.hasWindow(label)) {
    host.setTitle(label, definition.title);
    if (!definition.headless) {
      host.setResizable(label, definition.resizable);
      placePopup(label, placement, definition.maximized);
    }
    const context = toContext(label);
    if (context) emitTo(label, "window-context-updated", context);
  } else {
    host.createWindow(label, { url: appUrl(), placement, visible: false, title: definition.title, resizable: definition.resizable });
    if (definition.maximized) host.maximize(label);
  }
  syncSystemMenuState(false);
}

/** 常駐画面に続けて読み込む。Tips と汎用ポップアップは非表示で用意し、表示時の iframe 起動待ちを省く。 */
export function prewarmPopups(): void {
  ensureTipsWindow();
  for (let i = 0; i < 3 && state.hiddenLru.length < MAX_HIDDEN_WINDOWS; i++) {
    const label = `popup-${nextWindowId++}`;
    host.createWindow(label, { url: appUrl(), placement: centeredOnMonitor(800, 600), visible: false });
    state.hiddenLru.unshift(label);
  }
}

export function popupRendered(label: string, openSeq: number): void {
  const popup = state.openWindows.get(label);
  if (!popup?.awaitingRender || popup.hidden || popup.openSeq !== openSeq) return;
  popup.awaitingRender = false;
  host.show(label);
  reapplyUiCloak();
  host.focus(label);
}

function placePopup(label: string, placement: Placement, maximized: boolean): void {
  host.unmaximize(label);
  host.place(label, placement);
  if (maximized) host.maximize(label);
}

/**
 * 都市を切り替えたら同期・花火・描き直しの待機を解放する。UIは実行IDの失効を確認し、古い計算や結果表示へ進まない。
 */
export function cancelEpochPresentation(): void {
  const id = state.epochPresentationId;
  if (id !== null) {
    finishEpochPresentation(id);
    emit("epoch:ready", { id });
    emit("epoch:fireworks_done", { id });
    emit("epoch:redrawn", { id: null });
  }
}

/** エポックの結果を描き終えたら操作を返す(`unlock_epoch`)。演出(実績と日の出)は続く。 */
export function unlockEpoch(id: string): void {
  if (state.epochPresentationId !== id || state.epochUnlocked) return;
  state.epochUnlocked = true;
  if (state.graphicConnected) sendQuietly("", "epoch:unlocked", { id });
  emit("epoch:executing", { executing: false });
}

export function finishEpochPresentation(id: string): void {
  if (state.epochPresentationId !== id) return;
  state.epochPresentationId = null;
  const unlocked = state.epochUnlocked;
  state.epochUnlocked = false;
  const connected = state.graphicConnected;
  if (connected) {
    try {
      sendUiAction("", null, "epoch:executing", { executing: false });
    } catch (error) {
      console.error("epoch presentation finish:", error);
    }
  }
  if (!unlocked) emit("epoch:executing", { executing: false });
}

function sendQuietly(windowType: string, action: string, params: unknown): void {
  try {
    sendUiAction(windowType, null, action, params);
  } catch {
    // 閉じる処理は Unity へ送れなくても続ける(exe でも結果を見ない)。
  }
}

/** Synchronize whether the system menu (`save_load`) is visible to Unity (`sync_system_menu_state`). */
export function syncSystemMenuState(force = false): void {
  const open = [...state.openWindows.values()].some((window) => !window.hidden && window.windowType === "save_load");
  if (!force && state.systemMenuOpen === open) return;
  state.systemMenuOpen = open;
  sendQuietly("save_load", "system:menu_state", { open });
}

/** 編集系ウィンドウを閉じる・別オプションで開き直す前に Unity の編集状態と従属ウィンドウを片付ける(`cleanup_edit_window`)。 */
function cleanupEditWindow(windowType: string): void {
  if (!EDIT_MODE_WINDOW_TYPES.includes(windowType)) return;
  sendQuietly(windowType, "world:change_state", { state: "STATE_NORMAL" });
  if (windowType === "path_build") {
    sendQuietly(windowType, "view:set_grid", { mode: "off" });
    sendQuietly(windowType, "world:clear_highlights", { source: "path_build" });
    closeWindowsByType("path_shape_editor");
  }
  if (windowType === "building_construction") {
    sendQuietly(windowType, "world:clear_highlights", { source: "building_construction" });
    closeWindowsByType("building_footprint_editor");
  }
}

/**
 * ポップアップを閉じる(`close_window_by_label`)。破棄せず非表示にして再利用を待たせ、上限を超えた古いものから破棄する。
 * 閉じても React はアンマウントされないので、Unity の編集状態などの後始末はここで送る。
 */
export function closeWindowByLabel(label: string): void {
  const window = state.openWindows.get(label);
  if (!window || window.hidden) return;
  const windowType = window.windowType;
  const entityId = window.entity?.id && /^-?\d+$/.test(window.entity.id) ? Number(window.entity.id) : null;

  if (EDIT_MODE_WINDOW_TYPES.includes(windowType)) {
    cleanupEditWindow(windowType);
  } else if (windowType === "display_options") {
    sendQuietly(windowType, "view:restore_preset", { preset: "display_colors" });
  } else if (windowType === "agent_detail") {
    sendQuietly(windowType, "edit_connector:hide", {});
  } else if (windowType === "parcel_detail") {
    sendQuietly(windowType, "parcel:hide_front_path", {});
    sendQuietly(windowType, "edit_parcel:update_preview", { mode: "merge", preview_polygons: [], original_polygon: null });
    sendQuietly(windowType, "view:restore_preset", { preset: "parcel_detail" });
  } else if (windowType === "road_detail") {
    const params = entityId !== null ? { road_id: entityId } : {};
    sendQuietly(windowType, "world:clear_road_focus", params);
    sendQuietly(windowType, "edit_road:cancel", params);
    emitTo(label, "road:panel_closing", {});
  } else if (windowType === "path_detail") {
    sendQuietly(windowType, "world:clear_highlights", { source: "path_detail" });
    sendQuietly(windowType, "edit_path:cancel_topology_edit", {});
  } else if (windowType === "path_rebuild") {
    sendQuietly(windowType, "path_rebuild:clear_preview", {});
    sendQuietly(windowType, "world:clear_highlights", { source: "path_rebuild" });
  } else if (windowType === "asset_manager") {
    sendQuietly(windowType, "asset_manager:preview_close", {});
  } else if (windowType === "aerial_capture") {
    sendQuietly(windowType, "aerial:cancel", {});
  } else if (windowType === "vehicle_detail") {
    sendQuietly(windowType, "vehicle:close", {});
  } else if (windowType === "station_signs") {
    sendQuietly(windowType, "station:close", {});
  } else if (windowType === "mayor_office_letter") {
    sendQuietly(windowType, "interior:exit", { kind: "mayor_office" });
    emit("mayor-office:closing", {});
  }

  const toDestroy: string[] = [];
  while (state.hiddenLru.length >= MAX_HIDDEN_WINDOWS) {
    const old = state.hiddenLru.shift();
    if (old !== undefined) toDestroy.push(old);
  }
  state.hiddenLru.push(label);
  window.hidden = true;
  if (window.awaitingRender) {
    window.awaitingRender = false;
    emitTo(label, "window-context-updated", { cancelled: true, open_seq: window.openSeq });
  }
  for (const old of toDestroy) {
    state.openWindows.delete(old);
    host.destroy(old);
  }

  host.hide(label);
  if (windowType === "confirm_dialog" && state.graphicConnected) {
    // 確認モーダルははい・いいえ・閉じるのいずれで閉じても Unity へフォーカスを戻す。
    sendQuietly("", "system:focus", {});
  }
  syncSystemMenuState(false);
  emitTo("tutorial", "tutorial:window_visibility", { label, window: windowType, entity: entityId, visible: false });
  // 閉じるのを待つ呼び出し元へ。閉じるボタンだけでなく、一括で閉じた場合も届く。
  emit("popup-closed", { window_type: windowType });
  emitTo("hintbar", "hintbar:set-text", { owner: label, text: "" });
  emitTo("cockpit", "window:editing", { owner: label, editing: false });
  startPostIntroGuidesIfDue();
}

export function closeWindowsByType(windowType: string): void {
  const labels = [...state.openWindows.values()].filter((window) => !window.hidden && window.windowType === windowType).map((window) => window.label);
  for (const label of labels) closeWindowByLabel(label);
}

function applyMutexRules(windowType: string): void {
  if (EDIT_MODE_WINDOW_TYPES.includes(windowType)) emit("hud:mode_changed", { mode: null });
  const blocked = state.mutexGroups[windowType] ?? [];
  if (blocked.length === 0) return;
  const labels = [...state.openWindows.values()].filter((window) => blocked.includes(window.windowType)).map((window) => window.label);
  for (const label of labels) closeWindowByLabel(label);
}

function makeInstanceKey(windowType: string, entity: EntityRef | null): string {
  return entity?.id ? `${windowType}:${entity.id}` : windowType;
}

/** 破棄したポップアップを管理から外す(`on_window_destroyed`)。ポップアップ以外の常駐・専用ウィンドウは管理の対象外。 */
export function onWindowDestroyed(label: string): void {
  if (!label.startsWith("popup-")) return;
  state.openWindows.delete(label);
  state.hiddenLru = state.hiddenLru.filter((hidden) => hidden !== label);
  syncSystemMenuState(false);
  emit("popup-count-changed", {});
}

export function closeAllPopupWindows(preferLast?: string): void {
  const labels = [...state.openWindows.keys()];
  if (preferLast) {
    const index = labels.indexOf(preferLast);
    if (index >= 0) {
      labels.splice(index, 1);
      labels.push(preferLast);
    }
  }
  for (const label of labels) closeWindowByLabel(label);
}

/** セッション開始が失敗したとき、直前に隠した呼び出し元ポップアップを戻してエラー表示を見せる。 */
export function reopenHiddenPopup(label: string): void {
  const window = state.openWindows.get(label);
  if (!window || !window.hidden) return;
  window.hidden = false;
  state.hiddenLru = state.hiddenLru.filter((hidden) => hidden !== label);
  reapplyUiCloak();
  host.show(label);
  host.focus(label);
  syncSystemMenuState(false);
  const entityId = window.entity?.id ? Number.parseInt(window.entity.id, 10) : null;
  emitTo("tutorial", "tutorial:window_visibility", {
    label,
    window: window.windowType,
    entity: Number.isNaN(entityId) ? null : entityId,
    visible: true,
  });
}

/** プレイ中の室内訪問に入ったとき、ヘッドレス制御以外の表示中ポップアップを閉じる(`close_non_headless_popup_windows`)。 */
export function closeNonHeadlessPopupWindows(): void {
  const labels = [...state.openWindows.values()]
    .filter((window) => !window.hidden && !state.registry[window.windowType]?.headless)
    .map((window) => window.label);
  for (const label of labels) closeWindowByLabel(label);
}

export function getConnectionStatus() {
  return {
    api_base_url: state.apiBaseUrl,
    backend_connected: state.backendHealth.connected,
    open_window_count: [...state.openWindows.values()].filter((window) => !window.hidden).length,
    epoch_executing: state.epochPresentationId !== null && !state.epochUnlocked,
  };
}

/** パラメータ設定ウィンドウを開く。editMode はシナリオ制作モード中の再編集(完了しても game:start を送らない)。 */
export function openParameterSetupWindow(editMode: boolean): void {
  state.parameterSetupEditMode = editMode;
  if (host.hasWindow("parameter-setup")) {
    host.focus("parameter-setup");
    return;
  }
  host.createWindow("parameter-setup", {
    url: appUrl(),
    placement: centeredOnMonitor(PARAMETER_SETUP_WIDTH, PARAMETER_SETUP_HEIGHT),
    visible: true,
    title: "ゲームパラメータ設定",
  });
}

export function closeParameterSetupWindow(): void {
  host.destroy("parameter-setup");
}

function ensureTipsWindow(): void {
  if (host.hasWindow("tips")) return;
  host.createWindow("tips", {
    url: appUrl(""),
    placement: centeredOnMonitor(TIPS_WIDTH, TIPS_HEIGHT),
    visible: false,
    title: "Tips",
  });
}

/** 初期ロードの Tips のウィンドウ。開始ボタンを待つ。常駐させて非表示から再利用する。 */
export function openTipsWindow(): void {
  state.tipsVisible = true;
  state.tipsShowSeq += 1;
  ensureTipsWindow();
  host.place("tips", centeredOnMonitor(TIPS_WIDTH, TIPS_HEIGHT));
  emitTo("tips", "tips:state", { visible: true, showSeq: state.tipsShowSeq, ready: state.graphicLoadReady });
  host.show("tips");
  reapplyUiCloak();
}

export function closeTipsWindow(): void {
  state.tipsVisible = false;
  if (!host.hasWindow("tips")) return;
  emitTo("tips", "tips:state", { visible: false, showSeq: state.tipsShowSeq, ready: false });
  host.hide("tips");
}

/** 通知を待ち行列に積み、表示中でなければ表示を始める(`enqueue_notification`)。 */
export function enqueueNotification(payload: NotificationPayload): void {
  state.notificationQueue.push(payload);
  if (!state.notificationShowing) setTimeout(processNotificationQueue, 50);
}

function processNotificationQueue(): void {
  if (state.notificationShowing) return;
  const payload = state.notificationQueue.shift();
  if (!payload) return;
  state.notificationShowing = true;
  state.notificationGeneration += 1;
  const generation = state.notificationGeneration;
  if (!host.hasWindow("notification")) {
    host.createWindow("notification", {
      url: appUrl(),
      placement: notificationPlacement(NOTIFICATION_MAX_HEIGHT),
      visible: false,
      title: "Notification",
    });
  }
  // 最大高さの透明な領域を見せないよう、表示は本文を実測したリサイズの後に行う。
  emit("notification-show", payload);
  setTimeout(() => dismissNotificationGeneration(generation), payload.duration_ms ?? 5000);
}

export function dismissNotification(): void {
  dismissNotificationGeneration(null);
}

function dismissNotificationGeneration(generation: number | null): void {
  if ((generation !== null && generation !== state.notificationGeneration) || !state.notificationShowing) return;
  state.notificationShowing = false;
  state.notificationGeneration += 1;
  host.hide("notification");
  if (state.notificationQueue.length > 0) setTimeout(processNotificationQueue, 300);
}

export function resizeNotificationWindow(height: number): void {
  if (!state.notificationShowing || !host.hasWindow("notification")) return;
  host.place("notification", notificationPlacement(clamp(height, NOTIFICATION_MIN_HEIGHT, NOTIFICATION_MAX_HEIGHT)));
  host.show("notification");
}

/** 記憶した位置・サイズを捨て、開いているポップアップを初期配置へ戻す(`reset_window_geometries`)。 */
export function resetWindowGeometries(): void {
  state.savedGeometries.clear();
  for (const window of state.openWindows.values()) {
    const definition = state.registry[window.windowType];
    if (!definition || !host.hasWindow(window.label)) continue;
    if (definition.headless || (window.hidden && definition.maximized)) continue;
    const payload: OpenWindowPayload = { window_type: window.windowType, entity: null, params: null };
    placePopup(window.label, computeWindowGeometry(definition, payload, null), definition.maximized);
  }
}

/** ヒントバーは設定で非表示にしているときとチュートリアル中は出さない(`show_hintbar_if_enabled`)。 */
export function showHintbarIfEnabled(): void {
  if (loadSettings().hintbar_visible && state.tutorialId === null) host.show("hintbar");
  else host.hide("hintbar");
}

function clamp(value: number, min: number, max: number): number {
  return Math.min(Math.max(value, min), max);
}
