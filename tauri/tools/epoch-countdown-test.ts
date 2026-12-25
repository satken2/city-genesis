import assert from "node:assert/strict";
import {
  COUNTDOWN_ALERT_TURN_SECONDS,
  COUNTDOWN_BEEP_SECONDS,
  COUNTDOWN_BLINK_SECONDS,
  evaluateCountdownBeep,
  isAlertedTurn,
  isCountdownImminent,
  nextCountdownTickDelayMs,
} from "../src/components/hud/EpochCountdown";
import { remainingSecondsOf } from "../src/components/hud/useEpochClock";
import {
  playCountdownBeep,
  playEpochStartSound,
  resetAudioContextForTest,
  resolveSfxVolume,
} from "../src/utils/playSound";

// 音量設定(master × sfx)の算出とクランプ。
assert.ok(Math.abs(resolveSfxVolume() - 0.56) < 1e-9);
assert.ok(Math.abs(resolveSfxVolume({ master: 50, sfx: 40 }) - 0.2) < 1e-9);
assert.equal(resolveSfxVolume({ master: 0, sfx: 100 }), 0);
assert.equal(resolveSfxVolume({ master: 150, sfx: -10 }), 0);
assert.equal(resolveSfxVolume({ master: Number.NaN, sfx: 70 }), 0);

const turn = { turn: 0, turnStartedAt: 0, countedSeconds: 0 };

// 残り時間計算は、clock の受信時刻より古い now を渡しても残り時間が増えない。
assert.equal(
  remainingSecondsOf({ ...turn, remainingSeconds: 10, running: true, receivedAt: 1000 }, 900),
  10,
);
assert.equal(
  remainingSecondsOf({ ...turn, remainingSeconds: 10, running: true, receivedAt: 1000 }, 1500),
  9.5,
);
assert.equal(
  remainingSecondsOf({ ...turn, remainingSeconds: 10, running: false, receivedAt: 1000 }, 5000),
  10,
);

// 次の整数秒切り替わりまでの待ち時間計算。
assert.equal(nextCountdownTickDelayMs(10.25), 255);
assert.equal(nextCountdownTickDelayMs(10), 1005);
assert.equal(nextCountdownTickDelayMs(9.5), 505);
assert.equal(nextCountdownTickDelayMs(0.001), 16);
assert.equal(nextCountdownTickDelayMs(0), null);
assert.equal(nextCountdownTickDelayMs(-1), null);

// 赤点滅と音で知らせるのは、止めていた間や延長も含めて1分以上かかるターンだけ。
assert.equal(COUNTDOWN_ALERT_TURN_SECONDS, 60);
assert.equal(isAlertedTurn(null), false);
assert.equal(isAlertedTurn({ ...turn, remainingSeconds: 30, running: true, receivedAt: 0 }), false);
assert.equal(isAlertedTurn({ ...turn, remainingSeconds: 5, running: true, receivedAt: 54_000 }), false);
assert.equal(isAlertedTurn({ ...turn, remainingSeconds: 5, running: true, receivedAt: 55_000 }), true);
assert.equal(isAlertedTurn({ ...turn, remainingSeconds: 60, running: true, receivedAt: 0 }), true);
// 通知の遅れで長さが秒未満だけ足りなくても、1分のターンとして扱う。
assert.equal(isAlertedTurn({ ...turn, remainingSeconds: 40, running: true, receivedAt: 19_700 }), true);
assert.equal(isAlertedTurn({ ...turn, remainingSeconds: 60, running: false, receivedAt: 0 }), false);

// 残り1分未満の赤点滅条件。
assert.equal(COUNTDOWN_BLINK_SECONDS, 60);
assert.equal(isCountdownImminent(true, 60), false);
assert.equal(isCountdownImminent(true, 59), true);
assert.equal(isCountdownImminent(true, 0), true);
assert.equal(isCountdownImminent(false, 30), false);
assert.equal(isCountdownImminent(true, null), false);

// 残り10秒〜1秒のカウントダウン音判定と、ドリフト補正時の二重鳴り防止・停止リセット。
assert.equal(COUNTDOWN_BEEP_SECONDS, 10);
{
  let last: number | null = null;
  const fired: number[] = [];
  for (const sec of [12, 11, 10, 10, 9, 8, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0]) {
    const decision = evaluateCountdownBeep(true, sec, last);
    last = decision.nextLastBeepSecond;
    if (decision.shouldBeep) fired.push(sec);
  }
  assert.deepEqual(fired, [10, 9, 8, 7, 6, 5, 4, 3, 2, 1]);

  // 停止・実行中・ロックなどで非アクティブになると記録がリセットされ、再開後に再び鳴る。
  const paused = evaluateCountdownBeep(false, 5, 5);
  assert.deepEqual(paused, { shouldBeep: false, nextLastBeepSecond: null });
  const resumed = evaluateCountdownBeep(true, 5, paused.nextLastBeepSecond);
  assert.deepEqual(resumed, { shouldBeep: true, nextLastBeepSecond: 5 });

  // 次サイクルなどで 10 秒超へ戻った場合もリセットされる。
  const nextCycle = evaluateCountdownBeep(true, 600, 1);
  assert.deepEqual(nextCycle, { shouldBeep: false, nextLastBeepSecond: null });
}

