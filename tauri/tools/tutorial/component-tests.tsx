import { PLAY_MODE_NORMAL, PLAY_MODE_SCENARIO, PLAY_MODE_TUTORIAL } from "../../src/constants";
import assert from "node:assert/strict";
import React, { act } from "react";
import { createRoot } from "react-dom/client";
import { Window } from "happy-dom";
import { Tutorial } from "../../src/components/tutorial/Tutorial";
import { FlatTabs } from "../../src/components/common/FlatTabs";
import { DEFINITIONS } from "../../src/tutorial/definitions";
import { installUiGuide } from "../../src/tutorial/dom";
import { emit, notifications, invocations, room, windowState } from "./mock-runtime";

const browser = new Window();
for (const name of ["window", "document", "navigator", "localStorage"]) Object.defineProperty(globalThis, name, { configurable: true, value: name === "window" ? browser : (browser as any)[name] });
Object.assign(globalThis, { IS_REACT_ACT_ENVIRONMENT: true });
for (const name of ["Element", "HTMLElement", "KeyboardEvent", "MutationObserver"]) Object.assign(globalThis, { [name]: (browser as any)[name] });
const container = document.createElement("div");
document.body.append(container);
const root = createRoot(container);
const settle = async (fn: () => void | Promise<void>) => {
  await act(async () => { await fn(); });
  await act(async () => { await new Promise(r => setTimeout(r, 10)); });
};
const button = (label: string) => [...container.querySelectorAll<HTMLButtonElement>("button")].find(b => b.textContent === label);
const session = async (id: string | null, extra: Record<string, unknown> = {}) =>
  settle(() => emit("session-state", { current_save_id: id, apiBaseUrl: "http://fixture", tutorialId: "controls", ...extra }));
const show = () => settle(() => emit("tutorial:show", "controls"));
const introRequests = () => invocations.filter(([command, args]) => command === "open_registered_window" && (args as { windowType?: string }).windowType === "info_dialog").length;
const confirmRequests = () => invocations
  .filter(([command, args]) => command === "open_registered_window" && (args as { windowType?: string }).windowType === "confirm_dialog")
  .map(([, args]) => (args as { params?: { extra?: { titleKey?: string; confirmRequest?: { requestId: string; message: string; confirmLabel?: string } } } }).params?.extra);
