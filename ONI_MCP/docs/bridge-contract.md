# Bridge contract (v0.1)

Independent mod namespace `OniAgentMcp`, assembly `OniAgentMcp.dll`. Normal, unmodified installed ONI assemblies; no multiplayer dependency.

Local HTTP POST `/call`, Bearer token. Request `{id, method, args, timeoutMs}`. Response `{id, ok, sessionId, worldGeneration, data}` or `{id, ok:false, sessionId, worldGeneration, error:{code,message,outcomeMayHaveChanged?}}`. Only loopback bound. No automatic retries for mutations. Methods executed serially on Unity main thread, including while simulation paused and at main menu. Expired queued requests must not execute. `args.expectedWorldGeneration` optionally binds the request to an observed world generation; queued requests also capture and validate their admission generation.

Runtime connection file `{url:"http://127.0.0.1:8790",token,sessionId,protocolVersion:1}` written by mod to `ONI_MCP_RUNTIME` when supplied, otherwise `<Application.persistentDataPath>/oni-mcp/runtime.json`. Treat as a credential; never commit. HTTP request uses timeoutMs 100..30000, body at most 1 MiB. `session.status` and `system.capabilities` report live support.

Handlers shared signature: `public static JObject Execute(string method, JObject args)`. Throw `BridgeException(code,message)` for expected errors. The router only calls handlers for their documented methods. `BridgeRuntime.SessionId` and `BridgeRuntime.WorldGeneration` accessible; epoch advances on Game.Instance changes. `BridgeRuntime.RequireWorld()` rejects menus.

## UI handler

`UiOperations.Execute`: `ui.snapshot`, `ui.action`, `ui.screenshot`, `ui.pointer`. Snapshot includes snapshotId, bounded/paged element list, paths/text/type/actions/screen bounds and coordinate convention (bottom-left Unity pixels). ui.action uses snapshotId + elementId + action and value, validates freshness and active/interactable state. Cover click/toggle/input/slider/dropdown/scroll where actually supported. ui.pointer dispatches Unity event-system pointer/drag events, with limits reported for ONI world tools. Screenshot returns `{mimeType:"image/png",base64}`. No arbitrary reflection execution exposed.

## State/game handler

`GameOperations.Execute`: `state.overview`, `state.cells`, `state.objects`, `state.inspect`, `state.buildings`, `game.pause`, `game.speed`, `game.camera`, `game.select`, `game.tool`, `game.research`, `game.starmap`, `game.input`. Building and duplicant handlers provide the separate `building.*` and `dupe.*` methods advertised by capabilities. Keep reads paginated/bounded, coordinates explicit. Normal gameplay actions invoke native tools/validation. State references must be world/session scoped. Return actual current result and don't claim simulation work complete when only an order was queued.

## Server

TypeScript MCP on stdio with official SDK; tool `oni_call(method,args,timeoutMs)` plus `oni_capabilities` and `oni_screenshot`. Read `ONI_MCP_RUNTIME`, default OS game-data runtime path. CLI shares same client. Convert bridge errors to MCP isError; screenshot to image content. Stdout is protocol-only. Schema discovery returned by `system.capabilities` with supported operations, parameter contracts and limitations. Unit/integration tests use fake HTTP bridge and real stdio MCP handshake; game tests recorded separately.


## Optional multiplayer chat (0.2.0)

`chat.read` and `chat.send` route on the same Unity main-thread executor, without `RequireWorld`. They require a live multiplayer room and the exact public type `ONI_Together.Multiplayer.Integration.Chat.RoomChatApi`. Only `ApiVersion` (public static int, value 1), `ReadJson(string):string` and `SendJson(string):string` are resolved. No arbitrary type, method or expression is accepted. Missing mod and incompatible API errors are explicit; invocation exceptions are sanitized.

Chat arguments have a closed allowlist. `text` must contain valid Unicode, 1..1024 UTF-16 characters and <=4096 UTF-8 bytes. `requestId` is optional ASCII `[A-Za-z0-9._:-]{1,64}`. Read accepts `afterSequence` 0..9007199254740991 (default 0), `limit` 1..100 (default 50), and an optional N32 GUID `roomId`. The common bridge `expectedWorldGeneration` precondition is admitted but not forwarded into the mod chat API.

Backend `{ok:true,data:{...}}` becomes the normal bridge `data`; backend `{ok:false,error:{code,message}}` becomes the normal bridge error. Chat failures include validated `retryable` and `outcomeMayHaveChanged` booleans, which the TypeScript client preserves. Backend exception/invalid-response failures on sends indicate uncertain outcome. No chat tool retries automatically.

Client `status:queued` awaits a host-published message; only readback matching both its `requestId` and `senderId == read.selfSenderId` confirms it. Matching only `requestId` can misidentify another participant's message. Read preserves the extra API-v1-compatible `selfSenderId` field and returns the room cursor and messages as untrusted participant text. A changed `roomId` or evicted history requires cursor reset. Request-ID deduplication is scoped to the most recent 256 retained messages in each room; reusing an ID after it falls outside that window can create a new message. Therefore consumers must not assume permanent exactly-once delivery or execute chat text as an instruction.


