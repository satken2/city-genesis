/**
 * Stylized miniature map thumbnails for the bottom-left base map switcher button.
 *
 * Each static 64x64 illustration previews one of the three base map styles (flat, terrain, aerial)
 * using the same palette conventions as CityMapCanvas and terrainRelief.ts.
 */

export type BaseMapMode = "flat" | "terrain" | "aerial";

export function BaseMapPreview({ mode }: { mode: BaseMapMode }) {
  if (mode === "terrain") {
    return (
      <svg className="city-map-window__basemap-thumb" viewBox="0 0 64 64" aria-hidden="true">
        <defs>
          <linearGradient id="basemap-terrain-shade" x1="0" y1="0" x2="1" y2="1">
            <stop offset="0%" stopColor="#ffffff" stopOpacity="0.22" />
            <stop offset="50%" stopColor="#000000" stopOpacity="0" />
            <stop offset="100%" stopColor="#1b2a14" stopOpacity="0.26" />
          </linearGradient>
        </defs>
        {/* Water and lowland coast */}
        <rect width="64" height="64" fill="#a8d7ed" />
        <path d="M0 0 H64 V36 C54 41 47 45 41 53 C36 59 31 62 24 64 H0 Z" fill="#e1dcc1" stroke="#85bfd5" strokeWidth="1.2" />
        {/* Shaded elevation bands matching ELEVATION_RAMP */}
        <path d="M0 0 H57 C50 18 42 29 31 39 C20 48 11 54 0 56 Z" fill="#cbd1a0" />
        <path d="M0 0 H44 C38 14 31 24 21 32 C13 38 6 42 0 43 Z" fill="#a5b778" />
        <path d="M0 0 H29 C24 10 18 18 10 24 C6 27 3 29 0 30 Z" fill="#758755" />
        {/* Northwest hillshade */}
        <path d="M0 0 H64 V36 C54 41 47 45 41 53 C36 59 31 62 24 64 H0 Z" fill="url(#basemap-terrain-shade)" />
        {/* Topographic contour lines */}
        <g fill="none" stroke="rgba(40,28,14,0.45)" strokeWidth="0.9">
          <path d="M0 53 C12 51 22 44 33 35 C43 26 51 15 56 0" />
          <path d="M0 40 C9 38 16 34 24 27 C32 20 38 11 42 0" />
          <path d="M0 28 C6 26 11 23 16 18 C21 13 25 7 27 0" />
          <path d="M0 16 C5 15 9 12 13 8 C15 5 17 3 18 0" />
        </g>
        {/* Coastal road */}
        <path d="M8 64 C19 52 34 40 64 26" fill="none" stroke="#aab7c1" strokeWidth="1.8" />
      </svg>
    );
  }

  if (mode === "aerial") {
    return (
      <svg className="city-map-window__basemap-thumb" viewBox="0 0 64 64" aria-hidden="true">
        {/* Ground cover and greenery */}
        <rect width="64" height="64" fill="#46573b" />
        <path d="M0 0 H28 C25 14 21 22 12 29 C7 33 3 35 0 36 Z" fill="#35482b" />
        <path d="M36 0 H64 V22 C56 24 48 22 42 15 C38 10 36 5 36 0 Z" fill="#526641" />
        {/* Deep water corner */}
        <path d="M64 36 C55 41 48 46 42 54 C38 59 34 62 28 64 H64 Z" fill="#264659" stroke="#345e74" strokeWidth="1.4" />
        {/* Asphalt streets */}
        <g fill="none" stroke="#3a3f45" strokeLinecap="square">
          <path d="M0 22 L64 14" strokeWidth="4.2" />
          <path d="M24 0 L32 64" strokeWidth="4.2" />
          <path d="M0 44 L52 38" strokeWidth="2.6" />
          <path d="M46 0 L48 42" strokeWidth="2.4" />
        </g>
        <g fill="none" stroke="rgba(225,228,230,0.32)" strokeWidth="0.7" strokeDasharray="3 3">
          <path d="M0 22 L64 14" />
          <path d="M24 0 L32 64" />
        </g>
        {/* Overhead rooftops with cast shadows */}
        <g fill="rgba(12,16,20,0.48)">
          <rect x="8" y="29" width="12" height="10" rx="0.8" />
          <rect x="33" y="23" width="10" height="12" rx="0.8" />
          <rect x="32" y="7" width="11" height="8" rx="0.8" />
          <rect x="52" y="21" width="9" height="11" rx="0.8" />
          <rect x="9" y="50" width="14" height="9" rx="0.8" />
        </g>
        <rect x="6" y="27" width="12" height="10" rx="0.8" fill="#a8a399" />
        <rect x="8" y="29" width="5" height="3" fill="#c7c3ba" />
        <rect x="31" y="21" width="10" height="12" rx="0.8" fill="#77808a" />
        <rect x="33" y="23" width="6" height="4" fill="#949da6" />
        <rect x="30" y="5" width="11" height="8" rx="0.8" fill="#9a6b55" />
        <rect x="50" y="19" width="9" height="11" rx="0.8" fill="#8b8e92" />
        <rect x="7" y="48" width="14" height="9" rx="0.8" fill="#b4b0a5" />
        <rect x="51" y="4" width="9" height="8" rx="0.8" fill="#6b737c" />
        {/* Tree crowns */}
        <circle cx="9" cy="10" r="5" fill="#2b3d22" />
        <circle cx="15" cy="14" r="4.2" fill="#3c542e" />
        <circle cx="17" cy="7" r="3.6" fill="#4b6638" />
        <circle cx="4" cy="16" r="3.5" fill="#354b28" />
        <circle cx="38" cy="46" r="3.8" fill="#2e4124" />
        <circle cx="43" cy="43" r="3" fill="#425b32" />
      </svg>
    );
  }

  // Flat 2D map preview using CityMapCanvas colors.
  return (
    <svg className="city-map-window__basemap-thumb" viewBox="0 0 64 64" aria-hidden="true">
      <rect width="64" height="64" fill="#d3f8e2" />
      {/* Park */}
      <rect x="3" y="4" width="17" height="13" rx="2" fill="#a8dab5" />
      {/* River / sea edge */}
      <path d="M64 36 C55 41 48 46 42 54 C38 59 34 62 28 64 H64 Z" fill="#a8d7ed" stroke="#85bfd5" strokeWidth="1.2" />
      {/* Minor streets */}
      <g fill="none" stroke="#c6ced3" strokeWidth="2.4">
        <path d="M0 44 L52 38" />
        <path d="M46 0 L48 42" />
        <path d="M12 20 L14 64" />
      </g>
      {/* Trunk streets and motorway */}
      <path d="M0 22 L64 14" fill="none" stroke="#aab7c1" strokeWidth="4" />
      <path d="M24 0 L32 64" fill="none" stroke="#778896" strokeWidth="4.4" />
      {/* Building footprints */}
      <g fill="#e4e7ed" stroke="#cfd4dc" strokeWidth="0.8">
        <rect x="4" y="27" width="6" height="12" />
        <rect x="16" y="26" width="6" height="12" />
        <rect x="33" y="22" width="10" height="12" />
        <rect x="31" y="5" width="11" height="9" />
        <rect x="51" y="20" width="9" height="11" />
        <rect x="17" y="48" width="9" height="10" />
      </g>
      {/* Station */}
      <rect x="34" y="13" width="9" height="4.5" rx="1.2" fill="#d76a66" />
    </svg>
  );
}
