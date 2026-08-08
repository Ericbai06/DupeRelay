using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using ONI_Together.Multiplayer.GameBridge.Native;

namespace ONI_Together.HeadlessTests;

internal static class SaveArtifactCatalogRegressionTests
{
    internal static int RunCli(string[] args)
    {
        if (args.Length != 2)
            throw new ArgumentException(
                "Expected a save artifact path and ONI Managed directory.",
                nameof(args));

        string path = Path.GetFullPath(args[0]);
        string managedDirectory = Path.GetFullPath(args[1]);
        if (!File.Exists(path))
            throw new FileNotFoundException(
                "Save artifact regression fixture was not found.", path);
        if (!Directory.Exists(managedDirectory))
            throw new DirectoryNotFoundException(managedDirectory);

        AssemblyLoadContext.Default.Resolving += (_, assemblyName)
            => ResolveGameAssembly(assemblyName, managedDirectory);

        LoadGameAssemblies(managedDirectory);
        object gameInfo = ReadGameInfo(path);
        object rawDlcIds = ReadMember(gameInfo, "dlcIds")
            ?? throw new InvalidOperationException(
                "Save header did not expose dlcIds.");
        var dlcIds = new List<string>();
        foreach (object value in (IEnumerable)rawDlcIds)
            dlcIds.Add(value as string ?? string.Empty);
        int blankDlcCount = dlcIds.Count(string.IsNullOrWhiteSpace);
        if (blankDlcCount == 0)
            throw new InvalidOperationException(
                "Regression fixture no longer contains a blank DLC marker.");

        MethodInfo describeDlc = typeof(NativeSnapshotArtifactAdapter).GetMethod(
            "DescribeDlc",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMethodException(
                typeof(NativeSnapshotArtifactAdapter).FullName,
                "DescribeDlc");
        string marker = (string)describeDlc.Invoke(
            null, new object[] { dlcIds })!;
        if (string.IsNullOrWhiteSpace(marker))
            throw new InvalidOperationException(
                "Blank DLC entries must produce a non-empty catalog marker.");

        Console.WriteLine(
            $"PASS save artifact DLC marker fixture file={Path.GetFileName(path)} "
            + $"blank-dlc-count={blankDlcCount} marker={marker}");
        return 0;
    }

    private static void LoadGameAssemblies(string managedDirectory)
    {
        foreach (string name in new[] { "Assembly-CSharp-firstpass", "Assembly-CSharp" })
        {
            if (AssemblyLoadContext.Default.Assemblies.Any(
                    assembly => string.Equals(
                        assembly.GetName().Name, name, StringComparison.Ordinal)))
                continue;
            string path = Path.Combine(managedDirectory, name + ".dll");
            if (!File.Exists(path))
                throw new FileNotFoundException(
                    "Required ONI managed assembly was not found.", path);
            AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
        }
    }

    private static object ReadGameInfo(string path)
    {
        Type saveGameType = FindGameType("SaveGame");
        Type fastReaderType = FindGameType("FastReader");
        MethodInfo[] headerMethods = saveGameType.GetMethods(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(method => string.Equals(
                method.Name, "GetHeader", StringComparison.Ordinal))
            .ToArray();
        MethodInfo? getHeader = headerMethods.SingleOrDefault(method =>
            {
                ParameterInfo[] parameters = method.GetParameters();
                return parameters.Length == 3
                    && string.Equals(
                        parameters[0].ParameterType.Name,
                        "IReader",
                        StringComparison.Ordinal)
                    && parameters[0].ParameterType.IsAssignableFrom(fastReaderType)
                    && parameters[1].ParameterType.IsByRef
                    && parameters[2].ParameterType == typeof(string);
            });
        if (getHeader == null)
            throw new InvalidOperationException(
                "No compatible SaveGame.GetHeader overload. Candidates: "
                + string.Join(" | ", headerMethods.Select(method => method.ToString())));
        ConstructorInfo readerConstructor = fastReaderType.GetConstructor(
                new[] { typeof(byte[]) })
            ?? throw new MissingMethodException(
                fastReaderType.FullName, ".ctor(byte[])");
        object reader = readerConstructor.Invoke(
            new object[] { File.ReadAllBytes(path) });
        object?[] arguments = { reader, null, Path.GetFileName(path) };
        return getHeader.Invoke(null, arguments)
            ?? throw new InvalidOperationException(
                "SaveGame.GetHeader returned no game info.");
    }

    private static Type FindGameType(string simpleName)
    {
        foreach (Assembly assembly in AssemblyLoadContext.Default.Assemblies)
        {
            Type? type = assembly.GetType(simpleName)
                ?? assembly.GetType("Klei." + simpleName);
            if (type != null)
                return type;
        }

        throw new TypeLoadException("ONI game type was not found: " + simpleName);
    }

    private static object? ReadMember(object instance, string name)
    {
        Type type = instance.GetType();
        FieldInfo? field = type.GetField(
            name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (field != null)
            return field.GetValue(instance);
        PropertyInfo? property = type.GetProperty(
            name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        return property?.GetValue(instance);
    }

    private static Assembly? ResolveGameAssembly(
        AssemblyName assemblyName,
        string managedDirectory)
    {
        string? name = assemblyName.Name;
        if (string.IsNullOrWhiteSpace(name))
            return null;
        string assemblyPath = Path.Combine(
            managedDirectory, name + ".dll");
        return File.Exists(assemblyPath)
            ? AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath)
            : null;
    }
}
