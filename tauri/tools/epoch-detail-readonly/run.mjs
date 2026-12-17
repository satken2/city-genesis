import { build } from "esbuild";
import { resolve } from "node:path";
import { pathToFileURL } from "node:url";
import { Window } from "happy-dom";

const window = new Window();
Object.assign(globalThis, {
  window,
  document: window.document,
  HTMLElement: window.HTMLElement,
  SVGElement: window.SVGElement,
  IS_REACT_ACT_ENVIRONMENT: true,
  ResizeObserver: class { observe() {} unobserve() {} disconnect() {} },
  Audio: class { play() { return Promise.resolve(); } pause() {} },
  __emptyGlob: () => ({}),
});

const output = resolve("node_modules/.cache/epoch-detail-readonly-tests.mjs");
const mock = resolve("tools/epoch-detail-readonly/mock-runtime.ts");
await build({
  entryPoints: ["tools/epoch-detail-readonly/tests.tsx"],
  outfile: output,
  bundle: true,
  platform: "node",
  format: "esm",
  packages: "external",
  define: { "import.meta.glob": "__emptyGlob" },
  loader: { ".css": "empty", ".png": "empty", ".svg": "empty", ".mp3": "empty", ".opus": "empty" },
  plugins: [
    {
      name: "mock-master",
      setup(b) {
        b.onResolve({ filter: /contexts\/MasterDataContext$/ }, () => ({
          path: resolve("tools/path-rebuild/mock-master.ts"),
        }));
      },
    },
  ],
  alias: {
    "@tauri-apps/api/core": mock,
    "@tauri-apps/api/event": mock,
    "@tauri-apps/api/window": mock,
    "react-i18next": mock,
  },
});
await import(pathToFileURL(output).href);
