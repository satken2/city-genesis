import { build } from "esbuild";
import { resolve } from "node:path";
import { pathToFileURL } from "node:url";
import { Window } from "happy-dom";

const window = new Window();
Object.assign(globalThis, {
  window,
  document: window.document,
  HTMLElement: window.HTMLElement,
  IS_REACT_ACT_ENVIRONMENT: true,
  testImageGlob: () => ({}),
});
const output = resolve("node_modules/.cache/city-hall-relocate-tests.mjs");
const mock = resolve("tools/city-hall-relocate/mock-runtime.ts");
await build({
  entryPoints: ["tools/city-hall-relocate/tests.tsx"],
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
