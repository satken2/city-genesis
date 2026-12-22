import { useEffect, useRef, useState } from "react";
import { emit, listen } from "@tauri-apps/api/event";
import { DEFINITIONS } from "./definitions";
import { createEnvironment } from "./environment";
import { evaluate, execute, findPhase, resolve } from "./engine";
import { acceptSnapshot, GUIDE_OBSERVE, GUIDE_QUERY, GUIDE_STATE } from "./bus";
import { useMasterData } from "../contexts/MasterDataContext";
import { useHudMode } from "../components/hud/hudMode";
import { IPC_EVENT_INTERIOR_STATE, sendChangeDisplay, sendTutorialGuide, type InteriorStateEvent } from "../utils/ipc";
import type { Bindings, Environment, Facts, Phase, Snapshot } from "./model";

type Observation = { runId: string; revision: number; label?: string; window?: string; visible?: boolean; entity?: number; pathVariant?: number; pathShape?: Facts["pathShape"]; savedPaths?: number[]; expansionBounds?: number[] };
const idleUi: Phase["ui"] = { policy: "highlight", allow: [], highlight: [] };

export function useTutorialGuide(active: boolean, scenario: string, stepNumber: number, saveId: string | null, base: string) {
  const definition = DEFINITIONS[scenario];
  const master = useMasterData();
  const step = definition?.steps.find(s => s.legacyStep === stepNumber);
  const [ready, setReady] = useState(false);
  const [failed, setFailed] = useState(false);
  const [textKey, setTextKey] = useState<string>();
  const [visit, setVisit] = useState<Facts["homeVisit"]>();
  const [debug, setDebug] = useState("");
  const [attempt, setAttempt] = useState(0);
  const checkRef = useRef<() => Promise<boolean>>(async () => false);
  const advanceRef = useRef<() => Promise<boolean>>(async () => false);
  const hudMode = useHudMode();
  const hudModeRef = useRef(hudMode);
  const reconcileHudModeRef = useRef<(() => void) | null>(null);

  useEffect(() => {
    hudModeRef.current = hudMode;
    reconcileHudModeRef.current?.();
  }, [hudMode]);

  useEffect(() => {
    setVisit(undefined);
    if (!active || !saveId || !base || !definition || !master) { setReady(!definition); setTextKey(undefined); return; }
    let disposed = false, current: Snapshot | undefined, env: Environment | undefined, phaseIndex = -1;
    const runId = crypto.randomUUID();
    const key = `tutorial_runtime_v1:${scenario}:${saveId}`;
    let stored: { bindings: Bindings; pendingCreates?: Record<string, boolean>; setupDone?: boolean };
    try { stored = JSON.parse(localStorage.getItem(key) ?? '{"bindings":{}}'); } catch { stored = { bindings: {} }; }
    stored.pendingCreates ??= {};
    // 常駐モードはステップが切り替わっても有効なので、ステップ外の購読結果を参照する。
    const facts: Facts = { windows: {}, pages: {}, get hudMode() { return hudModeRef.current ?? undefined; } };
    const home = step?.phases.map(phase => phase.until).find(until => until.type === "homeVisit");
    let expansionCenter: [number, number] | undefined;
    let inRoom = false;
    const passed = new Set<number>();
    const unlisten: (() => void)[] = [];
    let queue = Promise.resolve();
    setReady(false); setFailed(false); setTextKey(undefined);
    const assertCurrent = () => { if (disposed) throw new Error("Tutorial operation cancelled"); };
    const checkpoint = () => { assertCurrent(); localStorage.setItem(key, JSON.stringify(stored)); };
    const fail = (error: unknown) => { if (!disposed) { console.error("Tutorial guide:", error); setFailed(true); setReady(false); } };
    const applyToUnity = async (state: Snapshot) => {
      // カメラの移動前に表示を切り替える。再接続時も進行中の段階だけを適用する。
      if (state.ui.hideLayer) await sendChangeDisplay(state.ui.hideLayer, "hidden");
      if (!disposed && current === state) await sendTutorialGuide(state);
    };
    const publish = async (index: number, preparing = false) => {
      if (disposed || !env) return;
      const phase = step?.phases[index];
      const world = phase ? JSON.parse(JSON.stringify(phase.world)) : { mode: preparing ? "blocked" : "observe" };
      // 住宅完成後に転居することがあるため、案内の開始時とエポック終了時に入居先を引き直す。
      if (home && world.camera) {
        const resident = env.bindings[home.target];
        if (resident) {
          const [household] = await env.read("agents", resident.id);
          const parcelId = household?.parcel_id;
          if (typeof parcelId === "number" && parcelId > 0) {
            const [parcel] = await env.read("parcels", parcelId);
            const center = parcel?.center_point;
            if (Array.isArray(center) && center.length === 2 && center.every(Number.isFinite)) {
              if (world.markers) world.markers = [[center[0], 0, center[1]]];
              world.camera.target = [center[0], world.camera.target[1], center[1]];
            }
          }
          assertCurrent();
        }
      }
      // 提案の確認中と承認直後は同じ場所を映す。高さと画角はそれぞれの案内に従う。
      if (expansionCenter && world.camera) {
        world.camera.target = [expansionCenter[0], world.camera.target[1], expansionCenter[1]];
      }
      if (world.camera?.accidentPath) {
        const road = env.bindings[world.camera.accidentPath.$ref];
        world.camera.accidentPath = road?.kind === "paths" ? road.id : undefined;
      }
      if (world.path) world.path.variant = resolve(world.path.variant, env);
      if (world.building) world.building.variant = resolve(world.building.variant, env);
      current = { active: preparing || !!phase, runId, revision: (current?.revision ?? 0) + 1, saveId, scenario, stepId: step?.id ?? "", phaseId: phase?.id ?? "", ui: preparing ? { policy: "strict", allow: [], highlight: [] } : phase?.ui ?? idleUi, world };
      phaseIndex = index;
      acceptSnapshot(current);
      setTextKey(preparing ? "tutorial.guide.preparing" : phase?.textKey);
      setDebug(JSON.stringify({ step: step?.id, phase: phase?.id, until: phase?.until, bindings: stored.bindings }, null, 2));
      await emit(GUIDE_STATE, current);
      await applyToUnity(current);
      await emit(GUIDE_QUERY, { runId });
    };
    const reconcile = async () => {
      if (!env || !step || disposed) return;
      const index = await findPhase(step, env, passed);
      // When returning to an earlier stage, reset page advances from that stage onward to unsent so closing and reopening a panel restarts its explanation.
      if (index < phaseIndex) for (const phase of step.phases.slice(index)) if (phase.until.type === "page") delete facts.pages![phase.until.id];
      if (index !== phaseIndex) await publish(index);
    };
    reconcileHudModeRef.current = () => { queue = queue.then(reconcile).catch(fail); };
    async function subscribe<T>(event: string, handler: (payload: T) => void) {
      const stop = await listen<T>(event, e => handler(e.payload));
      if (disposed) stop(); else unlisten.push(stop);
    }
    // Return whether Next handled paging (including a failed page advance). When false, the caller checks completion conditions.
    advanceRef.current = async () => {
      if (!env || disposed) return false;
      try {
        await queue;
        await reconcile();
        const until = step?.phases[phaseIndex]?.until;
        if (until?.type !== "page") return false;
        facts.pages![until.id] = true;
        await reconcile();
        return true;
      } catch (error) { fail(error); return true; }
    };
    checkRef.current = async () => {
      if (!env || disposed) return false;
      try {
        await queue;
        if (inRoom) return false;
        if (!step) return true;
        await reconcile();
        // For steps with completion conditions, check those conditions directly rather than the stage (open panel). Next remains available even after confirmation closes the panel.
        const last = step.phases.length - 1;
        if ((phaseIndex !== last && !step.complete) || !(passed.has(last) || await evaluate(step.phases[last].until, env))) return false;
        await execute(step.beforeCheck ?? [], env);
        if (step.complete && !await evaluate(step.complete, env)) return false;
        await execute(step.afterCheck ?? [], env);
        checkpoint();
        return true;
      } catch (error) { fail(error); return false; }
    };
    void (async () => {
      if (step && home) {
        await subscribe<InteriorStateEvent>(IPC_EVENT_INTERIOR_STATE, state => {
          if (disposed || !current?.active || state.kind !== "household" || state.is_menu) return;
          // 入室を要求しただけでは達成にしない。退出しても見た内容はこのステップの間だけ保持する。
          if (state.active && state.reason === "entered" && state.household_id != null && state.powered != null) {
            const entered = { householdId: state.household_id, powered: state.powered };
            inRoom = true;
            setVisit(entered);
            queue = queue.then(async () => { facts.homeVisit = entered; await reconcile(); }).catch(fail);
          } else if (!state.active) {
            inRoom = false;
            setVisit(undefined);
          }
        });
        await subscribe<{ executing: boolean }>("epoch:executing", data => {
          if (!data.executing && step.phases[phaseIndex]?.world.camera) {
            queue = queue.then(() => publish(phaseIndex)).catch(fail);
          }
        });
      }
      await subscribe<Observation>(GUIDE_OBSERVE, data => {
        if (!current?.active || data.runId !== runId || data.revision !== current.revision) return;
        if (data.expansionBounds) {
          const until = step?.phases[phaseIndex]?.until;
          const bounds = data.expansionBounds;
          if (until?.type === "window" && until.window === "city_expansion_proposal" && bounds.length === 4 && bounds.every(Number.isFinite)) {
            expansionCenter = [(bounds[0] + bounds[2]) / 2, (bounds[1] + bounds[3]) / 2];
          }
          return;
        }
        if (data.label && data.window) {
          facts.windows[data.label] = { window: data.window, visible: data.visible === true, entity: data.entity };
          if (data.window === "path_build" && !data.visible) { delete facts.pathVariant; delete facts.pathShape; }
        }
        if (data.pathVariant !== undefined) facts.pathVariant = data.pathVariant;
        if (data.pathShape) facts.pathShape = data.pathShape;
        if (data.savedPaths?.length === 1 && current.world.path?.bind) {
          stored.bindings[current.world.path.bind] = { kind: "paths", id: data.savedPaths[0] }; checkpoint();
        }
        queue = queue.then(reconcile).catch(fail);
      });
      await subscribe<{ label: string; window: string; entity?: number; visible: boolean }>("tutorial:window_visibility", data => {
        facts.windows[data.label] = data;
        if (data.window === "path_build" && !data.visible) { delete facts.pathVariant; delete facts.pathShape; }
        queue = queue.then(reconcile).catch(fail);
      });
      await subscribe("graphic-reconnected", () => { if (current) void applyToUnity(current).catch(fail); });
      await subscribe<{ request?: boolean }>(GUIDE_QUERY, payload => { if (payload.request && current) void emit(GUIDE_STATE, current).catch(fail); });
      env = await createEnvironment(base, saveId, stored.bindings, stored.pendingCreates!, facts, master, checkpoint, assertCurrent);
      if (!stored.setupDone) {
        await publish(-1, true);
        if (!stored.setupDone) { await execute(definition.setup ?? [], env); stored.setupDone = true; checkpoint(); }
      }
      assertCurrent();
      await publish(step ? await findPhase(step, env, passed) : 0);
      setReady(true);
    })().catch(fail);
    return () => {
      reconcileHudModeRef.current = null;
      disposed = true; unlisten.forEach(stop => stop()); checkRef.current = async () => false; advanceRef.current = async () => false;
      const cleared: Snapshot = { active: false, runId, revision: (current?.revision ?? 0) + 1, saveId, scenario, stepId: "", phaseId: "", ui: idleUi, world: { mode: "observe" } };
      acceptSnapshot(cleared);
      void emit(GUIDE_STATE, cleared).catch(console.error);
      void sendTutorialGuide(cleared).catch(console.error);
    };
  }, [active, scenario, stepNumber, saveId, base, attempt, definition, step, master]);

  return { managed: !!step, hasSetup: !!definition?.setup, ready: definition ? ready : true, failed, textKey, debug, visit,
    check: () => checkRef.current(), advance: () => advanceRef.current(), retry: () => setAttempt(a => a + 1) };
}
