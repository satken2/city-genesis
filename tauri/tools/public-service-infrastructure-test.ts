import assert from "node:assert/strict";
import {
  PRODUCT_ELECTRICITY,
  PRODUCT_HIGH_ELECTRICITY,
  PRODUCT_HIGH_WATER,
  PRODUCT_WATER_SUPPLY,
  PRODUCT_FIRE_SERVICE,
  STATUS_ACTIVE,
  STATUS_CONSTRUCTING,
  STATUS_PENDING,
  STATUS_SCHEDULED_CONSTRUCTION,
  VARIANT_IMPORT,
} from "../src/constants";
import {
  getPublicServiceCapacity,
  getPublicServiceFacilities,
  getPublicServiceInfrastructure,
  hasPublicServiceFacility,
} from "../src/components/budget/publicServiceInfrastructure";
import { isFacilityMissing, isSupplyMissing, sumTrade, TRADE_GAUGE, type SupplyGauge } from "../src/components/hud/usePublicServiceGauges";
import type { LogisticsHub } from "../src/components/budget/LogisticsPane";
import type { PublicFacilityAgent, PublicServiceSupply } from "../src/types";

const facility = (agent_id: number, production_capacity: number | null): PublicFacilityAgent => ({
  agent_id, production_capacity, name: String(agent_id), variant: 1, status: 1, reserves: 0, balance: 0, utilization_rate: 0.5,
});
const supply = (product_id: number, facilities: PublicFacilityAgent[]): PublicServiceSupply => ({
  product_id, free_supply: false, facilities, supply_capacity: 10, production: 9, demand: 8,
});
const supplies = {
  [PRODUCT_ELECTRICITY]: supply(PRODUCT_ELECTRICITY, [facility(1, 3000)]),
  [PRODUCT_HIGH_ELECTRICITY]: supply(PRODUCT_HIGH_ELECTRICITY, [facility(2, 2.5), facility(3, null)]),
  [PRODUCT_HIGH_WATER]: supply(PRODUCT_HIGH_WATER, [facility(4, 8)]),
};
assert.equal(getPublicServiceInfrastructure(PRODUCT_FIRE_SERVICE), undefined);
assert.equal(getPublicServiceInfrastructure(PRODUCT_WATER_SUPPLY)?.productId, PRODUCT_HIGH_WATER);
assert.equal(getPublicServiceInfrastructure(PRODUCT_WATER_SUPPLY)?.quantityScale, 1000);
assert.deepEqual(getPublicServiceFacilities(PRODUCT_ELECTRICITY, supplies).map(row => [row.agent_id, row.production_capacity]),
  [[1, 3000], [2, 2500], [3, null]], "変電所と発電所を並べ、MWhからkWhに揃える");
assert.deepEqual(getPublicServiceFacilities(PRODUCT_WATER_SUPPLY, supplies).map(row => [row.agent_id, row.production_capacity]), [[4, 8000]]);
assert.equal(supplies[PRODUCT_HIGH_ELECTRICITY].facilities![0].production_capacity, 2.5, "APIデータ自体は換算で書き換えない");
assert.deepEqual(getPublicServiceFacilities(PRODUCT_FIRE_SERVICE, supplies), []);
assert.deepEqual(getPublicServiceFacilities(PRODUCT_ELECTRICITY, {}), []);
const electricCapacity = (substation: number, powerPlant: number) => getPublicServiceCapacity(PRODUCT_ELECTRICITY, {
  [PRODUCT_ELECTRICITY]: { ...supplies[PRODUCT_ELECTRICITY], supply_capacity: substation },
  [PRODUCT_HIGH_ELECTRICITY]: { ...supplies[PRODUCT_HIGH_ELECTRICITY], supply_capacity: powerPlant },
});
assert.equal(electricCapacity(3000, 2), 2000, "発電容量が小さければ、MWhからkWhに換算した発電容量が上限になる");
assert.equal(electricCapacity(1000, 2), 1000, "変電容量が小さければ変電容量が上限になる");
assert.equal(getPublicServiceCapacity(PRODUCT_WATER_SUPPLY, {
  [PRODUCT_WATER_SUPPLY]: supply(PRODUCT_WATER_SUPPLY, []),
  [PRODUCT_HIGH_WATER]: { ...supplies[PRODUCT_HIGH_WATER], supply_capacity: 0.005 },
}), 5, "水道もKLからLに換算して小さい方を比較する");
assert.equal(getPublicServiceCapacity(PRODUCT_ELECTRICITY, {}), 0);
assert.equal(getPublicServiceCapacity(PRODUCT_ELECTRICITY, { [PRODUCT_ELECTRICITY]: supplies[PRODUCT_ELECTRICITY] }), 0,
  "高圧側の容量が無い場合は供給上限も0になる");

