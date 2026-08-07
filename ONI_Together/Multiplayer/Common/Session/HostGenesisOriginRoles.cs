using System;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.Multiplayer.Common.Session
{
    public static class HostGenesisOriginRoles
    {
        public static bool IsHostGenesisOrigin(WorldLoadLifecycleRole role)
            => role == WorldLoadLifecycleRole.HostBootstrap
                || role == WorldLoadLifecycleRole.HostCanonicalReload;

        public static void RequireHostGenesisRole(WorldLoadLifecycleRole role)
        {
            if (!IsHostGenesisOrigin(role))
                throw new ArgumentException(
                    "The lifecycle role is not a host genesis origin.", nameof(role));
        }

        public static bool RequiresSnapshotGeneration(
            WorldLoadLifecycleRole role)
            => role == WorldLoadLifecycleRole.HostCanonicalReload;

        public static void RequireConsistentNativeShape(
            WorldLoadLifecycleRole role,
            NativeWorldLoadKind kind,
            bool hasSnapshotGeneration)
        {
            if (!IsHostGenesisOrigin(role))
                throw new ArgumentException(
                    "The lifecycle role is not a host genesis origin.", nameof(role));
            bool isCanonicalReload =
                role == WorldLoadLifecycleRole.HostCanonicalReload;
            if (isCanonicalReload
                    != (kind == NativeWorldLoadKind.SnapshotArtifact)
                || isCanonicalReload != hasSnapshotGeneration)
            {
                throw new ArgumentException(
                    "The host genesis role and native world-load shape do not match.",
                    nameof(kind));
            }
        }
    }
}
