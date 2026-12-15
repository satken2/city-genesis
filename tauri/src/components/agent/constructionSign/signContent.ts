import type { TFunction } from "i18next";
import type { ReactElement } from "react";
import { formatEpochDate, formatEpochDateRange } from "../../../utils/date";

/**
 * What a construction sign prints. Text and number formats follow the city's naming language, since the sign
 * stands in the city. Figures come from data the detail panel already has, so they are approximate.
 */
export type SignContent = {
  /** Translator fixed to the city's naming language. */
  t: TFunction;
  /** Intl locale of the city's naming language. */
  locale: string;
  /** Printed as the permit number. */
  permitId: number;
  name: string;
  use: string;
  site: string;
  owner: string;
  floors: number | null;
  height: number | null;
  buildingArea: number | null;
  floorArea: number | null;
  startDay: number;
  /** Start day plus the standard construction duration; null while the estimate is unavailable. */
  endDay: number | null;
};

export type SignDesignProps = { content: SignContent };

/** Rendering component for one sign design. Each city language picks one in signDesigns.ts. */
export type SignDesign = (props: SignDesignProps) => ReactElement;

export type SignField =
  | "name"
  | "use"
  | "site"
  | "owner"
  | "floors"
  | "height"
  | "buildingArea"
  | "floorArea"
  | "period";

export type SignRow = { field: SignField; label: string; value: string };

function formatValue(content: SignContent, field: SignField): string {
  const { t, locale } = content;
  const number = (value: number, digits: number) =>
    new Intl.NumberFormat(locale, { maximumFractionDigits: digits }).format(value);
  switch (field) {
    case "name":
    case "use":
    case "site":
    case "owner":
      return content[field];
    case "floors":
      return content.floors == null ? "" : t("constructionSign.floorsValue", { floors: content.floors });
    case "height":
      return content.height == null ? "" : `${number(content.height, 1)} m`;
    case "buildingArea":
    case "floorArea": {
      const area = content[field];
      return area == null ? "" : `${number(area, 0)} m²`;
    }
    case "period":
      return content.endDay == null
        ? formatEpochDate(content.startDay, locale)
        : formatEpochDateRange(content.startDay, content.endDay, locale);
  }
}

/** Label and value rows for the fields in the given order. Fields without a value are left out. */
export function signRows(content: SignContent, fields: SignField[]): SignRow[] {
  return fields
    .map((field) => ({ field, label: content.t(`constructionSign.${field}`), value: formatValue(content, field) }))
    .filter((row) => row.value !== "");
}
