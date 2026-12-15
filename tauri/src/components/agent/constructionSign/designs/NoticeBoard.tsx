import { signRows, type SignDesignProps } from "../signContent";

/**
 * White notice board on two posts, after the Japanese building plan notice: a centered title over a ruled
 * table, with the ordinance line at the bottom.
 */
export function NoticeBoard({ content }: SignDesignProps) {
  const { t } = content;
  const rows = signRows(content, ["name", "site", "use", "owner", "floors", "height", "buildingArea", "floorArea", "period"]);
  return (
    <div className="construction-sign-stand">
      <div className="construction-sign-board notice-board">
        <h3 className="notice-board-title">{t("constructionSign.title")}</h3>
        <table className="notice-board-table">
          <tbody>
            {rows.map((row) => (
              <tr key={row.field}>
                <th>{row.label}</th>
                <td>{row.value}</td>
              </tr>
            ))}
          </tbody>
        </table>
        <p className="notice-board-note">{t("constructionSign.notice")}</p>
      </div>
      <div className="construction-sign-posts" aria-hidden="true" />
    </div>
  );
}
