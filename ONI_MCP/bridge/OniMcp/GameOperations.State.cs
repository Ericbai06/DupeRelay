using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class GameOperations
    {
        private static JObject Overview()
        {
            var world = ClusterManager.Instance.activeWorld;
            var worlds = new JArray();
            foreach (WorldContainer item in ClusterManager.Instance.WorldContainers.Where(w => w != null && w.IsDiscovered).Take(64))
                worlds.Add(new JObject { ["id"] = item.id, ["name"] = item.worldName, ["width"] = item.Width, ["height"] = item.Height,
                    ["offsetX"] = item.WorldOffset.x, ["offsetY"] = item.WorldOffset.y, ["active"] = item == world });
            JObject result = SpeedState();
            result["sessionId"] = BridgeRuntime.SessionId;
            result["worldGeneration"] = BridgeRuntime.WorldGeneration;
            result["activeWorldId"] = world.id;
            result["cycle"] = GameClock.Instance.GetCycle();
            result["simulationSeconds"] = GameClock.Instance.GetTime();
            result["livingDuplicants"] = Components.LiveMinionIdentities.Count;
            result["grid"] = new JObject { ["width"] = Grid.WidthInCells, ["height"] = Grid.HeightInCells,
                ["coordinates"] = "Global grid, origin bottom-left, +x right, +y up. cell = x + y * grid.width. World offsets are included above." };
            result["worlds"] = worlds;
            result["selected"] = SelectTool.Instance?.selected == null ? null : Describe(SelectTool.Instance.selected.gameObject);
            if (CameraController.Instance != null)
            {
                var camera = CameraController.Instance;
                result["camera"] = new JObject { ["x"] = camera.transform.position.x, ["y"] = camera.transform.position.y, ["zoom"] = camera.OrthographicSize };
            }
            result["research"] = ResearchState();
            return result;
        }

        private static JObject Cells(JObject args)
        {
            int x = Int(args, "x", ClusterManager.Instance.activeWorld.WorldOffset.x, 0, Grid.WidthInCells - 1);
            int y = Int(args, "y", ClusterManager.Instance.activeWorld.WorldOffset.y, 0, Grid.HeightInCells - 1);
            int width = Int(args, "width", 16, 1, 64);
            int height = Int(args, "height", 16, 1, 64);
            if (x + width > Grid.WidthInCells || y + height > Grid.HeightInCells) throw new BridgeException("invalid_argument", "Region extends beyond grid bounds.");
            int count = width * height;
            int offset = Int(args, "offset", 0, 0, count);
            int limit = Int(args, "limit", 256, 1, 512);
            int end = Math.Min(offset + limit, count);
            var cells = new JArray();
            for (int i = offset; i < end; i++)
            {
                int cell = Grid.XYToCell(x + i % width, y + i / width);
                cells.Add(DescribeCell(cell));
            }
            return new JObject { ["x"] = x, ["y"] = y, ["width"] = width, ["height"] = height,
                ["offset"] = offset, ["nextOffset"] = end < count ? (JToken)end : JValue.CreateNull(), ["total"] = count,
                ["cells"] = cells, ["temperatureUnit"] = "kelvin", ["massUnit"] = "kg" };
        }

        private static JObject DescribeCell(int cell)
        {
            bool active = Grid.WorldIdx[cell] == ClusterManager.Instance.activeWorldId;
            bool revealed = active && Grid.IsVisible(cell);
            var result = new JObject { ["cell"] = cell, ["x"] = Grid.CellToXY(cell).x, ["y"] = Grid.CellToXY(cell).y,
                ["activeWorld"] = active, ["revealed"] = revealed };
            if (!revealed) return result;
            result["element"] = Grid.Element[cell]?.id.ToString();
            result["massKg"] = Grid.Mass[cell];
            result["temperatureK"] = Grid.Temperature[cell];
            result["solid"] = Grid.Solid[cell];
            result["foundation"] = Grid.Foundation[cell];
            result["diseaseIndex"] = Grid.DiseaseIdx[cell];
            result["diseaseCount"] = Grid.DiseaseCount[cell];
            result["digOrdered"] = Grid.Objects[cell, (int)ObjectLayer.DigPlacer] != null;
            var objects = new JArray();
            for (int layer = 0; layer < (int)ObjectLayer.NumLayers; layer++)
            {
                GameObject obj = Grid.Objects[cell, layer];
                if (obj == null || !obj.activeInHierarchy) continue;
                objects.Add(new JObject { ["layer"] = ((ObjectLayer)layer).ToString(), ["objectRef"] = Reference(obj),
                    ["name"] = obj.GetComponent<KSelectable>()?.GetName() ?? obj.name });
            }
            result["objects"] = objects;
            return result;
        }

        private static JObject Objects(JObject args)
        {
            int offset = Int(args, "offset", 0, 0, 1000000);
            int limit = Int(args, "limit", 100, 1, 500);
            string filter = args["filter"] == null ? "" : RequiredString(args, "filter");
            string kind = args["kind"] == null ? "all" : RequiredString(args, "kind");
            if (!new[] { "all", "duplicant", "building", "pickupable", "critter" }.Contains(kind))
                throw new BridgeException("invalid_argument", "kind must be all, duplicant, building, pickupable, or critter.");
            var found = UnityEngine.Object.FindObjectsByType<KSelectable>(FindObjectsSortMode.None).Where(selectable =>
            {
                if (selectable == null || !selectable.gameObject.activeInHierarchy) return false;
                GameObject obj = selectable.gameObject;
                int cell = Grid.PosToCell(obj);
                if (!Grid.IsValidCell(cell) || Grid.WorldIdx[cell] != ClusterManager.Instance.activeWorldId || !Grid.IsVisible(cell)) return false;
                if (filter.Length > 0 && (selectable.GetName() ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0 && obj.name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) return false;
                if (kind == "duplicant") return obj.GetComponent<MinionIdentity>() != null;
                if (kind == "building") return obj.GetComponent<Building>() != null;
                if (kind == "pickupable") return obj.GetComponent<Pickupable>() != null;
                if (kind == "critter") return obj.GetComponent<KPrefabID>()?.HasTag(GameTags.Creature) ?? false;
                return true;
            }).OrderBy(o => o.gameObject.GetInstanceID()).ToArray();
            var items = new JArray(found.Skip(offset).Take(limit).Select(o => Describe(o.gameObject)));
            int next = offset + items.Count;
            return new JObject { ["objects"] = items, ["total"] = found.Length, ["offset"] = offset,
                ["nextOffset"] = next < found.Length ? (JToken)next : JValue.CreateNull(),
                ["consistency"] = "Live enumeration; pause the game when paging a changing colony. References are scoped to this game session and load generation." };
        }

        private static JObject Describe(GameObject obj)
        {
            int cell = Grid.PosToCell(obj);
            KPrefabID prefab = obj.GetComponent<KPrefabID>();
            var result = new JObject { ["objectRef"] = Reference(obj), ["name"] = obj.GetComponent<KSelectable>()?.GetName() ?? obj.name,
                ["prefabId"] = prefab?.PrefabTag.ToString(), ["cell"] = cell,
                ["x"] = obj.transform.position.x, ["y"] = obj.transform.position.y,
                ["selectable"] = obj.GetComponent<KSelectable>()?.IsSelectable ?? false,
                ["constructionOrdered"] = obj.GetComponent<Constructable>() != null };
            if (Grid.IsValidCell(cell)) result["worldId"] = Grid.WorldIdx[cell];
            var primary = obj.GetComponent<PrimaryElement>();
            if (primary != null) result["element"] = new JObject { ["id"] = primary.ElementID.ToString(), ["massKg"] = primary.Mass,
                ["temperatureK"] = primary.Temperature, ["diseaseCount"] = primary.DiseaseCount };
            Prioritizable priority = obj.GetComponent<Prioritizable>();
            if (priority != null)
            {
                PrioritySetting setting = priority.GetMasterPriority();
                result["priority"] = new JObject { ["class"] = setting.priority_class.ToString(), ["value"] = setting.priority_value };
            }
            Deconstructable deconstruct = obj.GetComponent<Deconstructable>();
            if (deconstruct != null) result["deconstructionOrdered"] = deconstruct.IsMarkedForDeconstruction();
            return result;
        }

        private static JObject Inspect(JObject args)
        {
            GameObject obj = Resolve(args);
            JObject result = Describe(obj);
            result["components"] = new JArray(obj.GetComponents<Component>().Where(c => c != null).Select(c => c.GetType().Name).Distinct().Take(128));
            KPrefabID prefab = obj.GetComponent<KPrefabID>();
            if (prefab != null) result["tags"] = new JArray(prefab.Tags.Select(t => t.ToString()).OrderBy(t => t).Take(128));
            Storage storage = obj.GetComponent<Storage>();
            if (storage != null)
            {
                int offset = Int(args, "offset", 0, 0, 1000000);
                int limit = Int(args, "limit", 50, 1, 100);
                GameObject[] items = storage.items.Where(item => item != null).ToArray();
                result["storage"] = new JObject { ["capacityKg"] = storage.capacityKg, ["total"] = items.Length,
                    ["offset"] = offset, ["nextOffset"] = offset + limit < items.Length ? (JToken)(offset + limit) : JValue.CreateNull(),
                    ["items"] = new JArray(items.Skip(offset).Take(limit).Select(Describe)) };
            }
            return result;
        }

        private static JObject ResearchState()
        {
            Research research = Research.Instance;
            if (research == null) return new JObject { ["available"] = false };
            TechInstance active = research.GetActiveResearch();
            return new JObject { ["available"] = true, ["active"] = active?.tech.Id,
                ["queue"] = new JArray(research.GetResearchQueue().Take(256).Select(t => t.tech.Id)) };
        }

        private static JObject ResearchOperation(JObject args)
        {
            Research research = Research.Instance;
            if (research == null) throw new BridgeException("unavailable", "Research is unavailable.");
            string action = args["action"] == null ? "list" : RequiredString(args, "action");
            if (action == "list")
            {
                int offset = Int(args, "offset", 0, 0, 10000);
                int limit = Int(args, "limit", 100, 1, 250);
                var techs = Db.Get().Techs.resources.Where(t => t.FoundNode).OrderBy(t => t.tier).ThenBy(t => t.Id).ToArray();
                var result = ResearchState();
                result["total"] = techs.Length;
                result["offset"] = offset;
                result["nextOffset"] = offset + limit < techs.Length ? (JToken)(offset + limit) : JValue.CreateNull();
                result["technologies"] = new JArray(techs.Skip(offset).Take(limit).Select(t => new JObject { ["id"] = t.Id, ["name"] = t.Name,
                    ["complete"] = research.Get(t)?.IsComplete() ?? false, ["progress"] = research.Get(t)?.GetTotalPercentageComplete() ?? 0f,
                    ["requires"] = new JArray(t.requiredTech.Select(r => r.Id)), ["unlocks"] = new JArray(t.unlockedItemIDs) }));
                return result;
            }
            if (action == "clear") research.SetActiveResearch(null, true);
            else if (action == "set")
            {
                string id = RequiredString(args, "technologyId");
                Tech tech = Db.Get().Techs.TryGet(id);
                if (tech == null || !tech.FoundNode) throw new BridgeException("unknown_technology", "Technology is not in the active research tree: " + id);
                if (!(research.Get(tech)?.IsComplete() ?? false)) research.SetActiveResearch(tech, true);
            }
            else throw new BridgeException("invalid_argument", "Research action must be list, set, or clear.");
            var state = ResearchState();
            state["result"] = "Native research queue updated; research work and prerequisites are handled by the game.";
            return state;
        }
    }
}
