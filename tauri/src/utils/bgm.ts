import { invoke } from "@tauri-apps/api/core";
import { listen, type UnlistenFn } from "@tauri-apps/api/event";
import { loadAppSettings, type AppSettings } from "./settings";
import { parseDaysSinceEpoch } from "./date";
import {
  INTERIOR_BGM_PRIORITY,
  INTERIOR_BGM_REQUEST_ID,
  IPC_EVENT_INTERIOR_STATE,
  type InteriorStateEvent,
} from "./ipc";

import bgmDefault from "../assets/sounds/bgm-default.opus";
import bgm01 from "../assets/sounds/bgm-01.opus";
import bgm02 from "../assets/sounds/bgm-02.opus";
import bgm04 from "../assets/sounds/bgm-04.opus";
import bgm05 from "../assets/sounds/bgm-05.opus";
import bgm06 from "../assets/sounds/bgm-06.opus";
import bgm07 from "../assets/sounds/bgm-07.opus";
import bgm08 from "../assets/sounds/bgm-08.opus";
import bgm09 from "../assets/sounds/bgm-09.opus";
import bgm10 from "../assets/sounds/bgm-10.opus";
import bgm12 from "../assets/sounds/bgm-12.opus";
import bgmResult from "../assets/sounds/bgm-result.opus";
import bgmOpeningCity from "../assets/sounds/bgm-opening-city.opus";

const BGM_TRACKS: Record<string, string> = {
  default: bgmDefault,
  result: bgmResult,
  "opening-city": bgmOpeningCity,
  "01": bgm01,
  "02": bgm02,
  "04": bgm04,
  "05": bgm05,
  "06": bgm06,
  "07": bgm07,
  "08": bgm08,
  "09": bgm09,
  "10": bgm10,
  "11": bgm06,
  "12": bgm12,
};

// Interior kind -> BGM track key ("none" silences city BGM until a dedicated room track is added).
const INTERIOR_BGM_TRACKS: Record<string, string> = {
  mayor_office: "none",
};
const INTERIOR_EXIT_FADE_IN_MS = 2000;

export type BgmRequest = {
  id: string;
  track: string;
  priority: number;
};

export type SessionStatePayload = {
  current_save_id: string | null;
  session?: Record<string, unknown>;
  city?: Record<string, unknown>;
  apiBaseUrl: string;
  isLoading?: boolean;
};

export class BgmManager {
  private audio: HTMLAudioElement | null = null;
  private currentTrackKey: string | null = null;
  private openingStage: number | null = null;

  private masterVolume: number = 80;
  private bgmVolume: number = 60;
  private fadeGain: number = 1;
  private fadeTimerId: ReturnType<typeof setInterval> | null = null;

  private isGameActive: boolean = false;
  private currentMonth: number | null = null;

  private overrideStack: BgmRequest[] = [];
  private unlistenFns: UnlistenFn[] = [];

  // Whether destroy() has run. listen() registers
  // asynchronously via a Promise, so its unlisten
  // function may not yet be in unlistenFns when destroy()
  // runs. The destroyed flag enables
  // self-unsubscription/early return to prevent leaked listeners
  // and duplicate BGM playback during StrictMode double mounts, etc.
  private destroyed: boolean = false;

