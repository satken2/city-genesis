import type { TFunction } from "i18next";
import type { MasterData } from "../types";

/** Name for a path without a section name: its path type name and ID, such as "Road #9". */
export function pathTitleWithId(
  masterData: MasterData | null | undefined,
  pathType: number | null | undefined,
  pathId: number,
  t: TFunction,
): string {
  const type = pathType != null ? masterData?.path_types[pathType]?.display_name : undefined;
  return t("path.titleWithId", { type: type ?? "", id: pathId });
}
