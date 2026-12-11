/**
 * Compact city-name input popup opened when clicking the desk nameplate in the 3D mayor's office.
 * Saves directly via PATCH /api/v1/city/ and emits `city:renamed` so the letter window updates the 3D nameplate.
 */

import { useEffect, useState, type FormEvent } from "react";
import { emit, listen } from "@tauri-apps/api/event";
import { useTranslation } from "react-i18next";

import { buildApiUrl, fetchApi } from "../../utils/api";
import { describeError } from "../../utils/errors";
import { EVENT_MAYOR_OFFICE_CLOSING } from "./MayorOfficeLetterWindow";
import "./MayorOfficeLetterWindow.css";

type MayorOfficeNameWindowProps = {
  apiBaseUrl: string;
  initialName?: string;
  onClose: () => void;
};

export function MayorOfficeNameWindow({ apiBaseUrl, initialName = "", onClose }: MayorOfficeNameWindowProps) {
  const { t } = useTranslation();
  const [name, setName] = useState(initialName);
  const [originalName, setOriginalName] = useState(initialName);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  useEffect(() => {
    const controller = new AbortController();
    fetchApi<{ city: { name: string } }>(buildApiUrl(apiBaseUrl, "/api/v1/city/"), {
      signal: controller.signal,
      cache: "reload",
    })
      .then(({ city }) => {
        setOriginalName(city.name);
        setName(city.name);
      })
      .catch(() => {});
    return () => controller.abort();
  }, [apiBaseUrl]);

  useEffect(() => {
    let disposed = false;
    let unlisten: (() => void) | undefined;
    listen(EVENT_MAYOR_OFFICE_CLOSING, () => {
      if (!disposed) onClose();
    }).then((fn) => {
      if (disposed) fn();
      else unlisten = fn;
    }).catch(() => {});
    return () => {
      disposed = true;
      unlisten?.();
    };
  }, [onClose]);

  async function handleSubmit(event: FormEvent) {
    event.preventDefault();
    const trimmed = name.trim();
    if (!trimmed || trimmed === originalName) {
      onClose();
      return;
    }
    setBusy(true);
    setError("");
    try {
      await fetchApi(buildApiUrl(apiBaseUrl, "/api/v1/city/"), {
        method: "PATCH",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ name: trimmed }),
      });
      await emit("city:renamed", { name: trimmed });
      onClose();
    } catch (cause) {
      setError(describeError(cause, t));
      setBusy(false);
    }
  }

  return (
    <form className="mayor-name-dialog" onSubmit={(e) => void handleSubmit(e)}>
      <label className="mayor-name-dialog__label" htmlFor="mayor-office-city-name">
        {t("newGame.cityNameLabel")}
      </label>
      <input
        id="mayor-office-city-name"
        className="mayor-name-dialog__input"
        type="text"
        value={name}
        onChange={(e) => setName(e.target.value)}
        disabled={busy}
        autoFocus
      />
      {error && <p className="mayor-name-dialog__error" role="alert">{error}</p>}
      <div className="mayor-name-dialog__actions">
        <button type="button" className="mayor-name-dialog__btn" disabled={busy} onClick={onClose}>
          {t("common.cancel")}
        </button>
        <button type="submit" className="mayor-name-dialog__btn mayor-name-dialog__btn--primary" disabled={busy}>
          {busy ? t("common.saving") : t("common.save")}
        </button>
      </div>
    </form>
  );
}
