import { SignRendering } from "../SignRendering";
import { signRows, type SignDesignProps } from "../signContent";

/**
 * White permit board with a navy title band, after the Korean building permit sign: the table sits beside
 * the bird's-eye rendering, with the permit number underneath.
 */
export function PermitBoard({ content }: SignDesignProps) {
  const { t } = content;
  const rows = signRows(content, ["name", "use", "site", "owner", "floors", "height", "buildingArea", "floorArea", "period"]);
  return (
    <div className="construction-sign-board permit-board">
      <h3 className="permit-board-title">{t("constructionSign.title")}</h3>
      <div className="permit-board-body">
        <div className="permit-board-details">
          <table className="permit-board-table">
            <tbody>
              {rows.map((row) => (
                <tr key={row.field}>
                  <th>{row.label}</th>
                  <td>{row.value}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        <figure className="permit-board-rendering">
          <SignRendering floors={content.floors} />
          <figcaption>{t("constructionSign.rendering")}</figcaption>
        </figure>
      </div>
      <p className="permit-board-number">{t("constructionSign.permitNo", { id: content.permitId })}</p>
      <p className="permit-board-note">{t("constructionSign.notice")}</p>
    </div>
  );
}
