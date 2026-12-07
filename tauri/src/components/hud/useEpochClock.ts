/**
 * 次のエポックまでの残り時間と、時間を止める操作(コックピットが持つ)
 *
 * 時計の正は Unity の太陽で、1周期は朝から、朝と同じ高さまで下がる夕方まで。周期が終わると Unity が `epoch:due` を送り、
 * onDue が開始ボタンと同じ手順でエポックを始める。始められなかったら、渡された stop で時間を止める。
 * UI が持つのは周期の長さ・時間を止めているか・正午に置くかだけで、変わったときと Unity の再起動時に送る。
 * 開始ボタンが押せない間(市庁舎の建設前)も止めて送る。時間を止めても交通の演出は止めない。
 *
 * 周期の長さは設定の分数。設定が「自動」なら人口で決まり、街が育って1ターンに考えることが増えるほど長くなる。
 *
 * 通常モードは進めた状態、それ以外のモードは止めた状態で始め、都市を開く・切り替えるたびとモードが変わるたびに
 * この既定へ戻す。通常モードではエポック完了時や誰も住んでいない待機状態の解除時にも手動停止を解除し、
 * 次のエポックへ進んだあとに止まったままにならないようにする。
 * 時間を固定する間は、止めたまま太陽を正午に置き、止める・進めるの切り替えもさせない(開始だけで進む)。
 * - チュートリアル: 案内を読む間にターンが始まらず、明るい街で説明できるようにするため。
 * - 通常モードで誰も住んでいない間: 最初のターンをプレイヤーの手で始めさせ、開始ボタンを知らないまま待たせないため。
 */
import { PLAY_MODE_NORMAL, PLAY_MODE_TUTORIAL } from "../../constants";

import { useCallback, useEffect, useRef, useState } from "react";
import { listen, type UnlistenFn } from "@tauri-apps/api/event";
import { IPC_EVENT_CLOCK_STATE, IPC_EVENT_EPOCH_DUE, sendClockSettings, type ClockState } from "../../utils/ipc";
import { resolveSfxVolume } from "../../utils/playSound";
import { loadAppSettings, type AppSettings } from "../../utils/settings";

/** 「自動」の周期。[この人口未満, 分] を人口の少ない順に並べ、どれにも当たらなければ最長の分数。 */
const AUTO_INTERVAL_STEPS = [[1000, 5], [10000, 10], [100000, 20]] as const;
/** 「自動」の最短・最長の分数。設定の説明にも出す。 */
export const AUTO_INTERVAL_MIN_MINUTES = AUTO_INTERVAL_STEPS[0][1];
export const AUTO_INTERVAL_MAX_MINUTES = 40;

export function autoEpochIntervalMinutes(population: number): number {
  return AUTO_INTERVAL_STEPS.find(([below]) => population < below)?.[1] ?? AUTO_INTERVAL_MAX_MINUTES;
}

/** プレイモードごとの既定の停止状態。通常モードだけ進めて始める。 */
export function defaultStoppedForPlayMode(playMode: number): boolean {
  return playMode !== PLAY_MODE_NORMAL;
}

/** Unity から受けた残り時間と、受けた時刻(performance.now)。 */
export type EpochClockSnapshot = { remainingSeconds: number; running: boolean; receivedAt: number };

function subscribe<T>(event: string, handler: (payload: T) => void): () => void {
  let disposed = false;
  let unlisten: UnlistenFn | undefined;
  listen<T>(event, ({ payload }) => {
    if (!disposed) handler(payload);
  })
    .then((fn) => (disposed ? fn() : (unlisten = fn)))
    .catch(console.error);
  return () => {
    disposed = true;
    unlisten?.();
  };
}

