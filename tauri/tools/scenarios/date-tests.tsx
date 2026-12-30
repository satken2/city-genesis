import assert from "node:assert/strict";
import { act } from "react";
import { createRoot } from "react-dom/client";
import { ScenarioToolsWindow } from "../../src/components/scenario/ScenarioToolsWindow";
import { MasterDataProvider } from "../../src/contexts/MasterDataContext";
import { PLAY_MODE_NORMAL, PLAY_MODE_SCENARIO } from "../../src/constants";
import { emit, state } from "./mock-runtime";

let current = {
  current_date: (2060 - 1800) * 360 + (4 - 1) * 30,
  year: 2060,
  month: 4,
  min_year: 1831,
  min_month: 2,
  max_year: 9998,
  max_month: 12,
};
let reject = false;
const writes: { year: number; month: number }[] = [];

globalThis.fetch = async (input, init) => {
  const url = String(input);
  if (url.endsWith("/api/v1/sessions")) {
    return new Response(JSON.stringify({ play_mode: PLAY_MODE_SCENARIO, debug_execution: false }));
  }
  if (url.endsWith("/api/v1/scenario-tools/date")) {
    if (init?.method === "POST") {
      const body = JSON.parse(String(init.body)) as { year: number; month: number };
      writes.push(body);
      if (reject) {
        return new Response(JSON.stringify({
          code: "SCENARIO_DATE_OUT_OF_RANGE",
          params: { min_year: 1831, min_month: 2, max_year: 9998, max_month: 12 },
        }), { status: 400 });
      }
      const nextDate = (body.year - 1800) * 360 + (body.month - 1) * 30;
      const delta = nextDate - current.current_date;
      current = { ...current, current_date: nextDate, year: body.year, month: body.month };
      return new Response(JSON.stringify({ ...current, delta_days: delta }));
    }
    return new Response(JSON.stringify(current));
  }
  const category = url.split("/").at(-1)!;
  return new Response(JSON.stringify({ [category]: {} }));
};

const container = document.createElement("div");
document.body.append(container);
const root = createRoot(container);
const render = () => (
  <MasterDataProvider apiBaseUrl="http://test" connected>
    <ScenarioToolsWindow apiBaseUrl="http://test" />
  </MasterDataProvider>
);
const settle = () => act(async () => { await new Promise(resolve => setTimeout(resolve, 20)); });
const yearInput = () => container.querySelector<HTMLInputElement>(".scenario-tools__date input")!;
const monthSelect = () => container.querySelector<HTMLSelectElement>(".scenario-tools__date select")!;
const applyButton = () => container.querySelector<HTMLButtonElement>(".scenario-tools__date button")!;

const setInput = (element: HTMLInputElement, value: string) => act(async () => {
  Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, "value")!.set!.call(element, value);
  element.dispatchEvent(new window.Event("input", { bubbles: true }));
});
const setSelect = (element: HTMLSelectElement, value: string) => act(async () => {
  Object.getOwnPropertyDescriptor(window.HTMLSelectElement.prototype, "value")!.set!.call(element, value);
  element.dispatchEvent(new window.Event("change", { bubbles: true }));
});

state.calls.length = 0;
state.emitted.length = 0;

await act(async () => { root.render(render()); });
await settle();

assert.equal(yearInput().value, "2060");
assert.equal(monthSelect().value, "4");
assert.equal(writes.length, 0);

// Out-of-range dates disable Apply without posting.
await setInput(yearInput(), "1831");
await setSelect(monthSelect(), "1");
assert.ok(applyButton().disabled, "year-month below min_year/min_month must disable Apply");

await setInput(yearInput(), "9999");
await setSelect(monthSelect(), "1");
assert.ok(applyButton().disabled, "year above max_year must disable Apply");

await setInput(yearInput(), "");
assert.ok(applyButton().disabled, "empty year must disable Apply");

// Valid target date posts, emits city:date-changed, and triggers session:reload.
await setInput(yearInput(), "2029");
await setSelect(monthSelect(), "10");
assert.ok(!applyButton().disabled);
assert.equal(writes.length, 0, "draft edits do not post before clicking Apply");

await act(async () => { applyButton().click(); });
await settle();

assert.equal(writes.length, 1);
assert.deepEqual(writes[0], { year: 2029, month: 10 });
assert.ok(state.emitted.includes("city:date-changed"));
assert.ok(state.calls.some(call => call.command === "send_window_action" && call.args.action === "session:reload"));
assert.equal(yearInput().value, "2029");
assert.equal(monthSelect().value, "10");

// Failed requests preserve the edited draft and show an alert.
await setInput(yearInput(), "2025");
await setSelect(monthSelect(), "7");
reject = true;
await act(async () => { applyButton().click(); });
await settle();
assert.ok(container.querySelector("[role=alert]"));
assert.equal(yearInput().value, "2025", "failed requests preserve the year draft");
assert.equal(monthSelect().value, "7", "failed requests preserve the month draft");

// Leaving scenario mode disables inputs and blocks writes.
const writesBefore = writes.length;
await act(async () => { await emit("session-state", { session: { play_mode: PLAY_MODE_NORMAL } }); });
assert.ok(yearInput().disabled);
assert.ok(monthSelect().disabled);
assert.ok(applyButton().disabled);
await act(async () => { applyButton().click(); });
assert.equal(writes.length, writesBefore);

await act(async () => { root.unmount(); });
container.remove();
console.log("PASS: scenario date shift UI, range validation, Apply writes, HUD event, failure recovery and mode restriction");