  constructor() {
    // Load initial volume settings
    void this.loadVolumeSettings();

    // Listen to volume settings changes
    listen<AppSettings>("settings-updated", (event) => {
      if (this.destroyed) return;
      const settings = event.payload;
      if (settings.volumes) {
        this.masterVolume = settings.volumes.master ?? 80;
        this.bgmVolume = settings.volumes.bgm ?? 60;
        this.updateVolume();
      }
    }).then((unlisten) => {
      if (this.destroyed) {
        unlisten();
      } else {
        this.unlistenFns.push(unlisten);
      }
    }).catch(console.error);

    // Listen to session state changes (game activation, loading, and time updates)
    listen<SessionStatePayload>("session-state", (event) => {
      if (this.destroyed) return;
      const payload = event.payload;
      const isGameActive = payload.current_save_id != null && !payload.isLoading;

      const cityData = payload.city?.city as Record<string, unknown> | undefined;
      const currentDate = (cityData?.current_date as number) ?? null;

      let month: number | null = null;
      if (currentDate != null) {
        const parsed = parseDaysSinceEpoch(currentDate);
        month = parsed.month;
      }

      if (payload.current_save_id == null) {
        this.overrideStack = this.overrideStack.filter((req) => req.id !== INTERIOR_BGM_REQUEST_ID);
      }

      this.updateGameState(isGameActive, month);
    }).then((unlisten) => {
      if (this.destroyed) {
        unlisten();
      } else {
        this.unlistenFns.push(unlisten);
      }
    }).catch(console.error);

    // 購読前に導入が始まっていても、描画済みの場面を取得して再生する。
    let receivedOpeningStage = false;
    listen<number | null>("opening-stage", ({ payload }) => {
      if (this.destroyed) return;
      receivedOpeningStage = true;
      this.setOpeningStage(payload);
    }).then((unlisten) => {
      if (this.destroyed) {
        unlisten();
        return;
      }
      this.unlistenFns.push(unlisten);
      return invoke<number | null>("get_opening_stage").then(stage => {
        if (!this.destroyed && !receivedOpeningStage) this.setOpeningStage(stage);
      });
    }).catch(console.error);

    // Listen to BGM request override event
    listen<{ id: string; track: string; priority?: number }>("bgm:request", (event) => {
      if (this.destroyed) return;
      const payload = event.payload;
      const priority = payload.priority ?? 0;
      this.requestBgm(payload.id, payload.track, priority);
    }).then((unlisten) => {
      if (this.destroyed) {
        unlisten();
      } else {
        this.unlistenFns.push(unlisten);
      }
    }).catch(console.error);

    // Listen to BGM release override event
    listen<{ id: string; fade_in_ms?: number }>("bgm:release", (event) => {
      if (this.destroyed) return;
      const payload = event.payload;
      this.releaseBgm(payload.id, payload.fade_in_ms ?? 0);
    }).then((unlisten) => {
      if (this.destroyed) {
        unlisten();
      } else {
        this.unlistenFns.push(unlisten);
      }
    }).catch(console.error);

    // Silence (or switch to dedicated) BGM while inside an interior room, and fade city BGM in when leaving.
    listen<InteriorStateEvent>(IPC_EVENT_INTERIOR_STATE, ({ payload }) => {
      if (this.destroyed || !payload) return;
      if (payload.active && payload.reason !== "leaving") {
        const track = INTERIOR_BGM_TRACKS[payload.kind];
        if (track) {
          this.requestBgm(INTERIOR_BGM_REQUEST_ID, track, INTERIOR_BGM_PRIORITY);
        }
      } else {
        this.releaseBgm(INTERIOR_BGM_REQUEST_ID, INTERIOR_EXIT_FADE_IN_MS);
      }
    }).then((unlisten) => {
      if (this.destroyed) {
        unlisten();
      } else {
        this.unlistenFns.push(unlisten);
      }
    }).catch(console.error);

    // エポック実行中は完了まで開始時点のBGMを維持し、処理中の日付進行による途中切替を防ぐ。
    // 結果ウィンドウの要求(priority: 10)より低い優先度にして、表示中だけ結果BGMへ切り替えられるようにする。
    listen<{ executing: boolean }>("epoch:executing", (event) => {
      if (this.destroyed) return;
      if (event.payload.executing) {
        this.requestBgm("epoch_executing", this.resolveMonthlyTrack(), 5);
      } else {
        this.releaseBgm("epoch_executing");
      }
    }).then((unlisten) => {
      if (this.destroyed) {
        unlisten();
      } else {
        this.unlistenFns.push(unlisten);
      }
    }).catch(console.error);
  }

  private async loadVolumeSettings() {
    try {
      const settings = await loadAppSettings();
      if (settings.volumes) {
        this.masterVolume = settings.volumes.master ?? 80;
        this.bgmVolume = settings.volumes.bgm ?? 60;
        this.updateVolume();
      }
    } catch (err) {
      console.error("[BgmManager] Failed to load volume settings initially:", err);
    }
  }

  private updateVolume() {
    if (this.audio) {
      const volumeScale = (this.masterVolume / 100) * (this.bgmVolume / 100);
      this.audio.volume = Math.max(0, Math.min(1, volumeScale * this.fadeGain));
    }
  }

