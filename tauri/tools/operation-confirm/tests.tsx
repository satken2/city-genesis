import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import i18n from "i18next";
import { act } from "react";
import { createRoot } from "react-dom/client";
import { PublicFacilityPanel } from "../../src/components/agent/PublicFacilityPanel";
import { AgentOperationPanel } from "../../src/components/agent/AgentOperationPanel";
import { PathOperationPanel } from "../../src/components/path/PathOperationPanel";
import {
  PATH_STREET,
  STATUS_ACTIVE,
  STATUS_COLLAPSED,
  STATUS_DEMOLISHING,
  STATUS_PAUSED,
  STATUS_PENDING,
  TYPE_STANDARD,
} from "../../src/constants";
import type { AgentData, PathData } from "../../src/types";
import { state } from "./mock-runtime";

const jaAgent = JSON.parse(readFileSync("src/i18n/ja/agent.json", "utf8"));
const jaPath = JSON.parse(readFileSync("src/i18n/ja/path.json", "utf8"));
await i18n.init({
  lng: "ja",
  interpolation: { escapeValue: false },
  resources: { ja: { translation: { ...jaAgent, ...jaPath } } },
});

const requests: { url: string; method: string; body: unknown }[] = [];
globalThis.fetch = async (input, init) => {
  requests.push({
    url: String(input),
    method: init?.method ?? "GET",
    body: init?.body ? JSON.parse(String(init.body)) : undefined,
  });
  return Response.json({ economic_agent: {}, ok: true });
};

const confirmCalls = () =>
  state.calls.filter((c) => c.command === "open_registered_window" && c.args?.windowType === "confirm_dialog");

const reset = () => {
  state.calls.length = 0;
  state.emitted.length = 0;
  state.confirmed = true;
  requests.length = 0;
};

const container = document.createElement("div");
document.body.append(container);
const root = createRoot(container);

const baseAgent = {
  agent_id: 10,
  name: "中央発電所",
  type: TYPE_STANDARD,
  variant: 100,
  status: STATUS_ACTIVE,
  public_facility: true,
  is_bd: true,
  durability: 0.734,
  abandoned: false,
  under_maintenance: false,
} as AgentData;

// 1. PublicFacilityPanel: pause/resume skip confirm; repair shows durability; abandon includes explanation.
const renderPf = async (agent: AgentData) => {
  await act(async () =>
    root.render(
      <PublicFacilityPanel
        agent={agent}
        apiBaseUrl="http://test"
        onActionPerformed={() => {}}
        utilizationTarget={100}
        setUtilizationTarget={() => {}}
        onUtilizationCommit={() => {}}
        constructionCostPerEpoch={null}
        remainingEpochs={null}
      />,
    ),
  );
};

reset();
await renderPf(baseAgent);
await act(async () => container.querySelector<HTMLButtonElement>('button[title="一時停止"]')!.click());
assert.equal(confirmCalls().length, 0, "pause must not open a confirmation dialog");
assert.deepEqual(requests, [{ url: "http://test/api/v1/agents/10", method: "PATCH", body: { status: STATUS_PAUSED } }]);

reset();
await renderPf({ ...baseAgent, status: STATUS_PAUSED });
await act(async () => container.querySelector<HTMLButtonElement>('button[title="再開"]')!.click());
assert.equal(confirmCalls().length, 0, "resume must not open a confirmation dialog");
assert.deepEqual(requests, [{ url: "http://test/api/v1/agents/10", method: "PATCH", body: { status: STATUS_ACTIVE } }]);

reset();
state.confirmed = false;
await renderPf(baseAgent);
await act(async () => container.querySelector<HTMLButtonElement>('button[title="修繕"]')!.click());
assert.equal(confirmCalls().length, 1);
assert.equal(confirmCalls()[0].args.params.extra.titleKey, "agent.action.repair");
assert.equal(confirmCalls()[0].args.params.extra.confirmRequest.tone, "default");
assert.equal(
  confirmCalls()[0].args.params.extra.confirmRequest.message,
  "「中央発電所」を修繕しますか？\n現在の耐久度：73%",
);
assert.equal(requests.length, 0, "declining repair must not send PATCH");

reset();
await renderPf(baseAgent);
await act(async () => container.querySelector<HTMLButtonElement>('button[title^="放棄"]')!.click());
assert.equal(confirmCalls().length, 1);
assert.equal(confirmCalls()[0].args.params.extra.titleKey, "agent.action.abandon");
assert.equal(
  confirmCalls()[0].args.params.extra.confirmRequest.message,
  "「中央発電所」の維持を放棄しますか？\n放棄すると、施設は即座に停止し、今後の修繕も行われなくなります。",
);
assert.deepEqual(requests, [{ url: "http://test/api/v1/agents/10", method: "PATCH", body: { abandoned: true } }]);

