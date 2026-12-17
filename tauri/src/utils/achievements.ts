import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import type { TFunction } from "i18next";
import { buildApiUrl, fetchApi } from "./api";

/** Achievement the core unlocked in this city. polygon is the planar location [[x, z], ...], or null for city-wide ones. */
export type UnlockedAchievement = { id: string; polygon: number[][] | null };

export function achievementNameLabels(t: TFunction): Record<string, string> {
  const items = t("steamAchievements.items", { returnObjects: true });
  if (typeof items !== "object" || items === null) return {};
  return Object.fromEntries(
    Object.entries(items as Record<string, { name: string }>).map(([id, { name }]) => [id, name]),
  );
}

/**
 * Take achievements unlocked in this city that have not been shown yet (POST /api/v1/achievements/take-unshown).
 * The core forgets them once taken, so pass the result to showUnlockedAchievements.
 */
export async function takeUnlockedAchievements(apiBaseUrl: string): Promise<UnlockedAchievement[]> {
  const data = await fetchApi<{ achievements: UnlockedAchievement[] }>(
    buildApiUrl(apiBaseUrl, "/api/v1/achievements/take-unshown"),
    { method: "POST" },
  );
  return data.achievements ?? [];
}

/**
 * Open the achievement window and copy the player profile's achievements to Steam at the same moment,
 * so the in-game window and Steam's notification appear together. 実績のウィンドウが閉じたら(一括で閉じた場合も)解決する。
 */
export async function showUnlockedAchievements(achievements: UnlockedAchievement[]): Promise<void> {
  if (achievements.length === 0) return;
  let markClosed!: () => void;
  const closed = new Promise<void>((resolve) => { markClosed = resolve; });
  const unlisten = await listen<{ window_type: string | null }>("popup-closed", (event) => {
    if (event.payload.window_type === "achievement_unlocked") markClosed();
  });
  try {
    await invoke("open_registered_window", {
      windowType: "achievement_unlocked",
      params: { extra: { achievements, openedAt: Date.now() } },
    });
    await invoke("sync_steam_achievements").catch(console.error);
    await closed;
  } finally {
    unlisten();
  }
}
