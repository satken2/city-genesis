import { RESOURCE_NONMETALLIC, RESOURCE_OIL, RESOURCE_ORE, RESOURCE_WATER } from "../../constants";

/** Area color by resource product. Match Unity's ResourceManager. */
const RESOURCE_COLORS: Record<number, string> = {
  [RESOURCE_OIL]: "#262626",
  [RESOURCE_ORE]: "#e6991a",
  [RESOURCE_WATER]: "#0099e6",
  [RESOURCE_NONMETALLIC]: "#b04f8a",
};

export const resourceColor = (productId: number) => RESOURCE_COLORS[productId] ?? "#808080";

/** Darker shade for names written over an area filled with the resource color. */
export const resourceNameColor = (productId: number) =>
  `rgb(${resourceColor(productId).match(/[0-9a-f]{2}/gi)!.map((hex) => Math.round(parseInt(hex, 16) * 0.55)).join(", ")})`;
