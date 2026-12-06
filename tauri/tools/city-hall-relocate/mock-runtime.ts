export const state = {
  calls: [] as { command: string; args: any }[],
};

export async function listen(_event: string, _callback: (event: any) => void) {
  return () => {};
}

export async function emit(_event: string, _payload?: unknown) {}

export async function invoke(command: string, args?: any) {
  state.calls.push({ command, args });
  return { error: null };
}

export function getCurrentWindow() {
  return {
    label: "building_construction",
    listen,
    isVisible: async () => true,
  };
}

export function useTranslation() {
  return {
    t: (key: string) => key,
    i18n: { language: "ja" },
  };
}
