export const mockState = {
  aerialManifest: null as unknown,
};

export async function listen(_event: string, _callback: (event: any) => void) {
  return () => {};
}

export async function emit(_event: string, _payload?: unknown) {}

export async function invoke(command: string, _args?: any) {
  if (command === "read_aerial_manifest") return mockState.aerialManifest;
  return { error: null };
}

export function getCurrentWindow() {
  return {
    label: "city_map",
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
