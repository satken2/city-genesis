/**
 * Render mayor's office textures (wall city plaque, desk mayor nameplate, and 3D standing whiteboard)
 * as base64-encoded PNGs using Canvas2D.
 * Using the browser's text shaper preserves all 31 languages (including Arabic RTL shaping and CJK glyphs)
 * without relying on Unity's legacy dynamic font renderer.
 */

const CITY_PLAQUE_WIDTH = 1024;
const CITY_PLAQUE_HEIGHT = 248;

const MAYOR_PLATE_WIDTH = 768;
const MAYOR_PLATE_HEIGHT = 200;

const WHITEBOARD_WIDTH = 1280;
const WHITEBOARD_HEIGHT = 960;

const PLAQUE_FONT_FAMILY = '"Yu Mincho", "Hiragino Mincho ProN", Georgia, "Noto Serif", serif';
const NAME_FONT_FAMILY = '"Segoe UI", "Yu Gothic UI", "Hiragino Sans", "Noto Sans", sans-serif';

function createPlaqueCanvas(width: number, height: number): {
  canvas: HTMLCanvasElement;
  ctx: CanvasRenderingContext2D;
} | null {
  if (typeof document === "undefined") return null;
  const canvas = document.createElement("canvas");
  canvas.width = width;
  canvas.height = height;
  const ctx = canvas.getContext("2d");
  if (!ctx || typeof ctx.createLinearGradient !== "function") return null;

  // Warm dark walnut / bronze plaque background with subtle vertical sheen.
  const bg = ctx.createLinearGradient(0, 0, 0, height);
  bg.addColorStop(0, "#3a281a");
  bg.addColorStop(0.5, "#28190f");
  bg.addColorStop(1, "#1c1109");
  ctx.fillStyle = bg;
  ctx.fillRect(0, 0, width, height);

  // Double brass border frame.
  ctx.strokeStyle = "#d8b46a";
  ctx.lineWidth = Math.max(4, Math.round(height * 0.032));
  const m1 = Math.round(height * 0.055);
  ctx.strokeRect(m1, m1, width - m1 * 2, height - m1 * 2);

  ctx.strokeStyle = "rgba(216, 180, 106, 0.55)";
  ctx.lineWidth = Math.max(2, Math.round(height * 0.012));
  const m2 = Math.round(height * 0.11);
  ctx.strokeRect(m2, m2, width - m2 * 2, height - m2 * 2);

  return { canvas, ctx };
}

function makeGoldFill(ctx: CanvasRenderingContext2D, height: number): CanvasGradient {
  const gold = ctx.createLinearGradient(0, height * 0.22, 0, height * 0.80);
  gold.addColorStop(0, "#fbf0ca");
  gold.addColorStop(0.52, "#e5c374");
  gold.addColorStop(1, "#be9340");
  return gold;
}

function canvasToBase64(canvas: HTMLCanvasElement, quality = 0.88): string {
  // Encode as JPEG (natively decoded by Unity Texture2D.LoadImage) so the combined
  // interior:enter payload stays well below the 1 MB IPC ring-buffer limit.
  const dataUrl = canvas.toDataURL("image/jpeg", quality);
  const comma = dataUrl.indexOf(",");
  return comma >= 0 ? dataUrl.slice(comma + 1) : "";
}

