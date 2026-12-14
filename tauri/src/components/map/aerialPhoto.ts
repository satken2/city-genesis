/**
 * Aerial photo tiles for the city map. Unity renders the city top-down into a JPEG tile pyramid per save
 * (`<user folder>/aerial/<save id>/`, written by AerialPhotoCapture). Level 0 is the finest level
 * (`manifest.levels[0].meters_per_pixel`, currently 0.5 m/px) and each level halves the resolution; tiles are counted
 * from the north-west and edge tiles are cropped to the city, so the last level is one tile of the whole city. Read
 * them only through the `read_aerial_manifest` / `read_aerial_tile` commands.
 */

import { invoke } from "@tauri-apps/api/core";

export type AerialLevel = { meters_per_pixel: number; width: number; height: number; columns: number; rows: number };
export type AerialManifest = {
  tile_size: number;
  /** City rectangle in world coordinates (m). */
  min_x: number;
  min_z: number;
  width: number;
  height: number;
  levels: AerialLevel[];
};
export type AerialPhoto = { saveId: string; manifest: AerialManifest };

/** null when the save has no photo yet. */
export async function loadAerialManifest(saveId: string): Promise<AerialManifest | null> {
  return await invoke<AerialManifest | null>("read_aerial_manifest", { saveId });
}

/** Decoded tiles kept for panning back (about 1 MB each). The whole-city tile is kept separately. */
const MAX_CACHED_TILES = 96;

type WorldBounds = { x1: number; z1: number; x2: number; z2: number };

/** Loads and draws one save's tiles; loaded tiles call onLoad (at most once per animation frame) so the map redraws. */
export class AerialTiles {
  private readonly cache = new Map<string, ImageBitmap>();
  private readonly loading = new Set<string>();
  private overview: ImageBitmap | null = null;
  private disposed = false;
  private redrawQueued = false;

  constructor(private readonly photo: AerialPhoto, private readonly onLoad: () => void) {}

  dispose(): void {
    this.disposed = true;
    for (const image of this.cache.values()) image.close();
    this.cache.clear();
    this.overview?.close();
    this.overview = null;
  }

  /**
   * Draw the photo inside the city rectangle under the world transform (+Z up). Pick the coarsest level that still has a pixel
   * per device pixel. The whole-city tile goes underneath so tiles still loading never leave holes.
   */
  draw(ctx: CanvasRenderingContext2D, bounds: WorldBounds, zoom: number, dpr: number): void {
    const { manifest } = this.photo;
    const top = manifest.levels.length - 1;
    if (top < 0) return;
    const baseScale = manifest.levels[0].meters_per_pixel;
    if (!(baseScale > 0)) return;
    const level = Math.max(0, Math.min(top, Math.floor(Math.log2(1 / (zoom * dpr * baseScale)))));
    ctx.save();
    ctx.beginPath();
    ctx.rect(manifest.min_x, manifest.min_z, manifest.width, manifest.height);
    ctx.clip();
    ctx.imageSmoothingEnabled = true;
    if (this.overview) this.drawTile(ctx, this.overview, top, 0, 0, zoom);
    else this.load(top, 0, 0);
    if (level < top) {
      const span = manifest.tile_size * manifest.levels[level].meters_per_pixel;
      const north = manifest.min_z + manifest.height;
      const { columns, rows } = manifest.levels[level];
      const c1 = Math.max(0, Math.floor((bounds.x1 - manifest.min_x) / span));
      const c2 = Math.min(columns - 1, Math.floor((bounds.x2 - manifest.min_x) / span));
      const r1 = Math.max(0, Math.floor((north - bounds.z2) / span));
      const r2 = Math.min(rows - 1, Math.floor((north - bounds.z1) / span));
      for (let row = r1; row <= r2; row++) {
        for (let column = c1; column <= c2; column++) {
          const key = `${level}/${column}_${row}`;
          const image = this.cache.get(key);
          if (!image) {
            this.load(level, column, row);
            continue;
          }
          // Refresh recency so eviction drops the tiles left behind longest ago.
          this.cache.delete(key);
          this.cache.set(key, image);
          this.drawTile(ctx, image, level, column, row, zoom);
        }
      }
    }
    ctx.restore();
  }

  /** Tile images have north at the top, so undo the world transform's Y flip. Overlap neighbors by a screen pixel to hide seams. */
  private drawTile(ctx: CanvasRenderingContext2D, image: ImageBitmap, level: number, column: number, row: number, zoom: number): void {
    const { manifest } = this.photo;
    const scale = manifest.levels[level].meters_per_pixel;
    const span = manifest.tile_size * scale;
    const pad = 1 / zoom;
    ctx.save();
    ctx.translate(manifest.min_x + column * span, manifest.min_z + manifest.height - row * span);
    ctx.scale(1, -1);
    ctx.drawImage(image, 0, 0, image.width * scale + pad, image.height * scale + pad);
    ctx.restore();
  }

  private load(level: number, column: number, row: number): void {
    const key = `${level}/${column}_${row}`;
    if (this.loading.has(key)) return;
    this.loading.add(key);
    void invoke<string>("read_aerial_tile", { saveId: this.photo.saveId, level, column, row })
      .then((base64) => createImageBitmap(new Blob([Uint8Array.from(atob(base64), (c) => c.charCodeAt(0))], { type: "image/jpeg" })))
      .then((image) => {
        if (this.disposed) {
          image.close();
          return;
        }
        if (level === this.photo.manifest.levels.length - 1) {
          this.overview = image;
        } else {
          this.cache.set(key, image);
          while (this.cache.size > MAX_CACHED_TILES) {
            const [oldest, evicted] = this.cache.entries().next().value as [string, ImageBitmap];
            this.cache.delete(oldest);
            evicted.close();
          }
        }
        this.loading.delete(key);
        this.queueRedraw();
      })
      // A failed tile stays marked as loading so redraws do not request it again.
      .catch((error) => console.warn("[aerialPhoto] failed to load a tile:", error));
  }

  private queueRedraw(): void {
    if (this.redrawQueued) return;
    this.redrawQueued = true;
    requestAnimationFrame(() => {
      this.redrawQueued = false;
      if (!this.disposed) this.onLoad();
    });
  }
}
