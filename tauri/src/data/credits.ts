/**
 * Credit display data. This list fulfills attribution requirements imposed by some free asset sites.
 * CreditsWindow, opened from settings, renders this array directly.
 *
 * ## Inclusion rules
 *
 * - **Include assets with known sources even when attribution is optional.** This preserves traceability if
 * terms change or the source is questioned. Trying to include only strictly required credits risks license
 * violations from misclassification.
 * - **Exclude original assets (models made with our own Blender scripts or AI assistance, etc.).** Credits
 * attribute others' work; original work has no external creator to credit. Keep production records in
 * `genesis-gallery`.
 * - **Copy `requiredText` exactly as specified by the terms.** Do not translate, shorten, or alter it; some
 * assets require exact wording.
 * - **Update this array in the same commit when adding/replacing assets.** Assets cannot be used without
 * verifying their source (see Skill `asset-credits` for the procedure).
 *
 * ## Translation
 *
 * Creator, site, and license names and required wording must remain in their original form, outside i18n.
 * Localize only category headings and field labels (`credits.*`).
 */

/**
 * Credit categories. `CREDIT_CATEGORY_ORDER` defines window order; i18n key `credits.categories.<category>`
 * supplies headings. Covers assets only, excluding game engines and OSS libraries. Bundle their copyright
 * notices and license text separately (see `city-genesis/docs/ja/contributing/素材クレジット管理.md`).
 * ダウンロードする地図の出典は各シナリオに含める。ゲームに同梱する導入用地形の出典はここに掲載する。
 */
export type CreditCategory = "bgm" | "sfx" | "image" | "font" | "model" | "texture" | "terrain";

/** Category display order. */
export const CREDIT_CATEGORY_ORDER: CreditCategory[] = [
  "bgm",
  "sfx",
  "image",
  "font",
  "model",
  "texture",
  "terrain",
];

export type CreditEntry = {
  /** List heading: asset or asset set name. */
  title: string;
  category: CreditCategory;
  /** Creator or rights holder name. */
  author?: string;
  /** Distributor name (site or organization). */
  source?: string;
  /** Source URL. When present, the heading becomes a link opened in the default browser. */
  url?: string;
  /** License name (`CC BY 4.0`, `MIT`, etc.). */
  license?: string;
  /**
   * Exact wording required by the terms, if any. Display the original verbatim in monospace; do not translate or
   * alter it.
   */
  requiredText?: string;
  /** Additional notes, such as usage location. Not translated; keep to proper names or short terms. */
  note?: string;
};

/**
 * Credit entries.
 *
 * Template for adding assets:
 *
 * ```ts
 * {
 *   title: "Asset or set name",
 *   category: "sfx",
 *   author: "Creator name",
 *   source: "Distribution site",
 *   url: "https://example.com/...",
 *   license: "CC BY 4.0",
 *   requiredText: "Exact attribution required by the terms, if any",
 *   note: "Usage location",
 * },
 * ```
 */
