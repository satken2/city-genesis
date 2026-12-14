/**
 * Floating search bar, place card, and directions flow for the 2D city map.
 *
 * In the idle state, only the rounded search bar floats over the map; search candidates, selected place details,
 * and route directions appear in a separate vertical card below the bar. Clicking the map selects a place (or the
 * active origin/destination field when picking). Route results come from batch route calculations and are read-only.
 */

import { useCallback, useEffect, useRef, useState, type ReactNode, type RefObject } from "react";
import { useTranslation } from "react-i18next";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { readingArrow, resolveIntlLocale } from "../../utils/locale";
import { fetchRoadDetail } from "../road/roadApi";
import type { CityMapCanvasHandle, CityMapPointerEvent, CityMapViewState } from "./CityMapCanvas";
import { MapIcon } from "./CityMapControls";
import { drawMapRoute, type MapRoute } from "./mapRoute";
import "./CityMapNavigation.css";

/** road represents a named road (id=road_id, x/z=first road-name label position, polygon=[]). */
type Place = {
  kind: "agent" | "zone" | "stop" | "station" | "point" | "road";
  id: number; name: string; x: number; z: number;
  zone_id: number; zone_name: string; parcel_id: number | null; polygon: number[][];
};
type Status = { ready: boolean; busy: boolean; snapshot: string | null; session: string | null };
type Field = "origin" | "destination";
/** Highlight for the road selected in location search. Pass to CityMapCanvas's focusPathIds / focusColor. */
export type MapRoadFocus = { roadId: number; pathIds: number[]; color: string };

/** Minimum world-coordinate padding (m) around a search result so surrounding neighborhoods stay visible. */
const PLACE_FIT_MIN_PADDING_M = 400;
/** Minimum world-coordinate padding (m) when fitting a route or route leg. */
const ROUTE_FIT_MIN_PADDING_M = 60;

/** Candidate symbol. Roads represent linear places rather than areas or points, so use a different symbol. */
const placeGlyph = (p: Place) => (p.kind === "road" ? "═" : "⌖");

