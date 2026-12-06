/** ブラウザ版の `@tauri-apps/plugin-opener`。Tauri 内蔵版は既定ブラウザ、ブラウザ単体は新しいタブで開く。 */
import { openExternalUrl } from "./bridge";

export async function openUrl(url: string | URL, openWith?: string): Promise<void> {
  await openExternalUrl(String(url), openWith);
}
