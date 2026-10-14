using Mono.Cecil;
using Mono.Cecil.Cil;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

if (args.Length == 1 && args[0] == "--self-test")
{
    InventoryTests.Run();
    return;
}
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: DeterminismInventory OUTPUT.json ASSEMBLY.dll [ASSEMBLY.dll ...]");
    Environment.ExitCode = 2;
    return;
}
var assemblies = args.Skip(1).Select(path => AssemblyDefinition.ReadAssembly(path)).ToArray();
try
{
    var result = Inventory.Scan(assemblies);
    var report = new {
        schema = 1,
        inputs = args.Skip(1).Select(path => new { path = Path.GetFullPath(path), sha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant() }),
        analysis = "Static conservative inventory; findings are review candidates, not proven divergences or proof of determinism.",
        limitations = new[] {
            "Only explicitly supplied assemblies are traversed. External/native calls are reported as boundaries.",
            "Virtual/interface dispatch conservatively includes same-signature methods on loaded related types; runtime receiver identity is unknown.",
            "Delegate function pointers are treated as reachable; dynamic reflection, generated methods and event registration outside the root graph can be missed.",
            "State machine roots use type/base name heuristics; pass all game assemblies and inspect roots before accepting coverage.",
            "Render shared-field writes use direct field read overlap with simulation; aliasing, array element writes and native memory are not modeled.",
            "Transform/property setters are candidates; this analysis cannot establish their simulation visibility.",
            "Existing Harmony patches are not applied to original game IL; patched findings require manual disposition."
        },
        result.roots, result.reachable, result.findings, result.boundaries
    };
    File.WriteAllText(args[0], JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }) + "\n");
    Console.WriteLine($"{result.roots.Length} roots, {result.findings.Length} findings, {result.boundaries.Length} boundaries -> {Path.GetFullPath(args[0])}");
}
finally { foreach (var assembly in assemblies) assembly.Dispose(); }

record Finding(string domain, string category, string method, string ilOffset, string operand, string[] callPath);
record Boundary(string domain, string method, string ilOffset, string target, string reason);
record ScanResult(string[] roots, object reachable, Finding[] findings, Boundary[] boundaries);

