const configuredCoreUrl: string = import.meta.env.VITE_CORE_API_URL ?? "";

/**
 * ブラウザ版が接続するコアの URL。値は `web/.env` の VITE_CORE_API_URL(手元だけの変更は `web/.env.local`)。
 * 相対 URL はページの場所から解決する(コアがページを配る版は、ページの場所でコアの URL が決まるため)。
 */
export const CORE_API_URL: string = (configuredCoreUrl ? new URL(configuredCoreUrl, location.href).href : "").replace(/\/+$/, "");

/** Rust の開発ビルド(`cfg!(all(debug_assertions, dev))`)に当たる。開発サーバーで動かしているときだけ真。 */
export const DEVELOPMENT: boolean = import.meta.env.DEV;

/** 各ウィンドウの iframe が読むページ。exe の各 WebView の `index.html` に当たる。 */
export const APP_PAGE = "app.html";

/** Unity の Web ビルドの置き場。既定はページからの相対(`unity/`)で、Tauri 内蔵版は起動時にカスタムプロトコル URL へ差し替える。 */
export const GRAPHIC_BUILD_URL = "unity/";

let graphicBaseUrl = GRAPHIC_BUILD_URL;

export function getGraphicBaseUrl(): string {
  return graphicBaseUrl;
}

export function setGraphicBaseUrl(url: string): void {
  graphicBaseUrl = url.endsWith("/") ? url : `${url}/`;
}
