import { openRegisteredWindow } from "../hud/hudCommon";
import { markWindowHelpSeen } from "../../utils/settings";

/**
 * ヘルプを持つウィンドウ種別。タイトルバーにヘルプボタンが付き、その種別を初めて開いたときにヘルプが自動で開く。
 * 文言は i18n の `windowHelp.<種別>.title`・`body`、画像は `assets/images/help/<種別>.jpg` に置く(無ければ本文だけ)。
 * 画像は言語ごとに用意しないので、UI の文字を写さない。
 */
export const WINDOW_HELP_TYPES: ReadonlySet<string> = new Set([
  "grading", "path_build", "parcel_creation", "zone_edit", "building_construction", "transit_management",
  "prop_placement", "city_development", "construction_projects", "city_regulation", "city_statistics",
]);

const helpImages = import.meta.glob<string>("../../assets/images/help/*.jpg", { eager: true, import: "default" });

export function windowHelpImage(windowType: string): string | undefined {
  return helpImages[`../../assets/images/help/${windowType}.jpg`];
}

export function openWindowHelp(windowType: string): Promise<void> {
  return openRegisteredWindow("window_help", { target: windowType });
}

/** 見た記録の無い種別だけヘルプを開く。どこから開いたかによらず、その種別で一度だけ出す。 */
export async function presentWindowHelpOnce(windowType: string): Promise<void> {
  if (WINDOW_HELP_TYPES.has(windowType) && await markWindowHelpSeen(windowType)) await openWindowHelp(windowType);
}