/** Render the large wall-mounted city name plaque hung below the city flag. */
export function renderCityPlaquePngBase64(cityName: string, direction: "ltr" | "rtl" = "ltr"): string {
  const surface = createPlaqueCanvas(CITY_PLAQUE_WIDTH, CITY_PLAQUE_HEIGHT);
  if (!surface) return "";
  const { canvas, ctx } = surface;

  const label = cityName.trim() || "City";
  const maxWidth = CITY_PLAQUE_WIDTH - 120;
  let fontSize = 118;
  ctx.direction = direction;
  ctx.textAlign = "center";
  ctx.textBaseline = "middle";
  while (fontSize > 38) {
    ctx.font = `700 ${fontSize}px ${PLAQUE_FONT_FAMILY}`;
    if (ctx.measureText(label).width <= maxWidth) break;
    fontSize -= 3;
  }

  const cx = CITY_PLAQUE_WIDTH / 2;
  const cy = CITY_PLAQUE_HEIGHT / 2 + 2;
  ctx.fillStyle = "rgba(0, 0, 0, 0.58)";
  ctx.fillText(label, cx + 3, cy + 4, maxWidth);
  ctx.fillStyle = makeGoldFill(ctx, CITY_PLAQUE_HEIGHT);
  ctx.fillText(label, cx, cy, maxWidth);

  return canvasToBase64(canvas, 0.90);
}

/**
 * Render the desk nameplate showing the mayor's title on the start side and the Steam persona name on the end side
 * (e.g. "市長  satken2"), or the centered mayor title alone when no Steam persona name is available.
 */
export function renderMayorNameplatePngBase64(
  mayorTitle: string,
  personaName?: string | null,
  direction: "ltr" | "rtl" = "ltr",
): string {
  const surface = createPlaqueCanvas(MAYOR_PLATE_WIDTH, MAYOR_PLATE_HEIGHT);
  if (!surface) return "";
  const { canvas, ctx } = surface;

  const title = mayorTitle.trim() || "Mayor";
  const user = (personaName ?? "").trim();
  const maxWidth = MAYOR_PLATE_WIDTH - 96;
  const cy = MAYOR_PLATE_HEIGHT / 2 + 2;

  ctx.textBaseline = "middle";

  if (!user) {
    let fontSize = 78;
    ctx.direction = direction;
    ctx.textAlign = "center";
    while (fontSize > 28) {
      ctx.font = `700 ${fontSize}px ${PLAQUE_FONT_FAMILY}`;
      if (ctx.measureText(title).width <= maxWidth) break;
      fontSize -= 2;
    }
    ctx.fillStyle = "rgba(0, 0, 0, 0.55)";
    ctx.fillText(title, MAYOR_PLATE_WIDTH / 2 + 2, cy + 3, maxWidth);
    ctx.fillStyle = makeGoldFill(ctx, MAYOR_PLATE_HEIGHT);
    ctx.fillText(title, MAYOR_PLATE_WIDTH / 2, cy, maxWidth);
    return canvasToBase64(canvas);
  }

  // Fit title (start side) + gap + persona name (end side) together inside maxWidth.
  let scale = 1.0;
  let titleSize = 54;
  let nameSize = 74;
  let gap = 30;
  let titleW = 0;
  let nameW = 0;
  while (scale >= 0.38) {
    titleSize = Math.round(54 * scale);
    nameSize = Math.round(74 * scale);
    gap = Math.max(14, Math.round(30 * scale));
    ctx.font = `600 ${titleSize}px ${PLAQUE_FONT_FAMILY}`;
    titleW = ctx.measureText(title).width;
    ctx.font = `700 ${nameSize}px ${NAME_FONT_FAMILY}`;
    nameW = ctx.measureText(user).width;
    if (titleW + gap + nameW <= maxWidth) break;
    scale -= 0.04;
  }

  const totalW = Math.min(titleW + gap + nameW, maxWidth);
  const gold = makeGoldFill(ctx, MAYOR_PLATE_HEIGHT);
  const titleFill = "#dec07c";

  if (direction === "rtl") {
    const startX = (MAYOR_PLATE_WIDTH + totalW) / 2;
    ctx.direction = "rtl";
    ctx.textAlign = "right";
    ctx.font = `600 ${titleSize}px ${PLAQUE_FONT_FAMILY}`;
    ctx.fillStyle = "rgba(0, 0, 0, 0.55)";
    ctx.fillText(title, startX + 2, cy + 3);
    ctx.fillStyle = titleFill;
    ctx.fillText(title, startX, cy);

    const nameX = startX - titleW - gap;
    ctx.direction = "ltr";
    ctx.textAlign = "right";
    ctx.font = `700 ${nameSize}px ${NAME_FONT_FAMILY}`;
    ctx.fillStyle = "rgba(0, 0, 0, 0.55)";
    ctx.fillText(user, nameX + 2, cy + 3);
    ctx.fillStyle = gold;
    ctx.fillText(user, nameX, cy);
  } else {
    const startX = (MAYOR_PLATE_WIDTH - totalW) / 2;
    ctx.direction = "ltr";
    ctx.textAlign = "left";
    ctx.font = `600 ${titleSize}px ${PLAQUE_FONT_FAMILY}`;
    ctx.fillStyle = "rgba(0, 0, 0, 0.55)";
    ctx.fillText(title, startX + 2, cy + 3);
    ctx.fillStyle = titleFill;
    ctx.fillText(title, startX, cy);

    const nameX = startX + titleW + gap;
    ctx.font = `700 ${nameSize}px ${NAME_FONT_FAMILY}`;
    ctx.fillStyle = "rgba(0, 0, 0, 0.55)";
    ctx.fillText(user, nameX + 2, cy + 3);
    ctx.fillStyle = gold;
    ctx.fillText(user, nameX, cy);
  }

  return canvasToBase64(canvas);
}