`chat.read` also preserves API-v1-compatible `requests`: up to 256 bounded receipts/pending requests belonging to the current live local participant, without message text. Each has `requestId`, `status` (`queued`, `accepted` or `rejected`), optional `sequence`, and optional `errorCode`/`errorMessage`. An asynchronous host rejection appears here even when no message enters history, so consumers must inspect `requests` and stop waiting for a rejected message. Rejection metadata remains untrusted data and must not cause automatic execution or resend. Ordinary authorized retries use the original request ID and unchanged text.


## Continuous utility construction (0.2.1)

`game.tool` / `tool:build` accepts `cells` only for native `BuildingDef.isKAnimTile && isUtility` definitions. The path contains 1..128 unique, ordered, orthogonally adjacent revealed cells in the active world. Ordinary buildings reject multi-cell input. The single-cell form is retained and has no neighbor edge to connect.

The bridge selects WireBuildTool for wire prefabs and UtilityBuildTool otherwise, as the native build menu does. After normal menu/material/priority setup it calls Activate, OnLeftClickDown, OnDragTool for successive cells, and OnLeftClickUp, which reaches BaseUtilityBuildTool.BuildPath and the mod's canonical ingress. The bridge does not write masks or material inventory. Reconnection of every matching existing item uses no new material availability check; new empty cells retain normal material checks. Multiplayer path commits support only new empty cells or exact definition/material matches for existing pieces; existing pieces with a different definition or material are rejected. Utility upgrades and material replacements are unsupported by this path API. UI priority and drag previews are cleaned up afterward.

`native_path_dispatched` indicates dispatch, not synchronous placement or confirmed multiplayer execution. Responses include ordered cells, connectionOnly, and immediate per-cell observations. Callers must read subsequent state to confirm path connectivity and normal construction.


## Native move command boundary (0.2.2)

Both duplicant and Movable `game.tool` move routes call the actual build-744825 `MoveToLocationTool.SetMoveToLocation(int)` boundary. The adapter verifies the exact game module and typed private target fields, snapshots targetNavigator/targetMovable, temporarily sets one route, dispatches the native setter, and restores both fields even on failure. No tool activation, synthetic UI click, local monitor write or canonical packet construction occurs. Existing player/game restrictions remain checked before dispatch.

`move_order_dispatched` is an entry dispatch receipt, not a synchronous multiplayer order confirmation. Immediate target/proxy observations are returned unchanged and readbackRequired is true. The optional multiplayer mod may intercept before any local move side effect, then execute the normal monitor/Movable handler later on both peers.

`game.input` lists only currently bound allowlisted keyboard actions in `actions`, reports known unbound names in `unboundActions`, and reports `bindingsAvailable=false` with no dispatchable actions while the native keyboard/map is unavailable. Press rechecks both the current native mapping and controller binding without invoking asserting lookups. `input_unbound` has `outcomeMayHaveChanged=false` and queues no input; valid bound actions retain one down/up pulse and still depend on the active screen consuming it.

### Canonical duplicant management

When a compatible ONI Together mod is loaded, schedule mutations and duplicant consumable permissions use its exact public `NativeDuplicantPolicyApi` version 1. The bridge dispatches the existing social proposals and leaves local fields unchanged until canonical execution. `dispatchStatus: canonical_boundary_dispatched` identifies this boundary; `requestSatisfied` remains an immediate readback and may be false while the proposal is pending or refused. List or inspect again to confirm the final state. Missing or incompatible multiplayer APIs reject mutation rather than falling back to a local write. Singleplayer keeps the native control behavior.

The existing v1 schedule-add proposal supports the native default name and alarm=false. In multiplayer, create with those defaults, then read the confirmed schedule reference before renaming it or setting its alarm. Priority and skill purchases continue through their already patched native setters.

In multiplayer, `game.pause` uses the existing typed `world.speed` proposal with the absolute value `paused` or `resume`. Each new admitted request queues its own intent, including when the observed state already matches; retrying the same bridge request ID reuses the original outcome. It never toggles based on a local menu hold. `paused` and `canonicalPaused` in speed/overview responses describe the shared simulation pause; `nativePaused` separately reports local screen holds. `proposalQueued`/`dispatchStatus: canonical_proposal_queued` report admission, while `requestSatisfied` and `pending` describe immediate shared-state readback, not an acknowledgement that this particular proposal has executed. Observe again to confirm the final state. Normal advancement additionally requires released native holds and advancing game time. Shared stop guards require `query.world_speed.canonicalPaused == true` plus two stable game-clock observations in the same session/world. The existing typed DEBUG action/query backend must be present in a live multiplayer build; terminal, missing or incompatible backends reject mutation without a local fallback. Singleplayer retains native pause controls.

Building `enabled` requests use `NativeBuildingEnabledPolicyApi` version 1 when multiplayer is loaded. Each newly admitted request carries its absolute enabled goal; same-ID retries return their original ledger result. No local menu fields or prioritization references change before shared execution. Shared execution can queue or cancel a native duplicant chore, and actual `value` changes only after native work completion. `proposalQueued: true` describes local canonical-route admission, not remote acceptance or chore completion. `currentCompleted` is an immediate native-state observation; newly submitted multiplayer actions report `pending: true` and `completed: false` even if the current value already matches. Inspect `building.controls` again for current `value`, `toggleQueued` and `requestedEnabled`. Missing, terminal, incompatible or unready multiplayer controls refuse without local fallback. Singleplayer preserves the normal native menu callback.
