/**
 * 人間関係ウィンドウ。選んだ市民から、家族・同僚・クラスメイト・ご近所の人を出していく図。
 *
 * - 人をクリックすると、その人の父・母・子・配偶者を出す(`/api/v1/citizens/{id}/relations?kind=family`)。
 * - 人の「同僚」「クラスメイト」と世帯の枠の「ご近所」は、まだ出ていない人を出す(表示中の人を exclude に渡す)。
 * - 表示中の人のうち同じ世帯の人を点線の枠で囲む。線は出した元の人から引く(ご近所は元の世帯の枠から)。
 * - 同時に出すのは MAX_PEOPLE 人まで。出た人・クリックした人・ボタンを押した人(ご近所は枠の全員)に触れた順を付け、
 *   超えたら古い人から消す。
 * - 市内にいない市民は ID だけを出す。クリックすると記録にある親と子だけが出る。
 * - 配置は小さなばねの計算で決める(線で引き合い、人どうしは離れ、同じ世帯は寄り合い、親は子の上)。新しい人は出した元の
 *   位置から生まれる。図はウィンドウに収まるよう縮める。
 */
import { useCallback, useEffect, useRef, useState, type MouseEvent } from "react";
import { useTranslation } from "react-i18next";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { citizenFaceUrl, citySkinTone } from "../../utils/citizenFace";
import { useCitizenPortraitSettings } from "../../hooks/useCitizenPortraitSettings";
import { useHintbarText } from "../../utils/hintbar";
import { playSound } from "../../utils/playSound";
import okSound from "../../assets/sounds/ok.mp3";
import "./CitizenRelationsWindow.css";

const MAX_PEOPLE = 20;
const PICK_COUNT = 5; // 同僚・クラスメイトを1回に出す人数
const NEIGHBOR_HOUSEHOLDS = 3; // ご近所を1回に出す世帯数

// 図の寸法(図の座標。縮めるときは全体を同じ倍率で縮める)。人の位置は顔の中心。
const NODE_HALF_WIDTH = 58;
const NODE_TOP = 30;
const NODE_BOTTOM = 84;
const BOX_PAD = 8;
const FIT_MARGIN = 24;

type Kind = "family" | "coworker" | "classmate" | "neighbor";
type Relation = "parent" | "spouse" | "coworker" | "classmate";

type ApiPerson = {
  citizen_id: number;
  present: boolean;
  relation?: "mother" | "father" | "spouse" | "child" | Kind;
  name?: string;
  age?: number;
  gender?: number;
  household_agent_id?: number;
  has_employer?: boolean;
  has_school?: boolean;
  has_home?: boolean;
};

type RelationsResponse = { citizen: ApiPerson | null; people: ApiPerson[] };

type Person = ApiPerson & { touched: number; x: number; y: number; vx: number; vy: number; leaving: boolean };

/** parent は a が親、b が子。ほかは a が出した元の人。 */
type Link = { a: number; b: number; relation: Relation };

type Graph = {
  people: Map<number, Person>;
  links: Link[];
  neighborLinks: { a: number; b: number }[]; // 世帯ID どうし
  touchSeq: number;
};

type Camera = { x: number; y: number; scale: number };

type Box = { household: number; members: Person[]; minX: number; minY: number; maxX: number; maxY: number; hasHome: boolean };

