# UI foundations

The Tauri UI consists of multiple WebViews. Rust manages window lifetimes, placement, and shared state; React renders content. In browsers, the web shell takes over the same responsibilities ([component integration](component-integration.md)).

## Window lifetime

Common management defines window types, placement, and which windows can coexist. Initial data is passed through window context rather than events sent before subscriptions exist.

At startup, hidden popup WebViews load shared settings. They wait for a window assignment before fetching panel data or starting edits in Unity. Both new and reused popups become visible once React reports that the requested panel has rendered. Window management ignores late notifications from closed or reassigned panels.

Closed popups can remain hidden and be reused, so React unmounting does not mark the end of interaction. Reset targets and editing state on reopening, and prevent hidden-window events from causing side effects such as Unity actions. Window management ends editing and clears highlighting on close. The title-bar close button and the Escape key in a focused popup use the same close path.

Transparent WebViews also receive input, so persistent UI windows must fit their actual panel area. Common management handles placement across monitors and DPI settings; screens do not correct positions independently.

Popup placement fits the window within the monitor work area or browser viewport so the title bar and content remain accessible.

## Shared state and data display

Use common session, version, and play-mode state without duplicating retrieval or checks per screen. Follow [IPC principles](ipc.md) for editing and display synchronization. After a successful change affecting multiple windows, the changing side emits a global event and recipients refresh their displays.

For creation actions that require preview review, enable confirmation only after receiving results for the current inputs, and invalidate that review when the inputs change.

Time-series statistics use a common cache keyed to endpoint and epoch and display finalized API values. Current city totals and record holders display results aggregated by the core from the city state at retrieval time. Use record values and their holders' IDs and names from the same response; do not fetch every entity to recalculate rankings in the frontend. Distinguish missing values from zero and do not substitute current-period values into historical breakdowns.

Use shared money formatting for digit grouping, compact notation, and currency units instead of defining them separately in screens or translation resources. Apply the same rule to chart ticks and tooltips, and do not reuse money formatting for quantities such as resource amounts or population counts.

Save the currency unit as an application setting, following the UI display language when no unit is specified. The initial language follows the existing Steam and OS detection, and each WebView applies unit changes when it receives the settings notification. Choosing a unit does not change monetary values or simulation calculations.

City and facility diagnostics display trees of factors investigated by the core from observed values; the UI does not reimplement economic checks. Factors and suggested actions arrive as identifiers, with wording translated in the UI. Suggestions lead to existing operation screens, where the player chooses policies or actions affecting citizens. Defer diagnostics during epoch execution and investigate again after completion.

2D maps use `CityMapCanvas`, with each screen supplying layers and overlays. Coordinates and orientation follow [terrain](../geometries/D_terrain.md); screens do not create separate conventions. Route guidance reflects the core's calculation-time results. Do not assume immediate road-edit reflection or exact shortest routes between arbitrary points. Distinguish travel times from route-selection weights.

## Common styles

Show what each window is for, and how to draw and select on the map, in the hint bar, and keep settings and action controls in the operation panel. Each window owns its guidance, which is withdrawn when the window closes.

Use shared tokens for colors, shadows, and state colors, and shared components for forms and tabs. Align body text, ordinary fields, and action labels to the common base size; vary headings, aggregate values, and supplementary text according to information roles.

Windows follow the UI theme the player chooses in settings. The player chooses the shape style and the color mode (dark or light) separately. Components do not hardcode colors, corner radii, or edges; they draw with role tokens such as plate, pressable key, readout well, value field, heading, tab, warning, meter, link, and status, and a theme swaps only the set of token values through attributes on the root element. Switching themes does not change component dimensions or text alignment, so edges and bevels are drawn in ways that do not affect layout. Data colors such as state colors come from the component, and the theme decides whether to fill the background with them or use them for text and marks.

Font sizes follow root settings, and dimensions tied to body text generally use rem. Treat physical coordinates, such as OS window placement, separately. Adapt to narrow windows according to width rather than runtime environment. Consult shared styles and component sources for concrete tokens and dimensions.

## Languages and author text

UI text belongs in i18n resources. Keep keys and [game terminology](../contributing/glossary.md) aligned across supported languages, using common language and locale definitions.

Each window loads the configured language and its Japanese fallback before its first render. Open windows load the newly selected translations when they receive a settings update.

Spanish uses distinct codes for Spain (`es-ES`) and Latin America (`es-419`). Brazilian Portuguese uses `pt-BR`.
For right-to-left languages such as Arabic, the content of each window is mirrored, while window placement on screen is not. Write horizontal spacing, positions, and text alignment with logical properties. Charts, maps, canvases, and components that place elements by physical coordinates are not mirrored.
Request names and descriptions of master data such as building types and products from the core's master data API using the current display language.

Player-facing explanations should give concrete causes, consequences of actions, and things to check when making decisions, without exposing internal formulas or processing steps. Do not pad them with obvious cautions.

Loading-screen Tips are short reads about real cityscapes and how they came to be; they do not explain game mechanics. Write each one so that someone who has never been to the country can understand it on its own: start with where and what the place is, then the unusual sight, its direct cause, and the background. Use only the name of the subject as the title, not a maxim or a lesson.

Scenario descriptions and goal texts are author-entered multilingual data, separate from UI translation resources. Use common input and resolution mechanisms, falling back to mandatory English when the display language is missing. The language of city proper names is also independent of UI language.

