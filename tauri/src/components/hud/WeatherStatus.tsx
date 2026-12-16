import { useEffect, useState } from "react";
import { Menu } from "@tauri-apps/api/menu";
import { LogicalPosition } from "@tauri-apps/api/window";
import { useTranslation } from "react-i18next";
import type { WeatherState } from "../../utils/ipc";

const icons: Record<string, string> = {
  clear: "☀️", high_clouds: "🌤️", fair: "🌤️", broken_clouds: "⛅", overcast: "☁️",
  rain_clouds: "🌧️", fog: "🌫️", drizzle: "🌦️", rain: "🌧️", heavy_rain: "⛈️",
  light_snow: "🌨️", snow: "❄️", blizzard: "🌬️",
};

/** Keep names and automatic-selection state in tooltips/menus so weather names or language do not change the persistent display width. */
export function WeatherStatus({ weather, failed, onSelect }: {
  weather: WeatherState | null;
  failed: boolean;
  onSelect: (id: string | null) => Promise<void>;
}) {
  const { t } = useTranslation();
  const [menu, setMenu] = useState<Menu | null>(null);
  const name = (id: string) => `${icons[id] ?? "-"} ${t(`weather.names.${id}`, { defaultValue: t("weather.unknown") })}`;
  const label = weather ? name(weather.id) : t("weather.loading");
  const icon = weather ? icons[weather.id] ?? "-" : "-";
  const currentLabel = weather && !weather.locked ? t("weather.automatic", { weather: label }) : label;
  const title = failed ? `${currentLabel}\n${t("weather.failed")}` : currentLabel;

  useEffect(() => {
    if (!weather) return;
    let disposed = false;
    let created: Menu | undefined;
    // Open choices outside the WebView. The browser version uses the same API replacement to display outside the iframe.
    // Omit fixed item IDs: Tauri keys JS action channels by item ID and removes them on drop, so reusing IDs lets a closing menu erase the rebuilt menu's handlers.
    void Menu.new({
      items: [
        { id: "auto", text: t("weather.automatic", { weather: label }) },
        ...weather.presets.map(({ id }) => ({ id, text: name(id) })),
      ].map(({ id, text }) => ({
        text,
        checked: id === (weather.locked ? weather.id : "auto"),
        action: () => { void onSelect(id === "auto" ? null : id); },
      })),
    }).then(async value => {
      if (disposed) { await value.close(); return; }
      created = value;
      setMenu(value);
    }).catch(console.error);
    return () => {
      disposed = true;
      setMenu(null);
      void created?.close().catch(console.error);
    };
  }, [weather, onSelect, t]);

  return <button
    type="button"
    className={`cockpit-weather cockpit-weather-select${failed ? " cockpit-weather--error" : ""}`}
    aria-label={`${t("weather.choose")}: ${currentLabel}`}
    aria-haspopup="menu"
    title={title}
    disabled={!weather || !menu}
    onClick={event => {
      const { left, bottom } = event.currentTarget.getBoundingClientRect();
      void menu?.popup(new LogicalPosition(left, bottom)).catch(console.error);
    }}
  >
    <span aria-hidden="true">{icon}</span>
    <span aria-hidden="true">▾</span>
  </button>;
}
