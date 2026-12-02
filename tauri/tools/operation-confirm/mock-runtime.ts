import i18n from "i18next";

export const state = {
  calls: [] as { command: string; args: any }[],
  confirmed: true,
  emitted: [] as string[],
};

const listeners = new Map<string, Set<(event: any) => void>>();

export async function listen(event: string, callback: (event: any) => void) {
  const callbacks = listeners.get(event) ?? new Set();
  callbacks.add(callback);
  listeners.set(event, callbacks);
  return () => {
    callbacks.delete(callback);
  };
}

function deliver(event: string, payload?: unknown) {
  for (const callback of [...(listeners.get(event) ?? [])]) callback({ payload });
}

export async function emit(event: string, payload?: unknown) {
  state.emitted.push(event);
  deliver(event, payload);
}

export async function invoke(command: string, args?: any) {
  state.calls.push({ command, args });
  if (command === "open_registered_window" && args.windowType === "confirm_dialog") {
    queueMicrotask(() =>
      deliver("confirm_dialog:result", {
        requestId: args.params.extra.confirmRequest.requestId,
        confirmed: state.confirmed,
      }),
    );
  }
  return { error: null };
}

export function useTranslation() {
  return { t: i18n.t.bind(i18n), i18n };
}
