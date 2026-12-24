/**
 * Disables every form control inside while an epoch is running, for windows that stay open for viewing: the core refuses the
 * changes, and values set midway would not apply to that epoch. Keep tabs and other navigation outside.
 */
import type { ReactNode } from "react";
import { useEpochExecuting } from "../../hooks/useEpochExecuting";
import "./EpochLockedFields.css";

export function EpochLockedFields({ children }: { children: ReactNode }) {
  return <fieldset className="epoch-locked-fields" disabled={useEpochExecuting()}>{children}</fieldset>;
}
