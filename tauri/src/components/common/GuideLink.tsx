/**
 * Shared controls for opening official reference pages (city-genesis.com) in the external browser.
 *
 * Uses our own inline SVGs to avoid adding external asset credits.
 * - `GuideTextLink`: underlined accent text link with an external-link arrow (used in WindowHelp).
 * - `GuideIconButton`: compact help-mark icon button (used on building cards and detail headers).
 */

import type { MouseEvent } from "react";
import { openUrl } from "@tauri-apps/plugin-opener";
import { useTranslation } from "react-i18next";
import "./GuideLink.css";

function ExternalLinkIcon() {
  return (
    <svg
      className="guide-external-icon rtl-mirror"
      viewBox="0 0 16 16"
      fill="none"
      stroke="currentColor"
      strokeWidth="1.6"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d="M6.5 3.5H3.5a1 1 0 0 0-1 1v8a1 1 0 0 0 1 1h8a1 1 0 0 0 1-1v-3" />
      <path d="M9.5 2.5h4v4" />
      <path d="M13.5 2.5 7 9" />
    </svg>
  );
}

function HelpMarkIcon() {
  return (
    <svg
      className="guide-help-icon"
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <circle cx="12" cy="12" r="9.5" />
      <path d="M9.3 9.3a2.8 2.8 0 0 1 5.4.9c0 1.8-2.7 2.2-2.7 3.8" />
      <circle cx="12" cy="17.2" r="0.8" fill="currentColor" stroke="none" />
    </svg>
  );
}

export function GuideTextLink({
  url,
  label,
  className = "",
}: {
  url: string;
  label?: string;
  className?: string;
}) {
  const { t } = useTranslation();
  const text = label ?? t("common.openGuideDetails");
  return (
    <button
      className={`guide-text-link ${className}`.trim()}
      type="button"
      title={url}
      onClick={() => void openUrl(url).catch(console.error)}
    >
      <span>{text}</span>
      <ExternalLinkIcon />
    </button>
  );
}

export function GuideIconButton({
  url,
  label,
  className = "",
}: {
  url: string;
  label?: string;
  className?: string;
}) {
  const { t } = useTranslation();
  const tooltip = label ?? t("common.openGuideInBrowser");
  const handleClick = (event: MouseEvent<HTMLButtonElement>) => {
    event.stopPropagation();
    void openUrl(url).catch(console.error);
  };
  return (
    <button
      className={`guide-icon-btn ${className}`.trim()}
      type="button"
      title={tooltip}
      aria-label={tooltip}
      onClick={handleClick}
    >
      <HelpMarkIcon />
    </button>
  );
}
