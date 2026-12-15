import { SignRendering } from "../SignRendering";
import { signRows, type SignDesignProps } from "../signContent";

/**
 * Developer's project board, after the German Bauschild: a "here arises" line over the project name and
 * rendering, the parties and key figures below, and a yellow keep-out strip along the bottom.
 */
export function ProjectBoard({ content }: SignDesignProps) {
  const { t } = content;
  const rows = signRows(content, ["owner", "site", "floors", "floorArea", "period"]);
  return (
    <div className="construction-sign-board project-board">
      <p className="project-board-kicker">{t("constructionSign.title")}</p>
      <h3 className="project-board-name">{content.name}</h3>
      <p className="project-board-use">{content.use}</p>
      <figure className="project-board-rendering">
        <SignRendering floors={content.floors} />
        <figcaption>{t("constructionSign.rendering")}</figcaption>
      </figure>
      <dl className="project-board-facts">
        {rows.map((row) => (
          <div key={row.field}>
            <dt>{row.label}</dt>
            <dd>{row.value}</dd>
          </div>
        ))}
      </dl>
      <p className="project-board-warning">{t("constructionSign.notice")}</p>
    </div>
  );
}
