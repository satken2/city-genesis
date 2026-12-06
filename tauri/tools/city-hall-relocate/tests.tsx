import assert from "node:assert/strict";
import { act } from "react";
import { createRoot } from "react-dom/client";
import { BuildingConstructionPanel } from "../../src/components/building/BuildingConstructionPanel";
import { PLAY_MODE_NORMAL, TYPE_CITY, VARIANT_CITY } from "../../src/constants";
import type { MasterData } from "../../src/types";
import { master } from "../path-rebuild/mock-master";
import { state } from "./mock-runtime";

master.data = {
  agents: {
    [VARIANT_CITY]: {
      display_name: "市政府",
      type: TYPE_CITY,
      building: true,
      bd_type: 512,
      bd_category: 9,
      min_floors: 4,
      max_floors: 4,
      height_per_floor: 4.0,
      default_width: 50,
      default_height: 50,
      resizable: false,
      parcel_type: 1,
    },
  },
  products: {},
  paths: {},
  bd_types: {},
  parcel_types: {},
  agent_types: {},
  path_types: {},
  skills: {},
  landmarks: {},
} as unknown as MasterData;

const container = document.createElement("div");
document.body.append(container);
const root = createRoot(container);

const flush = async () => {
  for (let i = 0; i < 6; i++) {
    await act(async () => {
      await Promise.resolve();
    });
  }
};

const actions = () =>
  state.calls
    .filter((c) => c.command === "send_window_action")
    .map((c) => ({ action: c.args.action as string, params: c.args.params as Record<string, unknown> }));

const originalRandom = Math.random;

