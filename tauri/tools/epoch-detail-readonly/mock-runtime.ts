import i18n from "i18next";

export const mockState = {
  epochExecuting: false,
  windowVisible: true,
  deferStatusQuery: false,
  statusResolver: null as ((value: { epoch_executing: boolean }) => void) | null,
  invocations: [] as { command: string; args: any }[],
  emitted: [] as { event: string; payload: unknown }[],
};

const listeners = new Map<string, Set<(event: { payload: any }) => void>>();

export function resetMockState() {
  mockState.epochExecuting = false;
  mockState.windowVisible = true;
  mockState.deferStatusQuery = false;
  mockState.statusResolver = null;
  mockState.invocations.length = 0;
  mockState.emitted.length = 0;
  listeners.clear();
}

export async function listen(event: string, callback: (event: { payload: any }) => void) {
  const set = listeners.get(event) ?? new Set();
  set.add(callback);
  listeners.set(event, set);
  return () => {
    set.delete(callback);
  };
}

export function deliver(event: string, payload?: unknown) {
  for (const callback of [...(listeners.get(event) ?? [])]) callback({ payload });
}

export async function emit(event: string, payload?: unknown) {
  mockState.emitted.push({ event, payload });
  deliver(event, payload);
}

export async function invoke(command: string, args?: any) {
  mockState.invocations.push({ command, args });
  if (command === "get_connection_status") {
    if (mockState.deferStatusQuery) {
      return new Promise((resolve) => {
        mockState.statusResolver = resolve;
      });
    }
    return {
      api_base_url: "http://test",
      backend_connected: true,
      open_window_count: 1,
      epoch_executing: mockState.epochExecuting,
    };
  }
  return { error: null };
}

export function getCurrentWindow() {
  return {
    label: "popup-test",
    isVisible: async () => mockState.windowVisible,
    listen,
  };
}

export function useTranslation() {
  return { t: i18n.t.bind(i18n), i18n };
}
