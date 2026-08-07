using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.Social;
using ONI_Together.Multiplayer.GameBridge.Tools;
using ONI_Together.Multiplayer.GameBridge.Native.World;

namespace ONI_Together.Multiplayer.GameBridge.Native.Composition
{
    internal static class NativeSyncPatchRegistryFactory
    {
        internal static SyncPatchRegistry Create(
            ToolHarmonyIngressBindings tools,
            SocialHarmonyIngressBindings social,
            WorldHarmonyIngressBindings world)
        {
            if (tools == null) throw new ArgumentNullException(nameof(tools));
            if (social == null) throw new ArgumentNullException(nameof(social));
            if (world == null) throw new ArgumentNullException(nameof(world));

            HarmonyIngressBinding[] bindings = tools.Bindings
                .Concat(social.Bindings)
                .Concat(world.Bindings)
                .OrderBy(binding => binding.TargetId, StringComparer.Ordinal)
                .ThenBy(binding => binding.Descriptor?.BindingKey,
                    StringComparer.Ordinal)
                .ThenBy(binding => binding.Descriptor?.BindingFingerprint,
                    StringComparer.Ordinal)
                .ToArray();
            var targets = new HashSet<string>(StringComparer.Ordinal);
            var builder = new SyncPatchRegistryBuilder();
            foreach (HarmonyIngressBinding binding in bindings)
            {
                if (binding == null || !targets.Add(binding.TargetId))
                    throw new InvalidOperationException(
                        "Native Harmony ingress targets must be unique in the patch registry.");
                AddBinding(builder, binding);
            }
            return builder.Freeze();
        }

        private static void AddBinding(
            SyncPatchRegistryBuilder builder,
            HarmonyIngressBinding binding)
        {
            switch (binding.Mode)
            {
                case HarmonyIngressMode.ClientProposal:
                    builder.AddMethod(CreateClientProposalRegistration(binding));
                    return;
                case HarmonyIngressMode.HostNativeObservation:
                    builder.AddMethod(CreateHostNativeObservationRegistration(binding));
                    return;
                default:
                    throw new InvalidOperationException(
                        "Native Harmony ingress mode is not recognized.");
            }
        }

        private static SyncMethodRegistration CreateClientProposalRegistration(
            HarmonyIngressBinding binding)
        {
            if (binding.Descriptor == null
                || binding.Routes == null
                || binding.Routes.Count == 0
                || binding.Routes.Any(route => route == null))
                throw new InvalidOperationException(
                    "Each Native client proposal ingress must declare at least one route.");
            return new SyncMethodRegistration(
                binding.Descriptor,
                new SyncMethodRegistrationMode.ClientProposal(
                    binding.Routes.Select(route => new SyncMethodRoute(
                        route.ProposalId,
                        route.ExecutionRegistrationId))));
        }

        private static SyncMethodRegistration CreateHostNativeObservationRegistration(
            HarmonyIngressBinding binding)
        {
            if (binding.Descriptor == null
                || binding.Routes == null
                || binding.Routes.Count != 0
                || binding.ObservationExecutionRegistrationId == null)
            {
                throw new InvalidOperationException(
                    "Native host-native observation ingress cannot declare a proposal route.");
            }
            return new SyncMethodRegistration(
                binding.Descriptor,
                new SyncMethodRegistrationMode.HostNativeObservation(
                    binding.ObservationExecutionRegistrationId));
        }
    }
}