export function useEpochClock(options: {
  visible: boolean;
  playMode: number;
  /** 取得前は null。 */
  population: number | null;
  blocked: boolean;
  /** 開いている都市のセッション識別子。別都市へ切り替わった検知に使う。 */
  sessionId?: string | null;
  /** エポック完了ごとに増える世代。次のエポックで手動停止を解除するために使う。 */
  epochSeq?: number;
  onDue: (stop: () => void) => void;
}) {
  const { visible, playMode, population, blocked, sessionId = null, epochSeq = 0, onDue } = options;
  const awaitingResidents = playMode === PLAY_MODE_NORMAL && population === 0;
  // 都市を開く・切り替えるたびとモードが変わるたびに既定の停止状態へ揃える。
  // 通常モードではエポック完了時や人口0の待機終了時にも手動停止を解除する。
  // 副作用で戻すと古い停止状態のまま先に clock:set が飛んで 2 連送信になるため、レンダー中に揃える。
  const [scope, setScope] = useState({ visible, playMode, sessionId, epochSeq, awaitingResidents });
  const [stopped, setStopped] = useState(() => (visible ? defaultStoppedForPlayMode(playMode) : true));
  const sessionReset = scope.visible !== visible || scope.playMode !== playMode || scope.sessionId !== sessionId;
  const resumeOnProgress = scope.epochSeq !== epochSeq || (scope.awaitingResidents && !awaitingResidents);
  if (sessionReset || scope.epochSeq !== epochSeq || scope.awaitingResidents !== awaitingResidents) {
    setScope({ visible, playMode, sessionId, epochSeq, awaitingResidents });
    if (visible && (sessionReset || (resumeOnProgress && !defaultStoppedForPlayMode(playMode)))) {
      setStopped(defaultStoppedForPlayMode(playMode));
    }
  }
  // undefined は読み込み前、null は「自動」。
  const [intervalSetting, setIntervalSetting] = useState<number | null | undefined>(undefined);
  const [sfxVolume, setSfxVolume] = useState(() => resolveSfxVolume());
  const [clock, setClock] = useState<EpochClockSnapshot | null>(null);
  const [listening, setListening] = useState(false);
  const onDueRef = useRef(onDue);
  onDueRef.current = onDue;
  const stop = useCallback(() => setStopped(true), []);

  useEffect(() => {
    let disposed = false;
    const apply = (settings: AppSettings) => {
      if (disposed) return;
      setIntervalSetting(settings.epoch_interval_minutes);
      setSfxVolume(resolveSfxVolume(settings.volumes));
    };
    void loadAppSettings().then(apply).catch(console.error);
    const unsubscribe = subscribe<AppSettings>("settings-updated", apply);
    return () => {
      disposed = true;
      unsubscribe();
    };
  }, []);

  const holdNoon = playMode === PLAY_MODE_TUTORIAL || awaitingResidents;
  const shownStopped = stopped || holdNoon;
  const sentStopped = shownStopped || blocked;
  const minutes = intervalSetting ?? (intervalSetting === null && population !== null ? autoEpochIntervalMinutes(population) : null);
  const latestSettingsRef = useRef<{ minutes: number; stopped: boolean; holdNoon: boolean } | null>(null);
  latestSettingsRef.current = minutes === null ? null : { minutes, stopped: sentStopped, holdNoon };

  // Unity は clock:set に即座に clock:state で応えるため、受信リスナーの登録完了を待ってから設定を送る。
  // graphic-reconnected もここで1度だけ購読し、設定変更時の再登録による送信遅延を避ける。
  useEffect(() => {
    if (!visible) {
      setClock(null);
      setListening(false);
      return;
    }
    let disposed = false;
    let unlistenState: UnlistenFn | undefined;
    let unlistenDue: UnlistenFn | undefined;
    let unlistenReconnect: UnlistenFn | undefined;
    void Promise.all([
      listen<ClockState>(IPC_EVENT_CLOCK_STATE, ({ payload }) => {
        if (disposed || !payload || !Number.isFinite(payload.remaining_seconds)) return;
        setClock({ remainingSeconds: payload.remaining_seconds, running: payload.running === true, receivedAt: performance.now() });
      }),
      listen(IPC_EVENT_EPOCH_DUE, () => {
        if (!disposed) onDueRef.current(stop);
      }),
      listen("graphic-reconnected", () => {
        if (disposed || !latestSettingsRef.current) return;
        const { minutes: currentMinutes, stopped: currentStopped, holdNoon: currentHoldNoon } = latestSettingsRef.current;
        void sendClockSettings(currentMinutes * 60, currentStopped, currentHoldNoon).catch(console.error);
      }),
    ])
      .then(([fnState, fnDue, fnReconnect]) => {
        if (disposed) {
          fnState();
          fnDue();
          fnReconnect();
          return;
        }
        unlistenState = fnState;
        unlistenDue = fnDue;
        unlistenReconnect = fnReconnect;
        setListening(true);
      })
      .catch(console.error);
    return () => {
      disposed = true;
      setListening(false);
      unlistenState?.();
      unlistenDue?.();
      unlistenReconnect?.();
    };
  }, [visible, stop]);

  useEffect(() => {
    if (!visible || !listening || minutes === null) return;
    void sendClockSettings(minutes * 60, sentStopped, holdNoon).catch(console.error);
  }, [visible, listening, sessionId, minutes, sentStopped, holdNoon]);

  const toggleStopped = useCallback(() => setStopped((value) => !value), []);

  return { clock, stopped: shownStopped, holdNoon, awaitingResidents, intervalMinutes: minutes, sfxVolume, toggleStopped };
}

/** 手元で減らした残り秒数。 */
export function remainingSecondsOf(clock: EpochClockSnapshot, now: number): number {
  const elapsedSeconds = Math.max(0, now - clock.receivedAt) / 1000;
  return clock.running ? Math.max(0, clock.remainingSeconds - elapsedSeconds) : clock.remainingSeconds;
}
