/**
 * Path construction placement method selection (automatic/manual/grid) and the settings of the selected method.
 *
 * Hide the entire section for variants with only one method (pathBuildMethods.buildMethodsFor).
 * Automatic placement draws a route through the clicked points; its smoothness runs from winding along the terrain to
 * straighter with more cut and fill. Grid placement fills the rectangle defined by three points forming a right angle
 * with evenly spaced roads (first side = point 1 → point 2, second side = point 2 → point 3).
 */

import { useTranslation } from "react-i18next";
import {
  PATH_BUILD_METHOD_AUTO, PATH_BUILD_METHOD_GRID, PATH_GRID_BUILD_MAX_DIVISIONS, PATH_SMOOTHNESS_MAX, PATH_SMOOTHNESS_MIN,
} from "../../constants";
import type { PathMasterEntry } from "../../types";
import { NumberStepper } from "../common/NumberStepper";
import { BUILD_METHOD_KEYS, buildMethodsFor } from "./pathBuildMethods";
import type { AutoRouteState } from "./useAutoRoute";

type PathBuildMethodSectionProps = {
  variant: PathMasterEntry | null;
  buildMethod: number;
  gridDivisions: [number, number];
  autoRoute: AutoRouteState;
  /** Whether clicks still collect points for the automatic route. */
  isAutoPlacing: boolean;
  onChangeBuildMethod: (method: number) => void;
  onChangeGridDivision: (index: 0 | 1, value: number) => void;
};

export function PathBuildMethodSection({
  variant,
  buildMethod,
  gridDivisions,
  autoRoute,
  isAutoPlacing,
  onChangeBuildMethod,
  onChangeGridDivision,
}: PathBuildMethodSectionProps) {
  const { t } = useTranslation();
  const methods = buildMethodsFor(variant);
  if (methods.length < 2) return null;

  return (
    <div className="pc-section">
      <div className="agent-detail-section-title">{t("path_construction.buildMethod.title")}</div>
      <div className="pc-platform-side-group">
        {methods.map((method) => (
          <button
            key={method}
            type="button"
            data-guide="path.buildMethod"
            data-guide-value={method}
            className={`pc-platform-side-btn ${buildMethod === method ? "active" : ""}`}
            onClick={() => onChangeBuildMethod(method)}
          >
            {t(`path_construction.buildMethod.${BUILD_METHOD_KEYS[method]}`)}
          </button>
        ))}
      </div>
      {buildMethod === PATH_BUILD_METHOD_AUTO && (
        <div className="pc-auto">
          <label className="pc-auto-smoothness" data-guide="path.smoothness">
            <span>{t("path_construction.auto.winding")}</span>
            <input
              type="range"
              aria-label={t("path_construction.auto.smoothness")}
              min={PATH_SMOOTHNESS_MIN}
              max={PATH_SMOOTHNESS_MAX}
              step={1}
              value={autoRoute.smoothness}
              onChange={(event) => autoRoute.setSmoothness(Number(event.target.value))}
            />
            <span>{t("path_construction.auto.smooth")}</span>
          </label>
          <button
            type="button"
            className="pc-btn pc-auto-propose"
            data-guide="path.route"
            disabled={!autoRoute.canPropose || autoRoute.searching}
            onClick={() => void autoRoute.propose()}
          >
            {t(isAutoPlacing ? "path_construction.auto.propose" : "path_construction.auto.redraw")}
          </button>
          {autoRoute.message && <p className="pc-auto-message" role="alert">{autoRoute.message}</p>}
        </div>
      )}
      {buildMethod === PATH_BUILD_METHOD_GRID && ([0, 1] as const).map((index) => (
        <div key={index} className="pc-settings-row">
          <span className="pc-settings-label">
            {t(index === 0 ? "path_construction.grid.divisionsFirst" : "path_construction.grid.divisionsSecond")}
          </span>
          <div className="pc-stepper-row">
            <NumberStepper
              value={gridDivisions[index]}
              onChange={(value) => onChangeGridDivision(index, value)}
              min={1}
              max={PATH_GRID_BUILD_MAX_DIVISIONS}
              step={1}
              integerOnly
            />
          </div>
        </div>
      ))}
    </div>
  );
}

/** Covers the panel while the core searches. Searching takes seconds, and settings changed meanwhile would not reach the result. */
export function AutoRouteWaiting({ autoRoute }: { autoRoute: AutoRouteState }) {
  const { t } = useTranslation();
  if (!autoRoute.searching) return null;
  return (
    <div className="pc-auto-waiting" role="status">
      <span className="pc-auto-spinner" aria-hidden="true" />
      <p>{t("path_construction.auto.waiting")}</p>
      <button type="button" className="pc-btn" onClick={autoRoute.cancel}>{t("path_construction.cancel")}</button>
    </div>
  );
}