// 2. AgentOperationPanel: pause/resume skip confirm; repair shows durability.
const renderAgentOp = async (agent: AgentData) => {
  await act(async () =>
    root.render(<AgentOperationPanel agent={agent} apiBaseUrl="http://test" onActionPerformed={() => {}} />),
  );
};

reset();
await renderAgentOp(baseAgent);
await act(async () => container.querySelector<HTMLButtonElement>('button[title="一時停止"]')!.click());
assert.equal(confirmCalls().length, 0, "AgentOperationPanel pause must not confirm");
assert.deepEqual(requests, [{ url: "http://test/api/v1/agents/10", method: "PATCH", body: { status: STATUS_PAUSED } }]);

reset();
await renderAgentOp({ ...baseAgent, status: STATUS_PAUSED });
await act(async () => container.querySelector<HTMLButtonElement>('button[title="再開"]')!.click());
assert.equal(confirmCalls().length, 0, "AgentOperationPanel resume must not confirm");
assert.deepEqual(requests, [{ url: "http://test/api/v1/agents/10", method: "PATCH", body: { status: STATUS_ACTIVE } }]);

reset();
await renderAgentOp(baseAgent);
await act(async () => container.querySelector<HTMLButtonElement>('button[title="修繕"]')!.click());
assert.equal(confirmCalls().length, 1);
assert.equal(
  confirmCalls()[0].args.params.extra.confirmRequest.message,
  "「中央発電所」を修繕しますか？\n現在の耐久度：73%",
);

// 3. PathOperationPanel: delete, bulldoze, cancelBulldoze, repair (with durability), rebuild confirm; start/stop do not.
let pathRefreshes = 0;
const renderPathOp = async (path: PathData, displayName = "国道1号(区間 #7)") => {
  await act(async () =>
    root.render(
      <PathOperationPanel
        path={path}
        displayName={displayName}
        apiBaseUrl="http://test"
        onActionPerformed={() => {
          pathRefreshes++;
        }}
        onStartTopologyEdit={() => {}}
        topologyEditMode={null}
        attachDeckAvailable={false}
        attachDeckOpen={false}
        onToggleAttachDeck={() => {}}
      />,
    ),
  );
};

const basePath = {
  path_id: 7,
  name: "",
  path_type: PATH_STREET,
  path_variant: 201,
  status: STATUS_ACTIVE,
  durability: 0.62,
  under_maintenance: false,
} as PathData;

// Pre-construction delete: danger confirmation, decline blocks DELETE, confirm sends DELETE.
reset();
state.confirmed = false;
await renderPathOp({ ...basePath, status: STATUS_PENDING });
await act(async () => container.querySelector<HTMLButtonElement>('button[title="削除"]')!.click());
assert.equal(confirmCalls().length, 1);
assert.equal(confirmCalls()[0].args.params.extra.titleKey, "path.action.delete");
assert.equal(confirmCalls()[0].args.params.extra.confirmRequest.tone, "danger");
assert.equal(
  confirmCalls()[0].args.params.extra.confirmRequest.message,
  "「国道1号(区間 #7)」の計画を削除しますか？",
);
assert.equal(requests.length, 0);

reset();
await renderPathOp({ ...basePath, status: STATUS_PENDING });
await act(async () => container.querySelector<HTMLButtonElement>('button[title="削除"]')!.click());
assert.equal(confirmCalls().length, 1);
assert.deepEqual(requests, [{ url: "http://test/api/v1/paths/7", method: "DELETE", body: undefined }]);

// Pre-construction start construction: no confirm.
reset();
await renderPathOp({ ...basePath, status: STATUS_PENDING });
await act(async () => container.querySelector<HTMLButtonElement>('button[title="着工"]')!.click());
assert.equal(confirmCalls().length, 0);
assert.equal(requests.length, 1);

// Active bulldoze: danger confirmation.
reset();
state.confirmed = false;
await renderPathOp(basePath);
await act(async () => container.querySelector<HTMLButtonElement>('button[title="取り壊し"]')!.click());
assert.equal(confirmCalls().length, 1);
assert.equal(confirmCalls()[0].args.params.extra.titleKey, "path.action.bulldoze");
assert.equal(confirmCalls()[0].args.params.extra.confirmRequest.tone, "danger");
assert.equal(requests.length, 0);

reset();
await renderPathOp(basePath);
await act(async () => container.querySelector<HTMLButtonElement>('button[title="取り壊し"]')!.click());
assert.deepEqual(requests, [{ url: "http://test/api/v1/paths/7/demolish", method: "POST", body: undefined }]);

