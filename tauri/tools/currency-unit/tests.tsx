import assert from "node:assert/strict";
import React, { act } from "react";
import { createRoot } from "react-dom/client";
import { I18nextProvider } from "react-i18next";
import { SettingsWindow } from "../../src/components/taskbar/SettingsWindow";
import { Money } from "../../src/components/common/Money";
import i18n from "../../src/i18n";
import { initializeDisplaySettings } from "../../src/i18n/displaySettings";
import { useCurrencyUnit } from "../../src/hooks/useCurrencyUnit";
import { formatExactAmount, getCurrencyUnit, setCurrencyUnit } from "../../src/utils/money";
import { languageFromLocaleTag, resolveIntlLocale } from "../../src/utils/locale";
import { loadSettings } from "../../web/shell/settings";
import { clearEventListeners, state, emit } from "./runtime";

const storageKey = "city-genesis.settings";
const tick = () => new Promise((resolve) => setTimeout(resolve, 0));
for (const [language, unit] of Object.entries({
  ja: "円", en: "$", "es-419": "$", "zh-Hans": "元", "zh-Hant": "元", fr: "€", ko: "₩",
  de: "€", pl: "zł", ru: "₽", "pt-BR": "R$", "es-ES": "€", tr: "₺", it: "€", id: "Rp",
  ar: "G", "pt-PT": "€", uk: "₴", th: "฿", vi: "₫", ms: "RM", nl: "€", sv: "kr", nb: "kr", da: "kr.", fi: "€",
  cs: "Kč", hu: "Ft", ro: "lei", bg: "€", el: "€",
})) {
  assert.equal(getCurrencyUnit(language), unit);
}
for (const [tag, language, locale] of [
  ["de-AT", "de", "de-DE"],
  ["pl-PL", "pl", "pl-PL"],
  ["ru-RU", "ru", "ru-RU"],
  ["pt_BR", "pt-BR", "pt-BR"],
  ["es-ES", "es-ES", "es-ES"],
  ["es-MX", "es-419", "es-419"],
  ["es", "es-419", "es-419"],
  ["tr-TR", "tr", "tr-TR"],
  ["it-IT", "it", "it-IT"],
  ["id-ID", "id", "id-ID"],
  ["ar-SA", "ar", "ar-EG-u-nu-latn"],
  ["pt-PT", "pt-PT", "pt-PT"],
  ["pt-AO", "pt-BR", "pt-BR"],
  ["nb-NO", "nb", "nb-NO"],
  ["el-GR", "el", "el-GR"],
]) {
  assert.equal(languageFromLocaleTag(tag), language);
  assert.equal(resolveIntlLocale(tag), locale);
}
assert.equal(getCurrencyUnit("fr-CA"), "€");
setCurrencyUnit("コイン");
assert.equal(formatExactAmount(75000, "en-US", true), "75,000コイン");
assert.equal(formatExactAmount(75000, "en-US"), "75,000");
setCurrencyUnit(null);

function UnitLabel() {
  return <span data-unit>{useCurrencyUnit()}</span>;
}
function Display() {
  return <><input data-draft defaultValue="編集中" /><Money value={75000} unit /><UnitLabel /></>;
}
async function mount(settings = true) {
  clearEventListeners();
  i18n.off("languageChanged");
  i18n.off("failedLoading");
  await initializeDisplaySettings();
  const host = document.createElement("div");
  document.body.append(host);
  const root = createRoot(host);
  await act(async () => {
    root.render(<I18nextProvider i18n={i18n}><Display />{settings && <SettingsWindow apiBaseUrl="" />}</I18nextProvider>);
    await tick();
  });
  await act(tick);
  return { host, i18n, async close() { await act(async () => root.unmount()); host.remove(); } };
}
async function edit(host: HTMLElement, value: string) {
  const input = host.querySelector<HTMLInputElement>(".settings-currency-unit")!;
  const setValue = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, "value")!.set!;
  await act(async () => {
    setValue.call(input, value);
    input.dispatchEvent(new window.Event("input", { bubbles: true }));
  });
  await act(async () => {
    input.dispatchEvent(new window.FocusEvent("focusout", { bubbles: true }));
    await tick();
  });
}

