/** Floors drawn at most; taller buildings keep the same outline so the drawing stays legible. */
const MAX_DRAWN_FLOORS = 12;
const GROUND_Y = 92;
const BUILDING_X = 52;
const BUILDING_WIDTH = 56;
const FLOOR_HEIGHT = 6.5;
const WINDOW_COLUMNS = 4;

/**
 * Line drawing of the finished building, standing in for the artist's rendering printed on many signs.
 * Only the floor count shapes it; the real exterior is shown by the 3D view.
 */
export function SignRendering({ floors }: { floors: number | null }) {
  const drawnFloors = Math.min(Math.max(floors ?? 1, 1), MAX_DRAWN_FLOORS);
  const height = drawnFloors * FLOOR_HEIGHT;
  const top = GROUND_Y - height;
  const windowWidth = BUILDING_WIDTH / WINDOW_COLUMNS - 5;
  return (
    <svg className="construction-sign-rendering" viewBox="0 0 160 100" aria-hidden="true" focusable="false">
      <circle className="construction-sign-rendering-tree" cx="28" cy="78" r="9" />
      <circle className="construction-sign-rendering-tree" cx="134" cy="80" r="7" />
      <line x1="28" y1="87" x2="28" y2={GROUND_Y} />
      <line x1="134" y1="87" x2="134" y2={GROUND_Y} />
      <rect className="construction-sign-rendering-wall" x={BUILDING_X} y={top} width={BUILDING_WIDTH} height={height} />
      {Array.from({ length: drawnFloors }, (_, floor) =>
        Array.from({ length: WINDOW_COLUMNS }, (_, column) => (
          <rect
            key={`${floor}-${column}`}
            className="construction-sign-rendering-window"
            x={BUILDING_X + 2.5 + column * (windowWidth + 5)}
            y={top + floor * FLOOR_HEIGHT + 1.5}
            width={windowWidth}
            height={FLOOR_HEIGHT - 3}
          />
        )),
      )}
      <line x1="6" y1={GROUND_Y} x2="154" y2={GROUND_Y} />
    </svg>
  );
}
