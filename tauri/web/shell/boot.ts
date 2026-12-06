/**
 * Web シェルの起動。exe で Rust(`src-tauri`)が受け持つアプリの制御を始める。
 * ページの入口(PC 向けの `main.ts`・開発用の地図ページの `debug-map/main.ts`)が、常駐ウィンドウの作り方と
 * グラフィック(全面に置く都市の表示)を渡す。
 */
import { SHELL_GLOBAL, type InvokeReply, type ListenTarget, type PopupMenuRequest, type ShellApi, type WindowOp } from "../shared/shellApi";
import { errorInfo, type ErrorInfo } from "../../src/utils/errors";
import { runCommand } from "./commands";
import { CORE_API_URL, setGraphicBaseUrl } from "./config";
import { addListener, emit, removeListener, removeListenersOf } from "./events";
import * as host from "./host";
import { installGraphicBridge, makeEnvelope, sendToParent } from "./ipc";
import {
  hasNativeHost,
  initNativeHost,
  nativeInvoke,
  nativeLogError,
  nativeMinimizeWindow,
  nativeOpenDialog,
  nativeOpenUrl,
  nativeSaveDialog,
} from "./nativeHost";
import { startSessionPolling } from "./session";
import { closePopupMenu, showPopupMenu } from "./popupMenu";
import { installNativeSettings, loadSettings } from "./settings";
import { state } from "./state";
import { definition } from "./version";
import { onWindowDestroyed, recordWindowGeometry, relayoutForViewport } from "./windows";

function errorValue(error: unknown): ErrorInfo {
  const info = errorInfo(error);
  if (info.code === "UNKNOWN_ERROR") console.error("Web command failed", error);
  return info;
}

async function reply(run: () => unknown): Promise<string> {
  // Tauri の IPC と同じく、呼び出した側の処理が終わってから実行する。
  await Promise.resolve();
  try {
    const value = await run();
    return JSON.stringify({ ok: true, value: value ?? null } satisfies InvokeReply);
  } catch (error) {
    return JSON.stringify({ ok: false, error: errorValue(error) } satisfies InvokeReply);
  }
}

function windowOperation(label: string, op: WindowOp, args: Record<string, unknown>): unknown {
  switch (op) {
    case "show":
      return host.show(label);
    case "hide":
      return host.hide(label);
    case "isVisible":
      return host.isVisible(label);
    case "setSize":
      return host.setSize(label, Number(args.width), Number(args.height));
    case "minimize":
      return hasNativeHost() ? nativeMinimizeWindow() : Promise.reject("ブラウザ版ではウィンドウを最小化できません");
    case "moveBy":
      return host.moveBy(label, Number(args.dx), Number(args.dy));
    case "moveEnd":
      return host.moveEnd(label);
    case "activate":
      return host.raise(label);
  }
}

const shellApi: ShellApi = {
  invoke: (label, command, argsJson) => reply(() => runCommand(label, command, JSON.parse(argsJson) as Record<string, unknown>)),
  listen: (label, event, targetJson, handler) => addListener(label, event, JSON.parse(targetJson) as ListenTarget, handler),
  unlisten: (id) => removeListener(id),
  emit: (event, payloadJson) => emit(event, JSON.parse(payloadJson)),
  windowOp: (label, op, argsJson) => reply(() => windowOperation(label, op, JSON.parse(argsJson) as Record<string, unknown>)),
  popupMenu: (label, requestJson, onSelect, onClose) => reply(() => {
    const rect = host.rect(label);
    if (!rect || !host.isVisible(label)) throw new Error("メニューの呼び出し元が表示されていません");
    const request = JSON.parse(requestJson) as PopupMenuRequest;
    showPopupMenu(label, { ...request, at: { x: rect.x + request.at.x, y: rect.y + request.at.y } }, onSelect, onClose);
  }),
  closeMenu: closePopupMenu,
  dialogOpen: (optionsJson) =>
    reply(() => {
      if (!hasNativeHost()) throw new Error("ファイルダイアログはブラウザ版では使えません");
      return nativeOpenDialog(JSON.parse(optionsJson));
    }),
  dialogSave: (optionsJson) =>
    reply(() => {
      if (!hasNativeHost()) throw new Error("ファイルダイアログはブラウザ版では使えません");
      return nativeSaveDialog(JSON.parse(optionsJson));
    }),
  openUrl: (url, openWith) =>
    reply(() => {
      if (hasNativeHost()) return nativeOpenUrl(url, openWith);
      window.open(url, "_blank", "noopener,noreferrer");
      return null;
    }),
};

export async function bootShell(options: { createWindows: () => void; startGraphic: () => Promise<void> }): Promise<void> {
  if (hasNativeHost()) {
    // Unity の Debug.LogError・例外・WebGPU エラーは console.error へ出るため、Tauri ログにも残す。
    const originalError = console.error.bind(console);
    let forwarding = false;
    console.error = (...args: unknown[]) => {
      originalError(...args);
      if (forwarding) return;
      forwarding = true;
      try {
        const text = args
          .map((arg) => (arg instanceof Error ? `${arg.message}${arg.stack ? `\n${arg.stack}` : ""}` : String(arg)))
          .join(" ")
          .slice(0, 2000);
        nativeLogError(`[console.error] ${text}`);
      } finally {
        forwarding = false;
      }
    };
    window.addEventListener("error", (event) => {
      nativeLogError(`[web-shell] ${event.message} (${event.filename}:${event.lineno}:${event.colno})`);
    });
    window.addEventListener("unhandledrejection", (event) => {
      nativeLogError(`[web-shell] unhandledrejection: ${String(event.reason)}`);
    });
  }
  const native = await initNativeHost();
  if (native) {
    state.apiBaseUrl = native.apiBaseUrl.replace(/\/+$/, "");
    setGraphicBaseUrl(native.graphicBaseUrl);
    installNativeSettings(native.settings, (next) => {
      void nativeInvoke("save_app_settings", { settings: next }).catch((error) => console.error("設定を保存できません", error));
    });
  } else if (!CORE_API_URL) {
    console.error("[web] コアの URL(VITE_CORE_API_URL)が設定されていません");
  }

  (window as unknown as Record<string, ShellApi>)[SHELL_GLOBAL] = shellApi;
  host.initHost(document.getElementById("windows") as HTMLElement, {
    destroyed: (label) => {
      removeListenersOf(label);
      onWindowDestroyed(label);
    },
    geometryChanged: (label, moved) => recordWindowGeometry(label, moved),
  });

  // exe は IPC を開いた直後に system:ready を送り、Unity が受信を始めるまで共有メモリに溜める。
  installGraphicBridge();
  sendToParent(makeEnvelope("tauri", "parent", "system:ready", definition()));

  const settings = loadSettings();
  state.multiDisplay = settings.multi_display;
  state.popupMonitorIndex = settings.popup_monitor_index;
  options.createWindows();
  window.addEventListener("resize", relayoutForViewport);

  void options.startGraphic();
  void startSessionPolling();
}
