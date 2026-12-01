import { listen } from "@tauri-apps/api/event";
import { loadAppSettings, type AppSettings } from "./settings";

const cache = new Map<string, HTMLAudioElement>();

// 効果音音量に対する基準ゲイン。BGM や環境音の上からでも聞き取れる強さにしつつ、最大音量時のクリップを避ける。
const COUNTDOWN_BEEP_FREQUENCY_HZ = 880;
const COUNTDOWN_BEEP_ATTACK_SECONDS = 0.005;
const COUNTDOWN_BEEP_DURATION_SECONDS = 0.08;
const COUNTDOWN_BEEP_BASE_GAIN = 0.6;
// Autoplay 制限等で resume() が遅れて解決した場合に、過去の秒の音が後から鳴るのを防ぐ上限。
const COUNTDOWN_BEEP_MAX_RESUME_DELAY_MS = 200;

let sharedAudioContext: AudioContext | null = null;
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

function getAudioContext(): AudioContext | null {
  if (typeof window === "undefined") return null;
  const Ctor = window.AudioContext;
  if (typeof Ctor !== "function") return null;
  if (!sharedAudioContext || sharedAudioContext.state === "closed") {
    sharedAudioContext = new Ctor();
  }
  return sharedAudioContext;
}

function scheduleBeep(ctx: AudioContext, peakGain: number) {
  const start = ctx.currentTime;
  const osc = ctx.createOscillator();
  const gain = ctx.createGain();
  osc.type = "sine";
  osc.frequency.setValueAtTime(COUNTDOWN_BEEP_FREQUENCY_HZ, start);
  // 0 から立ち上げて指数減衰させ、開始・終了時のクリックノイズを防ぐ。
  gain.gain.setValueAtTime(0.0001, start);
  gain.gain.linearRampToValueAtTime(peakGain, start + COUNTDOWN_BEEP_ATTACK_SECONDS);
  gain.gain.exponentialRampToValueAtTime(0.0001, start + COUNTDOWN_BEEP_DURATION_SECONDS);
  osc.connect(gain);
  gain.connect(ctx.destination);
  osc.onended = () => {
    osc.disconnect();
    gain.disconnect();
  };
  osc.start(start);
  osc.stop(start + COUNTDOWN_BEEP_DURATION_SECONDS + 0.01);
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

/** エポック開始直前のカウントダウン用に、短い電子音「ピッ」を Web Audio API で合成して鳴らす。 */
export function playCountdownBeep(volume: number) {
  if (!Number.isFinite(volume) || volume <= 0) return;
  const peakGain = Math.min(1, volume) * COUNTDOWN_BEEP_BASE_GAIN;
  const ctx = getAudioContext();
  if (!ctx) return;
  if (ctx.state === "running") {
    scheduleBeep(ctx, peakGain);
    return;
  }
  const requestedAt = performance.now();
  void ctx
    .resume()
    .then(() => {
      if (ctx.state === "running" && performance.now() - requestedAt < COUNTDOWN_BEEP_MAX_RESUME_DELAY_MS) {
        scheduleBeep(ctx, peakGain);
      }
    })
    .catch(() => {});
}

/** テスト用にキャッシュした AudioContext を解放する。 */
export function resetAudioContextForTest() {
  sharedAudioContext = null;
}