try {
  // 1. 移転モードでは既存市庁舎の外観を取得し終わるまで待機し、その値をそのままプレビューに送る。
  state.calls.length = 0;
  Math.random = () => 0.91;
  let resolveBuilding!: (res: Response) => void;
  const requestedUrls: string[] = [];
  globalThis.fetch = (async (input: RequestInfo | URL) => {
    const url = String(input);
    requestedUrls.push(url);
    if (url.endsWith("/api/v1/city/")) {
      return Response.json({ city: { city_hall_placed: true, city_agent_id: 42 } });
    }
    if (url.endsWith("/api/v1/buildings/42")) {
      return await new Promise<Response>((resolve) => {
        resolveBuilding = resolve;
      });
    }
    if (url.endsWith("/api/v1/sessions")) {
      return Response.json({ play_mode: PLAY_MODE_NORMAL });
    }
    if (url.endsWith("/api/v1/buildings/placed-landmarks")) {
      return Response.json({ landmark_ids: [] });
    }
    if (url.endsWith("/api/v1/buildings/variant-affordability")) {
      return Response.json({ available_funds: 100000, unlimited: false, reference_length: 100, variants: {} });
    }
    if (url.includes("/api/v1/buildings/effect-ranges")) {
      return Response.json({ restricted: false, ranges: [] });
    }
    return Response.json({});
  }) as typeof fetch;

  await act(async () => {
    root.render(<BuildingConstructionPanel apiBaseUrl="http://test" onClose={() => {}} relocateCityHall={true} />);
  });
  await flush();

  assert.ok(requestedUrls.includes("http://test/api/v1/buildings/42"), "relocation must fetch existing city hall");
  assert.equal(
    actions().filter((a) => a.action === "world:change_state").length,
    0,
    "must not enter STATE_EDIT_BUILDING before existing appearance arrives",
  );
  assert.equal(
    actions().filter((a) => a.action === "edit_building:update_appearance").length,
    0,
    "must not send random preview appearance before existing appearance arrives",
  );

  await act(async () => {
    resolveBuilding(
      Response.json({
        visual_variant: 0.12,
        visual_variant2: 0.34,
        visual_variant3: 0.56,
        color1: "#112233",
        color2: "#445566",
      }),
    );
  });
  await flush();

  const editState = actions().find((a) => a.action === "world:change_state");
  assert.deepEqual(editState?.params, {
    state: "STATE_EDIT_BUILDING",
    building_variant: VARIANT_CITY,
    agent_id: null,
    placement_mode: "free",
  });
  const appearanceActions = actions().filter((a) => a.action === "edit_building:update_appearance");
  assert.equal(appearanceActions.length, 1);
  assert.deepEqual(appearanceActions[0].params, {
    visual_variant: 0.12,
    visual_variant2: 0.34,
    visual_variant3: 0.56,
    color1: "#112233",
    color2: "#445566",
  });

  await act(async () => root.render(null));

  // 2. 既存市庁舎の取得に失敗してもフォールバックで移転モードへ進める。
  state.calls.length = 0;
  Math.random = () => 0.25;
  const origConsoleError = console.error;
  console.error = () => {};
  globalThis.fetch = (async (input: RequestInfo | URL) => {
    const url = String(input);
    if (url.endsWith("/api/v1/city/")) {
      return Response.json({ city: { city_hall_placed: true, city_agent_id: 42 } });
    }
    if (url.endsWith("/api/v1/buildings/42")) {
      return new Response("error", { status: 500 });
    }
    if (url.endsWith("/api/v1/sessions")) {
      return Response.json({ play_mode: PLAY_MODE_NORMAL });
    }
    if (url.endsWith("/api/v1/buildings/placed-landmarks")) {
      return Response.json({ landmark_ids: [] });
    }
    if (url.endsWith("/api/v1/buildings/variant-affordability")) {
      return Response.json({ available_funds: 100000, unlimited: false, reference_length: 100, variants: {} });
    }
    if (url.includes("/api/v1/buildings/effect-ranges")) {
      return Response.json({ restricted: false, ranges: [] });
    }
    return Response.json({});
  }) as typeof fetch;

  await act(async () => {
    root.render(<BuildingConstructionPanel apiBaseUrl="http://test" onClose={() => {}} relocateCityHall={true} />);
  });
  await flush();
  console.error = origConsoleError;

  assert.equal(actions().filter((a) => a.action === "world:change_state").length, 1);
  const fallbackAppearance = actions().filter((a) => a.action === "edit_building:update_appearance");
  assert.equal(fallbackAppearance.length, 1);
  assert.equal(fallbackAppearance[0].params.visual_variant, 0.25);

  await act(async () => root.render(null));

  // 3. 初回配置（relocateCityHall=false）では既存建物取得を行わない。
  state.calls.length = 0;
  const foundingUrls: string[] = [];
  globalThis.fetch = (async (input: RequestInfo | URL) => {
    const url = String(input);
    foundingUrls.push(url);
    if (url.endsWith("/api/v1/city/")) {
      return Response.json({ city: { city_hall_placed: false, city_agent_id: 42 } });
    }
    if (url.endsWith("/api/v1/sessions")) {
      return Response.json({ play_mode: PLAY_MODE_NORMAL });
    }
    if (url.endsWith("/api/v1/buildings/placed-landmarks")) {
      return Response.json({ landmark_ids: [] });
    }
    if (url.endsWith("/api/v1/buildings/variant-affordability")) {
      return Response.json({ available_funds: 100000, unlimited: false, reference_length: 100, variants: {} });
    }
    if (url.includes("/api/v1/buildings/effect-ranges")) {
      return Response.json({ restricted: false, ranges: [] });
    }
    return Response.json({});
  }) as typeof fetch;

  await act(async () => {
    root.render(<BuildingConstructionPanel apiBaseUrl="http://test" onClose={() => {}} relocateCityHall={false} />);
  });
  await flush();

  assert.ok(!foundingUrls.includes("http://test/api/v1/buildings/42"), "founding must not fetch existing city hall");
  assert.equal(actions().filter((a) => a.action === "world:change_state").length, 1);

  await act(async () => root.render(null));
  console.log("PASS: city-hall-relocate");
} finally {
  Math.random = originalRandom;
  act(() => root.unmount());
}
