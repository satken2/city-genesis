/**
 * 次のエポックまでの残り時間(分:秒)ボタン。
 * 数字が変わるたびに描き直すのはこの部品だけにし、コックピット全体を描き直さない。
 * 進行中に残り1分を切ると警告アイコンと同じ赤点滅を始め、残り10秒を切ると1秒ごとに短い電子音を鳴らす。
 * fixed の間(時間を固定している間)は残り時間が無いので --:-- を出し、止めている表示のまま押せない。
 * チュートリアルの説明で止めている表示を見せるため、無効化の灰色にはしない。
 */
import { useEffect, useRef, useState } from "react";
import { playCountdownBeep } from "../../utils/playSound";
import { remainingSecondsOf, type EpochClockSnapshot } from "./useEpochClock";

/** 赤点滅を始める残り秒数(表示が 0:59 以下)。 */
export const COUNTDOWN_BLINK_SECONDS = 60;
/** 1秒ごとの電子音を鳴らし始める表示秒数(実残り10秒未満の 0:10〜0:01)。 */
export const COUNTDOWN_BEEP_SECONDS = 10;

/** 次に表示の整数秒が切り替わるまでの待ち時間(ms)。0秒以下なら不要なので null。 */
export function nextCountdownTickDelayMs(remainingSeconds: number): number | null {
  if (!Number.isFinite(remainingSeconds) || remainingSeconds <= 0) return null;
  const total = Math.ceil(remainingSeconds);
  const untilNextSecondMs = (remainingSeconds - (total - 1)) * 1000;
  return Math.max(16, Math.ceil(untilNextSecondMs) + 5);
}

/** 進行中のカウントダウンが残り1分を切って点滅対象か。 */
export function isCountdownImminent(active: boolean, totalSeconds: number | null): boolean {
  return active && totalSeconds !== null && totalSeconds < COUNTDOWN_BLINK_SECONDS;
}

/**
 * 残り10秒〜1秒のカウントダウン音を今回鳴らすべきか判定し、次の記録秒を返す。
 * Unity からのドリフト補正で秒数がわずかに戻っても、同じ秒が二重に鳴らないよう前回より減ったときだけ鳴らす。
 */
export function evaluateCountdownBeep(
  active: boolean,
  totalSeconds: number | null,
  lastBeepSecond: number | null,
): { shouldBeep: boolean; nextLastBeepSecond: number | null } {
  if (!active || totalSeconds === null || totalSeconds > COUNTDOWN_BEEP_SECONDS) {
    return { shouldBeep: false, nextLastBeepSecond: null };
  }
  if (totalSeconds < 1) {
    return { shouldBeep: false, nextLastBeepSecond: lastBeepSecond };
  }
  if (lastBeepSecond !== null && totalSeconds >= lastBeepSecond) {
    return { shouldBeep: false, nextLastBeepSecond: lastBeepSecond };
  }
  return { shouldBeep: true, nextLastBeepSecond: totalSeconds };
}

export type EpochCountdownProps = {
  clock: EpochClockSnapshot | null;
  stopped: boolean;
  disabled: boolean;
  fixed: boolean;
  executing: boolean;
  sfxVolume: number;
  title: string;
  onToggle: () => void;
};

export function EpochCountdown({
  clock,
  stopped,
  disabled,
  fixed,
  executing,
  sfxVolume,
  title,
  onToggle,
}: EpochCountdownProps) {
  const [now, setNow] = useState(() => performance.now());
  const lastBeepSecondRef = useRef<number | null>(null);
  const sfxVolumeRef = useRef(sfxVolume);
  sfxVolumeRef.current = sfxVolume;

  useEffect(() => {
    setNow(performance.now());
  }, [clock]);

  const remaining = clock ? remainingSecondsOf(clock, now) : null;
  const total = remaining !== null ? Math.ceil(remaining) : null;
  // 停止・ロック・実行中は Unity の clock:state 応答を待たずに点滅と音を即座に止める。
  const active = Boolean(clock?.running) && !stopped && !disabled && !executing;
  const imminent = isCountdownImminent(active, total);

  // 次の秒境界に合わせて更新し、終盤の1秒ごとの音が等間隔で鳴るようにする。
  useEffect(() => {
    if (!clock?.running || remaining === null) return;
    const delay = nextCountdownTickDelayMs(remaining);
    if (delay === null) return;
    const timer = setTimeout(() => setNow(performance.now()), delay);
    return () => clearTimeout(timer);
  }, [clock, now, remaining]);

  useEffect(() => {
    const decision = evaluateCountdownBeep(active, total, lastBeepSecondRef.current);
    lastBeepSecondRef.current = decision.nextLastBeepSecond;
    if (decision.shouldBeep) {
      playCountdownBeep(sfxVolumeRef.current);
    }
  }, [active, total]);

  const label =
    fixed || total === null
      ? "--:--"
      : `${Math.floor(total / 60)}:${String(total % 60).padStart(2, "0")}`;

  return (
    <button
      className={`cockpit-epoch-time${stopped ? " cockpit-epoch-time--stopped" : ""}${imminent ? " cockpit-epoch-time--imminent" : ""}`}
      type="button"
      data-guide="hud.epochClock"
      title={title}
      aria-label={title}
      aria-pressed={stopped}
      aria-disabled={fixed || undefined}
      disabled={disabled}
      onClick={fixed ? undefined : onToggle}
    >
      {label}
    </button>
  );
}
