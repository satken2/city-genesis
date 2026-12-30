import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import vm from "node:vm";
import { Window } from "happy-dom";
import React, { act } from "react";
import { createRoot } from "react-dom/client";
import * as jsx from "react/jsx-runtime";
import ts from "typescript";

const window = new Window();
Object.assign(globalThis, { window, document: window.document, IS_REACT_ACT_ENVIRONMENT: true });
const requests = [];
const imports = {
  react: React,
  "react/jsx-runtime": jsx,
  "react-i18next": { useTranslation: () => ({ t: key => key, i18n: { language: "ja" } }) },
  "../../contexts/MasterDataContext": { useMasterData: () => null },
  "../../utils/api": {
    buildApiUrl: (_, path) => path,
    fetchApi: (path, init) => new Promise((resolve, reject) => {
      requests.push({ path, body: JSON.parse(init.body), resolve, reject });
    }),
  },
  "../../utils/locale": { resolveIntlLocale: () => "ja" },
  "../../utils/money": { formatExactAmount: String },
  "../../utils/errors": { errorInfo: err => err, describeError: err => err.code },
  "./developmentMapOverlay": {},
};
const source = new URL("../src/components/development/useAutoGrowthWorkflow.tsx", import.meta.url);
const { outputText } = ts.transpileModule(readFileSync(source, "utf8"), {
  compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS, jsx: ts.JsxEmit.ReactJSX },
});
const hooks = {};
vm.runInNewContext(outputText, { exports: hooks, require: name => imports[name] });
const root = createRoot(document.createElement("div"));
let growth;
function TestWindow({ strokes }) {
  growth = hooks.useAutoGrowthWorkflow({ apiBaseUrl: "", strokes, clearArea() {}, reload: async () => {} });
  return growth.settings;
}
const paint = strokes => act(async () => root.render(React.createElement(TestWindow, { strokes })));
const click = () => act(async () => { void growth.preview(); });
const respond = (request, id) => act(async () => {
  request.resolve({ preview_id: id, roads: [{}], parcels: [], estimated_cost: 0, rejected: {} });
});

await paint([]);
assert.equal(growth.canPreview, false);
await click();
assert.equal(requests.length, 0);
const stroke = { radius: 50, points: [{ x: 40, z: 80 }] };
await paint([stroke]);

// Clicks while the first request is in flight must extend its result with a single follow-up.
for (let i = 0; i < 4; i++) await click();
assert.equal(requests.length, 1);
assert.equal(requests[0].body.blocks, 1);
await respond(requests[0], "first");
assert.equal(requests.length, 2);
assert.equal(requests[1].body.preview_id, "first");
assert.equal(requests[1].body.blocks, 4);
assert.equal(growth.canCreate, false);
await respond(requests[1], "second");
assert.equal(growth.canCreate, true);

// An unchanged preview can still be confirmed at its original size.
await click();
assert.equal(requests[2].body.blocks, 5);
await respond(requests[2], "second");
assert.equal(growth.canPreview, false);
assert.equal(growth.canCreate, true);
await act(async () => { void growth.create(); });
assert.equal(requests[3].path, "/api/v1/city-development/auto-growth");
assert.equal(requests[3].body.preview_id, "second");
assert.equal(requests[3].body.blocks, 4);
await act(async () => requests[3].resolve({ path_ids: [1], rejected: {} }));

await click();
await respond(requests[4], "third");
await paint([stroke, { ...stroke, radius: 100 }]);
assert.equal(growth.canCreate, false);
await click();
assert.equal(requests[5].body.preview_id, undefined);
assert.equal(requests[5].body.blocks, 1);
await respond(requests[5], "fourth");
await click();
await act(async () => requests[6].reject({ code: "CONFLICT" }));
assert.equal(growth.canCreate, false);
assert.equal(growth.canPreview, true);
await act(async () => root.unmount());
await window.close();
console.log("PASS: incremental growth preview, confirmation and reset");
