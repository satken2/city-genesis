/**
 * Suburban residential block creation panel (window_type="suburb_edit", scenario mode only)
 *
 * Unity (SuburbBlockEditManager) owns the polygon vertices and perimeter entrance points.
 * - Sends STATE_EDIT_SUBURB on mount so Unity enters suburban block drawing mode.
 * - Receives edit_suburb:update_shape ({ polygon, entrances, finalized }) and requests
 *   debounced previews from POST /api/v1/suburbs/preview once the polygon is closed and has
 *   at least one entrance.
 * - Confirm submits POST /api/v1/suburbs, then emits edit_suburb:finish and closes the panel.
 */

import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";
import { getCurrentWindow } from "@tauri-apps/api/window";
import {
  STATUS_ACTIVE,
  STATUS_PAUSED,
  SUBURB_PROFILES,
} from "../../constants";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { describeError } from "../../utils/errors";
import { useHintbarText } from "../../utils/hintbar";
import {
  IPC_EVENT_EDIT_SUBURB_UPDATE_SHAPE,
  sendChangeState,
  sendEditSuburbFinish,
  sendEditSuburbPreview,
  sendEditSuburbSetTool,
} from "../../utils/ipc";
import { resolveIntlLocale } from "../../utils/locale";
import { showNotification } from "../../utils/notification";
import "../common/SettingsForm.css";
import "./SuburbCreationPanel.css";

const PREVIEW_DEBOUNCE_MS = 350;
const STREET_PATTERNS = ["rings", "terraces", "branches"] as const;

type CreationPlacementMode = "provisional" | "unannexed" | "annexed";

type SuburbShape = {
  polygon: number[][];
  entrances: number[][];
  finalized: boolean;
};

type SuburbPreview = {
  valid: boolean;
  area_m2: number;
  road_width?: number;
  streets?: number[][][];
  houses?: { polygon: number[][]; variant: number; floors?: number }[];
  street_count: number;
  house_count: number;
  target_population: number;
  estimated_infra: {
    electricity: number;
    water: number;
    sewage: number;
    waste: number;
  };
};

type PreviewState = {
  key: string;
  data: SuburbPreview | null;
  error: string | null;
};

const EMPTY_SHAPE: SuburbShape = { polygon: [], entrances: [], finalized: false };

type SuburbCreationPanelProps = {
  apiBaseUrl: string;
  onClose: () => void;
};

