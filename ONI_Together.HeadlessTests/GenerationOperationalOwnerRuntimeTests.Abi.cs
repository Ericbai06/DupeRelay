using System.Reflection;
using System.Runtime.Loader;
using ONI_Together.Multiplayer.GameBridge.Native.Abi;

namespace ONI_Together.HeadlessTests;

internal static partial class GenerationOperationalOwnerRuntimeTests
{
    // Resolved, not hardcoded: ONI_GAME_LIBS first, then the default Steam
    // location under this user's home. A literal /Users/eric path made these
    // runtime checks pass on one machine and fail everywhere else.
    private static readonly string SteamManagedDirectory =
        ModAssemblyFixture.ResolveGameLibs();
    private const string ExpectedManifestFingerprint =
        // Rebound 2026-08-18 after the 24 unbound dlc.* Harmony targets were
        // retired: 122 -> 98 targets. The three assembly identities are
        // unchanged (their MVIDs and SHA-256 are still asserted above), so the
        // only fingerprint input that moved is the sorted target-entry list.
        // Previously 86ad416baf2b795e4ed2f8b15aa06a4f14ff2800c5965c2c39e413811
        // 06206dd, rebound 2026-08-10 when AmbienceManager.LateUpdate and
        // InterfaceTool.LateUpdate joined the exact Native catalog.
        "native-game-abi-v1:4f8a1e2a5a9e8b6889d3b82378586641570b02e8c3033a393b92909391518eb2";

    private static readonly AssemblyExpectation[] ExpectedAssemblies =
    [
        new("Assembly-CSharp.dll", NativeGameAbiManifest.AssemblyCSharpFullName,
            "20cdadc4-12bf-48a5-b773-8fca8b598338",
            NativeGameAbiManifest.AssemblyCSharpSha256),
        new("Assembly-CSharp-firstpass.dll", NativeGameAbiManifest.FirstPassFullName,
            "d1331fd2-ec41-4db9-aebd-95f197063e59",
            NativeGameAbiManifest.FirstPassSha256),
        new("UnityEngine.CoreModule.dll", NativeGameAbiManifest.UnityCoreFullName,
            "9a777389-c899-4bc1-849d-78eaee164e3d",
            NativeGameAbiManifest.UnityCoreSha256)
    ];

    private static void InstalledSteamNativeAbiResolvesExactly()
    {
        Require(Directory.Exists(SteamManagedDirectory),
            "installed Steam Managed directory is missing: " + SteamManagedDirectory);
        foreach (AssemblyExpectation expected in ExpectedAssemblies)
        {
            string path = Path.Combine(SteamManagedDirectory, expected.FileName);
            Require(File.Exists(path), "installed Steam assembly is missing: " + path);
            ManagedAssemblyMetadata metadata = ManagedAssemblyMetadataReader.Read(
                SteamManagedDirectory, path);
            Require(metadata.Identity.FullName == expected.FullName,
                expected.FileName + "identity changed: " + metadata.Identity.FullName);
            Require(metadata.Mvid == expected.Mvid,
                expected.FileName + "MVID changed: " + metadata.Mvid);
            Require(metadata.Sha256 == "sha256:" + expected.Sha256,
                expected.FileName + "SHA-256 changed: " + metadata.Sha256);
            Console.WriteLine("INFO steam-abi " + path
                + "mvid=" + metadata.Mvid + " " + metadata.Sha256);
        }

        string productionAssembly = typeof(NativeGameAbiManifest).Assembly.Location;
        using var context = new SteamManagedLoadContext(
            SteamManagedDirectory, AppContext.BaseDirectory);
        Assembly isolatedProduction = context.LoadFromAssemblyPath(productionAssembly);
        Type catalogType = isolatedProduction.GetType(
            "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeHarmonyTargetCatalog",
            throwOnError: true)!;
        object catalog = InvokeIsolated(catalogType.GetMethod(
            "Create", BindingFlags.Public | BindingFlags.Static)!, null)!;
        object manifest = ReadIsolated(catalog, "AbiManifest")!;
        object targets = ReadIsolated(manifest, "Targets")!;
        object assemblies = ReadIsolated(manifest, "Assemblies")!;
        string fingerprint = (string)ReadIsolated(manifest, "Fingerprint")!;

        Require((int)ReadIsolated(targets, "Count")! == 98,
            "installed Steam ABI did not resolve 98/98 targets");
        Require((int)ReadIsolated(assemblies, "Count")! == 3,
            "installed Steam ABI did not retain three assembly identities");
        Require(fingerprint == ExpectedManifestFingerprint,
            "installed Steam ABI manifest fingerprint changed: " + fingerprint);
        Console.WriteLine("INFO steam-abi targets=98/98 assemblies=3 fingerprint="
            + fingerprint);
    }

    private static object? InvokeIsolated(
        MethodInfo method, object? target, params object?[] arguments)
    {
        try { return method.Invoke(target, arguments); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            throw new InvalidOperationException(
                "isolated installed-Steam ABI execution failed", error.InnerException);
        }
    }

    private static object? ReadIsolated(object target, string property)
        => target.GetType().GetProperty(property,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?.GetValue(target)
            ?? throw new MissingMemberException(target.GetType().FullName, property);

    private sealed record AssemblyExpectation(
        string FileName, string FullName, string Mvid, string Sha256);

    private sealed class SteamManagedLoadContext : AssemblyLoadContext, IDisposable
    {
        private readonly string _managed;
        private readonly string _application;

        internal SteamManagedLoadContext(string managed, string application)
            : base("generation-operational-steam-abi", isCollectible: true)
        {
            _managed = managed;
            _application = application;
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name is "mscorlib"or "netstandard"
                || assemblyName.Name?.StartsWith("System", StringComparison.Ordinal) == true
                || assemblyName.Name?.StartsWith("Microsoft", StringComparison.Ordinal) == true)
                return null;
            string fileName = assemblyName.Name + ".dll";
            string managedPath = Path.Combine(_managed, fileName);
            if (File.Exists(managedPath))
                return LoadFromAssemblyPath(managedPath);
            string applicationPath = Path.Combine(_application, fileName);
            return File.Exists(applicationPath)
                ? LoadFromAssemblyPath(applicationPath)
                : null;
        }

        public void Dispose() => Unload();
    }
}
