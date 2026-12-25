import assert from "node:assert/strict";
import { readFile } from "node:fs/promises";
import vm from "node:vm";
import ts from "typescript";

// 新しい道路・建物は、コアへ要求を送る前に3Dへ知らせて描かせ、応答(拒否も)が来たら同じIDで知らせる(utils/placements)。
const source = await readFile(new URL("../src/utils/placements.ts", import.meta.url), "utf8");
const code = ts.transpileModule(source, {
  compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.CommonJS },
}).outputText;

for (const scenario of ["created", "refused", "graphic-unavailable"]) {
  const calls = [], exports = {};
  let next = 0, answer;
  const fail = async () => { throw new Error("IPC unavailable"); };
  vm.runInNewContext(code, {
    exports, console: { error: () => {} }, crypto: { randomUUID: () => `placement-${++next}` },
    require: () => ({
      sendPlacementSent: async (id, paths) => {
        calls.push(["sent", id, paths]);
        if (scenario === "graphic-unavailable") await fail();
      },
      sendPlacementAnswered: async (id, placed) => {
        calls.push(["answered", id, placed]);
        if (scenario === "graphic-unavailable") await fail();
      },
    }),
  });
  const paths = [{ path_variant: 212 }];
  const { registered } = await exports.place(paths, () => {
    calls.push(["register"]);
    return new Promise((resolve, reject) => { answer = scenario === "refused" ? () => reject(new Error("refused")) : () => resolve({ pathIds: [7] }); });
  });
  assert.deepEqual(calls, [["sent", "placement-1", paths], ["register"]], "応答を待たずに戻る");
  answer();
  if (scenario === "refused") await assert.rejects(registered, /refused/);
  else assert.deepEqual(await registered, { pathIds: [7] });
  assert.equal(JSON.stringify(calls.at(-1)), JSON.stringify(["answered", "placement-1", scenario === "refused" ? {} : { pathIds: [7] }]));
}
console.log("PASS: placements are shown before the core answers and settled with the same ID");
