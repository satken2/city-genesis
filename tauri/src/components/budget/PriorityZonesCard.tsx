import { useEffect, useMemo, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { describeError } from "../../utils/errors";
import { EpochLockedFields } from "../common/EpochLockedFields";
import { buildPolygonPath, type CityMapPolygonItem, type CityMapViewState } from "../map/CityMapCanvas";
import { paintThroughScratch } from "../map/paintThroughScratch";

type District = CityMapPolygonItem & { zone_id: number; name: string };
type Settings = { priority_zones: Record<number, number[]> };
const endpoint = "/api/v1/city/public-service-priority-zones";
const PRIORITY_FILL_ALPHA = 0.28;

export function usePriorityZones(apiBaseUrl: string, productId: number | undefined, refreshKey: number, enabled: boolean) {
  const [districts, setDistricts] = useState<District[]>([]);
  const [settings, setSettings] = useState<Settings["priority_zones"]>({});
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [overlayVersion, setOverlayVersion] = useState(0);
  const scratchRef = useRef<HTMLCanvasElement | null>(null);

  useEffect(() => {
    if (!enabled) return;
    const controller = new AbortController();
    const { signal } = controller;
    setError(null);
    setSettings({});
    Promise.all([
      fetchApi<{ zones: District[] }>(buildApiUrl(apiBaseUrl, "/api/v1/zones/?include_outside=false"), { signal }),
      fetchApi<Settings>(buildApiUrl(apiBaseUrl, endpoint), { signal }),
    ]).then(([list, data]) => {
      if (signal.aborted) return;
      setDistricts(list.zones);
      setSettings(data.priority_zones);
    }).catch(err => {
      if (!signal.aborted) setError(describeError(err));
    });
    return () => controller.abort();
  }, [apiBaseUrl, enabled, refreshKey]);

  const selected = enabled && productId !== undefined ? settings[productId] : undefined;
  const ids = useMemo(() => new Set(selected), [selected]);
  const outlines = useMemo(() => districts.filter(zone => ids.has(zone.zone_id))
    .map(zone => ({ color: zone.color, path: buildPolygonPath([zone], false) })), [districts, ids]);
  useEffect(() => setOverlayVersion(v => v + 1), [outlines]);

  function draw(ctx: CanvasRenderingContext2D, view: CityMapViewState) {
    if (!outlines.length) return;
    const style = getComputedStyle(document.documentElement);
    const fill = style.getPropertyValue("--flat-warn").trim();
    const wellBg = style.getPropertyValue("--ui-well-bg").trim();
    const accent = style.getPropertyValue("--ui-accent").trim();
    // Fill with a uniform translucent yellow separate from district colors so priority areas stand out over coverage blue/red.
    scratchRef.current ??= document.createElement("canvas");
    paintThroughScratch(ctx, scratchRef.current, PRIORITY_FILL_ALPHA, s => {
      s.fillStyle = fill;
      for (const { path } of outlines) s.fill(path);
    });
    ctx.save();
    ctx.lineJoin = "round";
    for (const { color, path } of outlines) {
      ctx.strokeStyle = wellBg;
      ctx.lineWidth = 5 / view.zoom;
      ctx.stroke(path);
      ctx.strokeStyle = color || accent;
      ctx.lineWidth = 3 / view.zoom;
      ctx.stroke(path);
    }
    ctx.restore();
  }

  async function toggle(zoneId: number) {
    if (saving || productId === undefined || !selected) return;
    const next = ids.has(zoneId) ? selected.filter(id => id !== zoneId) : [...selected, zoneId];
    setSaving(true);
    setError(null);
    try {
      const result = await fetchApi<Settings>(buildApiUrl(apiBaseUrl, endpoint), {
        method: "PATCH",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ priority_zones: { [productId]: next } }),
      });
      setSettings(result.priority_zones);
    } catch (err) {
      setError(describeError(err));
    } finally {
      setSaving(false);
    }
  }

  return { districts, ids, available: selected !== undefined, saving, error, toggle, draw, overlayVersion };
}

export function PriorityZonesCard({ priority, readOnly }: {
  priority: ReturnType<typeof usePriorityZones>;
  readOnly: boolean;
}) {
  const { t } = useTranslation();
  return (
    <section className="psp-card psp-priority">
      <strong>{t("publicFacilities.priorityZones")}</strong>
      <span>{t(priority.districts.length ? "publicFacilities.priorityHelp" : "publicFacilities.noDistricts")}</span>
      <EpochLockedFields>
        <div className="psp-priority__zones">
          {priority.districts.map(zone => (
            <button key={zone.zone_id} type="button" data-guide="public-service-priority"
              aria-pressed={priority.ids.has(zone.zone_id)} disabled={readOnly || priority.saving}
              onClick={() => void priority.toggle(zone.zone_id)}>
              <span aria-hidden="true" style={{ backgroundColor: zone.color ?? "var(--ui-accent)" }} />
              {zone.name}
            </button>
          ))}
        </div>
      </EpochLockedFields>
    </section>
  );
}