function usePlaceSearch({
  apiBaseUrl,
  value,
  label,
  listId,
  refresh,
  sessionKey,
  onSelect,
  onClear,
  onFocus,
}: {
  apiBaseUrl: string;
  value: Place | null;
  label: string;
  listId: string;
  refresh: string;
  sessionKey: string;
  onSelect: (p: Place) => void;
  onClear: () => void;
  onFocus?: () => void;
}) {
  const { t } = useTranslation();
  const [query, setQuery] = useState("");
  const [results, setResults] = useState<Place[]>([]);
  const [active, setActive] = useState(0);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState(false);
  const [open, setOpen] = useState(false);
  const editing = useRef(false);
  const prevSession = useRef(sessionKey);
  const name = (p: Place) => p.name || t("mapNavigation.unnamed", { id: p.id, kind: t(`mapNavigation.kind.${p.kind}`) });
  const nameRef = useRef(name);
  nameRef.current = name;

  // Reset typed text and dropdown state when switching to a different save/session (not on initial status load).
  useEffect(() => {
    if (prevSession.current && sessionKey && prevSession.current !== sessionKey) {
      setQuery("");
      setResults([]);
      setOpen(false);
      setBusy(false);
      setError(false);
    }
    if (sessionKey) prevSession.current = sessionKey;
  }, [sessionKey]);

  useEffect(() => {
    if (!editing.current) {
      setQuery(value ? (value.kind === "point" ? `${value.x.toFixed(0)}, ${value.z.toFixed(0)}` : nameRef.current(value)) : "");
      setOpen(false);
    }
    editing.current = false;
  }, [value]);

  useEffect(() => {
    if (!open || !query.trim()) {
      setResults([]);
      setBusy(false);
      return;
    }
    const controller = new AbortController();
    setBusy(true);
    setError(false);
    setResults([]);
    setActive(0);
    const timer = window.setTimeout(() => {
      fetchApi<{ places: Place[] }>(
        buildApiUrl(apiBaseUrl, `/api/v1/navigation/places?q=${encodeURIComponent(query.trim())}`),
        { signal: controller.signal }
      )
        .then((data) => {
          if (!controller.signal.aborted) setResults(data.places);
        })
        .catch(() => {
          if (!controller.signal.aborted) setError(true);
        })
        .finally(() => {
          if (!controller.signal.aborted) setBusy(false);
        });
    }, 220);
    return () => {
      window.clearTimeout(timer);
      controller.abort();
    };
  }, [apiBaseUrl, query, open, refresh]);

  const showResults = open && !!query.trim();
  const select = (p: Place) => {
    setOpen(false);
    setQuery(name(p));
    onSelect(p);
  };

  const renderInput = (pill: boolean) => (
    <div className={pill ? "map-nav-search__input map-nav-search__input--pill" : "map-nav-search__input"}>
      <span className="map-nav-search__icon" aria-hidden="true">
        <MapIcon name="search" size={16} />
      </span>
      <input
        aria-label={label}
        placeholder={label}
        value={query}
        role="combobox"
        aria-autocomplete="list"
        aria-expanded={showResults}
        aria-controls={listId}
        aria-activedescendant={showResults && results[active] ? `${listId}-${active}` : undefined}
        onFocus={() => {
          onFocus?.();
          if (!value && query.trim()) setOpen(true);
        }}
        onChange={(e) => {
          onFocus?.();
          setQuery(e.target.value);
          setOpen(true);
          if (value) {
            editing.current = true;
            onClear();
          }
        }}
        onKeyDown={(e) => {
          if (e.key === "Escape") {
            setOpen(false);
            e.stopPropagation();
          }
          if (e.key === "ArrowDown") {
            e.preventDefault();
            setActive((a) => Math.min(a + 1, Math.max(0, results.length - 1)));
          }
          if (e.key === "ArrowUp") {
            e.preventDefault();
            setActive((a) => Math.max(a - 1, 0));
          }
          if (e.key === "Enter" && results[active] && showResults) {
            e.preventDefault();
            select(results[active]);
          }
        }}
      />
      {query && (
        <button
          type="button"
          className="map-nav-search__clear"
          aria-label={t("mapNavigation.clear")}
          onClick={() => {
            onFocus?.();
            onClear();
            setQuery("");
            setOpen(false);
          }}
        >
          ×
        </button>
      )}
    </div>
  );

  const renderResults = (cardVariant: boolean) =>
    showResults ? (
      <div
        className={cardVariant ? "map-nav-search__results map-nav-search__results--card" : "map-nav-search__results"}
        id={listId}
        role="listbox"
        aria-label={label}
      >
        {busy ? (
          <p role="status">{t("mapNavigation.searching")}</p>
        ) : error ? (
          <p role="alert">{t("mapNavigation.error")}</p>
        ) : !results.length ? (
          <p>{t("mapNavigation.noResults")}</p>
        ) : (
          results.map((p, i) => (
            <button
              type="button"
              key={`${p.kind}-${p.id}`}
              id={`${listId}-${i}`}
              role="option"
              aria-selected={active === i}
              className={active === i ? "is-active" : ""}
              onMouseEnter={() => setActive(i)}
              onClick={() => select(p)}
            >
              <span className="map-nav-search__pin" aria-hidden="true">{placeGlyph(p)}</span>
              <span>
                <strong>{name(p)}</strong>
                <small>{t(`mapNavigation.kind.${p.kind}`)}{p.zone_name ? ` · ${p.zone_name}` : ""}</small>
              </span>
            </button>
          ))
        )}
      </div>
    ) : null;

  return { showResults, renderInput, renderResults };
}

function SearchField({
  apiBaseUrl,
  value,
  label,
  listId,
  refresh,
  sessionKey,
  onSelect,
  onClear,
}: {
  apiBaseUrl: string;
  value: Place | null;
  label: string;
  listId: string;
  refresh: string;
  sessionKey: string;
  onSelect: (p: Place) => void;
  onClear: () => void;
}) {
  const search = usePlaceSearch({ apiBaseUrl, value, label, listId, refresh, sessionKey, onSelect, onClear });
  return (
    <div className="map-nav-search">
      {search.renderInput(false)}
      {search.renderResults(false)}
    </div>
  );
}

