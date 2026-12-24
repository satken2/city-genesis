/**
 * 次のエポックまでの残り時間と、時間を止める操作(コックピットが持つ)
 *
 * 時計の正は Unity の太陽で、1周期は朝から始まり、設定の「ターン中の空」に従って進む。周期が終わると Unity が `epoch:due` を送り、
 * onDue が開始ボタンと同じ手順でエポックを始める。始められなかったら、渡された stop で時間を止める。
 * UI が持つのは周期の長さ・時間を止めているか・空の選択だけで、変わったときと Unity の再起動時に送る。
 * 開始ボタンが押せない間(市庁舎の建設前)も止めて送る。時間を止めても交通の演出は止めない。
 *
 * 周期の長さは、直近3ターンにかけた時間の平均を10秒単位で切り上げたもの(記録が無ければ2分、最短30秒)。かけた時間は
 * 前のエポックの完了から次のエポックの開始までの実時間で、時間を止めていても延長しても固定していても同じに数える。
 * 記録は保存せず、下の停止状態と同じく都市を開く・切り替えるたびとモードが変わるたびに捨てる。
 * 残り時間の延長(`extendClock`)は Unity がその日だけ残り時間を延ばすもので、UI の周期の長さは変えない。
 *
 * 通常モードは進めた状態、それ以外のモードは止めた状態で始め、都市を開く・切り替えるたびとモードが変わるたびに
 * この既定へ戻す。通常モードではエポック完了時や誰も住んでいない待機状態の解除時にも手動停止を解除し、
 * 次のエポックへ進んだあとに止まったままにならないようにする。
 * 時間を固定する間は、設定によらず止めたまま太陽を正午に置き、止める・進めるの切り替えもさせない(開始だけで進む)。
 * - チュートリアル: 案内を読む間にターンが始まらず、明るい街で説明できるようにするため。
 * - 通常モードで誰も住んでいない間: 最初のターンをプレイヤーの手で始めさせ、開始ボタンを知らないまま待たせないため。
 */
import { PLAY_MODE_DIORAMA, PLAY_MODE_NORMAL, PLAY_MODE_TUTORIAL } from "../../constants";

import { useCallback, useEffect, useRef, useState } from "react";
import { listen, type UnlistenFn } from "@tauri-apps/api/event";
import {
  IPC_EVENT_CLOCK_STATE, IPC_EVENT_EPOCH_DUE, sendClockExtension, sendClockSettings, type ClockSky, type ClockState,
} from "../../utils/ipc";
import { resolveSfxVolume } from "../../utils/playSound";
import { loadAppSettings, type AppSettings, type TurnSky } from "../../utils/settings";

const FIRST_CYCLE_SECONDS = 120;
const MIN_CYCLE_SECONDS = 30;
const CYCLE_HISTORY_TURNS = 3;
const CYCLE_ROUNDING_SECONDS = 10;
/** 延長ボタン1回で延ばす秒数。 */
const CLOCK_EXTENSION_SECONDS = 60;

/** 直近のターンにかけた秒数(古い順)から次の周期の秒数を決める。 */
export function epochCycleSeconds(turnSeconds: readonly number[]): number {
  if (turnSeconds.length === 0) return FIRST_CYCLE_SECONDS;
  const average = turnSeconds.reduce((sum, seconds) => sum + seconds, 0) / turnSeconds.length;
  return Math.max(MIN_CYCLE_SECONDS, Math.ceil(average / CYCLE_ROUNDING_SECONDS) * CYCLE_ROUNDING_SECONDS);
}

/** プレイモードごとの既定の停止状態。通常モードだけ進めて始める。 */
export function defaultStoppedForPlayMode(playMode: number): boolean {
  return playMode !== PLAY_MODE_NORMAL;
}

