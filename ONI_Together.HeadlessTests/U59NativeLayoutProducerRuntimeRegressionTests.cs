using System.Reflection;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.U59.Simulation;

namespace ONI_Together.HeadlessTests;

internal static class U59NativeLayoutProducerRuntimeRegressionTests
{
    private const string RegressionFingerprint =
        "u59-native-layout-duplicate-registration-regression";

    internal static int RunCli()
    {
        try
        {
            U59NativeLayoutDuplicateRegistrationRegressionIsFailClosed();
            Console.WriteLine(
                "PASS U59 native layout duplicate-registration regression");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL U59 native layout duplicate-registration regression: " + error);
            return 1;
        }
    }

    internal static void U59NativeLayoutDuplicateRegistrationRegressionIsFailClosed()
    {
        SameProducerAtDistinctExactLayoutPositionsIsAccepted();
        SameExactLayoutSlotRemainsRejected();
    }

    internal static void SameProducerAtDistinctExactLayoutPositionsIsAccepted()
    {
        (U59NativeLayoutProducerTargetCatalog catalog,
         U59NativeLayoutProducerContext context) =
            CreateRegisteredSimulationProducer();

        var transaction = new U59NativeLayoutProducerTransaction(
            new U59NativeLayoutSinkGuards(catalog));

        // One producer identity recorded at four distinct exact layout positions:
        // the same frame group/slot identity with a different frame, a different
        // group, and a different frame-local slot.
        transaction.Record(context, groupIndex: 0, frame: 0, frameLocalSlot: 0);
        transaction.Record(context, groupIndex: 0, frame: 1, frameLocalSlot: 0);
        transaction.Record(context, groupIndex: 1, frame: 0, frameLocalSlot: 0);
        transaction.Record(context, groupIndex: 0, frame: 0, frameLocalSlot: 2);

        U59NativeLayoutManifest manifest = transaction.Seal(
            new CanonicalEpochGeneration(1),
            layoutEpoch: 1,
            RegressionFingerprint,
            new U59NativeLayoutCursorState(new[]
            {
                new U59NativeLayoutBucketGroupCursor(
                    groupIndex: 0, nextUpdateIndex: 0,
                    nextBucketFrame: 0, frameCount: 4),
                new U59NativeLayoutBucketGroupCursor(
                    groupIndex: 1, nextUpdateIndex: 0,
                    nextBucketFrame: 0, frameCount: 4)
            }));

        Equal(4, manifest.Registrations.Count,
            "distinct exact layout positions for one producer identity");
    }

    internal static void SameExactLayoutSlotRemainsRejected()
    {
        (U59NativeLayoutProducerTargetCatalog catalog,
         U59NativeLayoutProducerContext context) =
            CreateRegisteredSimulationProducer();

        var transaction = new U59NativeLayoutProducerTransaction(
            new U59NativeLayoutSinkGuards(catalog));
        transaction.Record(context, groupIndex: 0, frame: 0, frameLocalSlot: 0);
        RequireThrows<InvalidOperationException>(() =>
            transaction.Record(
                context, groupIndex: 0, frame: 0, frameLocalSlot: 0),
            "duplicate record at the same exact layout slot");
    }

    private static (U59NativeLayoutProducerTargetCatalog Catalog,
        U59NativeLayoutProducerContext Context)
        CreateRegisteredSimulationProducer()
    {
        MethodInfo target = typeof(U59NativeLayoutProducerRuntimeRegressionTests)
            .GetMethod(
                nameof(SimulationBucketProducerProbe),
                BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException(
                "U59 regression producer probe method is missing.");
        var catalog = new U59NativeLayoutProducerTargetCatalog();
        catalog.RegisterClosedTarget(
            target, U59NativeLayoutObservationKind.BucketRegistration);
        U59NativeLayoutProducerContext context = catalog.CreateBucketContext(
            target, typeof(SimulationBucket), "regression.bucket.simulation", rate: 4);
        return (catalog, context);
    }

    private static void SimulationBucketProducerProbe()
    {
    }

    private sealed class SimulationBucket
    {
    }

    private static void RequireThrows<TException>(Action action, string subject)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        catch (Exception unexpected)
        {
            throw new InvalidOperationException(
                subject + " threw " + unexpected.GetType().Name
                + " instead of " + typeof(TException).Name + ".",
                unexpected);
        }
        throw new InvalidOperationException(
            subject + " was accepted; expected " + typeof(TException).Name + ".");
    }

    private static void Equal<T>(
        T expected,
        T actual,
        string subject)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(
                subject + " expected " + expected + ", actual " + actual + ".");
    }
}