// Demolishing cancelBulldoze: default confirmation.
reset();
await renderPathOp({ ...basePath, status: STATUS_DEMOLISHING });
await act(async () => container.querySelector<HTMLButtonElement>('button[title="取り壊し解除"]')!.click());
assert.equal(confirmCalls().length, 1);
assert.equal(confirmCalls()[0].args.params.extra.titleKey, "path.action.cancelBulldoze");
assert.equal(confirmCalls()[0].args.params.extra.confirmRequest.tone, "default");
assert.deepEqual(requests, [{ url: "http://test/api/v1/paths/7/demolish", method: "DELETE", body: undefined }]);

// Active repair: shows durability and refreshes panel on confirmation; omits durability line when null.
reset();
pathRefreshes = 0;
await renderPathOp(basePath);
await act(async () => container.querySelector<HTMLButtonElement>('button[title="修繕"]')!.click());
assert.equal(confirmCalls().length, 1);
assert.equal(confirmCalls()[0].args.params.extra.titleKey, "path.action.repair");
assert.equal(
  confirmCalls()[0].args.params.extra.confirmRequest.message,
  "「国道1号(区間 #7)」を修繕しますか？\n現在の耐久度：62%",
);
assert.deepEqual(requests, [{ url: "http://test/api/v1/paths/7", method: "PATCH", body: { under_maintenance: true } }]);
assert.equal(pathRefreshes, 1);

reset();
state.confirmed = false;
await renderPathOp({ ...basePath, durability: null });
await act(async () => container.querySelector<HTMLButtonElement>('button[title="修繕"]')!.click());
assert.equal(
  confirmCalls()[0].args.params.extra.confirmRequest.message,
  "「国道1号(区間 #7)」を修繕しますか？",
);

// Collapsed rebuild: default confirmation.
reset();
await renderPathOp({ ...basePath, status: STATUS_COLLAPSED });
await act(async () => container.querySelector<HTMLButtonElement>('button[title="再建"]')!.click());
assert.equal(confirmCalls().length, 1);
assert.equal(confirmCalls()[0].args.params.extra.titleKey, "path.action.rebuild");
assert.equal(confirmCalls()[0].args.params.extra.confirmRequest.tone, "default");
assert.deepEqual(requests, [{ url: "http://test/api/v1/paths/7/reconstruct", method: "POST", body: undefined }]);

// 4. Disabled state (e.g. during epoch execution): all mutating buttons are disabled and send nothing.
reset();
await act(async () =>
  root.render(
    <PublicFacilityPanel
      agent={baseAgent}
      apiBaseUrl="http://test"
      onActionPerformed={() => {}}
      utilizationTarget={100}
      setUtilizationTarget={() => {}}
      onUtilizationCommit={() => {}}
      constructionCostPerEpoch={null}
      remainingEpochs={null}
      disabled={true}
    />,
  ),
);
for (const btn of container.querySelectorAll<HTMLButtonElement>("button:not(.operation-btn--util)")) {
  assert.equal(btn.disabled, true, `PublicFacilityPanel button "${btn.title}" must be disabled`);
  await act(async () => btn.click());
}
assert.equal(requests.length, 0);
assert.equal(confirmCalls().length, 0);

reset();
await act(async () =>
  root.render(<AgentOperationPanel agent={baseAgent} apiBaseUrl="http://test" onActionPerformed={() => {}} disabled={true} />),
);
for (const btn of container.querySelectorAll<HTMLButtonElement>("button")) {
  assert.equal(btn.disabled, true, `AgentOperationPanel button "${btn.title}" must be disabled`);
  await act(async () => btn.click());
}
assert.equal(requests.length, 0);

reset();
await act(async () =>
  root.render(
    <PathOperationPanel
      path={basePath}
      displayName="国道1号(区間 #7)"
      apiBaseUrl="http://test"
      onActionPerformed={() => {}}
      onStartTopologyEdit={() => {}}
      topologyEditMode={null}
      attachDeckAvailable={true}
      attachDeckOpen={false}
      onToggleAttachDeck={() => {}}
      disabled={true}
    />,
  ),
);
for (const btn of container.querySelectorAll<HTMLButtonElement>("button")) {
  assert.equal(btn.disabled, true, `PathOperationPanel button "${btn.title}" must be disabled`);
  await act(async () => btn.click());
}
assert.equal(requests.length, 0);

await act(async () => root.unmount());
console.log("PASS: agent and path operation confirmations (skip pause/resume, repair durability, abandon notice, path actions, disabled guards)");