export const CREDIT_ENTRIES: CreditEntry[] = [
  {
    title: "3D都市モデル（Project PLATEAU）渋谷区（2025年度）",
    category: "model",
    source: "G空間情報センター",
    url: "https://www.geospatial.jp/ckan/dataset/plateau-13113-shibuya-ku-2025",
    license: "公共データ利用規約（第1.0版）",
    requiredText: "出典：3D都市モデル（Project PLATEAU）渋谷区（2025年度）（https://www.geospatial.jp/ckan/dataset/plateau-13113-shibuya-ku-2025）\n建築物の形状と高さを抽出・簡略化し、市長室の都市模型を作成しました。\nhttps://www.mlit.go.jp/plateau/site-policy/",
  },
  {
    title: "久米島 · 地理院タイル",
    category: "terrain",
    author: "国土地理院",
    url: "https://maps.gsi.go.jp/development/ichiran.html",
    requiredText: "地理院タイル（標高タイル（基盤地図情報数値標高モデル））を加工して作成\n国土地理院 地理院タイル — https://maps.gsi.go.jp/development/ichiran.html\n国土地理院コンテンツ利用規約 — https://www.gsi.go.jp/kikakuchousei/kikakuchousei40182.html",
  },
  {
    title: "Kumejima · GEBCO_2026 Grid",
    category: "terrain",
    author: "GEBCO Bathymetric Compilation Group",
    url: "https://doi.org/10.5285/4f68d5c7-45eb-f999-e063-7086abc036fa",
    requiredText: "Bathymetry: GEBCO Bathymetric Compilation Group 2026 (2026). The GEBCO_2026 Grid - a continuous terrain model for oceans and land at 15 arc-second intervals. NERC EDS British Oceanographic Data Centre NOC. doi:10.5285/4f68d5c7-45eb-f999-e063-7086abc036fa GEBCO terms: https://www.gebco.net/data-products/gridded-bathymetry/terms-of-use. The former synthetic sea floor has been replaced with interpolated bathymetry, blended into the existing shoreline. Existing land elevations are unchanged. Not for navigation.",
  },
  {
    title: "Explode001",
    category: "sfx",
    author: "mitchelk",
    source: "Freesound",
    url: "https://freesound.org/people/mitchelk/sounds/136765/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Building explosion. Converted from stereo WAV to mono Ogg Vorbis (44.1 kHz, quality 4). License verified 2026-09-23.",
  },
  {
    title: "drip.wav",
    category: "sfx",
    author: "Nightflame",
    source: "Freesound",
    url: "https://freesound.org/people/Nightflame/sounds/188642/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Placing a stop or waypoint in the transit route editor. Converted from mono WAV to mono Ogg Vorbis (44.1 kHz, quality 4). License verified 2026-09-26.",
  },
  {
    title: "Paving Stones 033",
    category: "texture",
    source: "ambientCG",
    url: "https://ambientcg.com/view?id=PavingStones033",
    license: "CC0 1.0 Universal",
    note: "歩行者専用道路301・303・304・305。1K-PNGのColor・NormalGLを使用。2026-09-19取得。",
  },
  {
    title: "city pasture Den Bosch Nethernlands 1013 am 170328_1113",
    category: "sfx",
    author: "klankbeeld",
    source: "Freesound",
    url: "https://freesound.org/people/klankbeeld/sounds/808956/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "Base ambience. Unity ambience. Converted from WAV to Ogg Vorbis, loudness normalized and loop crossfaded. License verified 2026-09-13.",
  },
  {
    title: "City from pasture NL summer 140713_0298.wav",
    category: "sfx",
    author: "klankbeeld",
    source: "Freesound",
    url: "https://freesound.org/people/klankbeeld/sounds/242539/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "Near-ground city ambience. Unity ambience. Converted from WAV to Ogg Vorbis, loudness normalized and loop crossfaded. License verified 2026-09-13.",
  },
  {
    title: "Rain with distant traffic",
    category: "sfx",
    author: "olsonbock623",
    source: "Freesound",
    url: "https://freesound.org/people/olsonbock623/sounds/442296/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Drizzle. Unity ambience. Converted from WAV to Ogg Vorbis, loudness normalized and loop crossfaded. License verified 2026-09-13.",
  },
  {
    title: "Rain_03 (wav-24bit-96khz)",
    category: "sfx",
    author: "vincefred",
    source: "Freesound",
    url: "https://freesound.org/people/vincefred/sounds/515839/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Rain. Original recording includes distant thunder. Unity ambience. Converted from WAV to Ogg Vorbis, loudness normalized and loop crossfaded. License verified 2026-09-13.",
  },
  {
    title: "Rain without thunder",
    category: "sfx",
    author: "lebaston100",
    source: "Freesound",
    url: "https://freesound.org/people/lebaston100/sounds/346562/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "Heavy rain. Unity ambience. Converted from WAV to Ogg Vorbis, loudness normalized and loop crossfaded. License verified 2026-09-13.",
  },
  {
    title: "CONSTRUCTION WORK",
    category: "sfx",
    author: "SamuelGremaud",
    source: "Freesound",
    url: "https://freesound.org/people/SamuelGremaud/sounds/544335/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Building construction and demolition site loop. Unity 3D ambience. Converted from WAV to Ogg Vorbis, loudness normalized and loop crossfaded. License verified 2026-09-15.",
  },
  {
    title: "Construction Site",
    category: "sfx",
    author: "BO_Nanuz",
    source: "Freesound",
    url: "https://freesound.org/people/BO_Nanuz/sounds/753879/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Road and rail construction site loop. Unity 3D ambience. Converted from MP3 to Ogg Vorbis, loudness normalized and loop crossfaded. License verified 2026-09-15.",
  },
  {
    title: "Engine_loop_NO-shepard-tone-effect.wav",
    category: "sfx",
    author: "GazarianGorik",
    source: "Freesound",
    url: "https://freesound.org/people/GazarianGorik/sounds/628966/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Car and bus engine loop, pitch follows speed. Unity 3D ambience. Converted to Ogg Vorbis, loudness normalized and loop crossfaded. License verified 2026-09-15.",
  },
  {
    title: "Electric Train Motor Idle - Loop (Queensland Rail InterCity Express)",
    category: "sfx",
    author: "JotrainG",
    source: "Freesound",
    url: "https://freesound.org/people/JotrainG/sounds/700034/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Train motor loop, playback speed and pitch follow train speed. Converted from WAV to Ogg Vorbis and loudness normalized. License verified 2026-09-20.",
  },
  {
    title: "Idle F-22 Jet Plane.flac",
    category: "sfx",
    author: "qubodup",
    source: "Freesound",
    url: "https://freesound.org/people/qubodup/sounds/187734/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Airport jet whine (vehicle-jet-whine.ogg). Converted from FLAC to Ogg Vorbis, loudness normalized and loop crossfaded. License verified 2026-12-22.",
  },
  {
    title: "Jet Engine",
    category: "sfx",
    author: "m_cel",
    source: "Freesound",
    url: "https://freesound.org/people/m_cel/sounds/534856/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Airport jet rumble (vehicle-jet-rumble.ogg). Ogg Vorbis, loudness normalized and loop crossfaded. License verified 2026-12-22.",
  },
  {
    title: "Maybe Peaceful Sound",
    category: "bgm",
    author: "MessySloth",
    source: "Freesound",
    url: "https://freesound.org/people/MessySloth/sounds/750289/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "July BGM (bgm-07.opus). Converted from WAV to Ogg Opus with ffmpeg at 112 kbps VBR. License verified 2026-10-04.",
  },
  {
    title: "Relaxing Chiptune Music",
    category: "bgm",
    author: "Migfus20",
    source: "Freesound",
    url: "https://freesound.org/people/Migfus20/sounds/683268/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "February BGM (bgm-02.opus). Original title: Traveling in the Sea. Converted from MP3 to Ogg Opus at 112 kbps VBR. License verified 2026-11-29.",
  },
  {
    title: "Emotional Piano",
    category: "bgm",
    author: "Migfus20",
    source: "Freesound",
    url: "https://freesound.org/people/Migfus20/sounds/759641/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "June and November BGM (bgm-06.opus). Converted from MP3 to Ogg Opus at 112 kbps VBR. License verified 2026-11-29.",
  },
  {
    title: "Relaxing Jazz Music (loop)",
    category: "bgm",
    author: "Migfus20",
    source: "Freesound",
    url: "https://freesound.org/people/Migfus20/sounds/723287/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "August BGM (bgm-08.opus). Gain reduced by 7.5 dB and converted from MP3 to Ogg Opus at 112 kbps VBR. License verified 2026-11-29.",
  },
  {
    title: "Emotional Mysterious Music",
    category: "bgm",
    author: "Migfus20",
    source: "Freesound",
    url: "https://freesound.org/people/Migfus20/sounds/683270/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "October BGM (bgm-10.opus). Original title: I Got Lost. Converted from MP3 to Ogg Opus at 112 kbps VBR. License verified 2026-11-29.",
  },
  {
    title: "Relaxing Orchestra Music (Village)",
    category: "bgm",
    author: "Migfus20",
    source: "Freesound",
    url: "https://freesound.org/people/Migfus20/sounds/683260/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "May BGM (bgm-05.opus). Original title: Village Prosper. Converted from MP3 to Ogg Opus with ffmpeg at 112 kbps VBR. License verified 2026-10-04.",
  },
  {
    title: "Nostalgic Childhood - Grand Piano.mp3",
    category: "bgm",
    author: "akirawakira",
    source: "Freesound",
    url: "https://freesound.org/people/akirawakira/sounds/488683/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "September BGM (bgm-09.opus). Gain reduced by 7.5 dB and converted from MP3 to Ogg Opus with ffmpeg at 112 kbps VBR. License verified 2026-10-04.",
  },
  {
    title: "christmas carols on piano.wav",
    category: "bgm",
    author: "Casonika",
    source: "Freesound",
    url: "https://freesound.org/people/Casonika/sounds/496393/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "December BGM (bgm-12.opus). Converted from WAV to Ogg Opus with ffmpeg at 112 kbps VBR. License verified 2026-10-04.",
  },
  {
    title: "Piano loops 192 octave down long loop 120 bpm",
    category: "bgm",
    author: "josefpres",
    source: "Freesound",
    url: "https://freesound.org/people/josefpres/sounds/837174/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "March BGM (bgm-03.opus). Converted from WAV to Ogg Opus with ffmpeg at 112 kbps VBR. License verified 2026-12-25.",
  },
  {
    title: "Piano loops 204 octave down long loop 120 bpm",
    category: "bgm",
    author: "josefpres",
    source: "Freesound",
    url: "https://freesound.org/s/849657/",
    license: "CC0 1.0",
  },
  {
    title: "Piano loops 207 octave down short loop 120 bpm",
    category: "bgm",
    author: "josefpres",
    source: "Freesound",
    url: "https://freesound.org/s/850757/",
    license: "CC0 1.0",
  },
  {
    title: "Success Fanfare Trumpets",
    category: "sfx",
    author: "FunWithSound",
    source: "Freesound",
    url: "https://freesound.org/people/FunWithSound/sounds/456966/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Quest complete (fanfare.opus). Converted from the Freesound HQ Ogg preview to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-10-25.",
  },
  {
    title: "250603_201156-10_FR_Long_cheering",
    category: "sfx",
    author: "kevp888 (Kevin Luce)",
    source: "Freesound",
    url: "https://freesound.org/people/kevp888/sounds/861348/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "Achievement fireworks (achievement-cheer.ogg). First 9.2 seconds, gain reduced by 6 dB, faded out from 5 seconds and converted to stereo Ogg Vorbis.",
  },
  {
    title: "Congrats",
    category: "sfx",
    author: "Fupicat",
    source: "Freesound",
    url: "https://freesound.org/people/Fupicat/sounds/607207/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Achievement unlocked (achievement.opus). Converted from stereo WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-10-25.",
  },
  {
    title: "VS Button Click 04",
    category: "sfx",
    author: "Vilkas_Sound",
    source: "Freesound",
    url: "https://freesound.org/s/707041/",
    license: "CC BY 4.0",
    requiredText:
      '"VS Button Click 04" by Vilkas_Sound (https://freesound.org/s/707041/) — licensed under CC BY 4.0',
    note: "Interior room hotspot click (confirm.ogg). Converted from MP3 to mono Ogg Vorbis quality 4 with ffmpeg.",
  },
  {
    title: "trash.wav",
    category: "sfx",
    author: "dullbananas",
    source: "Freesound",
    url: "https://freesound.org/s/540877/",
    license: "CC BY 3.0",
    requiredText: '"trash.wav" by dullbananas (https://freesound.org/s/540877/) — licensed under CC BY 3.0',
    note: "Removal click (trash.ogg). Converted from WAV to mono Ogg Vorbis quality 4 with ffmpeg.",
  },
  {
    title: "SFX",
    category: "sfx",
    author: "Trinity Theatrical Studio",
    note: "UI click",
  },
  {
    title: "Sound Effects 01 03 2015 - 6 Object 5.wav",
    category: "sfx",
    author: "Bas Lamerichs (B_Lamerichs)",
    source: "Freesound",
    url: "https://freesound.org/people/B_Lamerichs/sounds/265399/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "Window tab click (object-5.opus). Converted from WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-01.",
  },
  {
    title: "5 beep c.wav",
    category: "sfx",
    author: "jobro",
    source: "Freesound",
    url: "https://freesound.org/people/jobro/sounds/33789/",
    license: "CC BY 3.0 — https://creativecommons.org/licenses/by/3.0/",
    note: "Placement error (5-beep-c.opus). Converted from WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-01.",
  },
  {
    title: "Confirm Sound (Mystic Chimes)",
    category: "sfx",
    author: "SilverIllusionist",
    source: "Freesound",
    url: "https://freesound.org/people/SilverIllusionist/sounds/667844/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    requiredText:
      "Confirm Sound (Mystic Chimes) by SilverIllusionist (https://freesound.org/people/SilverIllusionist/sounds/667844/)",
    note: "Candidate UI SFX (confirm-mystic-chimes.opus). Converted from WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-01.",
  },
  {
    title: "Confirm rpg (PSX UI SFX Free)",
    category: "sfx",
    author: "heyheytheree",
    source: "Freesound",
    url: "https://freesound.org/people/heyheytheree/sounds/873086/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "Candidate UI SFX (confirm-rpg-psx.opus). Synthesized via code (no generative audio model). Converted from WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-01.",
  },
  {
    title: "UI Click Crisp",
    category: "sfx",
    author: "Qvantor",
    source: "Freesound",
    url: "https://freesound.org/people/Qvantor/sounds/878236/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Construction tile click (ui-click-crisp.opus). Converted from WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-01.",
  },
  {
    title: "8-Bit Menu Select",
    category: "sfx",
    author: "Qvantor",
    source: "Freesound",
    url: "https://freesound.org/people/Qvantor/sounds/878330/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Candidate UI SFX (8-bit-menu-select.opus). Converted from WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-01.",
  },
  {
    title: "button confirm",
    category: "sfx",
    author: "EtherAudio",
    source: "Freesound",
    url: "https://freesound.org/people/EtherAudio/sounds/768848/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "Candidate UI SFX (button-confirm.opus). Converted from WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-01.",
  },
  {
    title: "alarm misc accept confirm positive open notification arp",
    category: "sfx",
    author: "jerry.berumen",
    source: "Freesound",
    url: "https://freesound.org/people/jerry.berumen/sounds/762106/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "Candidate UI SFX (confirm-notification-arp.opus). Converted from WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-01.",
  },
  {
    title: "UI_TextBlip_08",
    category: "sfx",
    author: "Wavewire",
    source: "Freesound",
    url: "https://freesound.org/people/Wavewire/sounds/849886/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "Candidate UI SFX (ui-textblip-08.opus). Converted from WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-01.",
  },
  {
    title: "menuSel.wav",
    category: "sfx",
    author: "RunnerPack",
    source: "Freesound",
    url: "https://freesound.org/people/RunnerPack/sounds/87035/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "Candidate UI SFX (menusel.opus). Converted from WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-01.",
  },
  {
    title: "UI MinimalistCursorConfirmTick",
    category: "sfx",
    author: "l8ent_space",
    source: "Freesound",
    url: "https://freesound.org/people/l8ent_space/sounds/879137/",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "HUD icon/cockpit button click (ui-confirm-tick.opus). Converted from WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-01.",
  },
  {
    title: "Hit Impact",
    category: "sfx",
    author: "MadPanCake",
    source: "Freesound",
    url: "https://freesound.org/people/MadPanCake/sounds/660770/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Building and road placement confirm (hit-impact.opus). Converted from Ogg Vorbis to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-02.",
  },
  {
    title: "Select, Granted 04.wav",
    category: "sfx",
    author: "LilMati",
    source: "Freesound",
    url: "https://freesound.org/people/LilMati/sounds/515823/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Candidate UI SFX (select-granted-04.opus). Converted from WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-02.",
  },
  {
    title: "Select, Granted 06.wav",
    category: "sfx",
    author: "LilMati",
    source: "Freesound",
    url: "https://freesound.org/people/LilMati/sounds/523763/",
    license: "CC0 1.0 — https://creativecommons.org/publicdomain/zero/1.0/",
    note: "Candidate UI SFX (select-granted-06.opus). Converted from WAV to Ogg Opus with ffmpeg at 96 kbps VBR. License verified 2026-12-02.",
  },
  {
    title: "Crack",
    category: "image",
    author: "Three musketeers",
    source: "Flaticon",
    url: "https://www.flaticon.com/free-icon/crack_16455914",
    license: "Flaticon Free License",
    requiredText: "Crack icon designed by Three musketeers from Flaticon",
  },
  {
    title: "Rock051 (崖の岩肌テクスチャ)",
    category: "texture",
    source: "ambientCG",
    url: "https://ambientcg.com/a/Rock051",
    license: "CC0 1.0",
    note: "Terrain cliff",
  },
  {
    title: "Aerial Beach 01 (砂の地面テクスチャ)",
    category: "texture",
    author: "Rob Tuytel",
    source: "Poly Haven",
    url: "https://polyhaven.com/a/aerial_beach_01",
    license: "CC0 1.0",
    note: "Terrain ground: desert and snowfield (2K diffuse). License verified 2026-09-25.",
  },
  {
    title: "Withered Grass (枯れ草の地面テクスチャ)",
    category: "texture",
    author: "Charlotte Baglioni",
    source: "Poly Haven",
    url: "https://polyhaven.com/a/withered_grass",
    license: "CC0 1.0",
    note: "Terrain ground: semi-arid (2K diffuse). License verified 2026-09-25.",
  },
  {
    title: "Twemoji Country Flags",
    category: "font",
    author: "Twitter, Inc. and other contributors",
    source: "country-flag-emoji-polyfill / Twemoji Mozilla",
    url: "https://github.com/talkjs/country-flag-emoji-polyfill",
    license: "CC BY 4.0 — https://creativecommons.org/licenses/by/4.0/",
    note: "Save-list language flag emojis (TwemojiCountryFlags.woff2 from country-flag-emoji-polyfill@0.1.10). Subset of Twemoji Mozilla (https://github.com/mozilla/twemoji-colr) built from Twemoji graphics (https://github.com/twitter/twemoji). License verified 2026-12-09.",
  },
];

