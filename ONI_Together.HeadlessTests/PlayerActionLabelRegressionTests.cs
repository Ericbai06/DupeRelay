using System.Reflection;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Build;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.HeadlessTests;

internal static class PlayerActionLabelRegressionTests
{
    internal static void Verify()
    {
        Assembly.LoadFrom(Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Newtonsoft.Json.dll"));
        Type labels = typeof(ProductionNativeProposal).Assembly.GetType(
            "ONI_Together.Multiplayer.Integration.Presentation.PlayerActionLabels", true)!;
        MethodInfo decode = labels.GetMethod("Decode", BindingFlags.Static | BindingFlags.NonPublic)!;
        MethodInfo describe = labels.GetMethod("Describe", BindingFlags.Static | BindingFlags.NonPublic)!;
        string Decode(string id, ImmutablePayload payload) => (string)decode.Invoke(null,
            [new ProductionNativeProposal(new ProposalRegistryId(id), "test", payload)])!;
        foreach (var example in new[] { (CellRangeToolAction.Dig, "Dig"), (CellRangeToolAction.Cancel, "Cancel orders") })
        {
            var proposal = new CellRangeToolProposal(example.Item1, 0, 1, 1, default, default,
                0, 0, new ToolPriority(0, 5), Array.Empty<string>());
            Require(Decode(ToolContractIds.CellRangeProposal, new CellRangeToolProposalCodec().Encode(proposal)) == example.Item2,
                "Cell-range actions must come from the typed payload rather than the shared proposal ID.");
        }
        foreach (var example in new[] { (GameplaySpeed.Paused, "Pause"), (GameplaySpeed.Normal, "Normal speed"),
                    (GameplaySpeed.Double, "Double speed"), (GameplaySpeed.Triple, "Triple speed") })
            Require(Decode(WorldContractIds.GameplaySpeedProposal.Value,
                new WorldProposalCodec<GameplaySpeedProposal>().Encode(new GameplaySpeedProposal(example.Item1))) == example.Item2,
                "Pause and resume/speed labels must preserve the typed gameplay speed.");
        var build = new BuildProposal(0, [1], new BuildOrientation(0), "Tile", ["SandStone"], "default", 0, 5);
        Require(Decode(ToolContractIds.BuildProposal, new BuildProposalCodec().Encode(build)) == "Build",
            "A real build payload must be labeled as construction.");
        var malformed = new ImmutablePayload([1]);
        Require(Decode(ToolContractIds.CellRangeProposal, malformed) == "Player action",
            "Undecodable presentation metadata must degrade safely.");
        Require(Decode("unrecognized.internal.proposal.v99", malformed) == "Player action",
            "Unknown operations must not leak protocol IDs.");
        Require((string)describe.Invoke(null, [ToolContractIds.CellRangeProposal])! == "Player action",
            "Old peers' raw protocol IDs must also get a generic user-facing label.");
        MethodInfo record = labels.GetMethod("Record", BindingFlags.Static | BindingFlags.NonPublic)!;
        record.Invoke(null, [new ProductionNativeProposal(new ProposalRegistryId(ToolContractIds.CellRangeProposal), "test", malformed),
            new System.Action<string>(_ => throw new InvalidOperationException("presentation unavailable"))]);
        Type text = labels.Assembly.GetType("ONI_Together.Multiplayer.Integration.Presentation.MultiplayerText", true)!;
        MethodInfo translate = text.GetMethod("Translate", BindingFlags.Static | BindingFlags.NonPublic)!;
        Require((string)translate.Invoke(null, ["Player action", "zh-CN"])! == "玩家操作",
            "Unknown operations must have a natural Chinese fallback.");
    }

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }
}