export function useMapNavigation(
  apiBaseUrl: string,
  mapRef: RefObject<CityMapCanvasHandle>,
  options: { active: boolean; onActivate: () => void }
) {
  const { t, i18n } = useTranslation();
  const [destination, setDestination] = useState<Place | null>(null);
  const [origin, setOrigin] = useState<Place | null>(null);
  const [directions, setDirections] = useState(false);
  const [mode, setMode] = useState<"pedestrian" | "automobile">("pedestrian");
  const [picking, setPicking] = useState<Field | null>(null);
  const [route, setRoute] = useState<MapRoute | null>(null);
  const [busy, setBusy] = useState(false);
  const [pickError, setPickError] = useState(false);
  const [status, setStatus] = useState<Status | null>(null);
  const [statusError, setStatusError] = useState(false);
  const [refresh, setRefresh] = useState(0);
  const [activeLeg, setActiveLeg] = useState<number | null>(null);
  const [overlayVersion, setOverlayVersion] = useState(0);
  const [roadFocus, setRoadFocus] = useState<MapRoadFocus | null>(null);
  const previous = useRef<Status | null>(null);
  const pickRequest = useRef<AbortController | null>(null);
  const roadRequest = useRef<AbortController | null>(null);
  const url = useCallback((path: string) => buildApiUrl(apiBaseUrl, `/api/v1/navigation/${path}`), [apiBaseUrl]);

  const fit = useCallback((points: number[][], minPadding = ROUTE_FIT_MIN_PADDING_M) => {
    if (!points.length) return;
    const bounds = { x1: Infinity, x2: -Infinity, z1: Infinity, z2: -Infinity };
    for (const [x, z] of points) {
      bounds.x1 = Math.min(bounds.x1, x);
      bounds.x2 = Math.max(bounds.x2, x);
      bounds.z1 = Math.min(bounds.z1, z);
      bounds.z2 = Math.max(bounds.z2, z);
    }
    const padding = Math.max(minPadding, Math.max(bounds.x2 - bounds.x1, bounds.z2 - bounds.z1) * 0.1);
    mapRef.current?.fitBounds({
      x1: bounds.x1 - padding,
      x2: bounds.x2 + padding,
      z1: bounds.z1 - padding,
      z2: bounds.z2 + padding,
    });
  }, [mapRef]);

  /**
   * Select an origin or destination place. Zoom/pan only when chosen from search results (focusView=true);
   * clicking directly on the map keeps the current viewport position and zoom unchanged.
   */
  const select = useCallback((field: Field, place: Place, focusView: boolean) => {
    pickRequest.current?.abort();
    setPicking(null);
    setPickError(false);
    setRoute(null);
    setActiveLeg(null);
    if (field === "origin") setOrigin(place);
    else setDestination(place);
    if (focusView) fit(place.polygon.length ? place.polygon : [[place.x, place.z]], PLACE_FIT_MIN_PADDING_M);
    if (place.kind !== "road") return;
    // Road candidates have no geometry; fetch bounds and sections from details to highlight its sections (and fit when from search).
    roadRequest.current?.abort();
    const controller = new AbortController();
    roadRequest.current = controller;
    fetchRoadDetail(apiBaseUrl, place.id, controller.signal)
      .then((road) => {
        if (controller.signal.aborted) return;
        setRoadFocus({ roadId: road.road_id, pathIds: road.path_ids, color: road.color });
        if (focusView && road.bbox) fit([[road.bbox[0], road.bbox[1]], [road.bbox[2], road.bbox[3]]], PLACE_FIT_MIN_PADDING_M);
      })
      .catch(() => {
        if (!controller.signal.aborted) setRoadFocus(null);
      });
  }, [fit, apiBaseUrl]);

  // Highlight only roads currently selected as the origin or destination.
  useEffect(() => {
    const roads = [destination, directions ? origin : null].filter((p): p is Place => p?.kind === "road");
    if (!roadFocus || !roads.some((p) => p.id === roadFocus.roadId)) {
      if (roadFocus) setRoadFocus(null);
      if (!roads.length) roadRequest.current?.abort();
    }
  }, [destination, origin, directions, roadFocus]);
  useEffect(() => () => roadRequest.current?.abort(), []);

  useEffect(() => {
    const controller = new AbortController();
    let timer = 0;
    const poll = async () => {
      try {
        const next = await fetchApi<Status>(url("status"), { signal: controller.signal });
        if (controller.signal.aborted) return;
        const prev = previous.current;
        if (prev && (prev.session !== next.session || prev.snapshot !== next.snapshot || prev.busy !== next.busy)) {
          pickRequest.current?.abort();
          setRoute(null);
          setPicking(null);
          setActiveLeg(null);
          if (prev.session !== next.session) {
            setOrigin(null);
            setDestination(null);
            setDirections(false);
          }
          if (!next.busy) mapRef.current?.reload();
        }
        previous.current = next;
        setStatus(next);
        setStatusError(false);
      } catch {
        if (!controller.signal.aborted) {
          setStatusError(true);
          setRoute(null);
        }
      }
      if (!controller.signal.aborted) timer = window.setTimeout(poll, 3000);
    };
    void poll();
    return () => {
      controller.abort();
      window.clearTimeout(timer);
    };
  }, [url, refresh, mapRef]);

  useEffect(() => {
    const controller = new AbortController();
    setRoute(null);
    setActiveLeg(null);
    setBusy(false);
    if (!directions || !origin || !destination || !status?.ready || statusError) return;
    setBusy(true);
    // Route finding has no road place type, so pass each road's representative point (road-name label position) as a map point.
    const endpoint = (p: Place) =>
      p.kind === "road"
        ? { kind: "point", id: 0, x: p.x, z: p.z }
        : { kind: p.kind, id: p.id, x: p.x, z: p.z };
    fetchApi<MapRoute>(url("route"), {
      method: "POST",
      signal: controller.signal,
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ origin: endpoint(origin), destination: endpoint(destination), mode }),
    })
      .then((result) => {
        if (controller.signal.aborted) return;
        setRoute(result);
        if (result.status === "ok") {
          fit(result.legs?.flatMap((l) => l.points) ?? [[origin.x, origin.z], [destination.x, destination.z]]);
        }
      })
      .catch(() => {
        if (!controller.signal.aborted) setRoute({ status: "error" });
      })
      .finally(() => {
        if (!controller.signal.aborted) setBusy(false);
      });
    return () => controller.abort();
  }, [url, origin, destination, mode, directions, status?.snapshot, status?.ready, statusError, refresh, fit]);

  useEffect(() => {
    setOverlayVersion((v) => v + 1);
  }, [destination, origin, directions, route, activeLeg]);
  useEffect(() => () => pickRequest.current?.abort(), []);
  useEffect(() => {
    const escape = (event: KeyboardEvent) => {
      if (event.key !== "Escape") return;
      pickRequest.current?.abort();
      if (picking) {
        event.stopPropagation();
        setPicking(null);
      }
    };
    document.addEventListener("keydown", escape);
    return () => document.removeEventListener("keydown", escape);
  }, [picking]);

  const onMapClick = useCallback((event: CityMapPointerEvent) => {
    if (status?.busy) return;
    const field = picking ?? (!directions ? "destination" : null);
    if (!field) return;
    pickRequest.current?.abort();
    const controller = new AbortController();
    pickRequest.current = controller;
    setPickError(false);
    const radius = Math.min(100, Math.max(1, 12 / event.view.zoom));
    fetchApi<{ place: Place | null }>(url(`pick?x=${event.world.x}&z=${event.world.z}&radius=${radius}`), {
      signal: controller.signal,
    })
      .then((data) => {
        if (!controller.signal.aborted && data.place) select(field, data.place, false);
      })
      .catch(() => {
        if (!controller.signal.aborted) setPickError(true);
      });
  }, [url, picking, directions, select, status?.busy]);

  const draw = useCallback((ctx: CanvasRenderingContext2D, view: CityMapViewState) => {
    const px = (n: number) => n / view.zoom;
    // Canvas uses the same shared game palette as the sidebar. Public transport lines retain their individually configured colors.
    const style = getComputedStyle(document.documentElement);
    const color = (token: string) => style.getPropertyValue(`--flat-${token}`).trim();
    const palette = { outline: color("sunken"), origin: color("good"), destination: color("warn") };
    drawMapRoute(ctx, view, route?.legs ?? [], activeLeg);
    ctx.save();
    ctx.lineJoin = "round";
    ctx.lineCap = "round";
    ctx.globalAlpha = 1;
    ctx.setLineDash([]);
    const marker = (place: Place, fillColor: string, label: string) => {
      if (place.polygon.length) {
        ctx.beginPath();
        place.polygon.forEach((p, i) => (i ? ctx.lineTo(p[0], p[1]) : ctx.moveTo(p[0], p[1])));
        ctx.closePath();
        ctx.fillStyle = fillColor;
        ctx.globalAlpha = 0.18;
        ctx.fill();
        ctx.globalAlpha = 1;
        ctx.strokeStyle = fillColor;
        ctx.lineWidth = px(2);
        ctx.stroke();
      }
      ctx.beginPath();
      ctx.arc(place.x, place.z, px(11), 0, Math.PI * 2);
      ctx.fillStyle = fillColor;
      ctx.fill();
      ctx.strokeStyle = palette.outline;
      ctx.lineWidth = px(3);
      ctx.stroke();
      // The map CTM includes a Y flip to keep +Z up, so cancel it for text to keep text upright.
      ctx.save();
      ctx.translate(place.x, place.z);
      ctx.scale(1, -1);
      ctx.fillStyle = palette.outline;
      ctx.font = `bold ${px(12)}px sans-serif`;
      ctx.textAlign = "center";
      ctx.textBaseline = "middle";
      ctx.fillText(label, 0, 0);
      ctx.restore();
    };
    if (directions && origin) marker(origin, palette.origin, "A");
    if (destination) marker(destination, palette.destination, directions ? "B" : "•");
    ctx.restore();
  }, [route, activeLeg, origin, destination, directions]);

  const sessionKey = status?.session ?? "";
  const refreshKey = `${status?.snapshot}-${refresh}`;
  const clearDestination = useCallback(() => {
    pickRequest.current?.abort();
    setRoute(null);
    setDestination(null);
  }, []);
  const clearOrigin = useCallback(() => {
    pickRequest.current?.abort();
    setRoute(null);
    setOrigin(null);
  }, []);

  const primarySearch = usePlaceSearch({
    apiBaseUrl,
    value: destination,
    label: t("mapNavigation.search"),
    listId: "map-search-primary",
    refresh: refreshKey,
    sessionKey,
    onSelect: (p) => select("destination", p, true),
    onClear: clearDestination,
    onFocus: () => {
      if (!options.active) {
        if (directions) setDirections(false);
        options.onActivate();
      }
    },
  });

  const displayName = (p: Place) =>
    p.name ||
    (p.kind === "point"
      ? t("mapNavigation.mapPoint")
      : t("mapNavigation.unnamed", { kind: t(`mapNavigation.kind.${p.kind}`), id: p.id }));
  const duration = (minutes: number) => t("mapNavigation.minutes", { count: Math.max(1, Math.round(minutes)) });
  const distance = (meters: number) =>
    meters >= 1000
      ? `${(meters / 1000).toLocaleString(resolveIntlLocale(i18n.language), { maximumFractionDigits: 1 })} km`
      : `${Math.round(meters)} m`;

  const topBar: ReactNode = options.active && directions ? (
    <div className="map-nav__directions-pill">
      <button
        type="button"
        className="map-nav__back"
        aria-label={t("mapNavigation.back")}
        title={t("mapNavigation.back")}
        onClick={() => {
          pickRequest.current?.abort();
          setDirections(false);
          setPicking(null);
          setRoute(null);
        }}
      >
        <MapIcon name="back" size={16} className="rtl-mirror" />
      </button>
      <div className="map-nav__modes" role="group" aria-label={t("mapNavigation.mode")}>
        {(["pedestrian", "automobile"] as const).map((m) => (
          <button
            type="button"
            key={m}
            aria-pressed={mode === m}
            className={mode === m ? "is-active" : ""}
            onClick={() => {
              if (mode !== m) {
                setRoute(null);
                setMode(m);
              }
            }}
          >
            {t(`mapNavigation.${m}`)}
          </button>
        ))}
      </div>
    </div>
  ) : (
    primarySearch.renderInput(true)
  );

  let card: ReactNode = null;
  if (options.active) {
    if (directions) {
      card = (
        <div className="map-nav__search">
          <div className="map-nav__fields">
            <SearchField
              apiBaseUrl={apiBaseUrl}
              value={origin}
              label={t("mapNavigation.origin")}
              listId="map-search-origin"
              refresh={refreshKey}
              sessionKey={sessionKey}
              onSelect={(p) => select("origin", p, true)}
              onClear={clearOrigin}
            />
            <button
              type="button"
              className="map-nav__pick"
              onClick={() => {
                pickRequest.current?.abort();
                setPicking("origin");
              }}
            >
              {t("mapNavigation.pickOrigin")}
            </button>
            <SearchField
              apiBaseUrl={apiBaseUrl}
              value={destination}
              label={t("mapNavigation.destination")}
              listId="map-search-destination"
              refresh={refreshKey}
              sessionKey={sessionKey}
              onSelect={(p) => select("destination", p, true)}
              onClear={clearDestination}
            />
            <div className="map-nav__field-actions">
              <button
                type="button"
                onClick={() => {
                  pickRequest.current?.abort();
                  setPicking("destination");
                }}
              >
                {t("mapNavigation.pickDestination")}
              </button>
              <button
                type="button"
                onClick={() => {
                  pickRequest.current?.abort();
                  setPicking(null);
                  setRoute(null);
                  setOrigin(destination);
                  setDestination(origin);
                }}
              >
                {t("mapNavigation.swap")}
              </button>
            </div>
          </div>
          <div className="map-nav__content">
            {picking && (
              <div className="map-nav__hint" role="status">
                {t(`mapNavigation.picking.${picking}`)}
                <button
                  type="button"
                  onClick={() => {
                    pickRequest.current?.abort();
                    setPicking(null);
                  }}
                >
                  {t("mapNavigation.cancel")}
                </button>
              </div>
            )}
            {pickError && <p role="alert">{t("mapNavigation.error")}</p>}
            {(statusError || status?.busy || (status && !status.ready)) && (
              <p className="map-nav__hint" role="status">
                {t(`mapNavigation.${statusError ? "error" : status?.busy ? "busy" : "not_ready"}`)}
              </p>
            )}
            {busy && <p role="status">{t("mapNavigation.routing")}</p>}
            {route && route.status !== "ok" && (
              <p className="map-nav__hint" role="status">{t(`mapNavigation.${route.status}`)}</p>
            )}
            {route?.status === "ok" && (
              <>
                <div className="map-nav__summary">
                  <strong>{duration(route.minutes ?? 0)}</strong>
                  <span>{distance(route.distance_m ?? 0)}</span>
                  <button
                    type="button"
                    onClick={() => {
                      setActiveLeg(null);
                      fit(route.legs?.flatMap((l) => l.points) ?? []);
                    }}
                  >
                    {t("mapNavigation.showRoute")}
                  </button>
                </div>
                <p className="map-nav__snapshot">{t("mapNavigation.snapshot", { epoch: route.epoch })}</p>
                <ol className="map-nav__legs">
                  {route.legs?.map((leg, index) => (
                    <li key={index}>
                      <button
                        type="button"
                        className={activeLeg === index ? "is-active" : ""}
                        onClick={() => {
                          setActiveLeg(index);
                          fit(leg.points);
                        }}
                      >
                        <span className={`map-nav__leg-icon map-nav__leg-icon--${leg.kind}`} aria-hidden="true">
                          {leg.kind === "transit" ? "▣" : leg.kind === "drive" ? "➜" : "⋮"}
                        </span>
                        <span>
                          <strong>{leg.kind === "transit" ? leg.name : t(`mapNavigation.leg.${leg.kind}`)}</strong>
                          {leg.from_stop && (
                            <small>{leg.from_stop} {readingArrow(i18n.language)} {leg.to_stop}</small>
                          )}
                          <small>{duration(leg.minutes)} · {distance(leg.distance_m)}</small>
                        </span>
                      </button>
                    </li>
                  ))}
                </ol>
              </>
            )}
            {!origin && !picking && <p className="map-nav__intro">{t("mapNavigation.chooseOrigin")}</p>}
          </div>
        </div>
      );
    } else if (primarySearch.showResults) {
      card = primarySearch.renderResults(true);
    } else if (destination || picking || pickError) {
      card = (
        <div className="map-nav__search">
          <div className="map-nav__content">
            {picking && (
              <div className="map-nav__hint" role="status">
                {t(`mapNavigation.picking.${picking}`)}
                <button
                  type="button"
                  onClick={() => {
                    pickRequest.current?.abort();
                    setPicking(null);
                  }}
                >
                  {t("mapNavigation.cancel")}
                </button>
              </div>
            )}
            {pickError && <p role="alert">{t("mapNavigation.error")}</p>}
            {destination && (
              <div className="map-nav__place">
                <div className="map-nav__place-icon" aria-hidden="true">{placeGlyph(destination)}</div>
                <h2>{displayName(destination)}</h2>
                <p>
                  {t(`mapNavigation.kind.${destination.kind}`)}
                  {destination.zone_name ? ` · ${destination.zone_name}` : ""}
                </p>
                <button
                  type="button"
                  className="map-nav__primary"
                  onClick={() => {
                    setDirections(true);
                    setPicking(null);
                  }}
                >
                  ↱ {t("mapNavigation.directions")}
                </button>
              </div>
            )}
          </div>
        </div>
      );
    }
  }

  return {
    topBar,
    card,
    draw,
    overlayVersion,
    onMapClick,
    picking,
    roadFocus,
    reload: () => {
      pickRequest.current?.abort();
      setRoute(null);
      setRefresh((v) => v + 1);
    },
  };
}