  private cancelFade() {
    if (this.fadeTimerId !== null) {
      clearInterval(this.fadeTimerId);
      this.fadeTimerId = null;
    }
  }

  private startFadeIn(audio: HTMLAudioElement, durationMs: number) {
    this.cancelFade();
    if (durationMs <= 0) {
      this.fadeGain = 1;
      this.updateVolume();
      return;
    }
    this.fadeGain = 0;
    this.updateVolume();
    // Use setInterval rather than requestAnimationFrame so fade-in still ticks while the cockpit window is DWM-cloaked during exit.
    const start = Date.now();
    this.fadeTimerId = setInterval(() => {
      if (this.destroyed || this.audio !== audio) {
        this.cancelFade();
        return;
      }
      const t = Math.min(1, Math.max(0, (Date.now() - start) / durationMs));
      // Mild convex ramp sounds linear to human hearing on HTMLAudioElement's amplitude scale.
      this.fadeGain = Math.pow(t, 1.4);
      this.updateVolume();
      if (t >= 1) {
        this.cancelFade();
      }
    }, 33);
  }

  public updateGameState(isGameActive: boolean, month: number | null) {
    let changed = false;
    if (this.isGameActive !== isGameActive) {
      this.isGameActive = isGameActive;
      changed = true;
    }
    if (this.currentMonth !== month) {
      this.currentMonth = month;
      changed = true;
    }

    if (changed) {
      this.evaluateTrack();
    }
  }

  public requestBgm(id: string, track: string, priority: number) {
    // Remove existing request from the same id if any
    this.overrideStack = this.overrideStack.filter((req) => req.id !== id);
    // Push new request
    this.overrideStack.push({ id, track, priority });
    // Sort by priority descending
    this.overrideStack.sort((a, b) => b.priority - a.priority);

    this.evaluateTrack();
  }

  public releaseBgm(id: string, fadeInMs: number = 0) {
    this.overrideStack = this.overrideStack.filter((req) => req.id !== id);
    this.evaluateTrack(fadeInMs);
  }

  private setOpeningStage(stage: number | null) {
    if (stage === this.openingStage) return;
    this.openingStage = stage;
    this.evaluateTrack();
  }

  private resolveMonthlyTrack(): string {
    if (this.currentMonth !== null) {
      const monthStr = this.currentMonth.toString().padStart(2, "0");
      if (BGM_TRACKS[monthStr]) {
        return monthStr;
      }
    }
    return "default";
  }

  private evaluateTrack(fadeInMs: number = 0) {
    if (!this.isGameActive && this.openingStage === null) {
      this.stop();
      return;
    }

    let targetTrackKey = "default";

    if (!this.isGameActive) {
      targetTrackKey = this.openingStage === 3 ? "opening-city" : "02";
    } else if (this.overrideStack.length > 0) {
      targetTrackKey = this.overrideStack[0].track;
    } else {
      targetTrackKey = this.resolveMonthlyTrack();
    }

    if (targetTrackKey === "none") {
      this.stop();
      return;
    }

    if (this.currentTrackKey === targetTrackKey) {
      return;
    }

    this.play(targetTrackKey, fadeInMs);
  }

  private play(trackKey: string, fadeInMs: number = 0) {
    if (this.destroyed) return;
    const src = BGM_TRACKS[trackKey] || BGM_TRACKS.default;

    this.stop();
    const audio = new Audio(src);
    this.audio = audio;
    this.currentTrackKey = trackKey;
    audio.loop = true;
    this.fadeGain = fadeInMs > 0 ? 0 : 1;
    this.updateVolume();

    void audio
      .play()
      .then(() => {
        if (this.destroyed || this.audio !== audio) return;
        if (fadeInMs > 0) this.startFadeIn(audio, fadeInMs);
      })
      .catch((err) => {
        if (this.audio !== audio) return;
        this.stop();
        console.error(`[BgmManager] Failed to play BGM track: ${trackKey}`, err);
      });
  }

  private stop() {
    this.cancelFade();
    this.fadeGain = 1;
    if (this.audio) {
      this.audio.pause();
      this.audio = null;
    }
    this.currentTrackKey = null;
  }

  public destroy() {
    this.destroyed = true;
    this.stop();
    for (const unlisten of this.unlistenFns) {
      unlisten();
    }
    this.unlistenFns = [];
  }
}