// Web Audio API でのビープ音合成・無音抑止・suspended 復帰と遅延キャンセル。
{
  let fakeNow = 1000;
  const origPerfNow = performance.now.bind(performance);
  performance.now = () => fakeNow;

  type OscRecord = {
    freq: number;
    startedAt: number | null;
    stoppedAt: number | null;
    disconnected: boolean;
    onended: (() => void) | null;
  };
  type GainRecord = {
    peak: number | null;
    setValues: Array<{ value: number; time: number }>;
    expRamps: Array<{ value: number; time: number }>;
    disconnected: boolean;
  };

  let createdContexts = 0;
  let resumeResolver: (() => void) | null = null;
  let nextState: AudioContextState = "running";
  const oscillators: OscRecord[] = [];
  const gains: GainRecord[] = [];

  class FakeAudioContext {
    state: AudioContextState = nextState;
    currentTime = 12;
    destination = {};
    constructor() {
      createdContexts++;
    }
    createOscillator() {
      const rec: OscRecord = {
        freq: 0,
        startedAt: null,
        stoppedAt: null,
        disconnected: false,
        onended: null,
      };
      oscillators.push(rec);
      return {
        frequency: { setValueAtTime: (v: number) => { rec.freq = v; } },
        connect() {},
        disconnect() { rec.disconnected = true; },
        start(t: number) { rec.startedAt = t; },
        stop(t: number) { rec.stoppedAt = t; },
        set onended(fn: (() => void) | null) { rec.onended = fn; },
      };
    }
    createGain() {
      const rec: GainRecord = { peak: null, setValues: [], expRamps: [], disconnected: false };
      gains.push(rec);
      return {
        gain: {
          setValueAtTime(value: number, time: number) { rec.setValues.push({ value, time }); },
          linearRampToValueAtTime(v: number) { rec.peak = v; },
          exponentialRampToValueAtTime(value: number, time: number) { rec.expRamps.push({ value, time }); },
        },
        connect() {},
        disconnect() { rec.disconnected = true; },
      };
    }
    resume() {
      return new Promise<void>((resolve) => {
        resumeResolver = () => {
          this.state = "running";
          resolve();
        };
      });
    }
  }

  const origWindow = (globalThis as Record<string, unknown>).window;
  (globalThis as Record<string, unknown>).window = { AudioContext: FakeAudioContext };

  try {
    resetAudioContextForTest();

    // 音量 0 なら AudioContext を作らず無音。
    playCountdownBeep(0);
    assert.equal(createdContexts, 0);
    assert.equal(oscillators.length, 0);

    // 通常の鳴動: 880Hz の正弦波1つ、ゲインは volume * 0.6、終了後に disconnect。
    playCountdownBeep(0.8);
    assert.equal(createdContexts, 1);
    assert.equal(oscillators.length, 1);
    assert.equal(oscillators[0].freq, 880);
    assert.equal(oscillators[0].startedAt, 12);
    assert.ok((oscillators[0].stoppedAt ?? 0) > 12);
    assert.ok(Math.abs((gains[0].peak ?? 0) - 0.48) < 1e-9);
    oscillators[0].onended?.();
    assert.equal(oscillators[0].disconnected, true);
    assert.equal(gains[0].disconnected, true);

    // suspended でも 200ms 未満で resume できれば鳴る。
    resetAudioContextForTest();
    nextState = "suspended";
    playCountdownBeep(0.5);
    assert.equal(oscillators.length, 1);
    fakeNow += 50;
    resumeResolver?.();
    await new Promise((resolve) => setImmediate(resolve));
    assert.equal(oscillators.length, 2);

    // suspended で resume が 200ms 以上遅れたら過去の音は鳴らさない。
    resetAudioContextForTest();
    nextState = "suspended";
    playCountdownBeep(0.5);
    fakeNow += 300;
    resumeResolver?.();
    await new Promise((resolve) => setImmediate(resolve));
    assert.equal(oscillators.length, 2);

    // ターン開始音: 音量 0 なら無音。鳴動時は高いほど早く消える倍音を同時に鳴らし、重ねても音割れしない。
    resetAudioContextForTest();
    nextState = "running";
    playEpochStartSound(0);
    assert.equal(oscillators.length, 2);

    playEpochStartSound(1);
    const partials = oscillators.slice(2).map((oscillator, index) => ({ oscillator, gain: gains[index + 2] }));
    assert.ok(partials.length > 5);
    for (const [index, { oscillator, gain }] of partials.entries()) {
      const next = partials[index + 1]?.oscillator;
      assert.equal(oscillator.startedAt, 12);
      assert.ok((oscillator.stoppedAt ?? 0) > gain.expRamps[0].time);
      if (next && index > 0) assert.ok(next.freq > oscillator.freq && (next.stoppedAt ?? 0) <= (oscillator.stoppedAt ?? 0));
      oscillator.onended?.();
      assert.equal(oscillator.disconnected, true);
      assert.equal(gain.disconnected, true);
    }
    assert.ok(partials.reduce((sum, { gain }) => sum + (gain.peak ?? 0), 0) <= 1);
  } finally {
    resetAudioContextForTest();
    performance.now = origPerfNow;
    if (origWindow === undefined) {
      delete (globalThis as Record<string, unknown>).window;
    } else {
      (globalThis as Record<string, unknown>).window = origWindow;
    }
  }
}

console.log("PASS: countdown tick delay, alerts only in turns of a minute or longer, 1-minute blink, 10-second beep deduplication and Web Audio synthesis");