export function CitizenRelationsWindow({ apiBaseUrl, citizenId }: { apiBaseUrl: string; citizenId: number }) {
  const { t } = useTranslation();
  useHintbarText(t("hint.citizenRelations"));
  const portrait = useCitizenPortraitSettings(apiBaseUrl);
  const graph = useRef<Graph>({ people: new Map(), links: [], neighborLinks: [], touchSeq: 0 });
  const camera = useRef<Camera>({ x: 0, y: 0, scale: 1 });
  const stageRef = useRef<HTMLDivElement>(null);
  const size = useRef({ width: 0, height: 0 });
  const frame = useRef<number | null>(null);
  const busy = useRef(false);
  const faces = useRef(new Map<string, string>());
  const [, setTick] = useState(0);

  const animate = useCallback(() => {
    if (frame.current !== null) return;
    const loop = () => {
      const moving = step(graph.current);
      const panning = follow(camera.current, fitCamera(graph.current, size.current));
      setTick((tick) => tick + 1);
      frame.current = moving || panning ? requestAnimationFrame(loop) : null;
    };
    frame.current = requestAnimationFrame(loop);
  }, []);

  useEffect(() => () => {
    if (frame.current !== null) cancelAnimationFrame(frame.current);
    frame.current = null;
  }, []);

  useEffect(() => {
    const stage = stageRef.current;
    if (!stage) return;
    const observer = new ResizeObserver(([entry]) => {
      size.current = { width: entry.contentRect.width, height: entry.contentRect.height };
      animate();
    });
    observer.observe(stage);
    return () => observer.disconnect();
  }, [animate]);

  const expand = useCallback(async (kind: Kind, sourceId: number, household?: number) => {
    if (busy.current) return;
    busy.current = true;
    try {
      const shown = [...graph.current.people.values()].filter((p) => !p.leaving).map((p) => p.citizen_id);
      const query = new URLSearchParams({ kind });
      if (kind !== "family") {
        query.set("count", String(kind === "neighbor" ? NEIGHBOR_HOUSEHOLDS : PICK_COUNT));
        for (const id of shown) query.append("exclude", String(id));
      }
      const url = buildApiUrl(apiBaseUrl, `/api/v1/citizens/${sourceId}/relations?${query.toString()}`);
      const response = await fetchApi<RelationsResponse>(url);
      if (response.citizen) {
        merge(graph.current, response, kind, sourceId, household);
        animate();
      }
    } catch (error) {
      console.error(error);
    } finally {
      busy.current = false;
    }
  }, [apiBaseUrl, animate]);

  useEffect(() => {
    void expand("family", citizenId);
  }, [citizenId, expand]);

  function press(event: MouseEvent, kind: Kind, sourceId: number, household?: number) {
    event.stopPropagation();
    playSound(okSound);
    void expand(kind, sourceId, household);
  }

  function face(person: Person): string | undefined {
    if (!portrait || person.gender === undefined || person.age === undefined) return undefined;
    const key = `${person.citizen_id}:${person.gender}:${person.age}`;
    let url = faces.current.get(key);
    if (!url) {
      url = citizenFaceUrl({
        citizenId: person.citizen_id,
        gender: person.gender,
        age: person.age,
        ...citySkinTone(portrait.climate),
        cityLanguage: portrait.cityLanguage,
      });
      faces.current.set(key, url);
    }
    return url;
  }

  const { people, links, neighborLinks } = graph.current;
  const boxes = householdBoxes(people);
  const boxOf = new Map(boxes.map((box) => [box.household, box]));
  const cam = camera.current;
  const width = size.current.width;
  const height = size.current.height;

  return (
    <div className="citizen-relations" ref={stageRef}>
      <div
        className="citizen-relations-world"
        style={{ transform: `translate(${width / 2}px, ${height / 2}px) scale(${cam.scale}) translate(${-cam.x}px, ${-cam.y}px)` }}
      >
        <svg className="citizen-relations-lines" aria-hidden="true">
          {boxes.map((box) => (
            <rect
              key={box.household}
              className="citizen-relations-box"
              x={box.minX}
              y={box.minY}
              width={box.maxX - box.minX}
              height={box.maxY - box.minY}
            />
          ))}
          {neighborLinks.map(({ a, b }) => {
            const from = boxOf.get(a);
            const to = boxOf.get(b);
            if (!from || !to) return null;
            return (
              <LinkLine
                key={`n:${a}:${b}`}
                className="citizen-relations-link citizen-relations-link--neighbor"
                x1={(from.minX + from.maxX) / 2}
                y1={(from.minY + from.maxY) / 2}
                x2={(to.minX + to.maxX) / 2}
                y2={(to.minY + to.maxY) / 2}
                label={t("citizenRelations.neighbor")}
              />
            );
          })}
          {links.map(({ a, b, relation }) => {
            const from = people.get(a);
            const to = people.get(b);
            if (!from || !to) return null;
            return (
              <LinkLine
                key={`${relation}:${a}:${b}`}
                className={`citizen-relations-link${from.leaving || to.leaving ? " citizen-relations-leaving" : ""}`}
                x1={from.x}
                y1={from.y}
                x2={to.x}
                y2={to.y}
                label={t(`citizenRelations.${relation}`)}
              />
            );
          })}
        </svg>
        {boxes.filter((box) => box.hasHome).map((box) => (
          <button
            key={`b:${box.household}`}
            className="citizen-relations-key citizen-relations-neighbor-key"
            type="button"
            data-guide="citizenRelations.neighbor"
            style={{ left: box.maxX, top: box.minY }}
            onClick={(event) => press(event, "neighbor", box.members[0].citizen_id, box.household)}
          >
            {t("citizenRelations.neighbor")}
          </button>
        ))}
        {[...people.values()].map((person) => (
          <div
            key={person.citizen_id}
            className={`citizen-relations-person${person.leaving ? " citizen-relations-leaving" : ""}`}
            style={{ left: person.x, top: person.y }}
            data-guide="citizenRelations.person"
            onClick={() => void expand("family", person.citizen_id)}
          >
            {person.present ? (
              <>
                <img className="citizen-relations-face" src={face(person)} alt="" />
                <span className="citizen-relations-name">{person.name}</span>
                <span className="citizen-relations-age">{t("citizen.ageValue", { age: person.age })}</span>
                {(person.has_employer || person.has_school) && (
                  <span className="citizen-relations-keys">
                    {person.has_employer && (
                      <button
                        className="citizen-relations-key"
                        type="button"
                        data-guide="citizenRelations.coworker"
                        onClick={(event) => press(event, "coworker", person.citizen_id)}
                      >
                        {t("citizenRelations.coworker")}
                      </button>
                    )}
                    {person.has_school && (
                      <button
                        className="citizen-relations-key"
                        type="button"
                        data-guide="citizenRelations.classmate"
                        onClick={(event) => press(event, "classmate", person.citizen_id)}
                      >
                        {t("citizenRelations.classmate")}
                      </button>
                    )}
                  </span>
                )}
              </>
            ) : (
              <span className="citizen-relations-departed">#{person.citizen_id}</span>
            )}
          </div>
        ))}
      </div>
    </div>
  );
}

