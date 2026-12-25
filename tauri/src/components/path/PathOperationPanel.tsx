import { requireApiSuccess } from "../../utils/api";
import { showNotice } from "../../utils/confirmDialog";
import { describeError } from "../../utils/errors";
import { useState } from "react";
import { useTranslation } from "react-i18next";
import { useEpochExecuting } from "../../hooks/useEpochExecuting";
import { invoke } from "@tauri-apps/api/core";
import type { PathData } from "../../types";
import {
  CONSTRUCTION_START_NEVER,
  STATUS_TEMPORARY,
  STATUS_SCHEDULED_CONSTRUCTION,
  STATUS_ACTIVE,
  STATUS_COLLAPSED,
  STATUS_PENDING,
  STATUS_CONSTRUCTING,
  STATUS_DEMOLISHING,
  PATH_TRANSPORT,
} from "../../constants";
import { isConstructionStopped } from "../../utils/constructionTags";
import { sendSessionReload } from "../../utils/ipc";
import { confirmPathAction } from "../../utils/operationConfirm";
import { notifyRoadsChanged } from "../road/roadApi";
import { isPathRebuilding } from "./pathRebuildApi";
import type { PathTopologyEditMode } from "./PathTopologyEditPanel";
import trashIcon from "../../assets/images/ui/trash.png";
import bulldozeIcon from "../../assets/images/bulldoze.png";
import editIcon from "../../assets/images/ui/edit.png";
import repairIcon from "../../assets/images/ui/repair.png";
import rocketIcon from "../../assets/images/ui/rocket.png";
import pendingIcon from "../../assets/images/ui/pending.png";
import mergeIcon from "../../assets/images/ui/path_merge.svg";
import splitIcon from "../../assets/images/ui/path_split.svg";
import attachDeckIcon from "../../assets/images/ui/path_attach_deck.svg";
import "./PathOperationPanel.css";

async function openPathEdit(pathId: number) {
  await invoke("open_registered_window", {
    windowType: "path_build",
    params: { extra: { editPathId: pathId } },
  });
}

type PathOperationPanelProps = {
  path: PathData;
  /** 確認ダイアログに表示する対象名。 */
  displayName: string;
  apiBaseUrl: string;
  onActionPerformed: () => void;
  /**
 * Start path merge/split. Actual target selection occurs in Unity's 3D view, so this only reports the mode
 * to the parent (PathDetailPanel). PathTopologyEditPanel handles the selection-waiting section and confirmation.
 */
  onStartTopologyEdit: (mode: PathTopologyEditMode) => void;
  /** Current merge/split operation (null if none), used for button on states. */
  topologyEditMode: PathTopologyEditMode | null;
  /** Whether a lower deck can still be built under this path. The parent opens PathAttachDeckSection. */
  attachDeckAvailable: boolean;
  attachDeckOpen: boolean;
  onToggleAttachDeck: () => void;
  disabled?: boolean;
};

const PRE_CONSTRUCTION = new Set([STATUS_TEMPORARY, STATUS_SCHEDULED_CONSTRUCTION, STATUS_PENDING]);

