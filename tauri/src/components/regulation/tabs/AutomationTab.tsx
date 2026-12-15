/**
 * Automation tab
 *
 * Whether to register the end-of-epoch proposals (city expansion roads and public facilities) without asking.
 * The proposal windows' "auto-approve" button turns these on; this tab is where the player turns them off.
 */

import { useTranslation } from "react-i18next";
import type { AutoApprovalKey, AutoApprovalRegulations } from "../regulationTypes";
import { RegulationSection } from "../RegulationForm";

/** Keys used for save payloads and change detection */
export const AUTO_APPROVAL_KEYS = ["auto_approve_expansion", "auto_approve_facilities"] as const;

const CHECKS: { key: AutoApprovalKey; labelKey: string }[] = [
  { key: "auto_approve_expansion", labelKey: "regulation.autoApproveExpansion" },
  { key: "auto_approve_facilities", labelKey: "regulation.autoApproveFacilities" },
];

export function AutomationTab({
  cityAutoApproval,
  pendingAutoApproval,
  onChange,
}: {
  /** Saved values retrieved from the API */
  cityAutoApproval: AutoApprovalRegulations;
  /** Draft values; absent keys display saved values. */
  pendingAutoApproval: Partial<AutoApprovalRegulations>;
  onChange: (key: AutoApprovalKey, value: boolean) => void;
}) {
  const { t } = useTranslation();
  return (
    <RegulationSection title={t("regulation.autoApprovalTitle")} description={t("regulation.autoApprovalDescription")}>
      <div className="regulation-immigration-list">
        {CHECKS.map(({ key, labelKey }) => {
          const value = pendingAutoApproval[key] ?? cityAutoApproval[key];
          return (
            <div key={key} className="regulation-immigration-row regulation-immigration-row--check">
              <label className="regulation-immigration-checkbox">
                <input type="checkbox" checked={value} onChange={(e) => onChange(key, e.target.checked)} />
                <span className={value !== cityAutoApproval[key] ? "regulation-immigration-checkbox--modified" : ""}>
                  {t(labelKey)}
                </span>
              </label>
            </div>
          );
        })}
      </div>
    </RegulationSection>
  );
}
