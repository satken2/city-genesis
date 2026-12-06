# Component integration

City Genesis consists of a core owning city state and economic calculations, Tauri for the UI, and Unity for 3D rendering and spatial input. The front end displays core results and sends player actions to the core. It does not reimplement economic calculations or edit eligibility.

| Route | Transport | Responsibility |
| --- | --- | --- |
| Tauri / Unity → core | HTTP | Fetch city data, confirm edits, and run epochs |
| Tauri ⇔ Unity | [IPC](ipc.md) | Synchronize selection, editing state, display, and loading progress |

## HTTP and shared state

Treat the core as a service addressed by URL, without assuming it runs on the same PC. Access its files through APIs. Tauri measures client resources such as memory and GPU information itself.

Use each module's common HTTP entry point for consistent version headers and endpoint handling: `fetchApi` in Tauri WebViews, the version-checked common client in Rust, and `ApiClient` in Unity. Tauri retrieves and shares core version and session state centrally; individual screens do not create independent monitors. See [sessions and saves](sessions-and-saves.md).

HTTP errors carry a language-independent reason `code` and interpolation values in `params`. The UI builds the message in its current language, using a translated generic message for unknown codes or unreadable responses. Core diagnostic text and response bodies are not displayed; Rust and browser relays preserve the code and values.

The core also checks limits on bulk operations to bound computation. The UI displays the reason and limit so the player can select a smaller area and retry.

The locally distributed core listens on `127.0.0.1`; other programs on the same PC can use ordinary APIs. Use the production core for front-end development too. For individual paths, fields, and errors, use Swagger (`/docs`) or OpenAPI (`/openapi.json`) in the distribution.

WebView CORS and CSP are browser restrictions, distinct from Rust and Unity HTTP behavior. The distributed UI does not permit runtime code generation. Development-server and distribution restrictions differ, so verify communication and dependency changes in distributed builds too.

## Process lifetime

On desktop, Tauri is the entry point and launches and monitors the bundled core and Unity as children. It establishes the core connection before launching Unity and checks [compatibility](compatibility.md) before gameplay communication. Development can also connect to an externally launched core or Unity Editor.

Unity signals readiness after the splash screen finishes. Tauri waits for this signal before showing the startup UI. On first launch, a welcome message on black leads into an overcast wilderness, a settlement in light rain, and the city in sunshine. Unity feeds the bundled Kumejima landscape and city data to the gameplay renderers and holds the saved viewpoint. While the caption is on screen, Unity prepares the next stage and keeps the current one visible until it receives the advance request from Tauri and the next stage is ready. Woodland uses the saved scatter area and excludes water and developed plots for each stage. Park plantings come from the saved building layout and appearance. The settlement has one foreground road and a few detached homes. The last scene shows the saved city with cars and pedestrians on its roads and a train crossing from left to right. The opening requires no city session. Tauri controls progression and can advance the captions within a single scene. The final “Start building your city” button asks whether to start the tutorial. Accepting opens the “Basic Controls” tutorial through the usual loading screen. Declining, skipping the opening, or launching the game again leads to the main menu. For UI-only development, pass `--ui-only` to Tauri.

The launcher supplies endpoints. `GENESIS_API_PORT` specifies the core's listening port; `--api-base-url` specifies Unity's endpoint; `GENESIS_UI_API_BASE_URL` directs Tauri to an external core.

Actions stop during connection loss. Restarted Unity reloads the city from the core. Tauri centralizes application shutdown regardless of its origin and requests shutdown of processes it launched. The core is given time to finish ongoing work and saving. On shutdown the core writes an emergency autosave of the open city, except when the player quit after a confirmation stating that progress is not autosaved; Tauri tells the core so, and it does not save.

Viewer-only Unity (`--viewer`) is a separate rendering client that does not join ordinary Tauri–Unity IPC. It does not edit or save camera positions and can observe the same city as the working client.

## Data ownership

| Data | Owner |
| --- | --- |
| Cities, saves, custom scenarios, player profile | Core |
| UI settings such as language and volume; terrain editor working copy | Tauri |
| 3D display destination and resolution | Unity |
| Placement of subscribed scenarios and DLC | Store |

The profile spans cities; saves belong to individual cities. Session-only state such as editing displays is separate from persistent data. Tauri terrain editing also submits its working copy through the core API to confirm changes.

The shared user data directory is `UrbanGenesis/`. On Windows it is under `%LOCALAPPDATA%`, falling back to `%APPDATA%`; on macOS, `~/Library/Application Support`; on Linux, `$XDG_DATA_HOME`, falling back to `~/.local/share`. Resolve it consistently so the UI opens the same directories the core uses.

Store integration belongs to Tauri, which passes the launched app ID, authentication tickets, and store-managed directories to the core. Use the core's ownership and loading eligibility results. Store achievements are also judged by the core and recorded in the profile; Tauri only copies that record to the store.

## Browser version

The browser version runs the same UI and Unity on one page. UI iframes overlay Unity's canvas; a web shell takes over Rust's window management and session monitoring responsibilities. The core remains an external URL-addressed service.

The UI replaces Tauri APIs with browser implementations at build time; Unity and the UI communicate through JavaScript instead of MMF. Keep environment differences within common entry points rather than creating per-screen state or communication rules.

The same setup can also run inside a single fullscreen Tauri window. In that configuration, the web shell still handles window management, session monitoring, and JavaScript IPC with Unity, while Tauri manages the bundled core process, settings and local file operations, store integration, and serving the Unity Web build from an external folder.

