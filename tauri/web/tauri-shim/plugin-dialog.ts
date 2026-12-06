/**
 * ブラウザ版の `@tauri-apps/plugin-dialog`。
 * Tauri 内蔵版では親シェル経由で OS のファイルダイアログを開き、ブラウザ単体では失敗を返す。
 */
import { dialogOpen, dialogSave } from "./bridge";

export async function open(options?: unknown): Promise<unknown> {
  return await dialogOpen(options);
}

export async function save(options?: unknown): Promise<unknown> {
  return await dialogSave(options);
}
