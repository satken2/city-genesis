/** Scenarios combine a finite set of actions/conditions. Accept neither arbitrary code nor API URLs. */
export type Policy = "highlight" | "related" | "strict";
export type Resource = "paths" | "parcels" | "buildings" | "agents" | "zones" | "city" | "budgets" | "lines" | "tutorial";
export type Value = null | boolean | number | string | Value[] | { [key: string]: Value };
export type Ref = { kind: Resource; id: number };
export type Bindings = Record<string, Ref>;
export type Match = { field: string; equals?: Value; notEquals?: Value; oneOf?: Value[]; greaterThan?: number };
export type Condition =
  | { type: "ack" }
  | { type: "page"; id: string }
  | { type: "all" | "any"; conditions: Condition[] }
  | { type: "window"; window: string; target?: string }
  | { type: "pathVariant"; value: Value }
  | { type: "pathPoints"; count: number; phase?: string }
  | { type: "hudMode"; mode: "bulldozer" }
  | { type: "homeVisit"; target: string; powered: boolean }
  | { type: "entity"; resource: Resource; where: Match[]; bind?: string; target?: string }
  | { type: "budgetRatio"; category: string; min: number }
  | { type: "connected"; from: string; to: string; terminal: string; where: Match[] };
export type Action =
  | { type: "create"; resource: "paths" | "parcels" | "zones" | "buildings"; bind: string; body: Record<string, Value> }
  | { type: "completeConstruction"; target: string }
  | { type: "scenarioAction"; scenario: string; action: string }
  | { type: "reload" };
/** target は地表（水上では水面）からの相対高を含む [x, y, z]。yaw は北から時計回り、pitch は俯角（lookUp なら仰角）。 */
export type CameraGuide = {
  target: number[]; distance: number; yaw: number; pitch: number; lookUp?: boolean;
  /** 定義では道路を参照し、Unity へは解決済みの道路 ID を渡す。事故車が未配置なら target を使う。 */
  accidentPath?: { $ref: string } | number;
};
export type WorldGuide = {
  mode: "observe" | "blocked" | "path";
  markers?: number[][];
  /** With auto, the player draws an automatic route, which may take any shape between the two points. */
  path?: { points: number[][]; radius: number; variant: Value; auto?: true; bind?: string };
  /** Where the given building is placed. Unity places it freely and snaps the center onto point within radius. */
  building?: { point: number[]; radius: number; variant: Value };
  camera?: CameraGuide;
  /** Show the night view while this stage is active. Unity turns it off when a later stage does not request it. */
  night?: boolean;
};
export type Phase = {
  id: string;
  textKey: string;
  ui: { policy: Policy; allow: string[]; highlight: string[]; hideLayer?: "alert" };
  world: WorldGuide;
  until: Condition;
};
export type GuideStep = { id: string; legacyStep: number; phases: Phase[]; beforeCheck?: Action[]; complete?: Condition; afterCheck?: Action[] };
export type Definition = { version: 1; id: string; setup?: Action[]; steps: GuideStep[] };
export type Facts = {
  windows: Record<string, { window: string; visible: boolean; entity?: number }>;
  pathVariant?: number;
  pathShape?: { selected_points: number[][]; phase: string; is_curved?: boolean };
  /** Persistent HUD mode (bulldozer). Unset in normal state. */
  hudMode?: "bulldozer";
  homeVisit?: { householdId: number; powered: boolean };
  /** Pages advanced through Next (`page` condition IDs). Reset to empty when restarting a step. */
  pages?: Record<string, boolean>;
};
export type Snapshot = {
  active: boolean; runId: string; revision: number; saveId: string; scenario: string;
  stepId: string; phaseId: string; ui: Phase["ui"]; world: WorldGuide;
};
export interface Environment {
  bindings: Bindings;
  pendingCreates: Record<string, boolean>;
  facts: Facts;
  constants: Record<string, unknown>;
  read(resource: Resource, id?: number): Promise<Record<string, unknown>[]>;
  create(resource: string, body: unknown): Promise<number>;
  complete(ref: Ref): Promise<void>;
  scenarioAction?(scenario: string, action: string): Promise<void>;
  reload(): Promise<void>;
  checkpoint(): void;
  assertCurrent(): void;
}