function LinkLine({ className, x1, y1, x2, y2, label }: {
  className: string; x1: number; y1: number; x2: number; y2: number; label: string;
}) {
  return (
    <g className={className}>
      <line x1={x1} y1={y1} x2={x2} y2={y2} />
      <text x={(x1 + x2) / 2} y={(y1 + y2) / 2} textAnchor="middle" dominantBaseline="middle">{label}</text>
    </g>
  );
}

/** 応答の人を図に足し、触れた順を付け直して、上限を超えた古い人を消す。 */
function merge(graph: Graph, response: RelationsResponse, kind: Kind, sourceId: number, household?: number) {
  const { people } = graph;
  const origin = people.get(sourceId);
  const place = origin ?? { x: 0, y: 0 };
  const upsert = (data: ApiPerson) => {
    const known = people.get(data.citizen_id);
    if (known && !known.leaving) {
      Object.assign(known, data);
      return known;
    }
    const angle = Math.random() * Math.PI * 2;
    const person: Person = {
      ...data,
      touched: 0,
      x: place.x + Math.cos(angle) * 8,
      y: place.y + Math.sin(angle) * 8,
      vx: Math.cos(angle) * 9,
      vy: Math.sin(angle) * 9,
      leaving: false,
    };
    people.set(data.citizen_id, person);
    return person;
  };

  const source = upsert({ ...response.citizen!, relation: undefined });
  for (const data of response.people) {
    const person = upsert(data);
    person.touched = ++graph.touchSeq;
    const id = person.citizen_id;
    if (data.relation === "mother" || data.relation === "father") addLink(graph, { a: id, b: sourceId, relation: "parent" });
    else if (data.relation === "child") addLink(graph, { a: sourceId, b: id, relation: "parent" });
    else if (data.relation === "spouse") addLink(graph, { a: sourceId, b: id, relation: "spouse" });
    else if (data.relation === "coworker" || data.relation === "classmate") addLink(graph, { a: sourceId, b: id, relation: data.relation });
    else if (data.relation === "neighbor" && household !== undefined && data.household_agent_id !== undefined
      && !graph.neighborLinks.some((l) => l.a === household && l.b === data.household_agent_id)) {
      graph.neighborLinks.push({ a: household, b: data.household_agent_id });
    }
  }
  const sources = kind === "neighbor"
    ? [...people.values()].filter((p) => !p.leaving && p.household_agent_id === household)
    : [source];
  for (const person of sources) person.touched = ++graph.touchSeq;

  const staying = [...people.values()].filter((p) => !p.leaving).sort((p, q) => q.touched - p.touched);
  for (const person of staying.slice(MAX_PEOPLE)) {
    person.leaving = true;
    window.setTimeout(() => {
      if (people.get(person.citizen_id) !== person) return;
      people.delete(person.citizen_id);
      graph.links = graph.links.filter((l) => people.has(l.a) && people.has(l.b));
    }, 300);
  }
  const live = new Set([...people.values()].filter((p) => !p.leaving).map((p) => p.household_agent_id));
  graph.neighborLinks = graph.neighborLinks.filter((l) => live.has(l.a) && live.has(l.b));
}

