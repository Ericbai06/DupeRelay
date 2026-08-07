using System.Collections.Generic;
using System.Reflection;

namespace ONI_Together.Multiplayer.GameBridge.Native.Abi
{
    internal sealed class NativeAssemblyContract
    {
        internal NativeAssemblyRole Role { get; set; }
        internal string FullName { get; set; }
        internal System.Guid ModuleVersionId { get; set; }
        internal string Sha256 { get; set; }
    }

    internal sealed class NativeGameAbiManifestSource
    {
        internal Assembly GameAssembly { get; set; }
        internal Assembly FirstPassAssembly { get; set; }
        internal Assembly UnityCoreAssembly { get; set; }
        internal IReadOnlyDictionary<string, MethodInfo> Methods { get; set; }
        internal IReadOnlyDictionary<string, NativeAbiTargetInventory> Inventories
        {
            get;
            set;
        }
    }
}
