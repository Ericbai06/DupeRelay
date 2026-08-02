using System.Reflection;

namespace ONI_Together.HeadlessTests;

internal static class ActualDebugUnitTestEnvironmentContract
{
    internal static void ValidateStaticUnsupportedClassification(
        ActualDebugUnitTestBatchInput input)
    {
        True(input.ExpectedTests.Count == 0,
            "retired in-mod UnitTest surface re-entered the Debug assembly");
        ActualDebugUnitTestDescriptor[] metadataClassified =
            input.ExpectedTests.Where(test =>
                    test.HeadlessUnsupportedReason is not null)
                .ToArray();
        foreach (ActualDebugUnitTestDescriptor descriptor in
                 metadataClassified)
        {
            string reason = descriptor.HeadlessUnsupportedReason!;
            True(!string.IsNullOrWhiteSpace(reason),
                $"empty environment reason: {descriptor.MethodSymbol}");
            True(descriptor.DirectRuntimeReferences.SequenceEqual([reason]),
                $"NotRun evidence does not equal attribute metadata: " +
                descriptor.MethodSymbol);
        }
        IReadOnlyList<string> directNative =
            ActualDebugUnitTestRuntimeClassifierLoader.Load().Classify(
                new ActualDebugUnitTestRuntimeClassificationInput(
                    "Contract.DirectNative()",
                    null,
                    [new ActualDebugUnitTestDirectCall(
                        "UnityEngine.GameObject.Find(System.String)",
                        "UnityEngine.CoreModule",
                        false,
                        false,
                        true,
                        false)]));
        True(directNative.Count == 1 &&
            directNative[0].StartsWith("direct-native|",
                StringComparison.Ordinal),
            "direct Unity native terminal was not statically classified");
        Console.WriteLine("ACTUAL_UNIT_STATIC_CLASSIFIER " +
            $"notRun={input.ExpectedTests.Count(test =>
                test.DirectRuntimeReferences.Count != 0)} " +
            $"environmentMetadata={metadataClassified.Length}");
    }

    internal static void RequirePermissionsAssembly()
    {
        Assembly permissions;
        try
        {
            permissions = Assembly.Load(
                new AssemblyName("System.Security.Permissions"));
        }
        catch (Exception error)
        {
            throw new InvalidOperationException(
                "HeadlessTests cannot resolve System.Security.Permissions", error);
        }
        Type? reflectionPermission = permissions.GetType(
            "System.Security.Permissions.ReflectionPermission",
            throwOnError: false);
        True(reflectionPermission is not null,
            "System.Security.Permissions lacks ReflectionPermission");
        Equal(new Version(8, 0, 0, 0), permissions.GetName().Version);
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(
                $"expected {expected}, actual {actual}");
    }

    private static void True(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
