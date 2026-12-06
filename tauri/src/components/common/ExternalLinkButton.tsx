import { openUrl } from "@tauri-apps/plugin-opener";
import { useTranslation } from "react-i18next";
import type { ExternalLink } from "../../utils/externalLinks";
import "./ExternalLinkButton.css";

export function ExternalLinkButton({ link, className = "" }: { link: ExternalLink; className?: string }) {
  const { t } = useTranslation();
  return (
    <button
      className={`external-link-button ${className}`}
      type="button"
      onClick={() => void openUrl(link.url).catch(console.error)}
    >
      {t(link.labelKey)}
    </button>
  );
}
