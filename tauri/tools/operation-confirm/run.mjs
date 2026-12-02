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
});
const output = resolve("node_modules/.cache/operation-confirm-tests.mjs");
const mock = resolve("tools/operation-confirm/mock-runtime.ts");
await build({
  entryPoints: ["tools/operation-confirm/tests.tsx"],
  outfile: output,
  bundle: true,
  platform: "node",
  format: "esm",
  packages: "external",
  loader: { ".css": "empty", ".png": "empty", ".svg": "empty" },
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
    "react-i18next": mock,
  },
});
await import(pathToFileURL(output).href);
