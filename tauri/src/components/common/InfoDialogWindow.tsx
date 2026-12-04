/**
 * Generic information window
 *
 * Shows the pages the opener passes in `params.extra`, in order. Every page but the last has Next at the lower
 * right; the last page's button (`buttonKey`) closes the window. The title bar's close button closes it on any page;
 * openers that wait for dismissal watch its hidden notification.
 *
 * 試験版の案内から「次へ」を押すと、紹介と設定を並べられる横長のシナリオ開始ウィンドウを開く。
 *
 * Page kinds:
 * - text: image above; heading, subheading, and explanation below. Text is passed as translation keys so it follows
 *   the display language (development notice, tutorial introduction).
 * - scenario_start: two columns for the landscape scenario start window. The author's introduction (thumbnail, title,
 *   description, completion conditions) on the start side, matching the scenario details on the New Game screen, and
 *   the settings chosen after the city appears (StartSettingsPage) on the end side. Multilingual text resolves in the
 *   display language, falling back to English.
 */

import { useState } from "react";
import { invoke } from "@tauri-apps/api/core";
import { openUrl } from "@tauri-apps/plugin-opener";
import { useTranslation } from "react-i18next";
import { describeError } from "../../utils/errors";
import { resolveLocalizedText } from "../../utils/locale";
import { scenarioDisplayTitle, type ScenarioEntry } from "../../utils/saves";
import { ScenarioThumbnail } from "./ScenarioThumbnail";
import { StartSettingsPage } from "./StartSettingsPage";
import "./InfoDialogWindow.css";

/** Scenario list item fields shown on a scenario page */
export type ScenarioIntro = Pick<ScenarioEntry,
  "id" | "content_revision" | "scenario_title" | "scenario_city_name" | "scenario_description" | "scenario_objective">;

type TextPage = {
  kind: "text";
  image?: string;
  headingKey: string;
  subheadingKey: string;
  textKey: string;
  /** Shown after the explanation and opened in the default browser, because text in the WebView cannot be selected or copied. */
  url?: string;
};

export type InfoDialogPage = TextPage | { kind: "scenario_start"; scenario: ScenarioIntro };

export type InfoDialogContent = {
  /** Title bar text. Defaults to the window type's name. */
  titleKey?: string;
  pages: InfoDialogPage[];
  /** Label of the last page's button */
  buttonKey: string;
  nextScenario?: ScenarioIntro;
};

type InfoDialogWindowProps = {
  apiBaseUrl: string;
  content: InfoDialogContent;
  onClose: () => void;
};

export function InfoDialogWindow({ apiBaseUrl, content, onClose }: InfoDialogWindowProps) {
  const { t } = useTranslation();
  const [index, setIndex] = useState(0);
  const [openingScenario, setOpeningScenario] = useState(false);
  const [error, setError] = useState("");
  const page = content.pages[index];
  const last = index === content.pages.length - 1;
  const buttonLabel = t(last ? content.buttonKey : "common.next");
  const done = last ? finish : () => setIndex(index + 1);

  async function finish() {
    if (content.nextScenario) {
      const scenarioContent: InfoDialogContent = {
        titleKey: "scenarios.startSettings",
        pages: [{ kind: "scenario_start", scenario: content.nextScenario }],
        buttonKey: "newGame.startButton",
      };
      setOpeningScenario(true);
      setError("");
      try {
        await invoke("open_registered_window", { windowType: "scenario_start", params: { extra: scenarioContent } });
      } catch (cause) {
        setError(describeError(cause, t));
        setOpeningScenario(false);
        return;
      }
    }
    onClose();
  }

  return (
    <div className="info-dialog">
      {page.kind === "scenario_start" ? (
        <div className="info-dialog-columns">
          <div className="info-dialog-column">
            <ScenarioPageView apiBaseUrl={apiBaseUrl} scenario={page.scenario} />
          </div>
          <div className="info-dialog-column">
            <StartSettingsPage apiBaseUrl={apiBaseUrl} buttonLabel={buttonLabel} onDone={done} />
          </div>
        </div>
      ) : (
        <>
          <TextPageView page={page} />
          {error && <p className="info-dialog-error" role="alert">{error}</p>}
          <button className="info-dialog-button" type="button" disabled={openingScenario} onClick={done}>
            {buttonLabel}
          </button>
        </>
      )}
    </div>
  );
}

function TextPageView({ page }: { page: TextPage }) {
  const { t } = useTranslation();
  return (
    <>
      {page.image && (
        <div className="info-dialog-image">
          <img src={page.image} alt="" />
        </div>
      )}
      <div className="info-dialog-content">
        <h2 className="info-dialog-heading">{t(page.headingKey)}</h2>
        <h3 className="info-dialog-subheading">{t(page.subheadingKey)}</h3>
        <p className="info-dialog-text">{t(page.textKey)}</p>
        {page.url && (
          <button className="info-dialog-link" type="button" onClick={() => void openUrl(page.url!)}>
            {page.url}
          </button>
        )}
      </div>
    </>
  );
}

function ScenarioPageView({ apiBaseUrl, scenario }: { apiBaseUrl: string; scenario: ScenarioIntro }) {
  const { t, i18n } = useTranslation();
  return (
    <>
      <div className="info-dialog-image">
        <ScenarioThumbnail
          apiBaseUrl={apiBaseUrl}
          scenarioId={scenario.id}
          revision={scenario.content_revision}
          className="info-dialog-thumbnail"
          placeholderModifier=""
        />
      </div>
      <div className="info-dialog-content">
        <h2 className="info-dialog-heading">{scenarioDisplayTitle(scenario, i18n.language)}</h2>
        <p className="info-dialog-text info-dialog-text--authored">
          {resolveLocalizedText(scenario.scenario_description, i18n.language) || t("newGame.detailNoDescription")}
        </p>
        <h3 className="info-dialog-subheading">{t("newGame.detailObjectiveLabel")}</h3>
        <p className="info-dialog-text info-dialog-text--authored">
          {resolveLocalizedText(scenario.scenario_objective, i18n.language) || t("newGame.detailNoObjective")}
        </p>
      </div>
    </>
  );
}
