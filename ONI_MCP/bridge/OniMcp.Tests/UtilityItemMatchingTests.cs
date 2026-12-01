using OniAgentMcp;

internal static class UtilityItemMatchingTests
{
    public static (string Name, Action Run)[] Cases => new (string, Action)[] {
        ("Utility matching skips CLR-null and destroyed Unity wrappers before native component reads", Missing),
        ("Utility matching preserves live def/material/graph requirements and construction needs", Live),
        ("Utility matching does not hide genuine live component-read exceptions", Failure),
    };
    private static readonly BuildingDef Def = new() { TileLayer = 1 };
    private static readonly Tag Material = new("Copper");
    private static readonly Tag[] Selected = { Material };
    private static bool Match(UnityEngine.GameObject item)
    {
        Grid.Objects[0, 1] = item;
        return GameOperations.TestMatchingUtilityItem(0, Def, Selected);
    }
    private static UnityEngine.GameObject Item() => new UnityEngine.GameObject()
        .Add(new Building { Def = Def }).Add(new PrimaryElement { Element = new Element { tag = Material } })
        .Add(new KAnimGraphTileVisualizer());
    private static void Missing()
    {
        Check(!Match(null), "CLR-null slot matched.");
        var item = Item(); item.Destroyed = true;
        Check(!ReferenceEquals(item, null) && item == null, "Fixture must model a retained destroyed Unity wrapper.");
        // Demonstrate the exact old ?. failure, then run the linked production guard.
        try { item?.GetComponent<Building>(); throw new Exception("Old read did not enter the native lifetime failure."); }
        catch (NullReferenceException) { }
        item.ComponentReads = 0;
        Check(!Match(item) && item.ComponentReads == 0, "Destroyed item reached GetComponent.");
        Check(ReferenceEquals(Grid.Objects[0, 1], item), "Reader changed the grid or cleaned a native object.");
        Check(UtilityPathContract.RequiresConstruction(new[] { Match(item) }), "Missing utility incorrectly bypassed new-construction material checks.");
    }
    private static void Live()
    {
        var item = Item();
        Check(Match(item) && !UtilityPathContract.RequiresConstruction(new[] { Match(item) }), "Exact live reconnection no longer matched.");
        Check(!GameOperations.TestMatchingUtilityItem(0, Def, Array.Empty<Tag>()), "Empty materials matched.");
        item.GetComponent<Building>().Def = new BuildingDef(); Check(!Match(item), "Different building matched.");
        item = Item(); item.GetComponent<PrimaryElement>().Element.tag = new Tag("Iron"); Check(!Match(item), "Different material matched.");
        item = Item(); item.Remove<KAnimGraphTileVisualizer>(); Check(!Match(item), "Non-graph object matched.");
        item = Item(); item.Remove<Building>(); Check(!Match(item), "Missing building matched.");
        item = Item(); item.Remove<PrimaryElement>(); Check(!Match(item), "Missing primary element matched.");
        item = Item(); item.GetComponent<Building>().Destroyed = true; Check(!Match(item), "Destroyed building component matched.");
        item = Item(); item.GetComponent<PrimaryElement>().Destroyed = true; Check(!Match(item), "Destroyed primary element matched.");
        item = Item(); item.GetComponent<KAnimGraphTileVisualizer>().Destroyed = true; Check(!Match(item), "Destroyed graph component matched.");
    }
    private static void Failure()
    {
        var item = Item(); var expected = new InvalidOperationException("Native component failure"); item.ReadFailure = expected;
        try { Match(item); }
        catch (InvalidOperationException error) { Check(ReferenceEquals(error, expected), "Reader replaced the error."); return; }
        throw new Exception("A genuine live read failure was hidden.");
    }
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
}

namespace OniAgentMcp
{
    public static partial class GameOperations
    {
        internal static bool TestMatchingUtilityItem(int cell, BuildingDef def, IList<Tag> selected) => MatchingUtilityItem(cell, def, selected);
    }
}

// Headless lifetime model: native destruction leaves the managed wrapper alive.
// Installed Unity and compiled bridge IL are checked separately; this is not a
// Unity runtime test and does not load or change the running game.
namespace UnityEngine
{
    public class Object
    {
        public bool Destroyed;
        public static bool operator ==(Object first, Object second)
        {
            bool firstMissing = ReferenceEquals(first, null) || first.Destroyed;
            bool secondMissing = ReferenceEquals(second, null) || second.Destroyed;
            return firstMissing || secondMissing ? firstMissing == secondMissing : ReferenceEquals(first, second);
        }
        public static bool operator !=(Object first, Object second) => !(first == second);
        public override bool Equals(object other) => ReferenceEquals(this, other);
        public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }
    public sealed class GameObject : Object
    {
        private readonly Dictionary<Type, Object> components = new();
        public int ComponentReads;
        public Exception ReadFailure;
        public GameObject Add<T>(T component) where T : Object { components[typeof(T)] = component; return this; }
        public void Remove<T>() => components.Remove(typeof(T));
        public T GetComponent<T>() where T : Object
        {
            ComponentReads++;
            if (Destroyed) throw new NullReferenceException("Native GameObject was destroyed.");
            if (ReadFailure != null) throw ReadFailure;
            return components.TryGetValue(typeof(T), out var component) ? (T)component : null;
        }
    }
}
public sealed class BuildingDef { public int TileLayer; }
public sealed class Building : UnityEngine.Object { public BuildingDef Def; }
public sealed class PrimaryElement : UnityEngine.Object { public Element Element; }
public sealed class KAnimGraphTileVisualizer : UnityEngine.Object { }
public sealed class Element { public Tag tag; }
public readonly record struct Tag(string Name);
public static class Grid { public static readonly UnityEngine.GameObject[,] Objects = new UnityEngine.GameObject[1, 2]; }
