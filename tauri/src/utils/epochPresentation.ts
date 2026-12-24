import { invoke } from "@tauri-apps/api/core";
import { listen } from "@tauri-apps/api/event";
import { logInfoToFile } from "./log";

const REPLY_TIMEOUT_MS = 10_000;
/** 描き直しは都市の大きさで延びるので、応答が無いとみなすまでを長く取る。 */
const REDRAW_TIMEOUT_MS = 60_000;

/**
 * 通知の購読を先に始め、同じ要求IDの応答だけを待つ(都市の切り替えでは ID が null の応答で全員を解放する)。
 * Unity不在・停止時も結果を表示できるよう待機を打ち切る。ready は、応答があったか Unity 不在なら true、打ち切ったら false。
 */
async function requestEpochStage(id: string, eventName: string, command: string, args: Record<string, unknown> = {}, timeoutMs = REPLY_TIMEOUT_MS) {
  let complete!: (replied: boolean) => void;
  const ready = new Promise<boolean>((resolve) => { complete = resolve; });
  const unlisten = await listen<{ id: string | null }>(eventName, (event) => {
    if (event.payload.id === id || event.payload.id === null) complete(true);
  });
  let timer: ReturnType<typeof setTimeout> | undefined;
  const dispose = () => { clearTimeout(timer); unlisten(); };
  try {
    const connected = await invoke<boolean>(command, { id, ...args });
    if (!connected) complete(true);
    else timer = setTimeout(() => {
      logInfoToFile(`epoch presentation: ${eventName} acknowledgement timed out id=${id}`);
      complete(false);
    }, timeoutMs);
  } catch (error) {
    dispose();
    throw error;
  }
  return { ready: ready.finally(dispose) };
}

/**
 * 道路・区画・地形の表示を、エポックが変えた後のコアに合わせる。合ったら true。
 * reload は今の都市を取り直すか。`session:reload` を送った直後なら false にして、その描き直しを待つ。
 */
export async function redrawForEpoch(reload: boolean): Promise<boolean> {
  const startedAt = performance.now();
  const { ready } = await requestEpochStage(crypto.randomUUID(), "epoch:redrawn", "request_epoch_redraw", { reload }, REDRAW_TIMEOUT_MS);
  const drawn = await ready;
  logInfoToFile(`epoch presentation: redraw reload=${reload} drawn=${drawn} ${Math.round(performance.now() - startedAt)}ms`);
  return drawn;
}

export async function beginEpochPresentation() {
  const id = crypto.randomUUID();
  const { ready } = await requestEpochStage(id, "epoch:ready", "begin_epoch_presentation");
  return {
    id,
    isCurrent: () => invoke<boolean>("is_epoch_presentation_current", { id }),
    ready,
    complete: () => invoke<boolean>("notify_epoch_completed", { id }),
    /** 操作を返す。演出(実績と日の出)は finish まで続く。 */
    unlock: () => invoke<void>("unlock_epoch", { id }),
    fireworks: async () => {
      const stage = await requestEpochStage(id, "epoch:fireworks_done", "begin_epoch_fireworks");
      await stage.ready;
    },
    finish: () => invoke<void>("finish_epoch_presentation", { id }),
  };
}
