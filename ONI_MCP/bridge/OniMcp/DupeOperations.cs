using System;
using System.Linq;
using Klei.AI;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    /// <summary>Normal duplicant management, using the same control APIs as the management screens.</summary>
    public static partial class DupeOperations
    {
        public static JObject Capabilities() => new JObject
        {
            ["methods"] = new JArray("dupe.inspect", "dupe.priorities", "dupe.schedule", "dupe.skills", "dupe.consumables"),
            ["operations"] = JObject.Parse(@"{
              'dupe.inspect': {
                'description':'Read native vitals, attributes, traits, current chore, priorities, schedule, skills and consumable permissions.',
                'parameters':{'objectRef':'required string from state.objects(kind=duplicant); living, revealed, active-world duplicant'}
              },
              'dupe.priorities': {
                'description':'Read or set personal chore priority without overriding trait restrictions.',
                'parameters':{'objectRef':'required duplicant reference','action':'list | set, default list','choreGroupId':'set only: required group id returned by list','priority':'set only: required integer 0..5'},
                'scale':{'0':'disallowed','1':'very low','2':'low','3':'standard','4':'high','5':'very high'}
              },
              'dupe.schedule': {
                'description':'Read and edit colony schedules. Changes affect every assigned duplicant. Schedule handles survive renames and list reordering; they expire after deletion or loading another game.',
                'parameters':{
                  'action':'list | inspect | assign | setBlock | create | duplicate | delete | rename | alarm | rotate | shift; default list',
                  'scheduleRef':'required for every action except list/create; get from list or create',
                  'objectRef':'assign only: required living duplicant reference',
                  'blockIndex':'setBlock only: required zero-based integer in the schedule totalBlocks range',
                  'groupId':'setBlock only: required id from the groups returned by list',
                  'name':'rename: required; create: optional; nonempty string of at most 64 characters',
                  'alarm':'create only: optional boolean, default false',
                  'enabled':'alarm action only: required boolean',
                  'timetableIndex':'rotate/shift only: zero-based row index, default 0; each row is 24 blocks',
                  'direction':'rotate: required left | right, moves by one hour; shift: required up | down, moves row by one',
                  'offset':'list only: integer 0..100000, default 0',
                  'limit':'list only: integer 1..64, default 16 schedules',
                  'blockOffset':'all actions: integer 0..100000, default 0, paginates returned blocks',
                  'blockLimit':'all actions: integer 1..240, default 96, maximum returned blocks per schedule'
                },
                'constraints':['create/duplicate limited to 128 schedules','delete retains at least one schedule and moves affected duplicants to the first remaining schedule','assign changes one duplicant; schedule edits change the shared schedule','timetable row creation/removal is not implemented','multiplayer creation uses the native default name and alarm=false; inspect the confirmed new schedule before rename or alarm edits','multiplayer mutations report canonical_boundary_dispatched; requestSatisfied is immediate observed state, not an execution acknowledgement']
              },
              'dupe.skills': {
                'description':'Read available skills or buy one using native points, prerequisites, model and DLC checks. Read nativeCanBuy and morale risk before buying.',
                'parameters':{'objectRef':'required duplicant reference','action':'list | buy, default list','skillId':'buy only: required skillId from list, max 256 characters','allowMoraleRisk':'buy only: optional boolean, default false; true accepts the native StressWarning','offset':'list only: integer 0..2147483647, default 0','limit':'list only: integer 1..100, default 50'},
                'semantics':'Already-mastered purchases return idempotent readback. No experience, granted-skill or point overrides.'
              },
              'dupe.consumables': {
                'description':'Read or set permissions for displayed, revealed native foods, medicines and compatible bionic consumables.',
                'parameters':{'objectRef':'required duplicant reference','action':'list | set, default list','consumableId':'set only: required exact consumableId from list, max 256 characters','permitted':'set only: required boolean','offset':'list only: integer 0..2147483647, default 0','limit':'list only: integer 1..100, default 50'},
                'semantics':'Only catalogued, discovered and model-compatible items are accepted; native dietary restrictions remain enforced.'
              }
            }"),
            ["priorities"] = "List or set one user-prioritizable choreGroupId, priority 0..5; trait-disabled chores remain unavailable.",
            ["scheduleActions"] = new JArray("list", "inspect", "assign", "setBlock", "create", "duplicate", "delete", "rename", "alarm", "rotate", "shift"),
            ["skillActions"] = new JArray("list", "buy"),
            ["consumableActions"] = new JArray("list", "set"),
            ["semantics"] = "Use state.objects(kind=duplicant) for objectRef. List schedules for a session-scoped scheduleRef. Configure native preferences; work and simulation still obey normal rules.",
            ["limitations"] = new JArray("Only living, revealed duplicants in the active world can be targeted.", "Skills retain native points, prerequisites and model checks; morale risk requires explicit allowMoraleRisk.", "Stored or off-world duplicants and adding/removing timetable rows require UI management.")
        };

        public static JObject Execute(string method, JObject args)
        {
            BridgeRuntime.RequireWorld();
            args = args ?? new JObject();
            if (method == "dupe.schedule") return ScheduleOperation(args);
            GameObject target = ResolveDupe(args);
            JObject result;
            switch (method)
            {
                case "dupe.inspect": result = Inspect(target); break;
                case "dupe.priorities": result = Priorities(target, args); break;
                case "dupe.skills": result = Skills(target, args); break;
                case "dupe.consumables": result = Consumables(target, args); break;
                default: throw new BridgeException("unknown_method", "Unsupported duplicant operation: " + method);
            }
            result["objectRef"] = args["objectRef"];
            return result;
        }

        private static GameObject ResolveDupe(JObject args)
        {
            GameObject target = GameOperations.ResolveObject(args);
            MinionIdentity identity = target.GetComponent<MinionIdentity>();
            if (identity == null || !Components.LiveMinionIdentities.Items.Contains(identity))
                throw new BridgeException("unsupported_target", "objectRef must identify a living duplicant.");
            return target;
        }

        private static JObject Inspect(GameObject target)
        {
            MinionIdentity identity = target.GetComponent<MinionIdentity>();
            Modifiers modifiers = target.GetComponent<Modifiers>();
            Traits traits = target.GetComponent<Traits>();
            Chore current = target.GetComponent<ChoreDriver>()?.GetCurrentChore();
            var vitals = new JArray();
            if (modifiers?.amounts != null)
                foreach (AmountInstance amount in modifiers.amounts.ModifierList.Where(a => !a.hide && a.amount.showInUI).Take(128))
                    vitals.Add(new JObject { ["id"] = amount.amount.Id, ["name"] = amount.amount.Name, ["value"] = Stat(amount.value),
                        ["min"] = Stat(amount.GetMin()), ["max"] = Stat(amount.GetMax()), ["deltaPerSecond"] = Stat(amount.GetDelta()),
                        // Amount constructors do not require a displayer even when showInUI is true.
                        ["units"] = amount.amount.units.ToString(), ["displayValueAvailable"] = amount.amount.displayer != null,
                        ["displayValue"] = amount.amount.displayer == null ? null : amount.GetValueString() });
            var attributes = new JArray();
            if (modifiers?.attributes != null)
                foreach (AttributeInstance attribute in modifiers.attributes.AttributeTable.Where(a => !a.hide).Take(256))
                    attributes.Add(new JObject { ["id"] = attribute.Id, ["name"] = attribute.Name, ["baseValue"] = Stat(attribute.GetBaseValue()),
                        // The native named Attribute constructor can also leave formatter unset.
                        ["value"] = Stat(attribute.GetTotalValue()), ["displayValueAvailable"] = attribute.Attribute.formatter != null,
                        ["displayValue"] = attribute.Attribute.formatter == null ? null : attribute.GetFormattedValue() });
            Schedulable schedulable = target.GetComponent<Schedulable>();
            Schedule schedule = schedulable == null ? null : ScheduleManager.Instance?.GetSchedule(schedulable);
            return new JObject
            {
                ["name"] = identity.GetProperName(), ["model"] = identity.model.Name,
                ["vitals"] = vitals, ["attributes"] = attributes,
                ["traits"] = new JArray(traits?.TraitList.Take(128).Select(t => new JObject { ["id"] = t.Id, ["name"] = t.GetName(), ["description"] = t.GetTooltip() }) ?? Enumerable.Empty<JObject>()),
                ["currentChore"] = current == null ? null : new JObject { ["id"] = current.choreType?.Id, ["name"] = current.choreType?.Name, ["reportName"] = current.GetReportName() },
                ["priorities"] = Priorities(target, new JObject()),
                ["schedule"] = schedule == null ? null : DescribeSchedule(schedule, 0, 96),
                ["skills"] = Skills(target, new JObject { ["limit"] = 100 }),
                ["consumables"] = Consumables(target, new JObject { ["limit"] = 100 }),
                ["coverage"] = "Read-only native state. Paginated skill, consumable and schedule details are available through their respective methods."
            };
        }

        private static JObject Priorities(GameObject target, JObject args)
        {
            ChoreConsumer consumer = target.GetComponent<ChoreConsumer>();
            if (consumer == null) throw new BridgeException("unavailable", "Duplicant has no native chore priority manager.");
            string action = args["action"] == null ? "list" : RequireText(args, "action");
            ChoreGroup changed = null;
            int requested = -1;
            if (action == "set")
            {
                string groupId = RequireText(args, "choreGroupId");
                changed = Db.Get().ChoreGroups.resources.FirstOrDefault(g => g.Id == groupId && g.userPrioritizable);
                if (changed == null) throw new BridgeException("invalid_chore_group", "choreGroupId must be an advertised user-prioritizable group.");
                if (consumer.IsChoreGroupDisabled(changed)) throw new BridgeException("chore_disabled_by_trait", "This duplicant's traits prevent this chore group.");
                requested = ReadInt(args, "priority", -1, ChoreConsumer.MIN_PERSONAL_PRIORITY, ChoreConsumer.MAX_PERSONAL_PRIORITY);
                consumer.SetPersonalPriority(changed, requested);
            }
            else if (action != "list") throw new BridgeException("invalid_argument", "Priority action must be list or set.");
            JObject result = new JObject
            {
                ["groups"] = new JArray(Db.Get().ChoreGroups.resources.Where(g => g.userPrioritizable).Select(g => new JObject
                {
                    ["id"] = g.Id, ["name"] = g.Name, ["priority"] = consumer.GetPersonalPriority(g), ["disabledByTrait"] = consumer.IsChoreGroupDisabled(g),
                    ["associatedSkillLevel"] = consumer.GetAssociatedSkillLevel(g)
                })),
                ["scale"] = new JObject { ["0"] = "disallowed", ["1"] = "very low", ["2"] = "low", ["3"] = "standard", ["4"] = "high", ["5"] = "very high" }
            };
            if (changed != null)
            {
                result["choreGroupId"] = changed.Id;
                result["requestedPriority"] = requested;
                result["priority"] = consumer.GetPersonalPriority(changed);
                result["requestSatisfied"] = consumer.GetPersonalPriority(changed) == requested;
            }
            return result;
        }

        private static JToken Stat(float value) => float.IsNaN(value) || float.IsInfinity(value) ? JValue.CreateNull() : new JValue(value);

        private static string RequireText(JObject args, string name, int max = 256)
        {
            JToken token = args[name];
            if (token?.Type != JTokenType.String || string.IsNullOrWhiteSpace(token.Value<string>()) || token.Value<string>().Length > max)
                throw new BridgeException("invalid_argument", name + " must be a nonempty string of at most " + max + " characters.");
            return token.Value<string>();
        }

        private static bool ReadBool(JObject args, string name, bool fallback = false)
        {
            JToken token = args[name];
            if (token == null) return fallback;
            if (token.Type != JTokenType.Boolean) throw new BridgeException("invalid_argument", name + " must be boolean.");
            return token.Value<bool>();
        }

        private static int ReadInt(JObject args, string name, int fallback, int min, int max)
        {
            JToken token = args[name];
            if (token == null && fallback >= min && fallback <= max) return fallback;
            if (token?.Type != JTokenType.Integer || !long.TryParse(token.ToString(), out long value) || value < min || value > max)
                throw new BridgeException("invalid_argument", name + " must be an integer between " + min + " and " + max + ".");
            return (int)value;
        }
    }
}
