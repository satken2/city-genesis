import { listen } from "@tauri-apps/api/event";
import { loadAppSettings, type AppSettings } from "./settings";

const cache = new Map<string, HTMLAudioElement>();

/** 音を成す正弦波の1つ。gain は音の中での強さの比、decaySeconds は鳴り始めから聞こえなくなるまで。 */
type TonePartial = { frequencyHz: number; gain: number; decaySeconds: number };

type ToneSpec = {
  attackSeconds: number;
  /** 効果音音量に対する基準ゲイン。BGM や環境音の上からでも聞き取れる強さにしつつ、最大音量時のクリップを避ける。 */
  baseGain: number;
  partials: readonly TonePartial[];
};

const COUNTDOWN_BEEP_TONE: ToneSpec = {
  attackSeconds: 0.005,
  baseGain: 0.6,
  partials: [{ frequencyHz: 880, gain: 1, decaySeconds: 0.08 }],
};
/**
 * トライアングルを打った「チーン」。曲げた鋼の棒が響くときの周波数は 1:3:5… の2乗に比例して並び(ここでは 19.7Hz × 奇数の2乗)、
 * 高いものほど早く消える。わずかにずれた組は、余韻をゆっくり揺らすためのもの。
 */
const EPOCH_START_TONE: ToneSpec = {
  attackSeconds: 0.002,
  baseGain: 0.2,
  partials: [
    { frequencyHz: 1596, gain: 0.12, decaySeconds: 2.6 },
    { frequencyHz: 2384, gain: 0.3, decaySeconds: 2.8 },
    { frequencyHz: 2386.5, gain: 0.15, decaySeconds: 2.8 },
    { frequencyHz: 3329, gain: 0.35, decaySeconds: 2.4 },
    { frequencyHz: 4432, gain: 0.5, decaySeconds: 2.2 },
    { frequencyHz: 4435.5, gain: 0.25, decaySeconds: 2.2 },
    { frequencyHz: 5693, gain: 0.3, decaySeconds: 1.6 },
    { frequencyHz: 7112, gain: 0.25, decaySeconds: 1.1 },
    { frequencyHz: 8688, gain: 0.15, decaySeconds: 0.7 },
    { frequencyHz: 10421, gain: 0.1, decaySeconds: 0.4 },
    { frequencyHz: 12313, gain: 0.06, decaySeconds: 0.25 },
  ],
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

function scheduleTone(ctx: AudioContext, spec: ToneSpec, volume: number) {
  const start = ctx.currentTime;
  for (const partial of spec.partials) {
    const end = start + partial.decaySeconds;
    const osc = ctx.createOscillator();
    const gain = ctx.createGain();
    osc.frequency.setValueAtTime(partial.frequencyHz, start);
    // 0 から立ち上げて指数減衰させ、開始・終了時のクリックノイズを防ぐ。
    gain.gain.setValueAtTime(0.0001, start);
    gain.gain.linearRampToValueAtTime(volume * spec.baseGain * partial.gain, start + spec.attackSeconds);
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
}

function playTone(spec: ToneSpec, requestedVolume: number) {
  if (!Number.isFinite(requestedVolume) || requestedVolume <= 0) return;
  const volume = Math.min(1, requestedVolume);
  const ctx = getAudioContext();
  if (!ctx) return;
  if (ctx.state === "running") {
    scheduleTone(ctx, spec, volume);
    return;
  }
  const requestedAt = performance.now();
  void ctx
    .resume()
    .then(() => {
      if (ctx.state === "running" && performance.now() - requestedAt < TONE_MAX_RESUME_DELAY_MS) {
        scheduleTone(ctx, spec, volume);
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

/** エポック開始の合図として、トライアングルの「チーン」を Web Audio API で合成して鳴らす。 */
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
