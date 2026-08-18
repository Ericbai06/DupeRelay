using System.Reflection;
using System.Runtime.ExceptionServices;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;

namespace ONI_Together.HeadlessTests;

internal static partial class GenerationOperationalOwnerRuntimeTests
{
    internal static int RunCli()
    {
        // These tests reflect into production types that reach into
        // Assembly-CSharp(-firstpass). Stand on our own rather than on whatever
        // an earlier test in the same process happened to load.
        using GameAssemblyResolver resolver = GameAssemblyResolver.Install();
        (string Name, Action Test)[] tests =
        [
            ("typed native facts claims fail closed", NativeFactsClaimsFailClosed),
            ("fresh allocator successors are monotonic", FreshAllocatorSuccessorsAreMonotonic),
            ("bootstrap reservations own exact incarnations", BootstrapReservationsOwnExactIncarnations),
            ("shared random owner resets on rollback and dispose", SharedRandomOwnerResetsOnRollbackAndDispose),
            ("installed Steam Native ABI resolves exactly", InstalledSteamNativeAbiResolvesExactly),
            ("production root boot constructs offline", ProductionRootBootConstructsOffline),
            ("production root boot rejects a second assembly bind",
                ProductionRootBootRejectsSecondAssemblyBind),
            ("absent provider still terminates boot with a typed blocker",
                AbsentProviderStillTerminatesBootWithTypedBlocker),
            ("every Native target can carry a Harmony patch",
                EveryNativeTargetCanCarryAHarmonyPatch),
            ("non-void Native ingress owns unique return adapters", NonVoidNativeIngressOwnsUniqueReturnAdapters),
            ("schedule shift prefix carries ref bool result", ScheduleShiftPrefixCarriesRefBoolResult)
        ];

        int failures = 0;
        foreach ((string name, Action test) in tests)
        {
            try
            {
                test();
                Console.WriteLine("PASS " + name);
            }
            catch (Exception error)
            {
                failures++;
                Console.Error.WriteLine("FAIL " + name + ": " + error);
            }
        }
        Console.WriteLine($"{tests.Length - failures}/{tests.Length} passed");
        return failures == 0 ? 0 : 1;
    }

    private static NativeWorldLoadCompletion Completion(long generation)
    {
        object capability = Construct(
            ProductionType("ONI_Together.Multiplayer.Common.Session.WorldLoadCapability"),
            new WorldLoadOperationGeneration(generation),
            WorldLoadLifecycleRole.HostBootstrap,
            null);
        var request = new NativeWorldLoadRequest(
            (WorldLoadCapability)capability,
            NativeWorldLoadKind.GeneratedWorld);
        return (NativeWorldLoadCompletion)Construct(
            typeof(NativeWorldLoadCompletion), request);
    }

    private static Type ProductionType(string fullName)
        => typeof(NativeWorldLoadCompletion).Assembly.GetType(fullName, true)
            ?? throw new InvalidOperationException("Production type is missing: " + fullName);

    private static object Construct(Type type, params object?[] arguments)
    {
        ConstructorInfo constructor = type.GetConstructors(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(candidate => ParametersMatch(candidate.GetParameters(), arguments));
        object? instance = InvokeCore(() => constructor.Invoke(arguments));
        if (instance == null)
            throw new InvalidOperationException(
                "Production constructor returned no instance: " + type.FullName);
        return instance;
    }

    private static object? Invoke(object target, string method, params object?[] arguments)
    {
        MethodInfo selected = target.GetType().GetMethods(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(candidate => candidate.Name == method
                && ParametersMatch(candidate.GetParameters(), arguments));
        return InvokeCore(() => selected.Invoke(target, arguments));
    }

    private static object? InvokeStatic(Type type, string method, params object?[] arguments)
    {
        MethodInfo selected = type.GetMethods(
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Single(candidate => candidate.Name == method
                && ParametersMatch(candidate.GetParameters(), arguments));
        return InvokeCore(() => selected.Invoke(null, arguments));
    }

    private static object? Read(object target, string member)
    {
        Type type = target.GetType();
        PropertyInfo? property = type.GetProperty(member,
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (property != null)
            return property.GetValue(target);
        FieldInfo field = type.GetField(member,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new MissingFieldException(type.FullName, member);
        return field.GetValue(target);
    }

    private static bool ParametersMatch(
        IReadOnlyList<ParameterInfo> parameters,
        IReadOnlyList<object?> arguments)
    {
        if (parameters.Count != arguments.Count) return false;
        for (int index = 0; index < parameters.Count; index++)
        {
            object? value = arguments[index];
            if (value != null && !parameters[index].ParameterType.IsInstanceOfType(value))
                return false;
        }
        return true;
    }

    private static object? InvokeCore(Func<object?> invoke)
    {
        try { return invoke(); }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }

    private static void Throws<TException>(Action action, string label)
        where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(label + "did not fail closed");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
