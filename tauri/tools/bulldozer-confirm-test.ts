import assert from "node:assert/strict";
import type { TFunction } from "i18next";

import { resolveRemoveObjectConfirmMessage } from "../src/components/hud/bulldozerConfirm";
import type { MasterData } from "../src/types";

const t = ((key: string, opts?: Record<string, unknown>) => `${key}:${String(opts?.name ?? "")}`) as unknown as TFunction;

const masterData = {
  prop_types: { 3: { display_name: "Oak Forest" } },
  agents: { 101: { display_name: "Power Plant" } },
  paths: { 201: { display_name: "2-Lane Street" } },
} as unknown as MasterData;

assert.equal(
  resolveRemoveObjectConfirmMessage({ object_type: "prop_scatter", id: 12, prop_type: 3 }, masterData, t),
  "taskbar.bulldozerConfirmScatter:Oak Forest",
  "scatter prop uses master display_name",
);

assert.equal(
  resolveRemoveObjectConfirmMessage({ object_type: "building", id: 42, variant: 101, name: "Central Station Tower" }, masterData, t),
  "taskbar.bulldozerConfirmBuilding:Central Station Tower",
  "building prefers entity name",
);

assert.equal(
  resolveRemoveObjectConfirmMessage({ object_type: "building", id: 42, variant: 101, name: "   " }, masterData, t),
  "taskbar.bulldozerConfirmBuilding:Power Plant",
  "building falls back to agent master display_name when name is blank",
);

assert.equal(
  resolveRemoveObjectConfirmMessage({ object_type: "building", id: 42 }, null, t),
  "taskbar.bulldozerConfirmBuilding:#42",
  "building falls back to ID when name and master are unavailable",
);

assert.equal(
  resolveRemoveObjectConfirmMessage({ object_type: "path", id: 77, variant: 201, name: "North Station" }, masterData, t),
  "taskbar.bulldozerConfirmPath:North Station",
  "path prefers section/station name",
);

assert.equal(
  resolveRemoveObjectConfirmMessage({ object_type: "path", id: 77, variant: 201, name: "" }, masterData, t),
  "taskbar.bulldozerConfirmPath:2-Lane Street",
  "unnamed path falls back to path master display_name",
);

assert.equal(
  resolveRemoveObjectConfirmMessage({ object_type: "path", id: 77 }, null, t),
  "taskbar.bulldozerConfirmPath:#77",
  "path falls back to ID when name and master are unavailable",
);

assert.equal(
  resolveRemoveObjectConfirmMessage({ object_type: "unknown", id: 1 }, masterData, t),
  null,
  "unrecognized object_type returns null so the caller rejects safely",
);

console.log("PASS: bulldozer confirmation message resolution");
