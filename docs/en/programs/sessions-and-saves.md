# Sessions and saves

A session is the currently open city and its interaction context; a save records that city for later continuation. The core owns saving and loading, accessed through APIs by the front end.

## Session identity

`session_id` changes whenever a city is opened and identifies city switches. The overwrite destination `current_save_id` also changes on Save As, so it does not identify a city session. Do not carry IDs, caches, or pending requests across city switches. Master data can also differ per city, so fetch it again after a switch.

The UI uses shared session state to distinguish startup from an operable city. The core rejects unavailable operations, such as city APIs before opening a city, another epoch during execution, or scenario terrain editing during ordinary play.

## Ordinary saves and scenarios

Ordinary saves continue cities; scenarios provide starting points for new games. Both store cities including terrain as `.cg` files. Starting from a scenario creates a new save rather than overwriting the original. This differs from editing the scenario itself.

Each city has one autosave, an ordinary save overwritten after each turn and at exit. When a city is opened from its autosave, the overwrite destination is the save the autosave was made from. On a save request, the core makes requests that change the city wait until it has copied the city, and responds after the file is written. The UI may return control to the player without waiting for the response.

Appearing in a list does not guarantee a file can be loaded. Display the core's compatibility, ownership, and editing eligibility results without reimplementing them. The core also determines scenario list order, so the front end displays scenarios in the order received. The contents of scenarios bundled with the game are not part of the distribution. For those that need downloading (`download_size`), ask the core to download them and wait until it finishes before starting. Save timestamps are real-world times, distinct from city dates. See [compatibility](compatibility.md).

A scenario's management source, official status, and required DLC are separate attributes. Only custom scenarios can be edited; scenarios bundled with the game or managed by a store are read-only. Do not infer official status from author names or locations, and use the core's DLC checks. Follow [UI foundations](ui-foundations.md) for multilingual descriptions. Scenario credits use wording prescribed by data providers, so they are not multilingual data and are shown verbatim.

## Play modes

| Mode | Context |
| --- | --- |
| Normal | Manage a city |
| Diorama | Build and view a cityscape without managing it |
| Scenario | Create or edit cities and starting conditions |
| Tutorial | Follow lesson guidance |
| Read-only | Observe without changing the city |

Play mode belongs to the session. Only the choice between normal and diorama is made in the start settings and stored in the city, so reopening it keeps the same mode. A diorama city has no prices, wages, or company accounts, so hide the screens and controls that present them; the other modes are not saved. The UI uses shared mode state to expose controls; final permission checks belong to the core. A city can continue in normal play after its tutorial ends.

Creating construction plans in bulk is also a normal city operation. In normal play, it follows the same funding checks, construction start, and completion process as individual construction. Creating plans is separate from instant completion, which is exclusive to scenario editing.

## Saved state and display state

Construction project tags and citizen tracking lists belong to city records. Camera following, individually hidden objects, and rendered weather belong to presentation and interaction state. See [Unity visual modes](unity-visual-modes.md) for display-state lifetimes.

Unity or the author supplies save images; the UI coordinates them with core saving. The front end never constructs `.cg` files directly. Loading a city does not guarantee all statistics are calculated; heatmaps can remain empty until the next epoch. Display missing values distinctly from zero.

