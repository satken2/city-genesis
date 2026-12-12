/**
 * 市長室の銘板とホワイトボードを Canvas2D で描き、Base64 にして送る。
 * Using the browser's text shaper preserves all 31 languages (including Arabic RTL shaping and CJK glyphs)
 * without relying on Unity's legacy dynamic font renderer.
 */

const CITY_PLAQUE_WIDTH = 1024;
const CITY_PLAQUE_HEIGHT = 248;

const MAYOR_PLATE_WIDTH = 768;
const MAYOR_PLATE_HEIGHT = 200;

// Matches the 3D whiteboard inner surface ratio (1.288 * 1.10) / (0.968 * 1.046) ≈ 1.40.
const WHITEBOARD_WIDTH = 1400;
const WHITEBOARD_HEIGHT = 1000;

const PLAQUE_FONT_FAMILY = '"Yu Mincho", "Hiragino Mincho ProN", Georgia, "Noto Serif", serif';
const NAME_FONT_FAMILY = '"Segoe UI", "Yu Gothic UI", "Hiragino Sans", "Noto Sans", sans-serif';
const BILLBOARD_FONT_FAMILY = '"Yu Mincho", "Hiragino Mincho ProN", Georgia, "Noto Serif", "Segoe UI", "Yu Gothic UI", "Hiragino Sans", "Noto Sans", serif';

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

function canvasToPngBase64(canvas: HTMLCanvasElement): string {
  const dataUrl = canvas.toDataURL("image/png");
  const comma = dataUrl.indexOf(",");
  return comma >= 0 ? dataUrl.slice(comma + 1) : "";
}

function traceRoundedRect(
  ctx: CanvasRenderingContext2D,
  x: number,
  y: number,
  w: number,
  h: number,
  r: number,
): void {
  const radius = Math.min(r, w * 0.5, h * 0.5);
  ctx.beginPath();
  ctx.moveTo(x + radius, y);
  ctx.lineTo(x + w - radius, y);
  ctx.arcTo(x + w, y, x + w, y + radius, radius);
  ctx.lineTo(x + w, y + h - radius);
  ctx.arcTo(x + w, y + h, x + w - radius, y + h, radius);
  ctx.lineTo(x + radius, y + h);
  ctx.arcTo(x, y + h, x, y + h - radius, radius);
  ctx.lineTo(x, y + radius);
  ctx.arcTo(x, y, x + radius, y, radius);
  ctx.closePath();
}

/**
 * 室内ホットスポット用の常時最前面ビルボード銘板を 2 倍解像度の透過 PNG で描く。
 * ブラウザのテキスト整形を使うことで、デスクトップ・Web の双方でアラビア語 RTL を含む全言語を崩さず表示できる。
 */
