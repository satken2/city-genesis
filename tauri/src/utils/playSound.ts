import { listen } from "@tauri-apps/api/event";
import { loadAppSettings, type AppSettings } from "./settings";

const cache = new Map<string, HTMLAudioElement>();

type ToneSpec = {
  type: OscillatorType;
  frequencyHz: number;
  attackSeconds: number;
  sustainSeconds: number;
  releaseSeconds: number;
  baseGain: number;
};

// 効果音音量に対する基準ゲイン。BGM や環境音の上からでも聞き取れる強さにしつつ、最大音量時のクリップを避ける。
const COUNTDOWN_BEEP_TONE: ToneSpec = {
  type: "sine",
  frequencyHz: 880,
  attackSeconds: 0.005,
  sustainSeconds: 0,
  releaseSeconds: 0.075,
  baseGain: 0.6,
};
// カウントダウンの「ピッ」(880Hz)と対になる1オクターブ下の「プー」。持続音のため基準ゲインを抑えて聴感音量を揃える。
const EPOCH_START_TONE: ToneSpec = {
  type: "triangle",
  frequencyHz: 440,
  attackSeconds: 0.01,
  sustainSeconds: 0.32,
  releaseSeconds: 0.12,
  baseGain: 0.32,
};
// Autoplay 制限等で resume() が遅れて解決した場合に、遅れた合図音が後から鳴るのを防ぐ上限。
const TONE_MAX_RESUME_DELAY_MS = 200;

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

function scheduleTone(ctx: AudioContext, spec: ToneSpec, peakGain: number) {
  const start = ctx.currentTime;
  const attackEnd = start + spec.attackSeconds;
  const sustainEnd = attackEnd + spec.sustainSeconds;
  const end = sustainEnd + spec.releaseSeconds;
  const osc = ctx.createOscillator();
  const gain = ctx.createGain();
  osc.type = spec.type;
  osc.frequency.setValueAtTime(spec.frequencyHz, start);
  // 0 から立ち上げて指数減衰させ、開始・終了時のクリックノイズを防ぐ。
  gain.gain.setValueAtTime(0.0001, start);
  gain.gain.linearRampToValueAtTime(peakGain, attackEnd);
  if (spec.sustainSeconds > 0) {
    gain.gain.setValueAtTime(peakGain, sustainEnd);
  }
  gain.gain.exponentialRampToValueAtTime(0.0001, end);
  osc.connect(gain);
  gain.connect(ctx.destination);
  osc.onended = () => {
    osc.disconnect();
    gain.disconnect();
  };
  osc.start(start);
  osc.stop(end + 0.01);
}

function playTone(spec: ToneSpec, volume: number) {
  if (!Number.isFinite(volume) || volume <= 0) return;
  const peakGain = Math.min(1, volume) * spec.baseGain;
  const ctx = getAudioContext();
  if (!ctx) return;
  if (ctx.state === "running") {
    scheduleTone(ctx, spec, peakGain);
    return;
  }
  const requestedAt = performance.now();
  void ctx
    .resume()
    .then(() => {
      if (ctx.state === "running" && performance.now() - requestedAt < TONE_MAX_RESUME_DELAY_MS) {
        scheduleTone(ctx, spec, peakGain);
      }
    })
    .catch(() => {});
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
  playTone(COUNTDOWN_BEEP_TONE, volume);
}

/** エポック開始の合図として、低めの電子音「プー」を Web Audio API で合成して鳴らす。 */
export function playEpochStartSound(volume?: number) {
  let resolved = volume;
  if (resolved === undefined) {
    ensureSfxVolumeSync();
    resolved = currentSfxVolume;
  }
  playTone(EPOCH_START_TONE, resolved);
}

/** テスト用にキャッシュした AudioContext を解放する。 */
export function resetAudioContextForTest() {
  sharedAudioContext = null;
}
