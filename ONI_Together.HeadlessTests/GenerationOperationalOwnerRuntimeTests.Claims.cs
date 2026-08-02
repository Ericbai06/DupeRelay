using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.U59.Simulation;

namespace ONI_Together.HeadlessTests;

internal static partial class GenerationOperationalOwnerRuntimeTests
{
    private static void NativeFactsClaimsFailClosed()
    {
        NativeWorldLoadCompletion firstCompletion = Completion(1);
        U59PreGenerationNativeTickFactsSource source = SealedSource(firstCompletion);
        var firstGeneration = new CanonicalEpochGeneration(11);
        PreGenerationNativeTickFactsClaimLease claim = source.Claim(
            firstCompletion, firstGeneration, 1);

        Require(claim.State == PreGenerationNativeTickFactsClaimState.Pending,
            "new typed claim is not pending");
        claim.CommitPublished();
        Require(claim.State == PreGenerationNativeTickFactsClaimState.Published,
            "committed typed claim is not published");
        Throws<InvalidOperationException>(
            () => claim.ReleasePublished(new CanonicalEpochGeneration(12)),
            "wrong-generation published release");
        Require(claim.State == PreGenerationNativeTickFactsClaimState.Published,
            "wrong-generation release mutated the claim");
        claim.ReleasePublished(firstGeneration);
        Require(claim.State == PreGenerationNativeTickFactsClaimState.Released,
            "exact published release did not release the claim");
        Throws<InvalidOperationException>(claim.CommitPublished,
            "stale claim recommit");
        Throws<InvalidOperationException>(
            () => claim.ReleasePublished(firstGeneration),
            "double published release");

        NativeWorldLoadCompletion secondCompletion = Completion(2);
        Invoke(source, "Arm", secondCompletion);
        object capture = Invoke(source, "BeginOrdinaryInvocation", 0.25f)
            ?? throw new InvalidOperationException("successor capture was not created");
        Invoke(source, "Commit", capture);
        PreGenerationNativeTickFactsClaimLease successor = source.Claim(
            secondCompletion, new CanonicalEpochGeneration(13), 2);
        successor.ReleaseUnpublished();
        Require(successor.State == PreGenerationNativeTickFactsClaimState.Released,
            "pending successor release did not release the claim");
        Throws<InvalidOperationException>(successor.ReleaseUnpublished,
            "double pending release");
    }

    private static U59PreGenerationNativeTickFactsSource SealedSource(
        NativeWorldLoadCompletion completion)
    {
        var source = new U59PreGenerationNativeTickFactsSource();
        Invoke(source, "BindNativeTimingAbi", "sim-every-tick@u59", "game-update@u59");
        Invoke(source, "Arm", completion);
        object capture = Invoke(source, "BeginOrdinaryInvocation", 0.2f)
            ?? throw new InvalidOperationException("first native capture was not created");
        Invoke(source, "Commit", capture);
        return source;
    }

    private static void FreshAllocatorSuccessorsAreMonotonic()
    {
        object allocator = Construct(ProductionType(
            "ONI_Together.Multiplayer.Integration.Runtime.P13FreshHostGenesisIdentityAllocator"));
        NativeWorldLoadCompletion firstCompletion = Completion(21);
        object first = Invoke(allocator, "Allocate", firstCompletion)
            ?? throw new InvalidOperationException("first fresh allocation was absent");
        var firstGeneration = (CanonicalEpochGeneration)(Read(
            first, "CanonicalGeneration")
            ?? throw new InvalidOperationException("first canonical generation was absent"));
        Invoke(allocator, "ReleaseExact", firstCompletion, firstGeneration);

        NativeWorldLoadCompletion successorCompletion = Completion(22);
        object successor = Invoke(allocator, "Allocate", successorCompletion)
            ?? throw new InvalidOperationException("successor fresh allocation was absent");
        var successorGeneration = (CanonicalEpochGeneration)(Read(
            successor, "CanonicalGeneration")
            ?? throw new InvalidOperationException("successor canonical generation was absent"));
        Require(successorGeneration.Value > firstGeneration.Value,
            "fresh allocator reused or regressed a released generation");
        Throws<InvalidOperationException>(
            () => Invoke(allocator, "ReleaseExact", firstCompletion, firstGeneration),
            "released predecessor allocation");
        Invoke(allocator, "ReleaseExact", successorCompletion, successorGeneration);
    }
}
