import { build } from "esbuild";
import { resolve } from "node:path";
import { pathToFileURL } from "node:url";

Object.assign(globalThis, {
  testImageGlob: () => ({}),
});

const output = resolve("node_modules/.cache/facility-info-tests.mjs");
await build({
  entryPoints: ["tools/facility-info/tests.tsx"],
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
});
await import(pathToFileURL(output).href);
