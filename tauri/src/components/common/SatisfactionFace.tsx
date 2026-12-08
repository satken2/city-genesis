import { useTranslation } from "react-i18next";

/**
 * 顔とメーターは20%ずつの5段階を共有し、100%は最上段に入る。
 * メーターは1色で、ふつうより下の段だけ赤にして足りない項目に目が行くようにする。
 */
const SATISFACTION_LEVELS = [
  { key: "exhausted", color: "var(--flat-danger)" },
  { key: "unhappy", color: "var(--flat-danger)" },
  { key: "neutral", color: "var(--flat-accent)" },
  { key: "happy", color: "var(--flat-accent)" },
  { key: "delighted", color: "var(--flat-accent)" },
] as const;

export function getSatisfactionAppearance(value: number) {
  const fraction = Number.isFinite(value) ? Math.max(0, Math.min(1, value)) : 0;
  const level = Math.min(4, Math.floor(fraction * 5));
  return { fraction, level, ...SATISFACTION_LEVELS[level] };
}

/** 段階ごとの目と口(32単位の顔)。字の色の1色の線で描く。 */
const FACE_PARTS = [
  <><path d="M9.5 11.5l3.5 2.5M22.5 11.5L19 14" /><path d="M11 22.5q1.3-2 2.5 0t2.5 0 2.5 0 2.5 0" /></>,
  <><circle cx="11.5" cy="13" r="1.1" fill="currentColor" stroke="none" /><circle cx="20.5" cy="13" r="1.1" fill="currentColor" stroke="none" /><path d="M11 22q5-4.2 10 0" /></>,
  <><circle cx="11.5" cy="13" r="1.1" fill="currentColor" stroke="none" /><circle cx="20.5" cy="13" r="1.1" fill="currentColor" stroke="none" /><path d="M11 20.5h10" /></>,
  <><circle cx="11.5" cy="13" r="1.1" fill="currentColor" stroke="none" /><circle cx="20.5" cy="13" r="1.1" fill="currentColor" stroke="none" /><path d="M10.5 19q5.5 4.4 11 0" /></>,
  <><path d="M9.5 13.5q2-2.6 4 0M18.5 13.5q2-2.6 4 0" /><path d="M10 18.5q6 7 12 0z" fill="currentColor" /></>,
];

/** 満足度(0〜1)から表情を選ぶ。 */
export function SatisfactionFace({ value, size = 32 }: { value: number; size?: number }) {
  const { t } = useTranslation();
  const appearance = getSatisfactionAppearance(value);
  const label = t(`satisfaction.${appearance.key}`);
  return (
    <svg
      className="satisfaction-face"
      role="img"
      aria-label={label}
      viewBox="0 0 32 32"
      width={size}
      height={size}
      fill="none"
      stroke="currentColor"
      strokeWidth={1.8}
      strokeLinecap="round"
      strokeLinejoin="round"
      style={{ flexShrink: 0 }}
    >
      <title>{label}</title>
      <circle cx="16" cy="16" r="13" />
      {FACE_PARTS[appearance.level]}
    </svg>
  );
}
