import { signRows, type SignDesignProps } from "../signContent";

/**
 * Blue table board in a steel frame, after the Chinese project overview board and the Russian object
 * passport: white lettering, the permit number under the table, and a safety slogan at the bottom.
 */
export function OverviewBoard({ content }: SignDesignProps) {
  const { t } = content;
  const rows = signRows(content, ["name", "site", "use", "owner", "floors", "height", "buildingArea", "floorArea", "period"]);
  return (
    <div className="construction-sign-board overview-board">
      <h3 className="overview-board-title">{t("constructionSign.title")}</h3>
      <table className="overview-board-table">
        <tbody>
          {rows.map((row) => (
            <tr key={row.field}>
              <th>{row.label}</th>
              <td>{row.value}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <p className="overview-board-number">{t("constructionSign.permitNo", { id: content.permitId })}</p>
      <p className="overview-board-slogan">{t("constructionSign.notice")}</p>
    </div>
  );
}
