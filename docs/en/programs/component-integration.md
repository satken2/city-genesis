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

While an epoch is running, players can plan roads, buildings and earthworks, cancel unstarted works, create [public transport lines](../economics/18_public-transport.md) and cancel lines pending activation. Other changes to the city are blocked. The core registers them at breaks in the computation, so in large cities the response takes several seconds. For roads and buildings, the UI moves on without waiting, and Unity draws what was sent as planned objects until the response arrives, then replaces them with the core's objects, or removes them if they were refused. For earthworks and transit lines, the UI waits for the response before applying the result. When a multi-epoch run advances to the next epoch, the HUD emits `epoch:advanced`. The line list and detail panels refresh if they are showing a line pending activation. Roads they connect to may move while the computation advances, so each road end is sent with whether it was snapped to an existing object, and the core attaches it to the latest position of its target. The position Unity shows may therefore differ slightly from the registered one; the core's response is authoritative. A turn cannot start while existing objects are being edited.

The locally distributed core listens on `127.0.0.1`; other programs on the same PC can use ordinary APIs. Use the production core for front-end development too. For individual paths, fields, and errors, use Swagger (`/docs`) or OpenAPI (`/openapi.json`) in the distribution.

WebView CORS and CSP are browser restrictions, distinct from Rust and Unity HTTP behavior. The distributed UI does not permit runtime code generation. Development-server and distribution restrictions differ, so verify communication and dependency changes in distributed builds too.

## Process lifetime

On desktop, Tauri is the entry point and launches and monitors the bundled core and Unity as children. It establishes the core connection before launching Unity and checks [compatibility](compatibility.md) before gameplay communication. Development can also connect to an externally launched core or Unity Editor.

After the splash screen ends, Unity holds a black screen until the 3D main-menu mayor's office finishes loading and signals readiness to Tauri. On subsequent launches, the office is prepared behind the blackout and fades in once loaded, enabling the main menu. On first launch, a welcome caption is shown on the black screen first; the rest of the introduction is presented cinema-style with black bars at the top and bottom of the screen, and Unity films the office with its camera scene by scene. The opening requires no city session. Tauri controls progression and the captions. Captions are drawn without a background in a window laid over the bottom bar, and appear only after Unity reports that the scene is ready. Captions within the same stage advance without changing the scene. When the introduction finishes or is skipped, Unity returns to the default view and removes the bars, then Tauri enables the main menu. If the introduction was not skipped, Tauri then asks once whether to start the tutorial; accepting opens the “Basic Controls” tutorial through the usual loading screen. For UI-only development, pass `--ui-only` to Tauri.

The launcher supplies endpoints. `GENESIS_API_PORT` specifies the core's listening port; `--api-base-url` specifies Unity's endpoint; `--ipc-port` specifies the IPC port Unity connects to on macOS; `GENESIS_UI_API_BASE_URL` directs Tauri to an external core.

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

Tauri handles store authentication and passes the launched app ID, authentication tickets, and store-managed directories to the core. Use the core's ownership and loading eligibility results. The core evaluates achievements and records them in the profile. Tauri syncs that record to Steam, and Unity reads the Steam unlock state to display trophies in the mayor's office.

## Browser version

The browser version runs the same UI and Unity on one page. UI iframes overlay Unity's canvas; a web shell takes over Rust's window management and session monitoring responsibilities. The core remains an external URL-addressed service.

The UI replaces Tauri APIs with browser implementations at build time; Unity and the UI communicate through JavaScript instead of the desktop IPC. Keep environment differences within common entry points rather than creating per-screen state or communication rules.