const originalFetch = globalThis.fetch;
const requests: { url: string; method?: string; body?: string }[] = [];
let finish: (response: Response) => void;
globalThis.fetch = async (url, options) => {
  requests.push({ url: String(url), method: options?.method, body: options?.body as string | undefined });
  if (options?.method !== "PATCH") return Response.json({});
  return new Promise<Response>(resolve => { finish = resolve; });
};
const patches = () => requests.filter(r => r.method === "PATCH");
try {
  await settle(() => root.render(<Tutorial />));
  await settle(() => emit("hud-guide:active", false));
  await session("first", { tutorialPending: true });
  assert.equal(container.querySelector("button"), null, "tutorial stays hidden while the mayor's office intro is still active");
  await settle(() => emit("hud-guide:active", true));
  await show();
  assert.equal(container.querySelector("button"), null, "guidance waits while the HUD guide covers the screen");
  await settle(() => emit("hud-guide:active", false));
  assert.equal(introRequests(), 0, "the tutorial introduction is shown in the mayor's office instead of a separate info dialog");
  const initialNext = button("tutorial.nextButton");
  assert.ok(initialNext, "guidance starts directly once the HUD guide closes");
  assert.ok(initialNext.classList.contains("tutorial-next-button--blink"), "the visible next button blinks slowly");
  assert.ok(container.querySelector(".tutorial-step-number"), "step number stays visible in the subtitle meta area");
  assert.ok(container.querySelector(".tutorial-step-title"), "step title stays visible in the subtitle meta area");
  assert.equal(container.querySelector(".tutorial-progress"), null, "progress dots are omitted in subtitle style");
  for (const powered of [false, true]) {
    room.visit = { householdId: 13, powered };
    await settle(() => root.render(<Tutorial />));
    assert.equal(button("tutorial.nextButton"), undefined);
    const expected = powered ? "tutorial.guide.homeLit" : "tutorial.guide.homeDark";
    const description = container.querySelector<HTMLElement>(".tutorial-step-description")!;
    assert.equal(description.getAttribute("aria-label"), expected);
    await settle(() => description.click());
    assert.equal(description.textContent, expected, "clicking the subtitle reveals the full text immediately");
    assert.equal(container.querySelector("kbd")?.textContent, "Esc");
    assert.ok(button("tutorial.exit.button"), "the early-exit button stays available while visiting a home");
  }
  room.visit = undefined;
  await act(async () => { root.render(<Tutorial />); });
  assert.ok(button("tutorial.nextButton"));
  assert.ok(button("tutorial.exit.button"), "steps always offer an exit button at the bottom-end corner");
  // Canceling the confirmation dialog keeps the tutorial open without switching play mode.
  await settle(() => button("tutorial.exit.button")!.click());
  assert.equal(confirmRequests().length, 1);
  assert.equal(confirmRequests().at(-1)?.titleKey, "tutorial.exit.title");
  assert.equal(confirmRequests().at(-1)?.confirmRequest?.message, "tutorial.exit.confirm");
  await settle(() => emit("confirm_dialog:result", { requestId: confirmRequests().at(-1)!.confirmRequest!.requestId, confirmed: false }));
  assert.equal(patches().length, 0, "canceling exit does not leave tutorial mode");
  assert.ok(button("tutorial.nextButton"), "canceling exit keeps the current step open");
  // Clicking Next while text is still revealing completes the current line without skipping the step.
  assert.notEqual(container.querySelector(".tutorial-step-description")?.textContent, "description1");
  for (let step = 0; step < 3; step++) {
    await settle(() => button("tutorial.nextButton")!.click());
    assert.equal(container.querySelector(".tutorial-step-description")?.textContent, `description${step + 1}`);
    await settle(() => button("tutorial.nextButton")!.click());
  }
  assert.equal(button("tutorial.nextButton"), undefined, "the last step leads to the completion message");
  assert.equal(button("tutorial.exit.button"), undefined, "the completion message uses only the main finish button");
  assert.equal(requests.some(r => r.method === "DELETE"), false, "completion does not end the session");
  assert.ok(button("tutorial.complete.button")!.classList.contains("tutorial-next-button--blink"), "the completion finish button blinks slowly");
  await settle(() => container.querySelector<HTMLElement>(".tutorial-step-description")!.click());
  await settle(() => button("tutorial.complete.button")!.click());
  assert.equal(button("tutorial.complete.button")!.disabled, true);
  assert.equal(button("tutorial.complete.button")!.classList.contains("tutorial-next-button--blink"), false, "blinking pauses while finish is pending");
  await settle(() => button("tutorial.complete.button")!.click());
  assert.equal(patches().length, 1, "pending finish blocks duplicate requests");
  assert.deepEqual(JSON.parse(patches()[0].body!), { play_mode: PLAY_MODE_NORMAL }, "finish returns to normal mode");
  await settle(() => { finish(Response.json({ code: "FAILED" }, { status: 500 })); });
  assert.equal(notifications.at(-1), "tutorial.guide.finishFailed");
  assert.equal(button("tutorial.complete.button")!.disabled, false, "HTTP failure permits another finish attempt");
  windowState.hidden = false;
  await settle(() => button("tutorial.complete.button")!.click());
  await settle(() => { finish(Response.json({ success: true, play_mode: PLAY_MODE_NORMAL })); });
  assert.equal(container.querySelector("button"), null, "finish hides the tutorial panel");
  assert.equal(windowState.hidden, true, "finish hides the tutorial window itself");
  windowState.hidden = false;
  await show();
  assert.equal(windowState.hidden, true, "a finished tutorial hides its window again when shown");
  assert.equal(container.querySelector("button"), null);
  await session("second"); await show();
  assert.equal(introRequests(), 0, "subsequent tutorials also start without opening info_dialog");
  assert.ok(button("tutorial.nextButton"), "next tutorial starts without remounting the window");
  // Confirming early exit leaves tutorial mode without posting completion, and keeps the tutorial hidden on re-show.
  const patchesBeforeExit = patches().length;
  const completesBeforeExit = requests.filter(r => r.url.endsWith("/api/v1/tutorials/complete")).length;
  windowState.hidden = false;
  await settle(() => button("tutorial.exit.button")!.click());
  await settle(() => emit("confirm_dialog:result", { requestId: confirmRequests().at(-1)!.confirmRequest!.requestId, confirmed: true }));
  assert.equal(patches().length, patchesBeforeExit + 1, "confirmed early exit switches back to normal mode");
  assert.deepEqual(JSON.parse(patches().at(-1)!.body!), { play_mode: PLAY_MODE_NORMAL });
  await settle(() => { finish(Response.json({ success: true, play_mode: PLAY_MODE_NORMAL })); });
  assert.equal(requests.filter(r => r.url.endsWith("/api/v1/tutorials/complete")).length, completesBeforeExit, "early exit does not record tutorial completion");
  assert.equal(windowState.hidden, true, "early exit hides the tutorial window");
  windowState.hidden = false;
  await show();
  assert.equal(windowState.hidden, true, "an early-exited tutorial stays hidden when shown again");
  await session(null); await session("second"); await show();
  assert.equal(introRequests(), 0);
  const home = DEFINITIONS.controls.steps.find(step => step.id === "controls.house")!;
  await settle(() => root.render(<>
    <button>Back</button><button data-guide="visit-home"><span>Visit</span></button><button>Trade</button>
  </>));
  const [back, visit, trade] = container.querySelectorAll("button");
  const releaseHome = installUiGuide(home.phases.find(phase => phase.id === "visit")!.ui, "agent_detail");
  assert.deepEqual([back.inert, visit.inert, trade.inert], [true, false, true]);
  assert.ok(visit.hasAttribute("data-tutorial-highlight"));
  releaseHome();
  assert.deepEqual([back.inert, visit.inert, trade.inert], [false, false, false]);
  // カードを1枚だけ許す案内で、貨物タブを開いてから指定カードを選べることを確認する。
  let selected = 0;
  function PlatformSelector() {
    const [active, setActive] = React.useState("track");
    return <>
      <FlatTabs tabs={[
        { id: "track", label: "Track", guide: { name: "path.variant", values: [411] } },
        { id: "passenger", label: "Passenger", guide: { name: "path.variant", values: [462] } },
        { id: "freight", label: "Freight", guide: { name: "path.variant", values: [463, 464] } },
        { id: "busy", label: "Busy", disabled: true, guide: { name: "path.variant", values: [464] } },
      ]} active={active} onChange={setActive} iconOnly idPrefix="platform" />
      {active === "freight" && [463, 464].map(id => <button key={id} data-guide="path.variant" data-guide-value={id} onClick={() => { selected = id; }}>{id}</button>)}
    </>;
  }
  await settle(() => root.render(<PlatformSelector />));
  const release = installUiGuide({ policy: "strict", allow: ["path.variant:464"], highlight: ["path.variant:464"] }, "path_build");
  try {
    const freight = container.querySelector<HTMLButtonElement>("#platform-tab-freight")!;
    assert.equal(freight.inert, false, "the tab containing the permitted platform stays usable");
    assert.ok(freight.hasAttribute("data-tutorial-highlight"), "the prerequisite tab is highlighted");
    for (const id of ["track", "passenger"]) assert.equal(container.querySelector<HTMLButtonElement>(`#platform-tab-${id}`)!.inert, true, "unrelated tabs stay blocked");
    assert.equal(container.querySelector<HTMLButtonElement>("#platform-tab-busy")!.disabled, true, "native disabled is preserved");
    await settle(() => freight.click());
    assert.equal(freight.getAttribute("aria-selected"), "true", "clicking the tab reveals its cards");
    await settle(() => button("463")!.click());
    assert.equal(selected, 0, "another freight platform stays blocked");
    await settle(() => button("464")!.click());
    assert.equal(selected, 464, "the required ore platform can be selected");
    for (const key of ["Home", "End", "ArrowLeft", "ArrowRight"]) {
      await settle(() => { freight.dispatchEvent(new browser.KeyboardEvent("keydown", { key, bubbles: true, cancelable: true }) as unknown as Event); });
      assert.equal(freight.getAttribute("aria-selected"), "true", "keyboard navigation skips blocked and disabled tabs");
    }
  } finally { release(); }
  assert.equal(container.querySelector<HTMLButtonElement>("#platform-tab-track")!.inert, false, "ending the guide releases tabs");
  assert.equal(container.querySelector<HTMLButtonElement>("#platform-tab-busy")!.disabled, true, "ending the guide preserves native disabled");
} finally {
  await settle(() => root.unmount());
  globalThis.fetch = originalFetch;
  await browser.happyDOM.close();
}
console.log("PASS: tutorial component next/finish buttons, repeated sessions and tab/card restrictions");
