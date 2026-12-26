import { listen, type EventCallback, type UnlistenFn } from "@tauri-apps/api/event";
import { DEFAULT_GRAPHICS_SETTINGS, loadAppSettings, type AppSettings, type GraphicsSettings } from "./settings";
import { sendGraphicsSettings } from "./ipc";

/** Synchronize 3D graphics settings owned by SettingsWindow to Unity via the persistent cockpit window. */
export class GraphicsSettingsSync {
  private disposed = false;
  private revision = 0;
  private graphics: GraphicsSettings | null = null;
  private unlisteners: UnlistenFn[] = [];

  constructor() {
    const revision = this.revision;
    void loadAppSettings()
      .then((settings) => {
        if (!this.disposed && revision === this.revision) this.apply(settings);
      })
      .catch(console.error);
    this.subscribe<AppSettings>("settings-updated", ({ payload }) => {
      this.revision++;
      if (!this.disposed) this.apply(payload);
    });
    // Unity startup (initial or restart) is announced through graphic-reconnected; resend each time.
    this.subscribe("graphic-reconnected", () => this.send());
  }

  private subscribe<T>(event: string, handler: EventCallback<T>) {
    void listen<T>(event, handler)
      .then((fn) => {
        if (this.disposed) fn();
        else this.unlisteners.push(fn);
      })
      .catch(console.error);
  }

  private apply(settings: AppSettings) {
    this.graphics = { ...DEFAULT_GRAPHICS_SETTINGS, ...settings.graphics };
    this.send();
  }

  private send() {
    if (!this.disposed && this.graphics !== null) void sendGraphicsSettings(this.graphics).catch(console.error);
  }

  destroy() {
    this.disposed = true;
    this.unlisteners.forEach((fn) => fn());
  }
}
