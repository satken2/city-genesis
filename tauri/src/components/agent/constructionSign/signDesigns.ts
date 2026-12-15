import type { SupportedLanguage } from "../../../utils/locale";
import type { SignDesign } from "./signContent";
import { DevelopmentSign } from "./designs/DevelopmentSign";
import { NoticeBoard } from "./designs/NoticeBoard";
import { OverviewBoard } from "./designs/OverviewBoard";
import { PermitBoard } from "./designs/PermitBoard";
import { PermitPanel } from "./designs/PermitPanel";
import { ProjectBoard } from "./designs/ProjectBoard";

/**
 * Sign design for each city naming language. Languages share a design by the look of signs where they are
 * spoken; the title and wording come from each language's constructionSign translations.
 */
export const SIGN_DESIGNS: Record<SupportedLanguage, SignDesign> = {
  ja: NoticeBoard,
  en: DevelopmentSign,
  "es-419": PermitPanel,
  "zh-Hans": OverviewBoard,
  "zh-Hant": OverviewBoard,
  fr: PermitPanel,
  ko: PermitBoard,
  de: ProjectBoard,
  pl: ProjectBoard,
  ru: OverviewBoard,
  "pt-BR": PermitPanel,
  "es-ES": PermitPanel,
  tr: DevelopmentSign,
  it: PermitPanel,
  id: DevelopmentSign,
  ar: DevelopmentSign,
  "pt-PT": PermitPanel,
  uk: OverviewBoard,
  th: DevelopmentSign,
  vi: OverviewBoard,
  ms: DevelopmentSign,
  nl: ProjectBoard,
  sv: ProjectBoard,
  nb: ProjectBoard,
  da: ProjectBoard,
  fi: ProjectBoard,
  cs: ProjectBoard,
  hu: ProjectBoard,
  ro: PermitPanel,
  bg: OverviewBoard,
  el: PermitPanel,
};
