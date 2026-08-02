using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;

namespace ONI_Together.Multiplayer.GameBridge.U59.Abi
{
    public sealed class U59GameAbiManifest
    {
        public const int ExpectedProtocolTargetCount = 116;
        public const int ExpectedInfrastructureTargetCount = 1;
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

        private readonly ReadOnlyDictionary<U59AssemblyRole, U59AssemblyIdentity>
            _assemblies;
        private readonly ReadOnlyDictionary<string, U59AbiTargetFact> _targets;

        public IReadOnlyDictionary<U59AssemblyRole, U59AssemblyIdentity> Assemblies
            => _assemblies;
        public IReadOnlyDictionary<string, U59AbiTargetFact> Targets => _targets;
        public string Fingerprint { get; }

        private U59GameAbiManifest(
            IDictionary<U59AssemblyRole, U59AssemblyIdentity> assemblies,
            IDictionary<string, U59AbiTargetFact> targets)
        {
            _assemblies = new ReadOnlyDictionary<U59AssemblyRole, U59AssemblyIdentity>(
                new Dictionary<U59AssemblyRole, U59AssemblyIdentity>(assemblies));
            _targets = new ReadOnlyDictionary<string, U59AbiTargetFact>(
                new Dictionary<string, U59AbiTargetFact>(targets, StringComparer.Ordinal));
            Fingerprint = "u59-game-abi-v1:"
                + U59AbiFingerprint.Compute(
                    "u59-game-abi-v1",
                    _assemblies.Values
                        .OrderBy(identity => identity.Role)
                        .Select(identity => identity.CanonicalIdentity())
                        .Concat(_targets.Values
                            .OrderBy(target => target.TargetId, StringComparer.Ordinal)
                            .Select(target => target.CanonicalManifestEntry())));
        }

        public U59AbiTargetFact GetTarget(string targetId)
        {
            if (!_targets.TryGetValue(targetId, out U59AbiTargetFact target))
                throw new InvalidOperationException(
                    $"U59 ABI target '{targetId}' is not registered.");
            return target;
        }

        internal static U59GameAbiManifest Create(
            U59GameAbiManifestSource source)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            if (source.Methods == null || source.Inventories == null)
                throw new ArgumentException(
                    "U59 ABI manifest source is incomplete.", nameof(source));
            var assemblies = CaptureAssemblies(
                source.GameAssembly,
                source.FirstPassAssembly,
                source.UnityCoreAssembly);
            var assemblyRoles = assemblies.Values.ToDictionary(
                identity => identity.FullName,
                identity => identity.Role,
                StringComparer.Ordinal);
            var targets = new Dictionary<string, U59AbiTargetFact>(
                StringComparer.Ordinal);
            foreach (KeyValuePair<string, MethodInfo> entry in source.Methods)
            {
                if (!source.Inventories.TryGetValue(
                        entry.Key, out U59AbiTargetInventory inventory))
                    throw new InvalidOperationException(
                        $"U59 ABI target '{entry.Key}' has no inventory classification.");
                string fullName = entry.Value.DeclaringType.Assembly.GetName().FullName;
                if (!assemblyRoles.TryGetValue(fullName, out U59AssemblyRole role))
                    throw new InvalidOperationException(
                        $"U59 ABI target '{entry.Key}' belongs to unsupported assembly "
                        + $"'{fullName}'.");
                targets.Add(entry.Key, new U59AbiTargetFact(
                    entry, inventory, assemblies[role]));
            }
            ValidateInventory(targets);
            return new U59GameAbiManifest(assemblies, targets);
        }

        private static Dictionary<U59AssemblyRole, U59AssemblyIdentity>
            CaptureAssemblies(
                Assembly gameAssembly,
                Assembly firstPassAssembly,
                Assembly unityCoreAssembly)
            => new()
            {
                [U59AssemblyRole.Game] = U59AssemblyIdentity.Capture(
                    gameAssembly,
                    new U59AssemblyContract
                    {
                        Role = U59AssemblyRole.Game,
                        FullName = AssemblyCSharpFullName,
                        ModuleVersionId = AssemblyCSharpMvid,
                        Sha256 = AssemblyCSharpSha256
                    }),
                [U59AssemblyRole.FirstPass] = U59AssemblyIdentity.Capture(
                    firstPassAssembly,
                    new U59AssemblyContract
                    {
                        Role = U59AssemblyRole.FirstPass,
                        FullName = FirstPassFullName,
                        ModuleVersionId = FirstPassMvid,
                        Sha256 = FirstPassSha256
                    }),
                [U59AssemblyRole.UnityCore] = U59AssemblyIdentity.Capture(
                    unityCoreAssembly,
                    new U59AssemblyContract
                    {
                        Role = U59AssemblyRole.UnityCore,
                        FullName = UnityCoreFullName,
                        ModuleVersionId = UnityCoreMvid,
                        Sha256 = UnityCoreSha256
                    })
            };

        private static void ValidateInventory(
            IReadOnlyDictionary<string, U59AbiTargetFact> targets)
        {
            int protocolCount = targets.Values.Count(
                target => target.Inventory == U59AbiTargetInventory.ProtocolSurface);
            int infrastructureCount = targets.Values.Count(
                target => target.Inventory == U59AbiTargetInventory.RuntimeInfrastructure);
            if (protocolCount != ExpectedProtocolTargetCount
                || infrastructureCount != ExpectedInfrastructureTargetCount
                || targets.Count != protocolCount + infrastructureCount)
            {
                throw new InvalidOperationException(
                    $"U59 ABI inventory mismatch: protocol={protocolCount}/"
                    + $"{ExpectedProtocolTargetCount}, infrastructure={infrastructureCount}/"
                    + $"{ExpectedInfrastructureTargetCount}, total={targets.Count}.");
            }
            if (!targets.TryGetValue("game.update", out U59AbiTargetFact update)
                || update.Inventory != U59AbiTargetInventory.RuntimeInfrastructure)
                throw new InvalidOperationException(
                    "U59 Game.Update infrastructure target is unavailable.");
        }
    }
}