function addLink(graph: Graph, link: Link) {
  if (!graph.links.some((l) => l.a === link.a && l.b === link.b && l.relation === link.relation)) graph.links.push(link);
}

/** 人の集まりを囲む枠。 */
function extent(members: Person[]) {
  return {
    minX: Math.min(...members.map((p) => p.x)) - NODE_HALF_WIDTH - BOX_PAD,
    minY: Math.min(...members.map((p) => p.y)) - NODE_TOP - BOX_PAD,
    maxX: Math.max(...members.map((p) => p.x)) + NODE_HALF_WIDTH + BOX_PAD,
    maxY: Math.max(...members.map((p) => p.y)) + NODE_BOTTOM + BOX_PAD,
  };
}

/** 表示中の人を世帯ごとにまとめた枠。市内にいない人は世帯を持たないので枠に入らない。 */
function householdBoxes(people: Map<number, Person>): Box[] {
  const groups = new Map<number, Person[]>();
  for (const person of people.values()) {
    if (person.leaving || !person.present || person.household_agent_id === undefined) continue;
    const members = groups.get(person.household_agent_id) ?? [];
    members.push(person);
    groups.set(person.household_agent_id, members);
  }
  return [...groups.entries()].map(([household, members]) => ({
    household,
    members,
    ...extent(members),
    hasHome: members.some((p) => p.has_home),
  }));
}

// ばねの強さと長さ(図の座標、1フレームあたり)。
const REPULSION = 14000;
const MIN_GAP = 136; // これより近い人どうしは強く押し離す(人の幅と同じくらい)
const COLLISION = 0.3;
const BOX_GAP = 24; // 世帯の枠どうしの間隔
const BOX_PUSH = 0.2;
const LINK_LENGTH = 150;
const LINK_STRENGTH = 0.02;
const NEIGHBOR_LENGTH = 300;
const HOUSEHOLD_STRENGTH = 0.04;
const GENERATION_GAP = 120;
const GRAVITY = 0.004;
const DAMPING = 0.82;
const REST_SPEED = 0.05;

