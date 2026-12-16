import { useCallback, useEffect, useState } from "react";
import { listen } from "@tauri-apps/api/event";
import { IPC_EVENT_WEATHER_STATE, queryWeather, setNightView, setWeather, type WeatherState } from "../../utils/ipc";
import { AmbienceVolumeSync } from "../../utils/weatherAudio";

export function useWeather(visible: boolean) {
  const [weather, updateWeather] = useState<WeatherState | null>(null);
  const [failed, setFailed] = useState(false);

  useEffect(() => {
    const sound = new AmbienceVolumeSync();
    return () => { sound.destroy(); };
  }, []);

  useEffect(() => {
    if (!visible) { updateWeather(null); setFailed(false); return; }
    let disposed = false;
    let unlisten: (() => void) | undefined;
    void listen<WeatherState>(IPC_EVENT_WEATHER_STATE, ({ payload }) => {
      if (disposed || !payload || typeof payload.id !== "string" || !Array.isArray(payload.presets)) return;
      updateWeather(payload);
      setFailed(false);
    }).then((fn) => {
      if (disposed) { fn(); return; }
      unlisten = fn;
      // Query only once when display starts. Unity sends weather:state on startup and weather changes.
      // Periodic queries would accumulate in MMF while Unity is absent and eventually fill it.
      void queryWeather().catch(console.error);
    }).catch(console.error);
    return () => { disposed = true; unlisten?.(); };
  }, [visible]);

  const select = useCallback(async (id: string | null) => {
    if (!visible) return;
    setFailed(false);
    try { await setWeather(id); } catch { setFailed(true); }
  }, [visible]);

  const toggleNight = async () => {
    if (!visible || !weather) return;
    try { await setNightView(!weather.night); } catch { setFailed(true); }
  };

  const changeNightBrightness = async (brightness: number) => {
    if (!visible || !weather?.night) return;
    updateWeather({ ...weather, night_brightness: brightness });
    try {
      await setNightView(true, brightness);
    } catch {
      updateWeather(weather);
      setFailed(true);
    }
  };

  return { weather, failed, select, toggleNight, changeNightBrightness };
}
