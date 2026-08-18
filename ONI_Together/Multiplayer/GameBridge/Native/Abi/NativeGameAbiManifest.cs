using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;

namespace ONI_Together.Multiplayer.GameBridge.Native.Abi
{
    public sealed class NativeGameAbiManifest
    {
        // 94 since the 24 unbound dlc.* Harmony targets were retired. They
        // resolved and entered this manifest, but the only ingress that ever
        // bound them went with the retired DLC command subsystem.
        public const int ExpectedProtocolTargetCount = 94;
        public const int ExpectedInfrastructureTargetCount = 4;
        public const string AssemblyCSharpFullName =
            "Assembly-CSharp, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null";
        public const string AssemblyCSharpSha256 =
            "9b6e9ef6d1cef9477d20a7cbb70680e892c1218a4ac0ba61d2affc4c3a496095";
        public const string FirstPassFullName =
            "Assembly-CSharp-firstpass, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null";
        public const string FirstPassSha256 =
            "a5e6ecac282327854f203b7f85e7628219ceb5aa05d9a87d23c2f097d2a97397";
        public const string UnityCoreFullName =
            "UnityEngine.CoreModule, Version=0.0.0.0, Culture=neutral, PublicKeyToken=null";
        public const string UnityCoreSha256 =
            "cdfa1d46931ab9ab6074bef5700b415691a0ce801c0e43c5d3a4865c4c891abd";

        private static readonly Guid AssemblyCSharpMvid =
            new("20cdadc4-12bf-48a5-b773-8fca8b598338");
        private static readonly Guid FirstPassMvid =
            new("d1331fd2-ec41-4db9-aebd-95f197063e59");
        private static readonly Guid UnityCoreMvid =
            new("9a777389-c899-4bc1-849d-78eaee164e3d");

        private readonly ReadOnlyDictionary<NativeAssemblyRole, NativeAssemblyIdentity>
            _assemblies;
        private readonly ReadOnlyDictionary<string, NativeAbiTargetFact> _targets;

        public IReadOnlyDictionary<NativeAssemblyRole, NativeAssemblyIdentity> Assemblies
            => _assemblies;
        public IReadOnlyDictionary<string, NativeAbiTargetFact> Targets => _targets;
        public string Fingerprint { get; }

        private NativeGameAbiManifest(
            IDictionary<NativeAssemblyRole, NativeAssemblyIdentity> assemblies,
            IDictionary<string, NativeAbiTargetFact> targets)
        {
            _assemblies = new ReadOnlyDictionary<NativeAssemblyRole, NativeAssemblyIdentity>(
                new Dictionary<NativeAssemblyRole, NativeAssemblyIdentity>(assemblies));
            _targets = new ReadOnlyDictionary<string, NativeAbiTargetFact>(
                new Dictionary<string, NativeAbiTargetFact>(targets, StringComparer.Ordinal));
            Fingerprint = "native-game-abi-v1:"
                + NativeAbiFingerprint.Compute(
                    "native-game-abi-v1",
                    _assemblies.Values
                        .OrderBy(identity => identity.Role)
                        .Select(identity => identity.CanonicalIdentity())
                        .Concat(_targets.Values
                            .OrderBy(target => target.TargetId, StringComparer.Ordinal)
                            .Select(target => target.CanonicalManifestEntry())));
        }

        public NativeAbiTargetFact GetTarget(string targetId)
        {
            if (!_targets.TryGetValue(targetId, out NativeAbiTargetFact target))
                throw new InvalidOperationException(
                    $"Native ABI target '{targetId}' is not registered.");
            return target;
        }

