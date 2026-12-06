/**
 * グラフィック(Unity)の起動とアプリの終了。exe の `src-tauri/src/process.rs` に当たる。
 * exe は Unity を子プロセスとして起動するが、ブラウザ版は同じページの canvas に Unity の Web ビルドを読み込む。
 */
import { startWithoutOpening } from "./opening";
import { getGraphicBaseUrl } from "./config";
import * as host from "./host";
import { sendUiAction } from "./ipc";
import { hasNativeHost, nativeExitApp, nativeLogError, nativeLogInfo } from "./nativeHost";
import { state } from "./state";

/** Unity の Web ビルドが書き出す読み込み用のファイル名(`unity/Assets/Editor/WebBuild.cs`)。 */
interface GraphicBuildManifest {
  loader: string;
  data: string;
  framework: string;
  code: string;
  companyName: string;
  productName: string;
  productVersion: string;
}

interface UnityInstance {
  Quit(): Promise<void>;
}

declare global {
  interface Window {
    createUnityInstance?: (canvas: HTMLCanvasElement, config: Record<string, unknown>) => Promise<UnityInstance>;
  }
}

let unityInstance: UnityInstance | null = null;
let resolveGraphicLoaded: () => void = () => {};

/** グラフィックの読み込みが終わった(失敗・ビルドが無い場合も含む)。exe で Unity のプロセスが起動し終えたことに当たる。 */
export const graphicLoaded = new Promise<void>((resolve) => {
  resolveGraphicLoaded = resolve;
});

/** Unity の代わりのグラフィック(開発用の地図ページの地図)が、読み込みの終わりを知らせる。 */
export function markGraphicLoaded(): void {
  resolveGraphicLoaded();
}

export async function startGraphic(canvas: HTMLCanvasElement): Promise<void> {
  const baseUrl = getGraphicBaseUrl();
  try {
    nativeLogInfo(`[graphic] loading build.json from ${baseUrl}`);
    const response = await fetch(`${baseUrl}build.json`, { cache: "no-store" });
    if (!response.ok) {
      const msg = `[graphic] Unity の Web ビルドがありません(${baseUrl}build.json)。描画なしで続けます`;
      console.warn(msg);
      nativeLogError(msg);
      return;
    }
    const manifest = (await response.json()) as GraphicBuildManifest;
    await loadScript(baseUrl + manifest.loader);
    if (!window.createUnityInstance) throw new Error("createUnityInstance が見つかりません");
    unityInstance = await window.createUnityInstance(canvas, {
      arguments: ["--api-base-url", `${state.apiBaseUrl}/api/v1`],
      dataUrl: baseUrl + manifest.data,
      frameworkUrl: baseUrl + manifest.framework,
      codeUrl: baseUrl + manifest.code,
      streamingAssetsUrl: `${baseUrl}StreamingAssets`,
      companyName: manifest.companyName,
      productName: manifest.productName,
      productVersion: manifest.productVersion,
      showBanner: (message: string, type: string) => {
        const text = `[graphic] ${message}`;
        (type === "error" ? console.error : console.warn)(text);
        if (type === "error") nativeLogError(text);
        else nativeLogInfo(text);
      },
    });
    nativeLogInfo("[graphic] createUnityInstance resolved");
  } catch (error) {
    console.error("[graphic] Unity を起動できません", error);
    nativeLogError(`[graphic] Unity を起動できません: ${String(error)}`);
  } finally {
    if (!unityInstance) startWithoutOpening();
    resolveGraphicLoaded();
  }
}

function loadScript(src: string): Promise<void> {
  return new Promise((resolve, reject) => {
    const script = document.createElement("script");
    script.src = src;
    script.onload = () => resolve();
    script.onerror = () => reject(new Error(`${src} を読み込めません`));
    document.body.appendChild(script);
  });
}

/**
 * アプリ全体の終了(`request_app_exit`)。発生源によらずここに合流する。
 * Tauri 内蔵版では Unity を停止したうえで Rust 側へ終了を委譲し、同梱コアの保存・終了まで待つ。
 * ブラウザ単体ではページを閉じられないため、画面を消して Unity を止めたところで終える。
 */
export function requestAppExit(playerConfirmed = false): void {
  if (state.exiting) return;
  state.exiting = true;
  state.shutdown = true;
  host.hideAll();
  try {
    sendUiAction("", null, "system:shutdown", {});
  } catch {
    // Unity がいなくても終了は続ける。
  }
  const instance = unityInstance;
  unityInstance = null;
  if (hasNativeHost()) {
    const shutdownUnity = async () => {
      if (!instance) return;
      await new Promise((resolve) => setTimeout(resolve, 100));
      await Promise.race([
        instance.Quit().catch(() => {}),
        new Promise((resolve) => setTimeout(resolve, 2000)),
      ]);
    };
    void shutdownUnity().finally(() => {
      void nativeExitApp(playerConfirmed).catch((error) => console.error("[process] 終了に失敗しました", error));
    });
    return;
  }
  // exe が Unity の終了を待ってから止めるのと同じく、system:shutdown を処理する猶予を置いてから止める。
  if (instance) setTimeout(() => void instance.Quit().catch(() => {}), 2000);
}
