using System;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.World;

namespace ONI_Together.Multiplayer.Integration.Presentation
{
    /// <summary>Advisory labels decoded from a successfully queued proposal.</summary>
    internal static class PlayerActionLabels
    {
        internal static void RecordSubmitted(ProductionNativeProposal proposal)
            => Record(proposal, PlayerPresenceService.RecordLocalAction);

        internal static void Record(ProductionNativeProposal proposal, System.Action<string> record)
        {
            try { record?.Invoke(Decode(proposal)); }
            catch (Exception) { } // A visual update must never fail a queued command.
        }

        internal static string Decode(ProductionNativeProposal proposal)
        {
            try
            {
                if (proposal == null) return "Player action";
                string id = proposal.ProposalId.Value;
                if (id == ToolContractIds.CellRangeProposal
                    && new CellRangeToolProposalCodec().TryDecode(proposal.Payload, out var range, out _))
                    return range.Action switch
                    {
                        CellRangeToolAction.Attack => "Attack",
                        CellRangeToolAction.Capture => "Capture",
                        CellRangeToolAction.Cancel => "Cancel orders",
                        CellRangeToolAction.Clear => "Sweep",
                        CellRangeToolAction.Dig => "Dig",
                        CellRangeToolAction.Disconnect => "Disconnect utilities",
                        CellRangeToolAction.Disinfect => "Disinfect",
                        CellRangeToolAction.EmptyPipe => "Empty pipe",
                        CellRangeToolAction.Harvest => "Harvest",
                        CellRangeToolAction.Mop => "Mop",
                        CellRangeToolAction.CellPriority => "Priority",
                        CellRangeToolAction.Deconstruct => "Deconstruct",
                        _ => "Player action"
                    };
                if (id == WorldContractIds.GameplaySpeedProposal.Value
                    && new WorldProposalCodec<GameplaySpeedProposal>().TryDecode(proposal.Payload, out var speed, out _))
                    return speed.Speed switch
                    {
                        GameplaySpeed.Paused => "Pause",
                        GameplaySpeed.Normal => "Normal speed",
                        GameplaySpeed.Double => "Double speed",
                        GameplaySpeed.Triple => "Triple speed",
                        _ => "Player action"
                    };
                if (id == ToolContractIds.BuildProposal
                    && new BuildProposalCodec().TryDecode(proposal.Payload, out _, out _)) return "Build";
                if (id == ToolContractIds.BuildingLifecycleProposal
                    && new BuildingLifecycleProposalCodec().TryDecode(proposal.Payload, out var building, out _))
                    return building.Action == BuildingLifecycleAction.QueueDeconstruction ? "Deconstruct" : "Cancel orders";
            }
            catch (Exception) { }
            return "Player action";
        }

        internal static string Describe(string action)
        {
            switch (action)
            {
                case "Attack": case "Capture": case "Cancel orders": case "Sweep": case "Dig":
                case "Disconnect utilities": case "Disinfect": case "Empty pipe": case "Harvest":
                case "Mop": case "Priority": case "Deconstruct": case "Pause": case "Normal speed":
                case "Double speed": case "Triple speed": case "Build":
                    return MultiplayerText.Get(action);
                default:
                    return MultiplayerText.Get("Player action");
            }
        }
    }
}