        internal static NativeGameAbiManifest Create(
            NativeGameAbiManifestSource source)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (source.Methods == null || source.Inventories == null)
                throw new ArgumentException(
                    "Native ABI manifest source is incomplete.", nameof(source));
            var assemblies = CaptureAssemblies(
                source.GameAssembly,
                source.FirstPassAssembly,
                source.UnityCoreAssembly);
            var assemblyRoles = assemblies.Values.ToDictionary(
                identity => identity.FullName,
                identity => identity.Role,
                StringComparer.Ordinal);
            var targets = new Dictionary<string, NativeAbiTargetFact>(
                StringComparer.Ordinal);
            foreach (KeyValuePair<string, MethodInfo> entry in source.Methods)
            {
                if (!source.Inventories.TryGetValue(
                        entry.Key, out NativeAbiTargetInventory inventory))
                    throw new InvalidOperationException(
                        $"Native ABI target '{entry.Key}' has no inventory classification.");
                string fullName = entry.Value.DeclaringType.Assembly.GetName().FullName;
                if (!assemblyRoles.TryGetValue(fullName, out NativeAssemblyRole role))
                    throw new InvalidOperationException(
                        $"Native ABI target '{entry.Key}' belongs to unsupported assembly "
                        + $"'{fullName}'.");
                targets.Add(entry.Key, new NativeAbiTargetFact(
                    entry, inventory, assemblies[role]));
            }
            ValidateInventory(targets);
            return new NativeGameAbiManifest(assemblies, targets);
        }

        private static Dictionary<NativeAssemblyRole, NativeAssemblyIdentity>
            CaptureAssemblies(
                Assembly gameAssembly,
                Assembly firstPassAssembly,
                Assembly unityCoreAssembly)
            => new()
            {
                [NativeAssemblyRole.Game] = NativeAssemblyIdentity.Capture(
                    gameAssembly,
                    new NativeAssemblyContract
                    {
                        Role = NativeAssemblyRole.Game,
                        FullName = AssemblyCSharpFullName,
                        ModuleVersionId = AssemblyCSharpMvid,
                        Sha256 = AssemblyCSharpSha256
                    }),
                [NativeAssemblyRole.FirstPass] = NativeAssemblyIdentity.Capture(
                    firstPassAssembly,
                    new NativeAssemblyContract
                    {
                        Role = NativeAssemblyRole.FirstPass,
                        FullName = FirstPassFullName,
                        ModuleVersionId = FirstPassMvid,
                        Sha256 = FirstPassSha256
                    }),
                [NativeAssemblyRole.UnityCore] = NativeAssemblyIdentity.Capture(
                    unityCoreAssembly,
                    new NativeAssemblyContract
                    {
                        Role = NativeAssemblyRole.UnityCore,
                        FullName = UnityCoreFullName,
                        ModuleVersionId = UnityCoreMvid,
                        Sha256 = UnityCoreSha256
                    })
            };

        private static void ValidateInventory(
            IReadOnlyDictionary<string, NativeAbiTargetFact> targets)
        {
            int protocolCount = targets.Values.Count(
                target => target.Inventory == NativeAbiTargetInventory.ProtocolSurface);
            int infrastructureCount = targets.Values.Count(
                target => target.Inventory == NativeAbiTargetInventory.RuntimeInfrastructure);
            if (protocolCount != ExpectedProtocolTargetCount
                || infrastructureCount != ExpectedInfrastructureTargetCount
                || targets.Count != protocolCount + infrastructureCount)
            {
                throw new InvalidOperationException(
                    $"Native ABI inventory mismatch: protocol={protocolCount}/"
                    + $"{ExpectedProtocolTargetCount}, infrastructure={infrastructureCount}/"
                    + $"{ExpectedInfrastructureTargetCount}, total={targets.Count}.");
            }
            if (!targets.TryGetValue("game.update", out NativeAbiTargetFact update)
                || update.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native Game.Update infrastructure target is unavailable.");
            if (!targets.TryGetValue("menu.main-prefab-init", out NativeAbiTargetFact mainMenu)
                || mainMenu.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native MainMenu.OnPrefabInit infrastructure target is unavailable.");
            if (!targets.TryGetValue(
                    "menu.pause-configure-buttons",
                    out NativeAbiTargetFact pauseMenu)
                || pauseMenu.Inventory != NativeAbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "Native PauseScreen.ConfigureButtonInfos infrastructure target is unavailable.");
        }
    }
}