export function SuburbCreationPanel({ apiBaseUrl, onClose }: SuburbCreationPanelProps) {
  const { t, i18n } = useTranslation();
  useHintbarText(t("hint.suburbCreation"));
  const locale = resolveIntlLocale(i18n.language);

  const [shape, setShape] = useState<SuburbShape>(EMPTY_SHAPE);
  const [tool, setTool] = useState<"polygon" | "entrances">("polygon");
  const [name, setName] = useState("");
  const [profile, setProfile] = useState<string>("standard");
  const [streetPattern, setStreetPattern] = useState<(typeof STREET_PATTERNS)[number]>("rings");
  const [targetPopText, setTargetPopText] = useState("");
  const [placementMode, setPlacementMode] = useState<CreationPlacementMode>("provisional");
  const [seed, setSeed] = useState<number>(42);

  const [previewState, setPreviewState] = useState<PreviewState | null>(null);
  const [isCreating, setIsCreating] = useState(false);
  const [createError, setCreateError] = useState<string | null>(null);

  useEffect(() => {
    sendChangeState("STATE_EDIT_SUBURB", undefined, "suburb_edit").catch((err) => {
      console.error("[SuburbCreationPanel] Failed to enter STATE_EDIT_SUBURB:", err);
    });
  }, []);

  useEffect(() => {
    let unlisten: (() => void) | undefined;
    getCurrentWindow()
      .listen<{ polygon?: number[][]; entrances?: number[][]; finalized?: boolean }>(
        IPC_EVENT_EDIT_SUBURB_UPDATE_SHAPE,
        (event) => {
          setShape({
            polygon: event.payload.polygon ?? [],
            entrances: event.payload.entrances ?? [],
            finalized: event.payload.finalized === true,
          });
        },
      )
      .then((fn) => {
        unlisten = fn;
      })
      .catch(console.error);
    return () => {
      unlisten?.();
    };
  }, []);

  const selectTool = useCallback((nextTool: "polygon" | "entrances") => {
    setTool(nextTool);
    sendEditSuburbSetTool(nextTool).catch((err) => {
      console.error("[SuburbCreationPanel] Failed to set tool:", err);
    });
  }, []);

  const parsedTargetPop = (() => {
    const trimmed = targetPopText.trim();
    if (!trimmed) return null;
    const n = Number.parseInt(trimmed, 10);
    return Number.isFinite(n) ? n : null;
  })();

  const requestBody =
    shape.finalized && shape.polygon.length >= 3 && shape.entrances.length >= 1
      ? JSON.stringify({
          polygon: shape.polygon,
          entrances: shape.entrances,
          profile,
          street_pattern: streetPattern,
          target_population: parsedTargetPop,
          seed,
        })
      : null;

  useEffect(() => {
    if (requestBody === null) {
      setPreviewState(null);
      return;
    }
    const controller = new AbortController();
    const timer = window.setTimeout(() => {
      fetchApi<SuburbPreview>(buildApiUrl(apiBaseUrl, "/api/v1/suburbs/preview"), {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: requestBody,
        signal: controller.signal,
      })
        .then((data) => {
          if (controller.signal.aborted) return;
          setPreviewState({ key: requestBody, data, error: null });
        })
        .catch((err: unknown) => {
          if (controller.signal.aborted) return;
          setPreviewState({ key: requestBody, data: null, error: describeError(err, t) });
        });
    }, PREVIEW_DEBOUNCE_MS);
    return () => {
      window.clearTimeout(timer);
      controller.abort();
    };
  }, [apiBaseUrl, requestBody, t]);

  const freshPreview = previewState !== null && previewState.key === requestBody ? previewState : null;
  const isPreviewLoading = requestBody !== null && freshPreview === null;
  const preview = freshPreview?.data ?? null;
  const previewError = freshPreview?.error ?? null;

  const canCreate = requestBody !== null && preview !== null && preview.valid && !isCreating;

  useEffect(() => {
    if (preview && preview.valid) {
      sendEditSuburbPreview({
        road_width: preview.road_width,
        streets: preview.streets ?? [],
        houses: preview.houses ?? [],
      }).catch((err) => {
        console.error("[SuburbCreationPanel] Failed to send 3D preview:", err);
      });
    } else if (!isPreviewLoading) {
      sendEditSuburbPreview(null).catch(() => {});
    }
  }, [preview, isPreviewLoading]);

  useEffect(() => {
    return () => {
      sendEditSuburbPreview(null).catch(() => {});
    };
  }, []);

  const handleReset = useCallback(() => {
    setShape(EMPTY_SHAPE);
    setPreviewState(null);
    setCreateError(null);
    setTool("polygon");
    sendEditSuburbPreview(null).catch(() => {});
    sendChangeState("STATE_EDIT_SUBURB", undefined, "suburb_edit").catch(console.error);
  }, []);

  const handleCreate = useCallback(async () => {
    if (!canCreate) return;
    setIsCreating(true);
    setCreateError(null);
    const isProvisional = placementMode === "provisional";
    const status = placementMode === "annexed" ? STATUS_ACTIVE : STATUS_PAUSED;
    try {
      const payload: Record<string, unknown> = {
        polygon: shape.polygon,
        entrances: shape.entrances,
        profile,
        street_pattern: streetPattern,
        status,
        provisional: isProvisional,
        seed,
      };
      if (name.trim()) {
        payload.name = name.trim();
      }
      if (parsedTargetPop !== null) {
        payload.target_population = parsedTargetPop;
      }
      const created = await fetchApi<{ name?: string }>(buildApiUrl(apiBaseUrl, "/api/v1/suburbs"), {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(payload),
      });
      await sendEditSuburbFinish();
      await showNotification({
        message: t(isProvisional ? "suburb.create.createdProvisional" : "suburb.create.created", {
          name: created.name || t("suburb.defaultName"),
        }),
      });
      onClose();
    } catch (err: unknown) {
      setCreateError(describeError(err, t));
      setIsCreating(false);
    }
  }, [
    apiBaseUrl,
    canCreate,
    name,
    onClose,
    parsedTargetPop,
    placementMode,
    profile,
    seed,
    shape.entrances,
    shape.polygon,
    streetPattern,
    t,
  ]);

  const formatNum = (v: number, digits = 0) =>
    v.toLocaleString(locale, { minimumFractionDigits: digits, maximumFractionDigits: digits });

  return (
    <div className="suburb-create">
      <div className="suburb-create__body">
        <section className="suburb-create__card">
          <h3 className="suburb-create__heading">{t("suburb.create.sectionDraw")}</h3>
          <div className="suburb-create__tool-row" role="group" aria-label={t("suburb.create.toolGroup")}>
            <button
              type="button"
              className={`suburb-create__tool-btn ${tool === "polygon" ? "is-active" : ""}`}
              onClick={() => selectTool("polygon")}
            >
              {t("suburb.create.toolPolygon")}
            </button>
            <button
              type="button"
              className={`suburb-create__tool-btn ${tool === "entrances" ? "is-active" : ""}`}
              disabled={!shape.finalized}
              onClick={() => selectTool("entrances")}
            >
              {t("suburb.create.toolEntrances")}
            </button>
          </div>
          <p className="suburb-create__hint">
            {!shape.finalized
              ? t("suburb.create.stepPolygon")
              : shape.entrances.length === 0
                ? t("suburb.create.stepEntrances")
                : t("suburb.create.stepReady")}
          </p>
          <dl className="suburb-create__stats">
            <div className="suburb-create__stat-row">
              <dt>{t("suburb.create.vertices")}</dt>
              <dd>
                {shape.polygon.length} ({shape.finalized ? t("suburb.create.closed") : t("suburb.create.open")})
              </dd>
            </div>
            <div className="suburb-create__stat-row">
              <dt>{t("suburb.create.entrances")}</dt>
              <dd>{shape.entrances.length}</dd>
            </div>
          </dl>
        </section>

        <section className="suburb-create__card">
          <h3 className="suburb-create__heading">{t("suburb.create.sectionSettings")}</h3>
          <div className="suburb-create__field">
            <label htmlFor="suburb-create-name">{t("suburb.create.name")}</label>
            <input
              id="suburb-create-name"
              type="text"
              maxLength={48}
              placeholder={t("suburb.create.namePlaceholder")}
              value={name}
              onChange={(e) => setName(e.currentTarget.value)}
            />
          </div>
          <div className="suburb-create__field">
            <label htmlFor="suburb-create-profile">{t("suburb.profile")}</label>
            <div className="settings-select-wrap suburb-create__select-wrap">
              <select
                id="suburb-create-profile"
                className="settings-select suburb-create__select"
                value={profile}
                onChange={(e) => setProfile(e.currentTarget.value)}
              >
                {SUBURB_PROFILES.map((p) => (
                  <option key={p} value={p}>
                    {t(`suburb.profiles.${p}`)}
                  </option>
                ))}
              </select>
            </div>
          </div>
          <div className="suburb-create__field">
            <label htmlFor="suburb-create-pattern">{t("suburb.create.pattern")}</label>
            <div className="settings-select-wrap suburb-create__select-wrap">
              <select
                id="suburb-create-pattern"
                className="settings-select suburb-create__select"
                value={streetPattern}
                onChange={(e) => setStreetPattern(e.currentTarget.value as (typeof STREET_PATTERNS)[number])}
              >
                {STREET_PATTERNS.map((pat) => (
                  <option key={pat} value={pat}>
                    {t(`suburb.patterns.${pat}`)}
                  </option>
                ))}
              </select>
            </div>
          </div>
          <div className="suburb-create__field">
            <label htmlFor="suburb-create-pop">{t("suburb.fieldTargetPopulation")}</label>
            <input
              id="suburb-create-pop"
              type="number"
              min={10}
              max={50000}
              step={50}
              placeholder={t("suburb.create.auto")}
              value={targetPopText}
              onChange={(e) => setTargetPopText(e.currentTarget.value)}
            />
          </div>
          <div className="suburb-create__field">
            <label htmlFor="suburb-create-status">{t("suburb.fieldStatus")}</label>
            <div className="settings-select-wrap suburb-create__select-wrap">
              <select
                id="suburb-create-status"
                className="settings-select suburb-create__select"
                value={placementMode}
                onChange={(e) => setPlacementMode(e.currentTarget.value as CreationPlacementMode)}
              >
                <option value="provisional">{t("suburb.create.statusProvisionalOption")}</option>
                <option value="unannexed">{t("suburb.statusUnannexedGraded")}</option>
                <option value="annexed">{t("suburb.statusAnnexedGraded")}</option>
              </select>
            </div>
          </div>
          <div className="suburb-create__field">
            <label htmlFor="suburb-create-seed">{t("suburb.create.seed")}</label>
            <div className="suburb-create__seed-group">
              <input
                id="suburb-create-seed"
                type="number"
                value={seed}
                onChange={(e) => setSeed(Number.parseInt(e.currentTarget.value, 10) || 0)}
              />
              <button
                type="button"
                className="suburb-create__mini-btn"
                onClick={() => setSeed(Math.floor(Math.random() * 100000))}
              >
                {t("suburb.create.randomize")}
              </button>
            </div>
          </div>
        </section>

        <section className="suburb-create__card">
          <h3 className="suburb-create__heading">{t("suburb.create.sectionPreview")}</h3>
          {isPreviewLoading && <p className="suburb-create__hint">{t("common.loading")}</p>}
          {previewError && (
            <div className="suburb-create__error" role="alert">
              {previewError}
            </div>
          )}
          {createError && (
            <div className="suburb-create__error" role="alert">
              {createError}
            </div>
          )}
          {preview && (
            <dl className="suburb-create__stats">
              <div className="suburb-create__stat-row">
                <dt>{t("suburb.scaleLayout")}</dt>
                <dd>
                  {t("suburb.scaleSummary", {
                    area: formatNum(Math.round(preview.area_m2)),
                    houses: formatNum(preview.house_count),
                    streets: formatNum(preview.street_count),
                  })}
                </dd>
              </div>
              <div className="suburb-create__stat-row">
                <dt>{t("suburb.estimatedPopulation")}</dt>
                <dd>
                  {formatNum(preview.target_population)} {t("suburb.unitPeople")}
                </dd>
              </div>
              <div className="suburb-create__stat-row">
                <dt>{t("suburb.infraElectricity")}</dt>
                <dd>{t("suburb.perDay", { value: formatNum(preview.estimated_infra.electricity, 1) })}</dd>
              </div>
              <div className="suburb-create__stat-row">
                <dt>{t("suburb.infraWater")}</dt>
                <dd>{t("suburb.perDay", { value: formatNum(preview.estimated_infra.water, 1) })}</dd>
              </div>
            </dl>
          )}
          {!isPreviewLoading && !preview && !previewError && (
            <p className="suburb-create__hint">{t("suburb.create.previewPrompt")}</p>
          )}
        </section>
      </div>

      <footer className="suburb-create__footer">
        <button type="button" className="suburb-create__btn" disabled={isCreating} onClick={handleReset}>
          {t("suburb.create.resetButton")}
        </button>
        <button
          type="button"
          className="suburb-create__btn suburb-create__btn--primary"
          disabled={!canCreate}
          data-enter-confirm={canCreate ? "" : undefined}
          onClick={() => void handleCreate()}
        >
          {isCreating
            ? t("suburb.create.creating")
            : placementMode === "provisional"
              ? t("suburb.create.placeProvisionalButton")
              : t("suburb.create.createButton")}
        </button>
      </footer>
    </div>
  );
}
