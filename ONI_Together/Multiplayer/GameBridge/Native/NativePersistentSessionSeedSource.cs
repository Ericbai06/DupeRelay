using System;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Harmony;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    internal sealed class NativePersistentSessionSeedSource
    {
        private const int SeedByteCount = sizeof(ulong);
        private static readonly Encoding StrictUtf8 =
            new UTF8Encoding(false, true);

        internal ImmutablePayload CaptureInitialCanonicalRandomState()
        {
            ValidateNativeMetadata();
            SaveLoader loader = SaveLoader.Instance
                ?? throw new InvalidOperationException(
                    "The loaded Native SaveLoader is unavailable.");
            SaveGame.GameInfo gameInfo = loader.GameInfo;
            string persistentIdentity = SaveGame.GetSaveUniqueID(gameInfo);
            RequirePersistentIdentity(gameInfo, persistentIdentity);
            ulong sessionSeed = DeriveSessionSeed(persistentIdentity);
            return SimulationSnapshotCodec.EncodeRandom(
                sessionSeed, Array.Empty<RandomStreamState>());
        }

        private static ulong DeriveSessionSeed(string persistentIdentity)
        {
            byte[] identityBytes = StrictUtf8.GetBytes(persistentIdentity);
            byte[] digest;
            using (SHA256 sha256 = SHA256.Create())
                digest = sha256.ComputeHash(identityBytes);
            ulong seed = 0;
            for (int index = 0; index < SeedByteCount; index++)
                seed = (seed << 8) | digest[index];
            return seed == 0 ? 1UL : seed;
        }

        private static void RequirePersistentIdentity(
            SaveGame.GameInfo gameInfo,
            string persistentIdentity)
        {
            bool legacyIdentity = persistentIdentity != null
                && persistentIdentity.IndexOf('/') >= 0;
            if (string.IsNullOrWhiteSpace(persistentIdentity)
                || (legacyIdentity
                    && (string.IsNullOrWhiteSpace(gameInfo.baseName)
                        || string.IsNullOrWhiteSpace(gameInfo.clusterId))))
                throw new InvalidOperationException(
                    "The loaded Native save has no persistent colony identity.");
        }

        private static void ValidateNativeMetadata()
        {
            NativeHarmonyTargetCatalog.ValidateNativeAssemblyFingerprint();
            PropertyInfo instance = typeof(SaveLoader).GetProperty(
                nameof(SaveLoader.Instance), BindingFlags.Static | BindingFlags.Public);
            PropertyInfo gameInfo = typeof(SaveLoader).GetProperty(
                nameof(SaveLoader.GameInfo), BindingFlags.Instance | BindingFlags.Public);
            MethodInfo getter = gameInfo?.GetGetMethod(false);
            MethodInfo uniqueId = typeof(SaveGame).GetMethod(
                nameof(SaveGame.GetSaveUniqueID),
                BindingFlags.Static | BindingFlags.Public,
                null,
                new[] { typeof(SaveGame.GameInfo) },
                null);
            if (instance?.PropertyType != typeof(SaveLoader)
                || instance.GetGetMethod(false) == null
                || !instance.GetGetMethod(false).IsStatic
                || gameInfo?.PropertyType != typeof(SaveGame.GameInfo)
                || getter == null || getter.IsStatic || getter.GetParameters().Length != 0
                || uniqueId?.ReturnType != typeof(string))
                throw new InvalidOperationException(
                    "Installed Native persistent save identity metadata differs from the exact contract.");
        }
    }
}
