using System.Collections.Generic;
using System.Reflection;

namespace ONI_Together.Multiplayer.GameBridge.U59.Abi
{
    internal sealed class U59AssemblyContract
    {
        internal U59AssemblyRole Role { get; set; }
        internal string FullName { get; set; }
        internal System.Guid ModuleVersionId { get; set; }
        internal string Sha256 { get; set; }
    }

    internal sealed class U59GameAbiManifestSource
    {
        internal Assembly GameAssembly { get; set; }
        internal Assembly FirstPassAssembly { get; set; }
        internal Assembly UnityCoreAssembly { get; set; }
        internal IReadOnlyDictionary<string, MethodInfo> Methods { get; set; }
        internal IReadOnlyDictionary<string, U59AbiTargetInventory> Inventories
        {
            get;
            set;
        }
    }
}
