/** Diorama endpoints of the core. Available only while the city is played as a diorama. */
import { buildApiUrl, fetchApi } from "../../utils/api";

export type PaintedParcel = {
  parcel_id: number;
  allowed_bd_mask: number;
  limit_height: number | null;
  polygon: [number, number][];
};

/** Citywide demand and supply of the goods one building type provides, as floor area in square meters. */
export type GoodsBalance = {
  variant: number;
  product_id: number | null;
  /** Key under dioramaBrush.goods for goods that exist only in diorama mode. */
  goods_name: string | null;
  bd_type: number;
  demand: number;
  supply: number;
};

export type DioramaPlan = { parcels: PaintedParcel[]; goods: GoodsBalance[] };

/** Averages over resident households from 0 to 1. Null until a household has been evaluated. */
export type DioramaScore = Record<"satisfaction" | ScoreAxis, number | null>;
export const SCORE_AXES = ["wealth", "leisure", "health", "comfort"] as const;
export type ScoreAxis = (typeof SCORE_AXES)[number];

export type DioramaTurn = { epoch: number; current_date: number; population: number };

export type DioramaFinance = {
  funds: number;
  taxes: { category: number; amount: number; rate: number }[];
  costs: { category: number; amount: number }[];
};

const JSON_HEADERS = { "Content-Type": "application/json" };

export function fetchDioramaPlan(apiBaseUrl: string, signal?: AbortSignal): Promise<DioramaPlan> {
  return fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/diorama/plan"), { signal });
}

/** Paint regulations along a stroke. A null mask erases the paint. */
export function paintDiorama(apiBaseUrl: string, body: {
  points: [number, number][];
  radius: number;
  allowed_bd_mask: number | null;
  limit_height: number | null;
}): Promise<{ parcel_ids: number[]; building_ids: number[] }> {
  return fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/diorama/brush"), {
    method: "POST", headers: JSON_HEADERS, body: JSON.stringify(body),
  });
}

/** Advance one turn. Other requests wait for it instead of failing, so nothing on screen has to be locked. */
export function runDioramaTurn(apiBaseUrl: string): Promise<DioramaTurn> {
  return fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/diorama/turn"), { method: "POST" });
}

export function fetchDioramaScore(apiBaseUrl: string, signal?: AbortSignal): Promise<DioramaScore> {
  return fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/diorama/score"), { signal });
}

export function fetchDioramaFinance(apiBaseUrl: string, signal?: AbortSignal): Promise<DioramaFinance> {
  return fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/diorama/finance"), { signal });
}

export function saveDioramaTaxRates(apiBaseUrl: string, rates: Record<number, number>): Promise<DioramaFinance> {
  return fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/diorama/finance"), {
    method: "PATCH", headers: JSON_HEADERS, body: JSON.stringify({ rates }),
  });
}

export const totalAmount = (items: { amount: number }[]) => items.reduce((sum, item) => sum + item.amount, 0);