/**
 * Wrap multilingual text (space-delimited scripts and CJK/unspaced scripts alike) into lines fitting maxWidth,
 * preserving author-written newline breaks.
 */
function wrapTextLines(ctx: CanvasRenderingContext2D, text: string, maxWidth: number): string[] {
  const lines: string[] = [];
  const paragraphs = text.replace(/\r\n/g, "\n").split("\n");
  for (const para of paragraphs) {
    if (!para.trim()) {
      lines.push("");
      continue;
    }
    const tokens = para.match(/\s+|\S+/g) ?? [para];
    let current = "";
    for (const token of tokens) {
      const candidate = current ? current + token : token.trimStart();
      if (ctx.measureText(candidate).width <= maxWidth) {
        current = candidate;
        continue;
      }
      if (current.trim()) {
        lines.push(current.trimEnd());
        current = "";
      }
      const trimmed = token.trimStart();
      if (ctx.measureText(trimmed).width <= maxWidth) {
        current = trimmed;
        continue;
      }
      // Break unspaced runs (Japanese, Chinese, Korean, Thai, or very long words) by grapheme/code point.
      for (const ch of trimmed) {
        if (current && ctx.measureText(current + ch).width > maxWidth) {
          lines.push(current);
          current = ch;
        } else {
          current += ch;
        }
      }
    }
    if (current.trim()) lines.push(current.trimEnd());
  }
  return lines;
}

function drawMagnet(ctx: CanvasRenderingContext2D, cx: number, cy: number, radius: number, color: string): void {
  ctx.save();
  ctx.fillStyle = "rgba(15, 25, 40, 0.28)";
  ctx.beginPath();
  ctx.arc(cx + 2, cy + 3, radius, 0, Math.PI * 2);
  ctx.fill();

  ctx.fillStyle = color;
  ctx.beginPath();
  ctx.arc(cx, cy, radius, 0, Math.PI * 2);
  ctx.fill();

  ctx.fillStyle = "rgba(255, 255, 255, 0.45)";
  ctx.beginPath();
  ctx.arc(cx - radius * 0.3, cy - radius * 0.3, radius * 0.32, 0, Math.PI * 2);
  ctx.fill();
  ctx.restore();
}

export type WhiteboardBriefingOptions = {
  title: string;
  description: string;
  objectiveLabel: string;
  objective: string;
  thumbnail?: HTMLImageElement | null;
  direction?: "ltr" | "rtl";
};

/**
 * Render the scenario briefing onto the 3D standing whiteboard (1280x960, 4:3).
 * Displays the title, an optional magnet-pinned scenario thumbnail, the scenario description,
 * and a highlighted objective card, auto-sizing body text so long localizations never clip.
 */
