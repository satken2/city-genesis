import { sendPlacementAnswered, sendPlacementSent, type PlacedIds } from "./ipc";

/**
 * Create new roads or a building without making the player wait for the core. During an epoch run the core registers them only
 * between phases of the calculation, which takes up to several seconds, so graphics draws them as planned at once and replaces
 * them with the core's records when it answers (or removes them if it refuses).
 *
 * Resolves once graphics has been told; `registered` settles with the core's answer.
 *
 * @param paths Entries sent to POST /paths, or null for the building in the placement preview.
 * @param register Sends the creation request and returns what it created.
 */
export async function place<T extends PlacedIds>(
  paths: Record<string, unknown>[] | null, register: () => Promise<T>,
): Promise<{ registered: Promise<T> }> {
  const id = crypto.randomUUID();
  await sendPlacementSent(id, paths).catch(console.error);
  const registered = register().then(
    async (placed) => {
      await sendPlacementAnswered(id, placed).catch(console.error);
      return placed;
    },
    async (error: unknown) => {
      await sendPlacementAnswered(id, {}).catch(console.error);
      throw error;
    },
  );
  return { registered };
}