export function renderHotspotBillboardPngBase64(
  label: string,
  direction: "ltr" | "rtl" = "ltr",
): string {
  if (typeof document === "undefined") return "";
  const text = label.trim();
  if (!text) return "";

  const canvas = document.createElement("canvas");
  const ctx = canvas.getContext("2d");
  if (!ctx || typeof ctx.createLinearGradient !== "function") return "";

  const padOuter = 10;
  const pillH = 84;
  const padX = 36;
  const minPillW = 216;
  const maxPillW = 500;
  const maxTextW = maxPillW - padX * 2;

  let fontSize = 42;
  ctx.direction = direction;
  while (fontSize > 24) {
    ctx.font = `700 ${fontSize}px ${BILLBOARD_FONT_FAMILY}`;
    if (ctx.measureText(text).width <= maxTextW) break;
    fontSize -= 2;
  }

  ctx.font = `700 ${fontSize}px ${BILLBOARD_FONT_FAMILY}`;
  const measuredW = Math.min(ctx.measureText(text).width, maxTextW);
  const pillW = Math.max(minPillW, Math.min(maxPillW, Math.ceil(measuredW + padX * 2)));
  const width = pillW + padOuter * 2;
  const height = pillH + padOuter * 2;

  canvas.width = width;
  canvas.height = height;

  const px = padOuter;
  const py = padOuter;

  // Translucent dark walnut plaque with soft shadow so foreground text stays legible over dark or bright wood.
  ctx.save();
  ctx.shadowColor = "rgba(0, 0, 0, 0.72)";
  ctx.shadowBlur = 12;
  ctx.shadowOffsetX = 0;
  ctx.shadowOffsetY = 3;
  const bg = ctx.createLinearGradient(0, py, 0, py + pillH);
  bg.addColorStop(0, "rgba(36, 23, 14, 0.88)");
  bg.addColorStop(1, "rgba(18, 11, 7, 0.92)");
  traceRoundedRect(ctx, px, py, pillW, pillH, 10);
  ctx.fillStyle = bg;
  ctx.fill();
  ctx.restore();

  // Antique brass hairline frame and subtle top inner bevel glint.
  ctx.save();
  traceRoundedRect(ctx, px + 1, py + 1, pillW - 2, pillH - 2, 9);
  ctx.strokeStyle = "rgba(226, 188, 108, 0.84)";
  ctx.lineWidth = 2;
  ctx.stroke();

  traceRoundedRect(ctx, px + 4, py + 4, pillW - 8, pillH - 8, 7);
  ctx.strokeStyle = "rgba(255, 240, 200, 0.22)";
  ctx.lineWidth = 1;
  ctx.stroke();
  ctx.restore();

  // Warm ivory-gold lettering centered inside the plaque.
  ctx.direction = direction;
  ctx.textAlign = "center";
  ctx.textBaseline = "middle";
  ctx.font = `700 ${fontSize}px ${BILLBOARD_FONT_FAMILY}`;
  const cx = width * 0.5;
  const cy = height * 0.5 + 1;

  ctx.fillStyle = "rgba(0, 0, 0, 0.85)";
  ctx.fillText(text, cx, cy + 2, maxTextW);

  const gold = ctx.createLinearGradient(0, py + 12, 0, py + pillH - 12);
  gold.addColorStop(0, "#fff8e4");
  gold.addColorStop(0.55, "#f0d38c");
  gold.addColorStop(1, "#d4aa54");
  ctx.fillStyle = gold;
  ctx.fillText(text, cx, cy, maxTextW);

  return canvasToPngBase64(canvas);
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

// 机には肩書きと名前、写真下の銀の銘板には Steam 表示名だけを刻む。
export function renderMayorPlates(mayorTitle: string, personaName: string | null, direction: "ltr" | "rtl") {
  const name = personaName?.trim();
  return {
    mayor_nameplate_png_base64: renderMayorNameplatePngBase64(mayorTitle, name, direction),
    mayor_caption_png_base64: name ? renderPortraitCaption(name, direction) : "",
  };
}

function renderPortraitCaption(name: string, direction: "ltr" | "rtl"): string {
  if (typeof document === "undefined") return "";
  const canvas = document.createElement("canvas");
  canvas.width = 640;
  canvas.height = 128;
  const ctx = canvas.getContext("2d");
  if (!ctx || typeof ctx.createLinearGradient !== "function") return "";

  const silver = ctx.createLinearGradient(0, 0, 0, canvas.height);
  silver.addColorStop(0, "#aab3bf");
  silver.addColorStop(0.36, "#f0f3f6");
  silver.addColorStop(1, "#adb7c2");
  ctx.fillStyle = silver;
  ctx.fillRect(0, 0, canvas.width, canvas.height);
  ctx.direction = direction;
  ctx.textAlign = "center";
  ctx.textBaseline = "middle";
  const maxWidth = canvas.width - 32;
  ctx.font = `700 80px ${NAME_FONT_FAMILY}`;
  const size = Math.min(80, Math.max(32, 80 * maxWidth / ctx.measureText(name).width));
  ctx.font = `700 ${size}px ${NAME_FONT_FAMILY}`;
  ctx.fillStyle = "#ffffff";
  ctx.fillText(name, 320, 66, maxWidth);
  ctx.fillStyle = "#17202a";
  ctx.fillText(name, 320, 64, maxWidth);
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
  headerTitle: string;
  title: string;
  description: string;
  objectiveLabel: string;
  objective: string;
  thumbnail?: HTMLImageElement | null;
  direction?: "ltr" | "rtl";
};

/**
 * Render the scenario briefing onto the 3D standing whiteboard (1400x1000, 7:5 matching the 3D board surface).
 * Top full-width header ("Scenario Description" + scenario title), followed by two columns:
 * - Start column: natural-aspect-ratio pinned thumbnail photo and scenario description.
 * - End column: pinned objective note card.
 * Auto-sizes body text independently per column so long localizations never clip.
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

  const padX = 52;
  const padTop = 36;
  const padBottom = 42;
  const contentW = WHITEBOARD_WIDTH - padX * 2;
  const startAlign: CanvasTextAlign = isRtl ? "right" : "left";
  const endAlign: CanvasTextAlign = isRtl ? "left" : "right";
  const headerStartX = isRtl ? WHITEBOARD_WIDTH - padX : padX;
  const headerEndX = isRtl ? padX : WHITEBOARD_WIDTH - padX;

  ctx.direction = direction;
  ctx.textBaseline = "middle";

  // --- Full-width top header ("Scenario Description" on start side + scenario title on end side) ---
  const headerText = options.headerTitle.trim() || "Scenario Description";
  const titleText = options.title.trim();
  const headerMidY = padTop + 30;

  let headerSize = 44;
  ctx.font = `700 ${headerSize}px ${NAME_FONT_FAMILY}`;
  let headerW = ctx.measureText(headerText).width;
  const maxHeaderW = titleText ? contentW * 0.44 : contentW;
  while (headerSize > 28 && headerW > maxHeaderW) {
    headerSize -= 2;
    ctx.font = `700 ${headerSize}px ${NAME_FONT_FAMILY}`;
    headerW = ctx.measureText(headerText).width;
  }

  ctx.textAlign = startAlign;
  ctx.fillStyle = "#162538";
  ctx.fillText(headerText, headerStartX, headerMidY, maxHeaderW);

  if (titleText) {
    const titleMaxW = Math.max(180, contentW - headerW - 36);
    let titleSize = 36;
    ctx.font = `700 ${titleSize}px ${NAME_FONT_FAMILY}`;
    while (titleSize > 22 && ctx.measureText(titleText).width > titleMaxW) {
      titleSize -= 2;
      ctx.font = `700 ${titleSize}px ${NAME_FONT_FAMILY}`;
    }
    ctx.textAlign = endAlign;
    ctx.fillStyle = "#2b5d8f";
    ctx.fillText(titleText, headerEndX, headerMidY + 2, titleMaxW);
  }

  // Marker underline bar separating header and 2-column body.
  const ruleY = padTop + 68;
  ctx.fillStyle = "#2b5d8f";
  ctx.fillRect(padX, ruleY, contentW, 5);

  // --- Two-column geometry (Start column: thumbnail + description / End column: objectives) ---
  const bodyTop = ruleY + 26;
  const bodyBottom = WHITEBOARD_HEIGHT - padBottom;
  const colGap = 44;
  const descColW = Math.round((contentW - colGap) * 0.555);
  const objColW = contentW - colGap - descColW;

  const descColLeft = isRtl ? WHITEBOARD_WIDTH - padX - descColW : padX;
  const objColLeft = isRtl ? padX : padX + descColW + colGap;
  const dividerX = isRtl ? objColLeft + objColW + colGap * 0.5 : descColLeft + descColW + colGap * 0.5;

  // Subtle vertical separator between the two columns.
  ctx.fillStyle = "rgba(43, 93, 143, 0.16)";
  ctx.fillRect(Math.round(dividerX - 1), bodyTop + 4, 2, bodyBottom - bodyTop - 8);

  ctx.textAlign = startAlign;
  ctx.textBaseline = "top";

  // --- Start column: natural-aspect-ratio pinned thumbnail photo + scenario description ---
  let leftY = bodyTop;
  const thumb = options.thumbnail;
  if (thumb && thumb.naturalWidth > 0 && thumb.naturalHeight > 0) {
    const framePad = 10;
    const maxInnerW = descColW - framePad * 2;
    const maxInnerH = 385;
    const scale = Math.min(maxInnerW / thumb.naturalWidth, maxInnerH / thumb.naturalHeight);
    const innerW = Math.max(1, Math.round(thumb.naturalWidth * scale));
    const innerH = Math.max(1, Math.round(thumb.naturalHeight * scale));
    const boxW = innerW + framePad * 2;
    const boxH = innerH + framePad * 2;
    const boxX = descColLeft + Math.round((descColW - boxW) * 0.5);
    const boxY = leftY;

    ctx.save();
    ctx.fillStyle = "rgba(18, 30, 46, 0.14)";
    ctx.fillRect(boxX + 4, boxY + 6, boxW, boxH);
    ctx.fillStyle = "#ffffff";
    ctx.fillRect(boxX, boxY, boxW, boxH);
    ctx.strokeStyle = "#cbd5e1";
    ctx.lineWidth = 2;
    ctx.strokeRect(boxX, boxY, boxW, boxH);
    ctx.drawImage(thumb, 0, 0, thumb.naturalWidth, thumb.naturalHeight, boxX + framePad, boxY + framePad, innerW, innerH);
    ctx.restore();

    drawMagnet(ctx, boxX + 22, boxY + 14, 11, "#c63d3a");
    drawMagnet(ctx, boxX + boxW - 22, boxY + 14, 11, "#2b5d8f");

    leftY += boxH + 26;
  }

  const descAvailH = Math.max(140, bodyBottom - leftY);
  const descTextX = isRtl ? descColLeft + descColW : descColLeft;
  let descSize = 32;
  let descLineH = 46;
  let descLines: string[] = [];
  while (descSize >= 18) {
    descLineH = Math.round(descSize * 1.46);
    ctx.font = `400 ${descSize}px ${NAME_FONT_FAMILY}`;
    descLines = wrapTextLines(ctx, options.description, descColW);
    if (descLines.length * descLineH <= descAvailH) break;
    descSize -= 2;
  }

  ctx.font = `400 ${descSize}px ${NAME_FONT_FAMILY}`;
  ctx.fillStyle = "#223042";
  for (const line of descLines) {
    if (leftY + descLineH > bodyBottom) break;
    if (line) ctx.fillText(line, descTextX, leftY, descColW);
    leftY += descLineH;
  }

  // --- End column: pinned objective note card ---
  const cardPadX = 28;
  const cardPadTop = 30;
  const cardPadBottom = 26;
  const cardInnerW = objColW - cardPadX * 2;
  const cardMaxH = bodyBottom - bodyTop;

  let objSize = 32;
  let objLineH = 46;
  let objHeadingSize = 32;
  let objHeadingH = 42;
  let objLines: string[] = [];
  while (objSize >= 18) {
    objLineH = Math.round(objSize * 1.46);
    objHeadingSize = Math.max(20, Math.round(objSize * 1.02));
    objHeadingH = Math.round(objHeadingSize * 1.32);
    ctx.font = `500 ${objSize}px ${NAME_FONT_FAMILY}`;
    objLines = wrapTextLines(ctx, options.objective, cardInnerW);
    const neededH = cardPadTop + objHeadingH + 18 + objLines.length * objLineH + cardPadBottom;
    if (neededH <= cardMaxH) break;
    objSize -= 2;
  }

  const cardH = cardMaxH;
  ctx.save();
  ctx.fillStyle = "rgba(18, 30, 46, 0.08)";
  ctx.fillRect(objColLeft + 4, bodyTop + 5, objColW, cardH);
  ctx.fillStyle = "#e8f0f8";
  ctx.fillRect(objColLeft, bodyTop, objColW, cardH);
  ctx.strokeStyle = "#b8cbe0";
  ctx.lineWidth = 2;
  ctx.strokeRect(objColLeft, bodyTop, objColW, cardH);
  // Accent bar along the reading-start edge of the objective card.
  ctx.fillStyle = "#2b5d8f";
  ctx.fillRect(isRtl ? objColLeft + objColW - 8 : objColLeft, bodyTop, 8, cardH);
  ctx.restore();

  drawMagnet(ctx, objColLeft + objColW * 0.5, bodyTop + 6, 11, "#2b5d8f");

  const cardTextX = isRtl ? objColLeft + objColW - cardPadX : objColLeft + cardPadX;
  let cy = bodyTop + cardPadTop;
  ctx.font = `700 ${objHeadingSize}px ${NAME_FONT_FAMILY}`;
  ctx.fillStyle = "#1d4b7a";
  ctx.fillText(options.objectiveLabel, cardTextX, cy, cardInnerW);
  cy += objHeadingH + 6;

  // Subtle divider line below objective heading.
  ctx.fillStyle = "rgba(43, 93, 143, 0.28)";
  ctx.fillRect(objColLeft + cardPadX, cy, cardInnerW, 2);
  cy += 14;

  ctx.font = `500 ${objSize}px ${NAME_FONT_FAMILY}`;
  ctx.fillStyle = "#172536";
  for (const line of objLines) {
    if (cy + objLineH > bodyTop + cardH - 12) break;
    if (line) ctx.fillText(line, cardTextX, cy, cardInnerW);
    cy += objLineH;
  }

  return canvasToBase64(canvas, 0.86);
}