export function renderWhiteboardPngBase64(options: WhiteboardBriefingOptions): string {
  if (typeof document === "undefined") return "";
  const canvas = document.createElement("canvas");
  canvas.width = WHITEBOARD_WIDTH;
  canvas.height = WHITEBOARD_HEIGHT;
  const ctx = canvas.getContext("2d");
  if (!ctx || typeof ctx.createLinearGradient !== "function") return "";

  const direction = options.direction ?? "ltr";
  const isRtl = direction === "rtl";

  // Clean porcelain whiteboard background with subtle edge shading.
  const bg = ctx.createLinearGradient(0, 0, WHITEBOARD_WIDTH, WHITEBOARD_HEIGHT);
  bg.addColorStop(0, "#fafbfd");
  bg.addColorStop(1, "#edf1f6");
  ctx.fillStyle = bg;
  ctx.fillRect(0, 0, WHITEBOARD_WIDTH, WHITEBOARD_HEIGHT);

  ctx.strokeStyle = "rgba(30, 48, 72, 0.08)";
  ctx.lineWidth = 10;
  ctx.strokeRect(5, 5, WHITEBOARD_WIDTH - 10, WHITEBOARD_HEIGHT - 10);

  const padX = 58;
  const contentW = WHITEBOARD_WIDTH - padX * 2;
  const startX = isRtl ? WHITEBOARD_WIDTH - padX : padX;
  const align: CanvasTextAlign = isRtl ? "right" : "left";

  ctx.direction = direction;
  ctx.textAlign = align;
  ctx.textBaseline = "top";

  // --- Title header ---
  let y = 44;
  let titleSize = 50;
  let titleLines: string[] = [];
  const titleText = options.title.trim() || "Scenario";
  while (titleSize >= 32) {
    ctx.font = `700 ${titleSize}px ${NAME_FONT_FAMILY}`;
    titleLines = wrapTextLines(ctx, titleText, contentW);
    if (titleLines.length <= 2) break;
    titleSize -= 3;
  }
  const titleLineH = Math.round(titleSize * 1.24);
  ctx.fillStyle = "#162538";
  for (const line of titleLines.slice(0, 2)) {
    ctx.fillText(line, startX, y, contentW);
    y += titleLineH;
  }

  // Marker underline bar.
  y += 6;
  ctx.fillStyle = "#2b5d8f";
  ctx.fillRect(padX, y, contentW, 5);
  y += 24;

  // --- Optional pinned scenario thumbnail photo ---
  const thumb = options.thumbnail;
  if (thumb && thumb.naturalWidth > 0 && thumb.naturalHeight > 0) {
    const photoH = 232;
    const framePad = 8;
    const boxX = padX;
    const boxY = y;
    const boxW = contentW;
    const boxH = photoH + framePad * 2;

    ctx.save();
    ctx.fillStyle = "rgba(18, 30, 46, 0.14)";
    ctx.fillRect(boxX + 4, boxY + 6, boxW, boxH);
    ctx.fillStyle = "#ffffff";
    ctx.fillRect(boxX, boxY, boxW, boxH);
    ctx.strokeStyle = "#cbd5e1";
    ctx.lineWidth = 2;
    ctx.strokeRect(boxX, boxY, boxW, boxH);

    // Top-aligned cover crop matching ScenarioThumbnail (`object-fit: cover; object-position: top`).
    const innerX = boxX + framePad;
    const innerY = boxY + framePad;
    const innerW = boxW - framePad * 2;
    const innerH = photoH;
    const srcAspect = thumb.naturalWidth / thumb.naturalHeight;
    const dstAspect = innerW / innerH;
    let sx = 0;
    let sy = 0;
    let sw = thumb.naturalWidth;
    let sh = thumb.naturalHeight;
    if (srcAspect > dstAspect) {
      sw = thumb.naturalHeight * dstAspect;
      sx = (thumb.naturalWidth - sw) * 0.5;
    } else {
      sh = thumb.naturalWidth / dstAspect;
      sy = 0;
    }
    ctx.drawImage(thumb, sx, sy, sw, sh, innerX, innerY, innerW, innerH);
    ctx.restore();

    drawMagnet(ctx, boxX + 24, boxY + 14, 12, "#c63d3a");
    drawMagnet(ctx, boxX + boxW - 24, boxY + 14, 12, "#2b5d8f");

    y += boxH + 26;
  }

  // --- Description + Objective note card (auto-fitted to remaining board height) ---
  const bottomLimit = WHITEBOARD_HEIGHT - 42;
  const availH = Math.max(160, bottomLimit - y);
  const cardPadX = 28;
  const cardPadY = 20;
  const cardInnerW = contentW - cardPadX * 2;

  let bodySize = 34;
  let descLines: string[] = [];
  let objLines: string[] = [];
  let lineH = 48;
  let headingSize = 30;
  let headingH = 38;
  let gapBeforeCard = 24;

  while (bodySize >= 18) {
    lineH = Math.round(bodySize * 1.44);
    headingSize = Math.max(18, Math.round(bodySize * 0.92));
    headingH = Math.round(headingSize * 1.32);
    gapBeforeCard = Math.max(14, Math.round(bodySize * 0.72));

    ctx.font = `400 ${bodySize}px ${NAME_FONT_FAMILY}`;
    descLines = wrapTextLines(ctx, options.description, contentW);
    objLines = wrapTextLines(ctx, options.objective, cardInnerW);

    const descH = descLines.length * lineH;
    const cardH = cardPadY * 2 + headingH + 8 + objLines.length * lineH;
    if (descH + gapBeforeCard + cardH <= availH) break;
    bodySize -= 2;
  }

  // Draw description text.
  ctx.font = `400 ${bodySize}px ${NAME_FONT_FAMILY}`;
  ctx.fillStyle = "#223042";
  for (const line of descLines) {
    if (y + lineH > bottomLimit) break;
    if (line) ctx.fillText(line, startX, y, contentW);
    y += lineH;
  }

  // Draw pinned objective card.
  y += gapBeforeCard;
  const cardH = Math.min(bottomLimit - y, cardPadY * 2 + headingH + 8 + objLines.length * lineH);
  if (cardH > headingH + cardPadY) {
    ctx.save();
    ctx.fillStyle = "rgba(18, 30, 46, 0.08)";
    ctx.fillRect(padX + 3, y + 4, contentW, cardH);
    ctx.fillStyle = "#e8f0f8";
    ctx.fillRect(padX, y, contentW, cardH);
    ctx.strokeStyle = "#b8cbe0";
    ctx.lineWidth = 2;
    ctx.strokeRect(padX, y, contentW, cardH);
    // Accent bar along the reading-start edge of the card.
    ctx.fillStyle = "#2b5d8f";
    ctx.fillRect(isRtl ? padX + contentW - 8 : padX, y, 8, cardH);
    ctx.restore();

    drawMagnet(ctx, WHITEBOARD_WIDTH * 0.5, y + 6, 10, "#2b5d8f");

    const cardTextX = isRtl ? padX + contentW - cardPadX : padX + cardPadX;
    let cy = y + cardPadY;
    ctx.font = `700 ${headingSize}px ${NAME_FONT_FAMILY}`;
    ctx.fillStyle = "#1d4b7a";
    ctx.fillText(options.objectiveLabel, cardTextX, cy, cardInnerW);
    cy += headingH + 8;

    ctx.font = `500 ${bodySize}px ${NAME_FONT_FAMILY}`;
    ctx.fillStyle = "#172536";
    for (const line of objLines) {
      if (cy + lineH > y + cardH - 8) break;
      if (line) ctx.fillText(line, cardTextX, cy, cardInnerW);
      cy += lineH;
    }
  }

  return canvasToBase64(canvas, 0.86);
}