/**
 * Flaticon icons with unverified creators (remaining incomplete credits). Flaticon's free license requires
 * **attribution including the creator's name** (`designed by <creator> from Flaticon`); do not add to
 * `CREDIT_ENTRIES` until verified. Incomplete attribution does not fulfill the requirement and is misleading.
 *
 * Each entry is the slug in `https://www.flaticon.com/free-icon/<slug>`. Open the page to verify creator and
 * attribution wording, then move to `CREDIT_ENTRIES`. Recovered from source URLs in browser download history;
 * **this does not cover all icons in the game** (history does not extend before February 2026, so older sources
 * remain unidentified).
 *
 * Obtaining the assets again through a paid Flaticon subscription removes attribution requirements. Given the
 * icon count, that is easier to maintain.
 */
export const FLATICON_PENDING_SLUGS: string[] = [
  "90-degrees_11207561",
  "anchor-point_5340625",
  "arrows_8145804",
  "bridge_6088487",
  "bulldozer_4819578",
  "car_3774278",
  "check_14090371",
  "close_1828778",
  "close_9068699",
  "construction_2486950",
  "copy_4922982",
  "crystal_12298496",
  "dashboard_11502622",
  "deadline_1479689",
  "diskette_2874091",
  "door_9403330",
  "down-arrow_608258",
  "earthquake_6143198",
  "eye_159604",
  "flying-airplane_69987",
  "frame_18384126",
  "github_2111432",
  "hand_16740809",
  "heatmap_6868944",
  "help-web-button_18436",
  "hourglass_483610",
  "land_10053849",
  "layers_6982571",
  "line_9613381",
  "natural-disaster_3436860",
  "next_15114481",
  "no-money_2762618",
  "pen_10336582",
  "region_992219",
  "road-intersection_2062607",
  "setting_3019014",
  "settings_2099058",
  "sign_16001176",
  "sketch_681560",
  "sketchbook_1286028",
  "table_9515212",
  "tool_9109810",
  "traffic-jam_4886426",
  "train_2062152",
  "transfer_4906853",
  "turn-back_3585896",
  "unlocked-padlock_880",
  "up-arrow_626075",
  "visibility_3395544",
];
