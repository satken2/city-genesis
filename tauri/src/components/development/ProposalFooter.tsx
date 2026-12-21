/**
 * Decision footer shared by the end-of-epoch proposal windows.
 *
 * OK runs the action chosen in the menu: approve this proposal, approve it and switch this kind of proposal to
 * auto-approval, or dismiss it and stop proposing this kind. The last two set the same mode as the regulations
 * window's proposal tab. While "don't suggest again for a while" is checked, the menu is disabled and OK only
 * dismisses the proposal with suppression. Escape dismisses with the current checkbox state.
 *
 * The windows are reused after closing, so the state resets whenever proposal_id changes.
 */
import { useCallback, useEffect, useState } from "react";
import { useTranslation } from "react-i18next";

import { PROPOSAL_MODE_AUTO, PROPOSAL_MODE_NEVER } from "../../constants";
import { buildApiUrl, fetchApi } from "../../utils/api";
import { describeError } from "../../utils/errors";
import { sendSessionReload } from "../../utils/ipc";

type ProposalAction = "approve" | "auto" | "never";

type DecisionOptions = {
  apiBaseUrl: string;
  proposalId: string | undefined;
  /** Proposal API path; `/apply` and `/dismiss` are appended. */
  endpoint: string;
  /** Extra fields sent with dismiss. */
  dismissFields?: Record<string, unknown>;
  /** Regulations PATCH body that sets this kind of proposal to `mode`. */
  modePatch: (mode: number) => Record<string, unknown>;
  onClose: () => void | Promise<void>;
};

export function useProposalDecision({
  apiBaseUrl,
  proposalId,
  endpoint,
  dismissFields,
  modePatch,
  onClose,
}: DecisionOptions) {
  const { t } = useTranslation();
  const [suppress, setSuppress] = useState(false);
  const [action, setAction] = useState<ProposalAction>("approve");
  const [submitting, setSubmitting] = useState<"apply" | "dismiss" | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    setSuppress(false);
    setAction("approve");
    setSubmitting(null);
    setError(null);
  }, [proposalId]);

  const request = useCallback(
    (method: "POST" | "PATCH", path: string, body: Record<string, unknown>) =>
      fetchApi(buildApiUrl(apiBaseUrl, path), {
        method,
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(body),
      }),
    [apiBaseUrl],
  );

  const postDismiss = useCallback(async (withSuppress: boolean) => {
    try {
      await request("POST", `${endpoint}/dismiss`, {
        proposal_id: proposalId ?? null,
        ...dismissFields,
        suppress: withSuppress,
      });
    } catch (err) {
      // Close the window even when dismissing fails so it never blocks play.
      console.error("failed to dismiss proposal", err);
    }
  }, [dismissFields, endpoint, proposalId, request]);

  const dismiss = useCallback(async () => {
    if (submitting !== null) return;
    setSubmitting("dismiss");
    setError(null);
    await postDismiss(suppress);
    setSubmitting(null);
    await onClose();
  }, [onClose, postDismiss, submitting, suppress]);

  const submit = useCallback(async () => {
    if (!proposalId || submitting !== null) return;
    const applying = !suppress && action !== "never";
    setSubmitting(applying ? "apply" : "dismiss");
    setError(null);
    try {
      if (!suppress && action !== "approve") {
        const mode = action === "auto" ? PROPOSAL_MODE_AUTO : PROPOSAL_MODE_NEVER;
        await request("PATCH", "/api/v1/city/regulations", modePatch(mode));
      }
      if (applying) {
        await request("POST", `${endpoint}/apply`, { proposal_id: proposalId });
        await sendSessionReload().catch(console.error);
      } else {
        await postDismiss(suppress);
      }
      setSubmitting(null);
      await onClose();
    } catch (err) {
      setError(describeError(err, t));
      setSubmitting(null);
    }
  }, [action, endpoint, modePatch, onClose, postDismiss, proposalId, request, submitting, suppress, t]);

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== "Escape") return;
      event.stopPropagation();
      void dismiss();
    };
    document.addEventListener("keydown", onKeyDown);
    return () => document.removeEventListener("keydown", onKeyDown);
  }, [dismiss]);

  return { suppress, setSuppress, action, setAction, submitting, error, submit };
}

type FooterProps = {
  decision: ReturnType<typeof useProposalDecision>;
  /** What this kind of proposal is called in the auto-approve and never actions. */
  target: string;
  cooldownEpochs: number;
  okGuide?: string;
};

export function ProposalFooter({ decision, target, cooldownEpochs, okGuide }: FooterProps) {
  const { t } = useTranslation();
  const { suppress, setSuppress, action, setAction, submitting, submit } = decision;
  const busy = submitting !== null;

  return (
    <footer className="expansion-proposal__footer">
      <label className="expansion-proposal__suppress">
        <input
          type="checkbox"
          checked={suppress}
          disabled={busy}
          onChange={(e) => setSuppress(e.currentTarget.checked)}
        />
        <span>{t("cityDevelopment.proposal.suppressLabel", { epochs: cooldownEpochs })}</span>
      </label>
      <div className="expansion-proposal__actions">
        <select
          className="expansion-proposal__action"
          value={action}
          disabled={busy || suppress}
          onChange={(e) => setAction(e.currentTarget.value as ProposalAction)}
        >
          <option value="approve">{t("cityDevelopment.proposal.actionApprove")}</option>
          <option value="auto">{t("cityDevelopment.proposal.actionAutoApprove", { target })}</option>
          <option value="never">{t("cityDevelopment.proposal.actionNever", { target })}</option>
        </select>
        <button
          type="button"
          className="expansion-proposal__primary"
          data-guide={okGuide}
          disabled={busy}
          onClick={() => void submit()}
        >
          {submitting === "apply" ? t("cityDevelopment.creating") : t("common.ok")}
        </button>
      </div>
    </footer>
  );
}