const row = (product_id: number, supply_capacity: number, constructing_count = 0): PublicServiceSupply => ({
  product_id, free_supply: false, supply_capacity, constructing_count, production: 0, demand: 0,
});
assert.equal(hasPublicServiceFacility(PRODUCT_ELECTRICITY, {
  [PRODUCT_ELECTRICITY]: row(PRODUCT_ELECTRICITY, 0, 1),
  [PRODUCT_HIGH_ELECTRICITY]: row(PRODUCT_HIGH_ELECTRICITY, 0, 1),
}), true, "発電所・変電所が両方とも建設中なら施設ありとみなす");
assert.equal(hasPublicServiceFacility(PRODUCT_ELECTRICITY, {
  [PRODUCT_ELECTRICITY]: row(PRODUCT_ELECTRICITY, 0, 1),
  [PRODUCT_HIGH_ELECTRICITY]: row(PRODUCT_HIGH_ELECTRICITY, 10, 0),
}), true, "片方が稼働中・もう片方が建設中でも施設ありとみなす");
assert.equal(hasPublicServiceFacility(PRODUCT_ELECTRICITY, {
  [PRODUCT_ELECTRICITY]: row(PRODUCT_ELECTRICITY, 0, 0),
  [PRODUCT_HIGH_ELECTRICITY]: row(PRODUCT_HIGH_ELECTRICITY, 0, 1),
}), false, "発電所だけ建設中で変電所が無い場合は不足のまま");
assert.equal(hasPublicServiceFacility(PRODUCT_WATER_SUPPLY, {
  [PRODUCT_WATER_SUPPLY]: row(PRODUCT_WATER_SUPPLY, 0, 1),
  [PRODUCT_HIGH_WATER]: row(PRODUCT_HIGH_WATER, 0, 1),
}), true, "水道も取水側・ポンプ側の両方が建設中なら施設ありとみなす");
assert.equal(hasPublicServiceFacility(PRODUCT_FIRE_SERVICE, {
  [PRODUCT_FIRE_SERVICE]: row(PRODUCT_FIRE_SERVICE, 0, 1),
}), true, "高圧インフラを持たないサービスは自身の建設中だけで施設ありになる");

const hub = (agent_id: number, variant: number, status: number, capacity = 100): LogisticsHub => ({
  agent_id, name: String(agent_id), variant, status, capacity, import_handled: 10, export_handled: 20, utilization: 0.2,
});
assert.deepEqual(sumTrade([
  hub(1, VARIANT_IMPORT, STATUS_ACTIVE, 500),
  hub(2, 401, STATUS_SCHEDULED_CONSTRUCTION, 100),
  hub(3, 401, STATUS_PENDING, 100),
]), { capacity: 0, handling: 0, hasFacility: false }, "支援拠点と計画中・保留中の拠点は数えない");
assert.deepEqual(sumTrade([
  hub(1, VARIANT_IMPORT, STATUS_ACTIVE, 500),
  hub(2, 404, STATUS_CONSTRUCTING, 0),
]), { capacity: 0, handling: 0, hasFacility: true }, "建設中の自前拠点は稼働能力0のまま施設ありとみなす");
assert.deepEqual(sumTrade([
  hub(1, 401, STATUS_ACTIVE, 100),
  hub(2, 402, STATUS_CONSTRUCTING, 200),
]), { capacity: 100, handling: 20, hasFacility: true }, "メーター用の能力と取扱量は稼働中だけで集計する");

const missingService = { load: 0, capacity: 0, hasFacility: false };
const gauges: SupplyGauge[] = [
  { ...missingService, id: PRODUCT_ELECTRICITY, freeSupply: true },
  { ...missingService, id: PRODUCT_WATER_SUPPLY, freeSupply: false },
  { ...missingService, id: TRADE_GAUGE },
];
assert.deepEqual(gauges.filter(isFacilityMissing).map(gauge => gauge.id), [PRODUCT_WATER_SUPPLY, TRADE_GAUGE],
  "電力だけ無限・無料供給なら水道と輸出入の警告は残る");
assert.equal(isSupplyMissing({ id: TRADE_GAUGE, load: 0, capacity: 0, hasFacility: true }), true, "建設中のみではメーターは×のまま");
assert.equal(isFacilityMissing({ id: TRADE_GAUGE, load: 0, capacity: 0, hasFacility: true }), false, "建設中があれば警告カードは消える");
assert.equal(isFacilityMissing({ id: TRADE_GAUGE, load: null, capacity: 0, hasFacility: false }), false, "取得前は欠如にしない");
console.log("PASS: infrastructure facility selection and capacity units");