static class Inventory
{
    static string Key(MethodReference m) => $"{m.DeclaringType.GetElementType().FullName}::{m.GetElementMethod().Name}({string.Join(",", m.GetElementMethod().Parameters.Select(p => p.ParameterType.FullName))})";
    static string FieldKey(FieldReference f) => $"{f.DeclaringType.GetElementType().FullName}::{f.Name}";
    static bool SimRoot(MethodDefinition m, Func<TypeDefinition, string[]> hierarchy) => Regex.IsMatch(m.Name, @"^Sim(EveryTick|\d+ms)$") ||
        ((m.Name is "Update" or "Tick" or "SimUpdate" or "UpdateState") && hierarchy(m.DeclaringType).Any(t => t.Contains("StateMachine", StringComparison.Ordinal)));
    static bool RenderRoot(MethodDefinition m) => m.Name == "LateUpdate" || m.Name.StartsWith("RENDER_", StringComparison.Ordinal);
    static string? Hazard(MethodReference m)
    {
        string type = m.DeclaringType.GetElementType().FullName;
        if (type == "UnityEngine.Time" && m.Name.StartsWith("get_", StringComparison.Ordinal)) return "unity-time";
        if (type == "UnityEngine.Random") return "unity-random";
        if (m.Name == "GetInstanceID" && type.StartsWith("UnityEngine.", StringComparison.Ordinal)) return "instance-id";
        if ((type.StartsWith("System.Collections.Generic.HashSet`", StringComparison.Ordinal) ||
             type.StartsWith("System.Collections.Generic.Dictionary`", StringComparison.Ordinal) ||
             type == "System.Collections.Hashtable") && m.Name is "GetEnumerator" or "get_Keys" or "get_Values") return "unordered-enumeration";
        return null;
    }
    public static ScanResult Scan(IEnumerable<AssemblyDefinition> assemblies)
    {
        var types = assemblies.SelectMany(a => a.MainModule.GetTypes()).ToArray();
        var typeIndex = types.GroupBy(t => t.FullName).ToDictionary(g => g.Key, g => g.First());
        var ancestryCache = new Dictionary<TypeDefinition, string[]>();
        string[] Hierarchy(TypeDefinition type)
        {
            if (ancestryCache!.TryGetValue(type, out var cached)) return cached;
            var seen = new HashSet<string>();
            TypeDefinition? current = type;
            while (current != null && seen.Add(current.FullName))
            {
                var baseName = current.BaseType?.GetElementType().FullName;
                if (baseName == null) break;
                if (!typeIndex!.TryGetValue(baseName, out current)) { seen.Add(baseName); break; }
            }
            return ancestryCache[type] = seen.ToArray();
        }
        bool IsSimRoot(MethodDefinition method) => SimRoot(method, Hierarchy);
        var methods = types.SelectMany(t => t.Methods).ToArray();
        var indexed = methods.GroupBy(Key).ToDictionary(g => g.Key, g => g.ToArray());
        var bySignature = methods.GroupBy(m => m.Name + "(" + string.Join(",", m.Parameters.Select(p => p.ParameterType.FullName)) + ")").ToDictionary(g => g.Key, g => g.ToArray());
        var targetCache = new Dictionary<(string, bool), MethodDefinition[]>();
        MethodDefinition[] Targets(MethodReference reference, bool virtualCall)
        {
            var cacheKey = (Key(reference), virtualCall);
            if (targetCache.TryGetValue(cacheKey, out var cached)) return cached;
            var targets = indexed.GetValueOrDefault(Key(reference), Array.Empty<MethodDefinition>()).ToList();
            if (virtualCall)
            {
                var element = reference.GetElementMethod();
                string signature = element.Name + "(" + string.Join(",", element.Parameters.Select(p => p.ParameterType.FullName)) + ")";
                string baseType = reference.DeclaringType.GetElementType().FullName;
                targets.AddRange(bySignature.GetValueOrDefault(signature, Array.Empty<MethodDefinition>()).Where(m =>
                    Hierarchy(m.DeclaringType).Contains(baseType) || m.DeclaringType.Interfaces.Any(i => i.InterfaceType.GetElementType().FullName == baseType) ||
                    m.Overrides.Any(o => Key(o) == Key(reference))));
            }
            var result = targets.Distinct().OrderBy(m => m.FullName, StringComparer.Ordinal).ToArray();
            targetCache[cacheKey] = result;
            return result;
        }
        Dictionary<MethodDefinition, string[]> Reach(Func<MethodDefinition, bool> root)
        {
            var paths = new Dictionary<MethodDefinition, string[]>();
            var queue = new Queue<MethodDefinition>();
            foreach (var method in methods.Where(root).OrderBy(m => m.FullName, StringComparer.Ordinal)) { paths[method] = new[] { method.FullName }; queue.Enqueue(method); }
            while (queue.TryDequeue(out var method))
            {
                if (!method.HasBody) continue;
                foreach (var instruction in method.Body.Instructions)
                    if (instruction.Operand is MethodReference reference && IsEdge(instruction))
                        foreach (var target in Targets(reference, instruction.OpCode.Code is Code.Callvirt or Code.Ldvirtftn))
                            if (!paths.ContainsKey(target)) { paths[target] = paths[method].Append(target.FullName).ToArray(); queue.Enqueue(target); }
            }
            return paths;
        }
        var sim = Reach(IsSimRoot);
        var render = Reach(RenderRoot);
        var simReadFields = sim.Keys.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Where(i => i.OpCode.Code is Code.Ldfld or Code.Ldsfld or Code.Ldflda or Code.Ldsflda)
            .Select(i => i.Operand).OfType<FieldReference>().Select(FieldKey).ToHashSet();
        var findings = new List<Finding>();
        var boundaries = new List<Boundary>();
        void Collect(string domain, Dictionary<MethodDefinition, string[]> paths)
        {
            foreach (var (method, path) in paths)
            {
                if (!method.HasBody) continue;
                foreach (var instruction in method.Body.Instructions)
                {
                    string offset = $"IL_{instruction.Offset:x4}";
                    if (instruction.Operand is MethodReference reference && IsEdge(instruction))
                    {
                        string? category = domain == "simulation" ? Hazard(reference) : null;
                        if (domain == "render" && reference.DeclaringType.GetElementType().FullName == "UnityEngine.Transform" && reference.Name.StartsWith("set_", StringComparison.Ordinal)) category = "render-transform-write";
                        if (domain == "render" && reference.Name.StartsWith("set_", StringComparison.Ordinal) && Targets(reference, true).Any(sim.ContainsKey)) category = "render-simulation-setter";
                        if (category != null) findings.Add(new(domain, category, method.FullName, offset, reference.FullName, path));
                        var targets = Targets(reference, instruction.OpCode.Code is Code.Callvirt or Code.Ldvirtftn);
                        if (targets.Length == 0 || targets.All(t => !t.HasBody)) boundaries.Add(new(domain, method.FullName, offset, reference.FullName, targets.Length == 0 ? "outside-input-universe" : "no-managed-body"));
                    }
                    if (domain == "render" && instruction.OpCode.Code is Code.Stfld or Code.Stsfld && instruction.Operand is FieldReference field && simReadFields.Contains(FieldKey(field)))
                        findings.Add(new(domain, "render-shared-field-write", method.FullName, offset, field.FullName, path));
                    if (instruction.OpCode.Code == Code.Calli) boundaries.Add(new(domain, method.FullName, offset, instruction.Operand?.ToString() ?? "calli", "indirect-call"));
                }
            }
        }
        Collect("simulation", sim); Collect("render", render);
        return new(methods.Where(m => IsSimRoot(m) || RenderRoot(m)).Select(m => m.FullName).Order(StringComparer.Ordinal).ToArray(),
            new { simulation = sim.Count, render = render.Count },
            findings.OrderBy(f => f.domain, StringComparer.Ordinal).ThenBy(f => f.method, StringComparer.Ordinal).ThenBy(f => f.ilOffset, StringComparer.Ordinal).ThenBy(f => f.category, StringComparer.Ordinal).ToArray(),
            boundaries.OrderBy(b => b.domain, StringComparer.Ordinal).ThenBy(b => b.method, StringComparer.Ordinal).ThenBy(b => b.ilOffset, StringComparer.Ordinal).ToArray());
    }
    static bool IsEdge(Instruction instruction) => instruction.OpCode.Code is Code.Call or Code.Callvirt or Code.Newobj or Code.Ldftn or Code.Ldvirtftn;
}
