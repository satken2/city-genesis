import { signRows, type SignDesignProps } from "../signContent";

/**
 * Yellow permit panel, after the French permis de construire panel: the permit title and number, form-style
 * fields on dotted lines, and the appeal notice in small print.
 */
export function PermitPanel({ content }: SignDesignProps) {
  const { t } = content;
  const rows = signRows(content, ["owner", "name", "use", "floorArea", "height", "site", "period"]);
  return (
    <div className="construction-sign-board permit-panel">
      <h3 className="permit-panel-title">{t("constructionSign.title")}</h3>
      <p className="permit-panel-number">{t("constructionSign.permitNo", { id: content.permitId })}</p>
      <dl className="permit-panel-fields">
        {rows.map((row) => (
          <div key={row.field}>
            <dt>{row.label}</dt>
            <dd>{row.value}</dd>
          </div>
        ))}
      </dl>
      <p className="permit-panel-legal">{t("constructionSign.notice")}</p>
    </div>
  );
}
