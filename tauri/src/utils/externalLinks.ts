export type ExternalLink = {
  url: string;
  labelKey: string;
};

export const STEAM_WISHLIST_LINK: ExternalLink = {
  url: "https://store.steampowered.com/app/5021240/CityGenesis/",
  labelKey: "common.wishlistOnSteam",
};

export const PLAYTEST_FEEDBACK_LINK: ExternalLink = {
  url: "https://docs.google.com/forms/d/e/1FAIpQLSeRlUecZu-9ALn-n68lJ8TsNuEnoz9BE5HLy9LrFOwgsitzaQ/viewform?usp=publish-editor",
  labelKey: "common.playtestFeedback",
};