/** Unity から受けた残り時間と、受けた時刻(performance.now)。 */
export type EpochClockSnapshot = { remainingSeconds: number; running: boolean; worldPaused?: boolean; receivedAt: number };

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
  /** エポック完了ごとに増える世代。次のエポックで手動停止を解除し、ターンにかけた時間を記録するために使う。 */
  epochSeq?: number;
  epochExecuting?: boolean;
  onDue: (stop: () => void) => void;
}) {
  const { visible, playMode, population, blocked, sessionId = null, epochSeq = 0, epochExecuting = false, onDue } = options;
  const awaitingResidents = playMode === PLAY_MODE_NORMAL && population === 0;
  // 都市を開く・切り替えるたびとモードが変わるたびに既定の停止状態へ揃える。
  // 通常モードではエポック完了時や人口0の待機終了時にも手動停止を解除する。
  // 副作用で戻すと古い停止状態や周期のまま先に clock:set が飛んで 2 連送信になるため、レンダー中に揃える。
  const [scope, setScope] = useState({ visible, playMode, sessionId, epochSeq, awaitingResidents, epochExecuting });
  const [stopped, setStopped] = useState(() => (visible ? defaultStoppedForPlayMode(playMode) : true));
  // startedAt はターンの始まり、executedAt はそのターンで最後にエポックを始めた時刻(どちらも performance.now)。
  const [turns, setTurns] = useState(() => ({ startedAt: performance.now(), executedAt: null as number | null, seconds: [] as number[] }));
  const sessionReset = scope.visible !== visible || scope.playMode !== playMode || scope.sessionId !== sessionId;
  const turnEnded = scope.epochSeq !== epochSeq;
  const resumeOnProgress = turnEnded || (scope.awaitingResidents && !awaitingResidents);
  if (sessionReset || turnEnded || scope.awaitingResidents !== awaitingResidents || scope.epochExecuting !== epochExecuting) {
    setScope({ visible, playMode, sessionId, epochSeq, awaitingResidents, epochExecuting });
    if (visible && (sessionReset || (resumeOnProgress && !defaultStoppedForPlayMode(playMode)))) {
      setStopped(defaultStoppedForPlayMode(playMode));
    }
    const now = performance.now();
    if (sessionReset) {
      setTurns({ startedAt: now, executedAt: null, seconds: [] });
    } else if (turnEnded) {
      const spent = ((turns.executedAt ?? now) - turns.startedAt) / 1000;
      setTurns({ startedAt: now, executedAt: null, seconds: [...turns.seconds, spent].slice(-CYCLE_HISTORY_TURNS) });
    } else if (epochExecuting && !scope.epochExecuting) {
      setTurns({ ...turns, executedAt: now });
    }
  }
  const [sfxVolume, setSfxVolume] = useState(() => resolveSfxVolume());
  const [turnSky, setTurnSky] = useState<TurnSky>("evening");
  const [clock, setClock] = useState<EpochClockSnapshot | null>(null);
  const [listening, setListening] = useState(false);
  const onDueRef = useRef(onDue);
  onDueRef.current = onDue;
  const stop = useCallback(() => setStopped(true), []);

  useEffect(() => {
    let disposed = false;
    const apply = (settings: AppSettings) => {
      if (disposed) return;
      setSfxVolume(resolveSfxVolume(settings.volumes));
      setTurnSky(settings.turn_sky);
    };
    void loadAppSettings().then(apply).catch(console.error);
    const unsubscribe = subscribe<AppSettings>("settings-updated", apply);
    return () => {
      disposed = true;
      unsubscribe();
    };
  }, []);

  // ジオラマのターンは残り時間も空も使わずに裏で進む(diorama/useSilentTurns)。Unity の時計は正午で止めておく。
  const fixed = playMode === PLAY_MODE_TUTORIAL || playMode === PLAY_MODE_DIORAMA || awaitingResidents;
  // 正午に置く空のうち、設定の「昼のまま」は計算中も昼のまま、時間を固定している間は計算中だけ夜にする。
  const sky: ClockSky = !fixed && turnSky === "noon" ? "daylight" : fixed ? "noon" : turnSky;
  const shownStopped = stopped || fixed;
  const sentStopped = shownStopped || blocked;
  const cycleSeconds = epochCycleSeconds(turns.seconds);
  const latestSettingsRef = useRef({ cycleSeconds, stopped: sentStopped, sky });
  latestSettingsRef.current = { cycleSeconds, stopped: sentStopped, sky };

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
        setClock({
          remainingSeconds: payload.remaining_seconds,
          running: payload.running === true,
          worldPaused: payload.world_paused === true,
          receivedAt: performance.now(),
        });
      }),
      listen(IPC_EVENT_EPOCH_DUE, () => {
        if (!disposed) onDueRef.current(stop);
      }),
      listen("graphic-reconnected", () => {
        if (disposed) return;
        const current = latestSettingsRef.current;
        void sendClockSettings(current.cycleSeconds, current.stopped, current.sky).catch(console.error);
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
    if (!visible || !listening) return;
    void sendClockSettings(cycleSeconds, sentStopped, sky).catch(console.error);
  }, [visible, listening, sessionId, cycleSeconds, sentStopped, sky]);

  const toggleStopped = useCallback(() => setStopped((value) => !value), []);
  const extendClock = useCallback(() => void sendClockExtension(CLOCK_EXTENSION_SECONDS).catch(console.error), []);

  const worldPaused = clock?.worldPaused === true;
  return { clock, stopped: shownStopped, fixed, worldPaused, awaitingResidents, sfxVolume, toggleStopped, extendClock };
}

/** 手元で減らした残り秒数。 */
export function remainingSecondsOf(clock: EpochClockSnapshot, now: number): number {
  const elapsedSeconds = Math.max(0, now - clock.receivedAt) / 1000;
  return clock.running ? Math.max(0, clock.remainingSeconds - elapsedSeconds) : clock.remainingSeconds;
}
