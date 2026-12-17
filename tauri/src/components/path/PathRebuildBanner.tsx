/**
 * パス詳細パネルの変更工事中バナー。
 *
 * 稼働中のまま別の種類へ造り替え（rebuild_variant 設定済み）を進めているパスに対して、
 * 変更先の種類・進捗率と取り消しボタンを表示する。取り消すと進捗が消えて返金されないため、
 * requestConfirm で確認してから DELETE /api/v1/paths/{id}/rebuild を送る。
 */

import { useEffect, useRef, useState } from "react";
import { useTranslation } from "react-i18next";
import { useMasterData } from "../../contexts/MasterDataContext";
import type { PathData } from "../../types";
import { requestConfirm } from "../../utils/confirmDialog";
import { describeError } from "../../utils/errors";
import { sendSessionReload } from "../../utils/ipc";
import { notifyRoadsChanged } from "../road/roadApi";
import { cancelPathRebuild, isPathRebuilding } from "./pathRebuildApi";
import "./PathRebuildBanner.css";

type PathRebuildBannerProps = {
  path: PathData;
  apiBaseUrl: string;
  onCancelled: () => void;
  disabled?: boolean;
};

export function PathRebuildBanner({ path, apiBaseUrl, onCancelled, disabled = false }: PathRebuildBannerProps) {
  const { t } = useTranslation();
  const masterData = useMasterData();
  const [cancelling, setCancelling] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const submitting = useRef(false);

  // パネル再利用で別のパスや別の状態へ切り替わったとき、前のエラーや送信中表示を残さない。
  useEffect(() => {
    setError(null);
    setCancelling(false);
    submitting.current = false;
  }, [path.path_id, path.rebuild_variant]);

  if (!isPathRebuilding(path)) return null;

  const targetVariant = path.rebuild_variant!;
  const targetName = masterData?.paths[targetVariant]?.display_name ?? `#${targetVariant}`;
  const progress = Math.max(0, Math.min(100, path.construction_progress ?? 0));
  const roundedProgress = Math.round(progress);

  async function handleCancel() {
    if (disabled || submitting.current) return;
    submitting.current = true;
    setError(null);
    try {
      const confirmed = await requestConfirm({
        titleKey: "path.rebuild.cancelTitle",
        message: t("path.rebuild.cancelConfirm", { target: targetName }),
        confirmLabel: t("path.rebuild.cancelButton"),
        tone: "danger",
      });
      if (!confirmed) return;

      setCancelling(true);
      await cancelPathRebuild(apiBaseUrl, path.path_id);
      await Promise.allSettled([
        sendSessionReload(),
        notifyRoadsChanged(undefined, "path_detail"),
      ]);
      onCancelled();
    } catch (err) {
      setError(describeError(err));
    } finally {
      submitting.current = false;
      setCancelling(false);
    }
  }

  return (
    <div className="path-rebuild-banner" role="status">
      <div className="path-rebuild-banner__title">
        {t("path.rebuild.inProgress", { target: targetName })}
      </div>
      <div className="path-rebuild-banner__progress">
        <div
          className="path-rebuild-banner__track"
          role="progressbar"
          aria-valuenow={roundedProgress}
          aria-valuemin={0}
          aria-valuemax={100}
        >
          <div className="path-rebuild-banner__fill" style={{ width: `${progress}%` }} />
        </div>
        <span className="path-rebuild-banner__pct">{roundedProgress}%</span>
      </div>
      <div className="path-rebuild-banner__actions">
        <button
          className="path-rebuild-banner__cancel-btn"
          type="button"
          data-guide="path.rebuild.cancel"
          disabled={disabled || cancelling}
          onClick={() => void handleCancel()}
        >
          {cancelling ? t("path.topology.submitting") : t("path.rebuild.cancelButton")}
        </button>
      </div>
      {error && (
        <div className="path-rebuild-banner__error" role="alert">
          {error}
        </div>
      )}
    </div>
  );
}
