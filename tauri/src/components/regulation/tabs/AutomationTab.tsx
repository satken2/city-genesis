/**
 * Proposal tab
 *
 * How end-of-epoch proposals (city expansion roads and public facilities per category) are handled: ask each time,
 * approve without asking, or stop proposing. Each proposal window's action menu also sets these; this tab is where
 * the player changes them back.
 */

import { useTranslation } from "react-i18next";
import { PROPOSAL_MODE_ASK, PROPOSAL_MODE_AUTO, PROPOSAL_MODE_NEVER } from "../../../constants";
import { useMasterData } from "../../../contexts/MasterDataContext";
import { facilityProposalCategoryLabel } from "../../../utils/facilityProposalCategory";
import type { ProposalModeRegulations } from "../regulationTypes";
import { RegulationSection } from "../RegulationForm";

const MODE_LABEL_KEYS: [number, string][] = [
  [PROPOSAL_MODE_ASK, "regulation.proposalModeAsk"],
  [PROPOSAL_MODE_AUTO, "regulation.proposalModeAuto"],
  [PROPOSAL_MODE_NEVER, "regulation.proposalModeNever"],
];

function ProposalModeRow({
  label,
  value,
  saved,
  onChange,
}: {
  label: string;
  value: number;
  saved: number;
  onChange: (value: number) => void;
}) {
  const { t } = useTranslation();
  return (
    <div className="regulation-immigration-row">
      <span
        className={[
          "regulation-immigration-row__name",
          value !== saved && "regulation-immigration-row__name--modified",
        ]
          .filter(Boolean)
          .join(" ")}
      >
        {label}
      </span>
      <select
        className="regulation-immigration-select"
        value={value}
        onChange={(e) => onChange(Number(e.target.value))}
      >
        {MODE_LABEL_KEYS.map(([mode, key]) => (
          <option key={mode} value={mode}>{t(key)}</option>
        ))}
      </select>
    </div>
  );
}

export function AutomationTab({
  cityProposalModes,
  pendingProposalModes,
  onExpansionChange,
  onFacilityCategoryChange,
}: {
  /** Saved values retrieved from the API */
  cityProposalModes: ProposalModeRegulations;
  /** Draft values; absent keys display saved values. */
  pendingProposalModes: Partial<ProposalModeRegulations>;
  onExpansionChange: (value: number) => void;
  onFacilityCategoryChange: (category: string, value: number) => void;
}) {
  const { t } = useTranslation();
  const masterData = useMasterData();
  const savedExpansion = cityProposalModes.expansion_proposal_mode;
  const facilityCategories = Object.keys(cityProposalModes.facility_proposal_modes);

  return (
    <>
      <RegulationSection title={t("regulation.proposalTitle")} description={t("regulation.proposalDescription")}>
        <div className="regulation-immigration-list">
          <ProposalModeRow
            label={t("regulation.proposalExpansion")}
            value={pendingProposalModes.expansion_proposal_mode ?? savedExpansion}
            saved={savedExpansion}
            onChange={onExpansionChange}
          />
        </div>
      </RegulationSection>

      <RegulationSection title={t("regulation.proposalFacilities")}>
        <div className="regulation-immigration-list">
          {facilityCategories.map((category) => {
            const saved = cityProposalModes.facility_proposal_modes[category] ?? PROPOSAL_MODE_ASK;
            return (
              <ProposalModeRow
                key={category}
                label={facilityProposalCategoryLabel(category, masterData, t)}
                value={pendingProposalModes.facility_proposal_modes?.[category] ?? saved}
                saved={saved}
                onChange={(value) => onFacilityCategoryChange(category, value)}
              />
            );
          })}
        </div>
      </RegulationSection>
    </>
  );
}
