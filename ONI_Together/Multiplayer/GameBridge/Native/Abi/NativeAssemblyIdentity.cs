using System;
using System.IO;
using System.Reflection;

namespace ONI_Together.Multiplayer.GameBridge.Native.Abi
{
    public sealed class NativeAssemblyIdentity
    {
        public NativeAssemblyRole Role { get; }
        public string Name { get; }
        public string FullName { get; }
        public Guid ModuleVersionId { get; }
        public string Sha256 { get; }

        private NativeAssemblyIdentity(
            NativeAssemblyContract contract,
            string name,
            string fullName)
        {
            Role = contract.Role;
            Name = name;
            FullName = fullName;
            ModuleVersionId = contract.ModuleVersionId;
            Sha256 = contract.Sha256;
        }

        internal static NativeAssemblyIdentity Capture(
            Assembly assembly,
            NativeAssemblyContract contract)
        {
            if (assembly == null)
                throw new ArgumentNullException(nameof(assembly));
            if (contract == null)
                throw new ArgumentNullException(nameof(contract));
            string path = assembly.Location;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new InvalidOperationException(
                    $"Native {contract.Role} assembly location is unavailable.");
            AssemblyName name = assembly.GetName();
            string fullName = name.FullName;
            Guid moduleVersionId = assembly.ManifestModule.ModuleVersionId;
            string sha256 = NativeAbiFingerprint.FileSha256(path);
            if (!string.Equals(fullName, contract.FullName, StringComparison.Ordinal)
                || moduleVersionId != contract.ModuleVersionId
                || !string.Equals(sha256, contract.Sha256, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Native {contract.Role} assembly identity mismatch: fullName={fullName}, "
                    + $"mvid={moduleVersionId:D}, sha256={sha256}.");
            }
            return new NativeAssemblyIdentity(contract, name.Name, fullName);
        }

        internal string CanonicalIdentity()
            => ((int)Role).ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "|" + FullName
                + "|" + ModuleVersionId.ToString("D")
                + "|" + Sha256;
    }
}
