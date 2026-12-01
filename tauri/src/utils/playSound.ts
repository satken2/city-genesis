import { listen } from "@tauri-apps/api/event";
import { loadAppSettings, type AppSettings } from "./settings";

const cache = new Map<string, HTMLAudioElement>();

let currentSfxVolume = resolveSfxVolume();
let volumeSyncStarted = false;

/** 設定の master・sfx 音量を初回再生時に購読し、以降の UI 効果音へ反映する。 */
function ensureSfxVolumeSync() {
  if (volumeSyncStarted || typeof window === "undefined") return;
  volumeSyncStarted = true;
  const apply = (settings: AppSettings) => {
    currentSfxVolume = resolveSfxVolume(settings.volumes);
  };
  void loadAppSettings().then(apply).catch(() => {});
  void listen<AppSettings>("settings-updated", (event) => apply(event.payload)).catch(() => {});
}

/** 設定の master・sfx 音量(0〜100)から効果音の再生ゲイン(0〜1)を算出する。 */
export function resolveSfxVolume(volumes?: Record<string, number>): number {
  const clamp = (value: number) => (Number.isFinite(value) ? Math.max(0, Math.min(100, value)) / 100 : 0);
  return clamp(volumes?.master ?? 80) * clamp(volumes?.sfx ?? 70);
}

export function playSound(src: string) {
  ensureSfxVolumeSync();
  if (currentSfxVolume <= 0) return;
  let audio = cache.get(src);
  if (!audio) {
    audio = new Audio(src);
    cache.set(src, audio);
  }
  audio.volume = currentSfxVolume;
  audio.currentTime = 0;
  void audio.play().catch(() => {});
}
