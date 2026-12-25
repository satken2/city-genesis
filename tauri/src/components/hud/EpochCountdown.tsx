/**
 * ゲーム内の日付と、次のエポックまでのゲージのボタン。
 * ゲージは日付の後ろで溜まっていき、いっぱいになると次のエポックが始まる。残り時間は数字では出さない。
 * ゲージは CSS のアニメーションで進め、Unity から時計の通知を受けるたびにその位置から描き直す。
 * 残り1分を切ると警告アイコンと同じ赤点滅を始め、残り10秒を切ると1秒ごとに短い電子音を鳴らす。どちらも、止めていた間と
 * 延長した分を含めてターンの長さが1分以上になるときだけで、短いターンが続く間は急かさない。
 * fixed の間(時間を固定している間)は押せないが、日付を読めるよう無効化の灰色にはしない。
 */
import { useEffect, useRef, useState } from "react";
import { playCountdownBeep } from "../../utils/playSound";
import { countedFractionOf, remainingSecondsOf, turnSecondsOf, type EpochClockSnapshot } from "./useEpochClock";

/** 赤点滅と電子音で知らせるターンの最短の長さ(秒)。 */
export const COUNTDOWN_ALERT_TURN_SECONDS = 60;
/** 赤点滅を始める残り秒数。 */
export const COUNTDOWN_BLINK_SECONDS = 60;
/** 1秒ごとの電子音を鳴らし始める残り秒数(端数は切り上げ)。 */
export const COUNTDOWN_BEEP_SECONDS = 10;

/** 次に残りの整数秒が切り替わるまでの待ち時間(ms)。0秒以下なら不要なので null。 */
export function nextCountdownTickDelayMs(remainingSeconds: number): number | null {
  if (!Number.isFinite(remainingSeconds) || remainingSeconds <= 0) return null;
  const total = Math.ceil(remainingSeconds);
  const untilNextSecondMs = (remainingSeconds - (total - 1)) * 1000;
  return Math.max(16, Math.ceil(untilNextSecondMs) + 5);
}

/** 進行中で、赤点滅と電子音で知らせる長さのターンか。通知の遅れで長さが秒未満ずれるので、秒に丸めて比べる。 */
export function isAlertedTurn(clock: EpochClockSnapshot | null): boolean {
  return clock !== null && clock.running && Math.round(turnSecondsOf(clock)) >= COUNTDOWN_ALERT_TURN_SECONDS;
}

/** 知らせる対象のカウントダウンが残り1分を切ったか。 */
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
  date: string;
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
  date,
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
  const active = isAlertedTurn(clock) && !stopped && !disabled && !executing;
  const imminent = isCountdownImminent(active, total);

  // 次の秒境界に合わせて更新し、終盤の1秒ごとの音が等間隔で鳴るようにする。
  useEffect(() => {
    if (!active || remaining === null) return;
    const delay = nextCountdownTickDelayMs(remaining);
    if (delay === null) return;
    const timer = setTimeout(() => setNow(performance.now()), delay);
    return () => clearTimeout(timer);
  }, [active, now, remaining]);

  useEffect(() => {
    const decision = evaluateCountdownBeep(active, total, lastBeepSecondRef.current);
    lastBeepSecondRef.current = decision.nextLastBeepSecond;
    if (decision.shouldBeep) {
      playCountdownBeep(sfxVolumeRef.current);
    }
  }, [active, total]);

  return (
    <button
      className={`cockpit-epoch-time cockpit-epoch-date${stopped ? " cockpit-epoch-time--stopped" : ""}${imminent ? " cockpit-epoch-date--imminent" : ""}`}
      type="button"
      data-guide="hud.epochClock"
      title={title}
      aria-pressed={stopped}
      aria-disabled={fixed || undefined}
      disabled={disabled}
      onClick={fixed ? undefined : onToggle}
    >
      {clock && (
        <span
          key={clock.receivedAt}
          className="cockpit-epoch-gauge"
          aria-hidden="true"
          style={{
            inlineSize: `${countedFractionOf(clock) * 100}%`,
            animation: clock.running ? `cockpit-epoch-fill ${clock.remainingSeconds}s linear forwards` : undefined,
          }}
        />
      )}
      <span className="cockpit-epoch-date-text">{date}</span>
    </button>
  );
}
