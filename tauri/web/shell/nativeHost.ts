/**
 * Tauri 単一ウィンドウ(feature: web-shell)内で動いているときのネイティブ機能への単一窓口。
 * 通常のブラウザ単体実行では `window.__TAURI__` が無いため何もせず、Web シェルは従来のブラウザ版として動く。
 * 将来デスクトップの外殻(WebView/ランタイム)を差し替えても影響がここだけに収まるよう境界を薄く保つ。
 */

interface GlobalTauri {
  core: {
    invoke<T = unknown>(command: string, args?: Record<string, unknown>): Promise<T>;
  };
  window?: {
    getCurrentWindow(): {
      minimize(): Promise<void>;
    };
  };
}

export interface NativeBootstrap {
  apiBaseUrl: string;
  graphicBaseUrl: string;
  settings: unknown;
}

function tauriApi(): GlobalTauri | null {
  if (typeof window === "undefined") return null;
  const candidate = (window as unknown as { __TAURI__?: GlobalTauri }).__TAURI__;
  return candidate && typeof candidate.core?.invoke === "function" ? candidate : null;
}

export function hasNativeHost(): boolean {
  return tauriApi() !== null;
}

export async function nativeInvoke<T = unknown>(command: string, args?: Record<string, unknown>): Promise<T> {
  const api = tauriApi();
  if (!api) throw new Error("Tauri ホストが利用できません");
  return await api.core.invoke<T>(command, args);
}

/** Rust 側が同梱コアの起動準備を終えるのを待ち、接続先 URL と永続化済み設定を受け取る。 */
export async function initNativeHost(): Promise<NativeBootstrap | null> {
  if (!hasNativeHost()) return null;
  return await nativeInvoke<NativeBootstrap>("wait_web_shell_bootstrap");
}

export async function nativeMinimizeWindow(): Promise<void> {
  const api = tauriApi();
  if (!api?.window?.getCurrentWindow) throw "ブラウザ版ではウィンドウを最小化できません";
  await api.window.getCurrentWindow().minimize();
}

export async function nativeOpenDialog(options?: unknown): Promise<unknown> {
  return await nativeInvoke("plugin:dialog|open", { options: options ?? {} });
}

export async function nativeSaveDialog(options?: unknown): Promise<unknown> {
  return await nativeInvoke("plugin:dialog|save", { options: options ?? {} });
}

export async function nativeOpenUrl(url: string, openWith?: string): Promise<void> {
  await nativeInvoke("plugin:opener|open_url", { url, with: openWith });
}

export async function nativeExitApp(playerConfirmed: boolean): Promise<void> {
  await nativeInvoke("exit_web_shell", { playerConfirmed });
}

export function nativeLogInfo(message: string): void {
  if (hasNativeHost()) void nativeInvoke("log_frontend_info", { message }).catch(() => {});
}

export function nativeLogError(message: string): void {
  if (hasNativeHost()) void nativeInvoke("log_frontend_error", { message }).catch(() => {});
}
