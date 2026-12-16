/**
 * Automation tab
 *
 * Whether to register end-of-epoch proposals (city expansion roads and public facilities per category) without asking.
 * Each proposal window's "auto-approve" button turns its setting on; this tab is where the player toggles them.
 */

import { useTranslation } from "react-i18next";
import { useMasterData } from "../../../contexts/MasterDataContext";
import { facilityProposalCategoryLabel } from "../../../utils/facilityProposalCategory";
import type { AutoApprovalRegulations } from "../regulationTypes";
import { RegulationSection } from "../RegulationForm";

export function AutomationTab({
  cityAutoApproval,
  pendingAutoApproval,
  onExpansionChange,
  onFacilityCategoryChange,
}: {
  /** Saved values retrieved from the API */
  cityAutoApproval: AutoApprovalRegulations;
  /** Draft values; absent keys display saved values. */
  pendingAutoApproval: Partial<AutoApprovalRegulations>;
  onExpansionChange: (value: boolean) => void;
  onFacilityCategoryChange: (category: string, value: boolean) => void;
}) {
  const { t } = useTranslation();
  const masterData = useMasterData();
  const expansionValue = pendingAutoApproval.auto_approve_expansion ?? cityAutoApproval.auto_approve_expansion;
  const facilityCategories = Object.keys(cityAutoApproval.auto_approve_facilities);

  return (
    <>
      <RegulationSection title={t("regulation.autoApprovalTitle")} description={t("regulation.autoApprovalDescription")}>
        <div className="regulation-immigration-list">
          <div className="regulation-immigration-row regulation-immigration-row--check">
            <label className="regulation-immigration-checkbox">
              <input
                type="checkbox"
                checked={expansionValue}
                onChange={(e) => onExpansionChange(e.target.checked)}
              />
              <span
                className={
                  expansionValue !== cityAutoApproval.auto_approve_expansion
                    ? "regulation-immigration-checkbox--modified"
                    : ""
                }
              >
                {t("regulation.autoApproveExpansion")}
              </span>
            </label>
          </div>
        </div>
      </RegulationSection>

      <RegulationSection title={t("regulation.autoApproveFacilities")}>
        <div className="regulation-immigration-list">
          {facilityCategories.map((category) => {
            const saved = cityAutoApproval.auto_approve_facilities[category] ?? false;
            const value = pendingAutoApproval.auto_approve_facilities?.[category] ?? saved;
            return (
              <div key={category} className="regulation-immigration-row regulation-immigration-row--check">
                <label className="regulation-immigration-checkbox">
                  <input
                    type="checkbox"
                    checked={value}
                    onChange={(e) => onFacilityCategoryChange(category, e.target.checked)}
                  />
                  <span className={value !== saved ? "regulation-immigration-checkbox--modified" : ""}>
                    {facilityProposalCategoryLabel(category, masterData, t)}
                  </span>
                </label>
              </div>
            );
          })}
        </div>
      </RegulationSection>
    </>
  );
}
