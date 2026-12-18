/**
 * Shared types for the regulations window
 *
 * Keep only types referenced by both CityRegulationWindow and its tab components.
 * Logic such as unit conversion and key lists belongs in the owning tab's file.
 */

/**
 * Fields used by the regulations window from GET /api/v1/city.
 */
export type CityData = {
  city: {
    max_speed: Record<string, number>;
    repair_threshold?: number;
    repair_threshold_path?: number;
    obstruction_light_height: number;
  };
};

/**
 * Response type for GET /api/v1/city/regulations.
 * Includes building regulations (parking requirement), immigration regulations, social security policies, and
 * education policy.
 */
export type RegulationsData = {
  work_hours: number;
  required_parking_ratio: number; // Parking area required of new tenant buildings, as a 0–1 ratio of total floor area. Citywide.
  // Immigration regulations (admission conditions set as player policy)
  immigration_age_min: number;
  immigration_age_max: number;
  immigration_enabled: boolean;
  immigration_allow_single: boolean;
  immigration_allow_married_no_children: boolean;
  immigration_allow_with_children: boolean;
  immigration_gender_policy: number; // 0 = unrestricted, 1 = male household heads only, 2 = female household heads only
  immigration_skill_thresholds: Record<string, number>; // skill_id (string) → minimum value
  immigration_quota: number; // Maximum people admitted per epoch. 0 = unlimited.
  immigration_max_unemployment_rate: number; // 0–1. No new applicants after an epoch above this unemployment rate. 1 = never stop.
  // Social security policies (benefit rates as 0–1 ratios)
  retirement_age: number;
  unemployment_benefit_ratio: number;
  pension_benefit_ratio: number;
  cash_payment_ratio: number;
  livelihood_assistance_ratio: number;
  // Education policy
  school_graduation_age: number;
  school_seats_needed: Record<string, number>; // selectable graduation age (string) → school capacity needed at that age
  // Register end-of-epoch proposals without asking
  auto_approve_expansion: boolean;
  auto_approve_facilities: Record<string, boolean>; // category key (product ID string or "education") → auto-approve
};

/** Draft auto-approval settings for end-of-epoch proposals. */
export type AutoApprovalRegulations = {
  auto_approve_expansion: boolean;
  auto_approve_facilities: Record<string, boolean>;
};

/**
 * Draft social security policy values.
 * Retirement age in years, unemployment benefits/pensions/cash payments as ratios of district standard wages,
 * and income support as a ratio of the shortfall.
 */
export type WelfareRegulations = {
  retirement_age: number;
  unemployment_benefit_ratio: number;
  pension_benefit_ratio: number;
  cash_payment_ratio: number;
  livelihood_assistance_ratio: number;
};

/**
 * Draft immigration regulation values.
 * Manage separately from building regulations because fields include bool/dict types.
 */
export type ImmigrationRegulations = {
  immigration_age_min: number;
  immigration_age_max: number;
  immigration_enabled: boolean;
  immigration_allow_single: boolean;
  immigration_allow_married_no_children: boolean;
  immigration_allow_with_children: boolean;
  immigration_gender_policy: number;
  immigration_skill_thresholds: Record<string, number>;
  immigration_quota: number;
  immigration_max_unemployment_rate: number;
};

/**
 * Keys for numeric building regulations.
 * Immigration includes bool/dict fields, so numeric building regulation handlers use only these keys.
 */
export type BuildingRegKey = "required_parking_ratio";

/**
 * Draft speed limits.
 * Keys are path_variant IDs (numeric strings); values are km/h.
 */
export type SpeedMap = Record<string, number>;

/**
 * Path variant information from master data.
 * Shared by save payload construction in the window and list rendering in the speed limit tab.
 */
export type PathVariantInfo = {
  id: number;
  display_name: string;
  type: number;
  default_speed_limit: number;
};
