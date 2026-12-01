using Newtonsoft.Json.Linq;

namespace OniAgentMcp
{
    public static partial class GameOperations
    {
        public static JObject Capabilities()
        {
            return new JObject
            {
                ["requiresLoadedWorld"] = "All methods except game.input require a loaded colony.",
                ["coordinateConvention"] = "Global grid cells: x increases right, y increases up, origin bottom-left. cell = x + y * grid.width; state.overview reports world offsets.",
                ["referenceLifetime"] = "objectRef values are scoped to session and world load generation, issued for observed objects, and expire after destruction or 8192 subsequently issued distinct references. Request state.objects again after loading a save.",
                ["methods"] = new JArray
                {
                    Method("state.overview", true, "Read time, pause/speed, active world, discovered worlds, camera, selection, duplicant count and research queue.", new JObject()),
                    Method("state.cells", true, "Read a bounded rectangular grid region in row-major order. Unrevealed cells expose no element or object state.", new JObject {
                        ["x"] = "optional integer; default active-world left edge", ["y"] = "optional integer; default active-world bottom edge",
                        ["width"] = "integer 1..64; default 16", ["height"] = "integer 1..64; default 16", ["offset"] = "integer 0..width*height; default 0",
                        ["limit"] = "integer 1..512; default 256" }),
                    Method("state.objects", true, "List active, revealed selectable objects in the current world; pause for consistent multi-page reads.", new JObject {
                        ["kind"] = "all|duplicant|building|pickupable|critter; default all", ["filter"] = "optional name substring",
                        ["offset"] = "integer >=0; default 0", ["limit"] = "integer 1..500; default 100" }),
                    Method("state.inspect", true, "Read one observed object's native identity, element, priority, order state, component names, tags and paged storage.", new JObject {
                        ["objectRef"] = "required scoped reference from state.objects or state.cells", ["offset"] = "storage offset >=0; default 0", ["limit"] = "storage limit 1..100; default 50" }),
                    Method("state.buildings", true, "Discover building IDs, rotations, research/placement requirements, materials and current eligibility.", new JObject {
                        ["search"] = "optional name/id substring", ["offset"] = "integer >=0; default 0", ["limit"] = "integer 1..1000; default 50",
                        ["includeMaterials"] = "boolean; default true" }),
                    Method("game.pause", false, "Set absolute shared pause/resume in multiplayer; canonicalPaused, nativePaused, pending and requestSatisfied distinguish queued proposals from confirmed state. Singleplayer retains normal pause control.", new JObject { ["paused"] = "required boolean" }),
                    Method("game.speed", false, "Select normal, fast or fastest gameplay speed; preserves pause state.", new JObject { ["speed"] = "required integer 1|2|3" }),
                    Method("game.camera", false, "Pan within the active world's camera bounds using native movement, including unrevealed cells.", new JObject {
                        ["cell"] = "integer cell index OR provide x and y", ["x"] = "integer global-grid x", ["y"] = "integer global-grid y",
                        ["zoom"] = "optional finite number within the game's current normal min/max zoom limits; smaller means closer. Omit to preserve the native target zoom. Response includes zoomBounds." }),
                    Method("game.select", false, "Select an observed object and open its normal game side screen, or clear selection.", new JObject {
                        ["objectRef"] = "required unless clear=true", ["clear"] = "boolean; default false", ["focus"] = "boolean; default true" }),
                    Method("game.starmap", false, "Read or control the open Spaced Out star map. Status returns native selection, zoom and paged revealedHexes with discoverable axial coordinates; focus also selects the target hex.", new JObject {
                        ["action"] = "status|zoom|focus; default status (read-only)",
                        ["offset"] = "status only: revealed-hex offset >=0; default 0; sorted by r then q",
                        ["limit"] = "status only: revealed-hex page size 1..500; default 500; each hex includes at most 16 visible entity names/layers",
                        ["zoom"] = "zoom only: required finite native scale 50..150; immediately zooms around viewport center and cancels pending focus movement",
                        ["r"] = "focus only: required integer axial r coordinate of a revealed/partially revealed hex",
                        ["q"] = "focus only: required integer axial q coordinate; focus requires Default mode, immediately centers at zoom 150 and selects this hex" }),
                    Method("game.tool", false, "Dispatch native normal-game tool callbacks. The result reports dispatch and immediate marker observations; duplicants must perform queued work.", new JObject {
                        ["tool"] = new JArray(toolNames), ["cell"] = "grid/attack/capture tools: one cell index OR x/y OR cells array; ordinary build, move and place accept one position; utility build also accepts a continuous cells path",
                        ["x"] = "integer global-grid x", ["y"] = "integer global-grid y", ["cells"] = "array of 1..256 cell indices; all must be revealed in active world; utility build is limited to 1..128 unique orthogonally adjacent cells in path order",
                        ["priority"] = "integer 1..9; default 5", ["filters"] = "optional nonempty string array; see filtersByTool",
                        ["harvest"] = "harvest tool only: boolean; true=harvest when ready, false=disable harvesting; default true",
                        ["mark"] = "attack/capture tools only: boolean; true=mark for work, false=remove native marks; default true",
                        ["buildingId"] = "build tool only: required ID from state.buildings", ["materials"] = "build tool only: required material IDs array in recipe ingredient order",
                        ["orientation"] = "build tool only: optional allowed rotation from state.buildings",
                        ["objectRef"] = "move tool only: required duplicant or native Movable reference; target is cell or x/y",
                        ["sourceRef"] = "copy_settings tool only: required compatible source reference",
                        ["targetRefs"] = "copy_settings tool only: required array of 1..100 compatible target references; all validated before applying",
                        ["fromCell"] = "disconnect tool only: required integer start cell index",
                        ["toCell"] = "disconnect tool only: required integer end cell index; must be orthogonally adjacent to fromCell" }),
                    Method("game.research", false, "Read or replace/clear the native research queue. Setting a target queues its incomplete prerequisites; it does not grant research points.", new JObject {
                        ["action"] = "list|set|clear; default list", ["technologyId"] = "required for set; ID from list",
                        ["offset"] = "list only: integer >=0; default 0", ["limit"] = "list only: integer 1..250; default 100" }),
                    Method("game.input", false, "Discover and pulse allowlisted native ONI actions with current keyboard bindings. Unbound actions are rejected before queuing; press/release events execute during the game's input update. Read UI/game state afterward.", new JObject {
                        ["operation"] = "list to discover currently bound actions and unavailable/unbound status", ["action"] = "case-sensitive native action name from operation=list actions" })
                },
                ["filtersByTool"] = new JObject {
                    ["dig"] = new JArray("TILES", "NATURALBACKWALL", "UPROOTPLANTS"),
                    ["deconstruct"] = new JArray("ALL", "WIRES", "LIQUIDPIPES", "GASPIPES", "SOLIDCONDUITS", "BUILDINGS", "LOGIC", "BACKWALL"),
                    ["cancel"] = new JArray("ALL", "WIRES", "LIQUIDPIPES", "GASPIPES", "SOLIDCONDUITS", "BUILDINGS", "LOGIC", "BACKWALL", "CLEANANDCLEAR", "DIGPLACER"),
                    ["priority"] = new JArray("ALL", "CONSTRUCTION", "DIG", "CLEAN", "OPERATE"),
                    ["empty_pipe"] = new JArray("ALL", "LIQUIDPIPES", "GASPIPES", "SOLIDCONDUITS"),
                    ["disconnect"] = new JArray("ALL", "WIRES", "LIQUIDPIPES", "GASPIPES", "SOLIDCONDUITS", "BUILDINGS", "LOGIC") },
                ["limitations"] = new JArray(
                    "Map tools require the active revealed world; Place instead follows the active world's native placement rules. Sandbox and instant-build must be disabled. Game rules can reject inapplicable cells.",
                    "Filters default to the native tool defaults for every call; current UI priority/filter selection is restored afterward.",
                    "Tool batches are bounded and not transactional. allDispatched=false includes attempted cells and partial errors; inspect state before any retry.",
                    "Attack/capture invoke native faction and capturability checks and return immediate per-target marks. Duplicants still need suitable skills and access to perform the work.",
                    "Move queues normal walking or hauling work. Duplicant destinations must be reachable; native hauling can be queued when unreachable. Existing hauling orders need cancellation before retargeting.",
                    "Copy settings applies only native-compatible prefab/copy groups. copyEventDispatched=true means the native copy event ran, not that every component changed. Batch failures report partial outcomes.",
                    "Utility build uses native WireBuildTool/UtilityBuildTool drag callbacks and the multiplayer canonical BuildPath entry. A matching existing path can be redrawn to reconnect without new inventory. New empty cells use normal material and construction rules. The multiplayer path supports matching existing items only; existing items with another definition or material are rejected, so utility upgrades/replacements are unsupported. A single-cell order has no path edge to connect. native_path_dispatched requires state readback, especially in multiplayer.",
                    "Move dispatches through the native MoveToLocationTool command boundary for optional multiplayer capture; it restores tool target fields and leaves UI activation unchanged. move_order_dispatched requires readback of the recorded target/proxy and eventual position.",
                    "Disconnect supports exactly one adjacent cell pair and the selected native filters; ALL affects each overlapping supported network. Network rebuild follows native updates.",
                    "Place completes only an already active native PlaceTool workflow, such as choosing a rover/lander deployment cell. It uses native world/foundation/sky validation; unlike dig/build it can place on a newly visited unrevealed surface when the game allows it. Deployment still requires normal simulation and crew work.",
                    "Star-map controls require the star-map screen to be open. Focus is blocked during destination selection because native focus also selects its target. Zoom cancels pending focus animation. Hidden star-map entity contents are never returned.",
                    "Building orders use native BuildTool and return to selection afterwards. Default facade only; special drag/conduit connection choices require normal UI controls.",
                    "state.objects enumerates selectable active objects; stored/inactive objects appear only in their storage inspection.",
                    "The semantic methods do not cover every expansion and mod-specific control. Use live ui.snapshot/ui.action and named game.input actions for additional screens; actual controls determine support.")
            };
        }

        private static JObject Method(string name, bool readOnly, string description, JObject args)
            => new JObject { ["name"] = name, ["readOnly"] = readOnly, ["description"] = description, ["args"] = args };
    }
}