/** 1フレーム分動かす。まだ動いている人がいれば true。 */
function step(graph: Graph): boolean {
  const nodes = [...graph.people.values()].filter((p) => !p.leaving);
  const force = new Map(nodes.map((p) => [p.citizen_id, { x: -p.x * GRAVITY, y: -p.y * GRAVITY }]));
  const push = (p: Person, fx: number, fy: number) => {
    const f = force.get(p.citizen_id);
    if (f) { f.x += fx; f.y += fy; }
  };
  for (let i = 0; i < nodes.length; i++) {
    for (let j = i + 1; j < nodes.length; j++) {
      const dx = nodes[j].x - nodes[i].x || 0.1;
      const dy = nodes[j].y - nodes[i].y || 0.1;
      const d2 = Math.max(dx * dx + dy * dy, 400);
      const d = Math.sqrt(d2);
      const f = REPULSION / d2 / d + Math.max(MIN_GAP - d, 0) * COLLISION / d;
      push(nodes[i], -dx * f, -dy * f);
      push(nodes[j], dx * f, dy * f);
    }
  }
  for (const { a, b, relation } of graph.links) {
    const p = graph.people.get(a);
    const q = graph.people.get(b);
    if (!p || !q || p.leaving || q.leaving) continue;
    const dx = q.x - p.x;
    const dy = q.y - p.y;
    const d = Math.max(Math.hypot(dx, dy), 1);
    const f = (d - LINK_LENGTH) * LINK_STRENGTH / d;
    push(p, dx * f, dy * f);
    push(q, -dx * f, -dy * f);
    if (relation === "parent" && dy < GENERATION_GAP) {
      const lift = (GENERATION_GAP - dy) * LINK_STRENGTH;
      push(p, 0, -lift);
      push(q, 0, lift);
    }
  }
  // 世帯(市内にいない人は1人ずつ)を1つの枠として、寄り合わせ、重なった枠どうしを押し離す。
  const groups = new Map<string, Person[]>();
  for (const p of nodes) {
    const key = p.present && p.household_agent_id !== undefined ? `h${p.household_agent_id}` : `c${p.citizen_id}`;
    groups.set(key, [...(groups.get(key) ?? []), p]);
  }
  const boxes = [...groups.entries()].map(([key, members]) => {
    const box = extent(members);
    return { key, members, ...box, cx: (box.minX + box.maxX) / 2, cy: (box.minY + box.maxY) / 2 };
  });
  for (const box of boxes) {
    const mx = box.members.reduce((sum, p) => sum + p.x, 0) / box.members.length;
    const my = box.members.reduce((sum, p) => sum + p.y, 0) / box.members.length;
    for (const p of box.members) push(p, (mx - p.x) * HOUSEHOLD_STRENGTH, (my - p.y) * HOUSEHOLD_STRENGTH);
  }
  for (let i = 0; i < boxes.length; i++) {
    for (let j = i + 1; j < boxes.length; j++) {
      const a = boxes[i];
      const b = boxes[j];
      const ox = Math.min(a.maxX, b.maxX) - Math.max(a.minX, b.minX) + BOX_GAP;
      const oy = Math.min(a.maxY, b.maxY) - Math.max(a.minY, b.minY) + BOX_GAP;
      if (ox <= 0 || oy <= 0) continue;
      const fx = ox < oy ? Math.sign(b.cx - a.cx || 1) * ox * BOX_PUSH : 0;
      const fy = ox < oy ? 0 : Math.sign(b.cy - a.cy || 1) * oy * BOX_PUSH;
      for (const p of a.members) push(p, -fx, -fy);
      for (const p of b.members) push(p, fx, fy);
    }
  }
  const byHousehold = new Map(boxes.map((box) => [box.key, box]));
  for (const { a, b } of graph.neighborLinks) {
    const p = byHousehold.get(`h${a}`);
    const q = byHousehold.get(`h${b}`);
    if (!p || !q) continue;
    const dx = q.cx - p.cx;
    const dy = q.cy - p.cy;
    const d = Math.max(Math.hypot(dx, dy), 1);
    const f = (d - NEIGHBOR_LENGTH) * LINK_STRENGTH / d;
    for (const m of p.members) push(m, dx * f / p.members.length, dy * f / p.members.length);
    for (const m of q.members) push(m, -dx * f / q.members.length, -dy * f / q.members.length);
  }
  let moving = false;
  for (const p of nodes) {
    const f = force.get(p.citizen_id)!;
    p.vx = (p.vx + f.x) * DAMPING;
    p.vy = (p.vy + f.y) * DAMPING;
    p.x += p.vx;
    p.y += p.vy;
    if (Math.abs(p.vx) > REST_SPEED || Math.abs(p.vy) > REST_SPEED) moving = true;
  }
  return moving;
}

/** 表示中の人が全員ウィンドウに収まるカメラ。等倍より大きくはしない。 */
function fitCamera(graph: Graph, size: { width: number; height: number }): Camera {
  const nodes = [...graph.people.values()].filter((p) => !p.leaving);
  if (!nodes.length || !size.width || !size.height) return { x: 0, y: 0, scale: 1 };
  const { minX, minY, maxX, maxY } = extent(nodes);
  const scale = Math.min(1, (size.width - FIT_MARGIN * 2) / (maxX - minX), (size.height - FIT_MARGIN * 2) / (maxY - minY));
  return { x: (minX + maxX) / 2, y: (minY + maxY) / 2, scale: Math.max(scale, 0.2) };
}

/** カメラを目標へ少し寄せる。まだ離れていれば true。 */
function follow(camera: Camera, target: Camera): boolean {
  camera.x += (target.x - camera.x) * 0.15;
  camera.y += (target.y - camera.y) * 0.15;
  camera.scale += (target.scale - camera.scale) * 0.15;
  return Math.abs(target.x - camera.x) > 0.5 || Math.abs(target.y - camera.y) > 0.5 || Math.abs(target.scale - camera.scale) > 0.002;
}
