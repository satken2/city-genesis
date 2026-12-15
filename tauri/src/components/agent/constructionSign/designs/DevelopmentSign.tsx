import { SignRendering } from "../SignRendering";
import { signRows, type SignDesignProps } from "../signContent";

/**
 * Large white land-use sign on posts, after North American development notices: a black heading band, the
 * project name, the rendering beside the details, and a contact line at the bottom.
 */
export function DevelopmentSign({ content }: SignDesignProps) {
  const { t } = content;
  const rows = signRows(content, ["use", "owner", "site", "floors", "floorArea", "period"]);
  return (
    <div className="construction-sign-stand">
      <div className="construction-sign-board development-sign">
        <h3 className="development-sign-title">{t("constructionSign.title")}</h3>
        <p className="development-sign-name">{content.name}</p>
        <div className="development-sign-body">
          <figure className="development-sign-rendering">
            <SignRendering floors={content.floors} />
            <figcaption>{t("constructionSign.rendering")}</figcaption>
          </figure>
          <dl className="development-sign-facts">
            {rows.map((row) => (
              <div key={row.field}>
                <dt>{row.label}</dt>
                <dd>{row.value}</dd>
              </div>
            ))}
          </dl>
        </div>
        <p className="development-sign-footer">
          <span>{t("constructionSign.notice")}</span>
          <span>{t("constructionSign.permitNo", { id: content.permitId })}</span>
        </p>
      </div>
      <div className="construction-sign-posts" aria-hidden="true" />
    </div>
  );
}
