import type { TFunction } from "i18next";
import type { MasterData } from "../types";

/** Category key for primary school proposals (not backed by a public_service product). */
export const FACILITY_PROPOSAL_EDUCATION_CATEGORY = "education";

/** Display label for a public facility proposal / auto-approval category key. */
export function facilityProposalCategoryLabel(
  category: string,
  masterData: MasterData | null | undefined,
  t: TFunction,
): string {
  if (category === FACILITY_PROPOSAL_EDUCATION_CATEGORY) {
    return t("regulation.autoApproveFacilityEducation");
  }
  const productId = Number(category);
  const name = Number.isFinite(productId) ? masterData?.products?.[productId]?.display_name : undefined;
  return name ?? `#${category}`;
}