// 以前の設定にも、既存の初期言語判定が返した言語にも、未指定の単位をそのまま追従させる。
localStorage.setItem(storageKey, JSON.stringify({ language: "en" }));
assert.equal(loadSettings().currency_unit, null);
assert.equal(loadSettings().ui_theme, "signage");
const view = await mount();
assert.equal(view.i18n.language, "en");
assert.deepEqual(Object.keys(view.i18n.store.data).sort(), ["en", "ja"]);
assert.equal(view.host.querySelector("[data-unit]")!.textContent, "$");
assert.equal(view.host.querySelector<HTMLInputElement>(".settings-currency-unit")!.placeholder, "$");
const draft = view.host.querySelector("[data-draft]");
await edit(view.host, " G ");
assert.equal(loadSettings().currency_unit, "G");
assert.equal(view.host.querySelector("[data-unit]")!.textContent, "G");
assert.equal(view.host.querySelector(".money")!.getAttribute("title"), "75,000G");
assert.equal(view.host.querySelector("[data-draft]"), draft, "編集中の画面を作り直さない");

await act(async () => {
  const select = view.host.querySelector<HTMLSelectElement>(".settings-select")!;
  select.value = "fr";
  select.dispatchEvent(new window.Event("change", { bubbles: true }));
  await tick();
});
assert.equal(view.i18n.language, "fr");
assert.deepEqual(Object.keys(view.i18n.store.data).sort(), ["en", "fr", "ja"]);
assert.equal(loadSettings().currency_unit, "G", "言語の変更で任意単位を上書きしない");
await edit(view.host, " ");
assert.equal(loadSettings().currency_unit, null);
assert.equal(view.host.querySelector("[data-unit]")!.textContent, "€");
await edit(view.host, "Cr");
await view.close();

// 後から開くウィンドウも、保存された単位を復元する。
setCurrencyUnit(null);
const reopened = await mount(false);
assert.equal(reopened.i18n.language, "fr");
assert.equal(reopened.host.querySelector("[data-unit]")!.textContent, "Cr");
await reopened.close();

// 起動時の読み込みより先に別ウィンドウの設定通知が届いても、古い値へ戻さない。
let finishLoad!: (settings: unknown) => void;
state.nextLoad = new Promise((resolve) => { finishLoad = resolve; });
const opening = mount(false);
await tick();
assert.equal(state.nextLoad, null, "起動時の読み込みを待機させる");
await act(async () => {
  await emit("settings-updated", { ...loadSettings(), language: "en", currency_unit: "¤" });
  finishLoad({ ...loadSettings(), language: "ja", currency_unit: null });
  await tick();
});
const racing = await opening;
assert.equal(racing.i18n.language, "en");
assert.equal(racing.host.querySelector("[data-unit]")!.textContent, "¤");
await racing.close();
setCurrencyUnit(null);

// Themed HUD and Tips windows follow both theme and color mode; dark-only overlays stay dark and topmenu stays signage dark.
for (const label of ["cockpit", "icon-panel", "system-tray", "display-tray", "citizen-voice", "tips"]) {
  state.windowLabel = label;
  clearEventListeners();
  localStorage.setItem(storageKey, JSON.stringify({ ...loadSettings(), ui_theme: "capsule", ui_color_mode: "light" }));
  await initializeDisplaySettings();
  assert.equal(document.documentElement.dataset.uiTheme, "capsule", `${label} follows ui_theme`);
  assert.equal(document.documentElement.dataset.uiMode, "light", `${label} follows ui_color_mode`);
}
for (const label of ["epoch-result-card", "hintbar", "tutorial"]) {
  state.windowLabel = label;
  clearEventListeners();
  await initializeDisplaySettings();
  assert.equal(document.documentElement.dataset.uiTheme, "capsule", `${label} follows ui_theme`);
  assert.equal(document.documentElement.dataset.uiMode, "dark", `${label} stays dark`);
}
state.windowLabel = "topmenu";
clearEventListeners();
await initializeDisplaySettings();
assert.equal(document.documentElement.dataset.uiTheme, "signage", "topmenu stays signage");
assert.equal(document.documentElement.dataset.uiMode, "dark", "topmenu stays dark");
state.windowLabel = "settings";
clearEventListeners();
localStorage.setItem(storageKey, JSON.stringify({ ...loadSettings(), ui_theme: "unknown-theme", ui_color_mode: "dark" }));
await initializeDisplaySettings();
assert.equal(document.documentElement.dataset.uiTheme, "signage", "unknown ui_theme falls back to default signage");
console.log("PASS: language defaults, custom units, unchanged amounts, settings edits, persistence, live updates, initialization races, and HUD theme modes");
