import { build } from "esbuild";
import { resolve } from "node:path";
import { pathToFileURL } from "node:url";
import { Window } from "happy-dom";

const window = new Window();
Object.assign(globalThis, {
  window,
  document: window.document,
  HTMLElement: window.HTMLElement,
  HTMLInputElement: window.HTMLInputElement,
  IS_REACT_ACT_ENVIRONMENT: true,
  testImageGlob: () => ({}),
});

const output = resolve("node_modules/.cache/city-map-window-tests.mjs");
const mock = resolve("tools/city-map-window/mock-runtime.ts");

await build({
  entryPoints: ["tools/city-map-window/tests.tsx"],
  outfile: output,
  bundle: true,
  platform: "node",
  format: "esm",
  packages: "external",
  define: {
    "import.meta.glob": "globalThis.testImageGlob",
    "import.meta.env.DEV": "false",
    "import.meta.env.PROD": "false",
  },
  loader: { ".css": "empty", ".png": "empty", ".svg": "empty", ".opus": "empty", ".mp3": "empty" },
  plugins: [
    {
      name: "mock-map-deps",
      setup(b) {
        b.onResolve({ filter: /contexts\/MasterDataContext$/ }, () => ({
          path: resolve("tools/path-rebuild/mock-master.ts"),
        }));
        b.onResolve({ filter: /^\.\/CityMapCanvas$/ }, (args) => {
          if (args.importer.replace(/\\/g, "/").includes("/tools/city-map-window/")) return null;
          return { path: resolve("tools/city-map-window/mock-map.tsx") };
        });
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
