import { RESOURCE_NONMETALLIC, RESOURCE_OIL, RESOURCE_ORE, RESOURCE_WATER } from "../../constants";

/** Area color by resource product. Match Unity's ResourceManager. */
const RESOURCE_COLORS: Record<number, string> = {
  [RESOURCE_OIL]: "#262626",
  [RESOURCE_ORE]: "#e6991a",
  [RESOURCE_WATER]: "#0099e6",
  [RESOURCE_NONMETALLIC]: "#b04f8a",
};

export const resourceColor = (productId: number) => RESOURCE_COLORS[productId] ?? "#808080";