export function PathOperationPanel({
  path,
  displayName,
  apiBaseUrl,
  onActionPerformed,
  onStartTopologyEdit,
  topologyEditMode,
  attachDeckAvailable,
  attachDeckOpen,
  onToggleAttachDeck,
  disabled = false,
}: PathOperationPanelProps) {
  const { t } = useTranslation();
  const [loading, setLoading] = useState(false);
  const isDisabled = disabled || loading;

  const base = apiBaseUrl.replace(/\/+$/, "");
  const isPreConstruction = PRE_CONSTRUCTION.has(path.status);
  // The core accepts canceling planned works at any time during an epoch run.
  const cancelableDuringEpoch = useEpochExecuting() && isPreConstruction;
  // A stopped work can also be deleted (cancelled), as before construction.
  const isStopped = isConstructionStopped(path.status, path.construction_start_date);
  // Collapsed paths are reconstructed rather than repaired.
  const isCollapsed = path.status === STATUS_COLLAPSED;
  const isRebuilding = isPathRebuilding(path);

  // A waiting work (on hold, or stopped during construction) starts now; any other is held with an undetermined
  // start date.
  async function handleToggleStatus() {
    if (disabled) return;
    setLoading(true);
    const waiting = path.status === STATUS_PENDING || isStopped;
    try {
      const res = await fetch(`${base}/api/v1/paths/${path.path_id}`, {
        method: "PATCH",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ construction_start_date: waiting ? 0 : CONSTRUCTION_START_NEVER }),
      });
      await requireApiSuccess(res);
      // This changes planned/under-construction lengths in road details and dashed line-map rendering.
      await notifyRoadsChanged(undefined, "path_detail");
      onActionPerformed();
    } catch (err) {
      console.error("Toggle status failed:", err);
      await showNotice({ message: describeError(err) });
    } finally {
      setLoading(false);
    }
  }

  async function handleDelete() {
    if (disabled && !cancelableDuringEpoch) return;
    if (!(await confirmPathAction(t, "delete", displayName))) return;
    setLoading(true);
    try {
      const res = await fetch(`${base}/api/v1/paths/${path.path_id}`, {
        method: "DELETE",
      });
      await requireApiSuccess(res);
      // Request a Unity data reload.
      await sendSessionReload();
      // Deletion removes road membership and deletes roads left with no sections. Notify before closing because hidden windows are reused.
      await notifyRoadsChanged(undefined, "path_detail");
      await invoke("close_current_window");
    } catch (err) {
      console.error("Delete failed:", err);
    } finally {
      setLoading(false);
    }
  }

  async function handleRepair() {
    if (disabled) return;
    if (!(await confirmPathAction(t, "repair", displayName, { durability: path.durability }))) return;
    setLoading(true);
    try {
      const res = await fetch(`${base}/api/v1/paths/${path.path_id}`, {
        method: "PATCH",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ under_maintenance: true }),
      });
      await requireApiSuccess(res);
      onActionPerformed();
    } catch (err) {
      console.error("Repair failed:", err);
    } finally {
      setLoading(false);
    }
  }

  // Demolish an active path (city government ownership allows the player to demolish freely). The dedicated
  // POST /demolish endpoint switches to STATUS_DEMOLISHING, after which construction
  // service goods advance demolition until the path is deleted. Press again during demolition to
  // cancel with DELETE /demolish and return to STATUS_ACTIVE (toggle between the two).
  // Status changes affect 3D rendering, so request a Unity data reload.
  async function handleDemolish() {
    if (disabled) return;
    const isDemolishing = path.status === STATUS_DEMOLISHING;
    if (!(await confirmPathAction(t, isDemolishing ? "cancelBulldoze" : "bulldoze", displayName))) return;
    setLoading(true);
    try {
      const res = await fetch(`${base}/api/v1/paths/${path.path_id}/demolish`, {
        method: isDemolishing ? "DELETE" : "POST",
      });
      await requireApiSuccess(res);
      await sendSessionReload();
      await notifyRoadsChanged(undefined, "path_detail");
      onActionPerformed();
    } catch (err) {
      console.error("Demolish failed:", err);
    } finally {
      setLoading(false);
    }
  }

  // Reconstruct a collapsed path in place. The dedicated /reconstruct endpoint switches to
  // STATUS_CONSTRUCTING, after which construction service goods advance work as with normal placement.
  // Completion restores STATUS_ACTIVE and new durability. Because status changes affect 3D rendering,
  // request a Unity data reload and refetch the detail panel.
  async function handleReconstruct() {
    if (disabled) return;
    if (!(await confirmPathAction(t, "rebuild", displayName))) return;
    setLoading(true);
    try {
      const res = await fetch(
        `${base}/api/v1/paths/${path.path_id}/reconstruct`,
        { method: "POST" },
      );
      await requireApiSuccess(res);
      await sendSessionReload();
      await notifyRoadsChanged(undefined, "path_detail");
      onActionPerformed();
    } catch (err) {
      console.error("Reconstruct failed:", err);
    } finally {
      setLoading(false);
    }
  }

  const attachDeckButton = attachDeckAvailable && (
    <button
      className={`operation-btn${attachDeckOpen ? " operation-btn--on" : ""}`}
      type="button"
      title={t("path.action.attachDeck")}
      aria-label={t("path.action.attachDeck")}
      data-guide="path.attachDeck.open"
      disabled={isDisabled}
      onClick={onToggleAttachDeck}
    >
      <img src={attachDeckIcon} alt="" />
    </button>
  );

  if (isPreConstruction) {
    return (
      <div className="operation-panel">
        <button
          className="operation-btn"
          type="button"
          title={t("path.action.delete")}
          disabled={loading || (disabled && !cancelableDuringEpoch)}
          onClick={() => void handleDelete()}
        >
          <img src={trashIcon} alt={t("path.action.delete")} />
        </button>
        {path.status === STATUS_PENDING ? (
          <button
            className="operation-btn"
            type="button"
            title={t("path.action.startConstruction")}
            disabled={isDisabled}
            onClick={() => void handleToggleStatus()}
          >
            <img src={rocketIcon} alt={t("path.action.startConstruction")} />
          </button>
        ) : (
          <button
            className="operation-btn"
            type="button"
            title={t("path.action.stopConstruction")}
            disabled={isDisabled}
            onClick={() => void handleToggleStatus()}
          >
            <img src={pendingIcon} alt={t("path.action.stopConstruction")} />
          </button>
        )}
        <button
          className="operation-btn"
          type="button"
          title={t("path.action.editShape")}
          disabled={isDisabled}
          onClick={() => {
            void openPathEdit(path.path_id);
          }}
        >
          <img src={editIcon} alt={t("path.action.editShape")} />
        </button>
        {attachDeckButton}
      </div>
    );
  }

  return (
    <div className="operation-panel">
      {/* When collapsed, show a "Reconstruct" button in place of the repair button (mutually exclusive). */}
      {isCollapsed ? (
        <button
          className="operation-btn"
          type="button"
          title={t("path.action.rebuild")}
          disabled={isDisabled}
          onClick={() => void handleReconstruct()}
        >
          <img src={repairIcon} alt={t("path.action.rebuild")} />
        </button>
      ) : (
        <>
          {path.status === STATUS_CONSTRUCTING && (
            <button
              className="operation-btn"
              type="button"
              title={isStopped ? t("construction.resume") : t("path.action.stopConstruction")}
              disabled={isDisabled}
              onClick={() => void handleToggleStatus()}
            >
              <img
                src={isStopped ? rocketIcon : pendingIcon}
                alt={isStopped ? t("construction.resume") : t("path.action.stopConstruction")}
              />
            </button>
          )}
          {isStopped && (
            <button
              className="operation-btn"
              type="button"
              title={t("path.action.delete")}
              disabled={isDisabled}
              onClick={() => void handleDelete()}
            >
              <img src={trashIcon} alt={t("path.action.delete")} />
            </button>
          )}
          {/*
 * Bulldoze: the player demolishes city government paths. Toggle active/demolishing;
 * while demolishing, this acts as Cancel demolition.
 */}
          {(path.status === STATUS_ACTIVE || path.status === STATUS_DEMOLISHING) && (
            <button
              className="operation-btn"
              type="button"
              title={path.status === STATUS_DEMOLISHING ? t("path.action.cancelBulldoze") : t("path.action.bulldoze")}
              disabled={isDisabled}
              onClick={() => void handleDemolish()}
            >
              <img src={bulldozeIcon} alt={t("path.action.bulldoze")} />
            </button>
          )}
          {path.status !== STATUS_DEMOLISHING && (
            <button
              className="operation-btn"
              type="button"
              title={t("path.action.repair")}
              disabled={isDisabled || !!path.under_maintenance || isRebuilding}
              onClick={() => void handleRepair()}
            >
              <img src={repairIcon} alt={t("path.action.repair")} />
            </button>
          )}
          {/* Rebuild, merge, and split also require active paths on the backend. */}
          {path.status === STATUS_ACTIVE && (
            <>
              {path.path_type !== PATH_TRANSPORT && (
                <button className="operation-btn" type="button"
                  title={t("path.rebuild.title")} aria-label={t("path.rebuild.title")}
                  data-guide="path.rebuild.open" disabled={isDisabled || isRebuilding}
                  onClick={() => {
                    void invoke("open_registered_window", {
                      windowType: "path_rebuild", entityId: String(path.path_id),
                    }).catch(console.error);
                  }}>
                  <img src={editIcon} alt="" />
                </button>
              )}
              <button
                className={`operation-btn${topologyEditMode === "merge" ? " operation-btn--on" : ""}`}
                type="button"
                title={t("path.action.merge")}
                disabled={isDisabled}
                onClick={() => onStartTopologyEdit("merge")}
              >
                <img src={mergeIcon} alt={t("path.action.merge")} />
              </button>
              <button
                className={`operation-btn${topologyEditMode === "split" ? " operation-btn--on" : ""}`}
                type="button"
                title={t("path.action.split")}
                disabled={isDisabled}
                onClick={() => onStartTopologyEdit("split")}
              >
                <img src={splitIcon} alt={t("path.action.split")} />
              </button>
            </>
          )}
        </>
      )}
      {attachDeckButton}
    </div>
  );
}
