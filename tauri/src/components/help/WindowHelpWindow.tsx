/**
 * ウィンドウのヘルプ(window_type="window_help")
 *
 * 開いた元のウィンドウ種別を `params.extra.target` で受け取り、その種別の題・本文・画像を出す。
 * 上の段にヘルプアイコンと題、下の段に本文と画像を並べる。対象の一覧と文言・画像の置き場は `windowHelp.ts`。
 */
import { useTranslation } from "react-i18next";
import helpIcon from "../../assets/images/ui/help.png";
import { windowHelpImage } from "./windowHelp";
import "./WindowHelpWindow.css";

export function WindowHelpWindow({ target }: { target: string }) {
  const { t } = useTranslation();
  const image = windowHelpImage(target);

  return (
    <div className="window-help">
      <header className="window-help-header">
        <img className="window-help-icon" src={helpIcon} alt="" draggable={false} />
        <h2 className="window-help-title">{t(`windowHelp.${target}.title`)}</h2>
      </header>
      <div className="window-help-content">
        <p className="window-help-body">{t(`windowHelp.${target}.body`)}</p>
        {image && <img className="window-help-image" src={image} alt="" draggable={false} />}
      </div>
    </div>
  );
}
