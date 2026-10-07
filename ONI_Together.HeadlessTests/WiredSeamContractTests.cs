using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the seams whose two halves have to stay connected to each other.
/// </summary>
/// <remarks>
/// Every entry here comes from the same failure shape: a producer and a
/// consumer that were written as a pair, and then one of them lost its wire
/// without the other noticing. A fail-closed check nothing calls, an admission
/// nothing can enter, an encoder whose decoder is live -- none of those show up
/// as a build error or a red test, because the half that remains still
/// compiles and still passes its own unit checks. Each assertion below fails
/// when a half goes missing, in either direction.
/// </remarks>
internal static class WiredSeamContractTests
{
    internal static int RunCli()
    {
        try
        {
            EverySnapshotEntryPointValidatesTheSnapshot();
            EveryNativeMutationAdmissionHasAnEntryPoint();
            EveryDescriptorCodecKeepsBothHalves();
            ProductionStaysOnOneThread();
            Console.WriteLine("PASS wired seam contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL wired seam contract: " + error);
            return 1;
        }
    }

    /// <summary>
    /// A snapshot cannot enter the client projection without being checked
    /// against the admission it arrived under.
    /// </summary>
    /// <remarks>
    /// The projection carried two checks: ValidateSnapshot, called by both
    /// entry points, and a private ValidateSnapshotIdentity whose clauses were
    /// a strict subset of it and which nothing called. A fail-closed check that
    /// never runs is worse than none, because the design reads as though two
    /// gates exist. The duplicate is gone; what has to stay true is that every
    /// way in still passes the one that remains -- including a third entry
    /// point somebody adds later.
    /// </remarks>
    private static void EverySnapshotEntryPointValidatesTheSnapshot()
    {
        TypeDeclarationSyntax projection = Declaration(
            Source("Multiplayer/Client/Session/AuthenticatedClientSessionProjection.cs"),
            "AuthenticatedClientSessionProjection");

        MethodDeclarationSyntax[] entryPoints = projection.Members
            .OfType<MethodDeclarationSyntax>()
            .Where(method => method.ParameterList.Parameters.Any(parameter =>
                parameter.Type?.ToString() == "CanonicalSnapshot"))
            .Where(method => method.Identifier.ValueText != "ValidateSnapshot")
            .ToArray();
        Require(entryPoints.Length >= 2,
            "the client projection no longer has the snapshot entry points this"
            + " contract was written against");
        foreach (MethodDeclarationSyntax entryPoint in entryPoints)
        {
            if (!entryPoint.ToFullString().Contains(
                    "ValidateSnapshot(snapshot);", StringComparison.Ordinal))
                throw new InvalidOperationException(
                    "a snapshot reaches the client projection through "
                    + entryPoint.Identifier.ValueText
                    + " without being validated against its admission");
        }
        Require(
            projection.Members.OfType<MethodDeclarationSyntax>().All(method =>
                method.Identifier.ValueText != "ValidateSnapshotIdentity"),
            "the superseded ValidateSnapshotIdentity duplicate is back");
    }

    /// <summary>
    /// Every mutation context the gate can admit is a context something can
    /// actually enter.
    /// </summary>
    /// <remarks>
    /// A LoadApplication kind and a matching admission flag were declared with
    /// no producer: EnterLoad had no caller, so the
    /// CommandExecution | LoadApplication masks on the entity materializers
    /// could only ever be satisfied by their first half, and the gate looked
    /// more permissive than it was. Both are retired. If a load context is
    /// wanted again, its entry point comes back in the same change.
    /// </remarks>
    private static void EveryNativeMutationAdmissionHasAnEntryPoint()
    {
        string source = Source(
            "Multiplayer/GameBridge/Simulation/NativeMutationGate.cs");
        CompilationUnitSyntax root = Parse(source);

        string[] kinds = EnumMembers(root, "NativeMutationContextKind");
        string[] admissions = EnumMembers(root, "NativeMutationAdmission")
            .Where(name => name != "None")
            .ToArray();
        RequireSameSet(kinds, admissions,
            "a native mutation admission flag has no matching context kind");

        string[] constructed = kinds
            .Where(kind => source.Contains(
                "base(NativeMutationContextKind." + kind + ")",
                StringComparison.Ordinal))
            .ToArray();
        RequireSameSet(kinds, constructed,
            "a native mutation context kind has no concrete context that carries it");

        TypeDeclarationSyntax gate = Declaration(source, "NativeMutationGate");
        int entryPoints = gate.Members.OfType<MethodDeclarationSyntax>()
            .Count(method => method.Identifier.ValueText.StartsWith(
                "Enter", StringComparison.Ordinal)
                && method.Modifiers.Any(modifier =>
                    modifier.ValueText == "public"));
        Require(entryPoints == kinds.Length,
            "the native mutation gate has " + entryPoints + " public entry point(s)"
            + " for " + kinds.Length + " admissible context kind(s)");

        foreach (string relative in new[]
                 {
                     "Multiplayer/GameBridge/Entity/NativeMaterializers.cs",
                     "Multiplayer/GameBridge/Build/BuildingMaterializer.cs",
                     "Multiplayer/GameBridge/World/NativeEventContracts.cs"
                 })
        {
            foreach (string flag in ReferencedAdmissionFlags(Source(relative)))
            {
                if (flag != "None" && !kinds.Contains(flag, StringComparer.Ordinal))
                    throw new InvalidOperationException(
                        relative + " admits NativeMutationAdmission." + flag
                        + ", which no context can supply");
            }
        }
    }

    /// <summary>
    /// The entity descriptor payload codec keeps encode and decode in pairs.
    /// </summary>
    /// <remarks>
    /// EncodeElementResource is fully wired -- ProductionHostNativeCommandPlanner
    /// encodes a captured native spawn, the wire carries it, and
    /// ElementResourceEntityLifecycleMaterializer decodes it.
    /// EncodeGenericPrefab is not: the GenericPrefab family has a registered
    /// route, a native adapter, a materializer and a live decoder, and no host
    /// producer, because there is no HostNativeReceiverClassification for a
    /// generic prefab spawn and so no planner branch that could emit one. That
    /// is a feature with its consumer half finished, not dead code, so the
    /// encoder stays where the planner will need it. What this refuses is the
    /// codec drifting into a shape where one direction exists alone.
    /// </remarks>
    private static void EveryDescriptorCodecKeepsBothHalves()
    {
        TypeDeclarationSyntax codec = Declaration(
            Source("Multiplayer/GameBridge/Entity/EntityLifecycleExecutionCatalog.cs"),
            "EntityLifecycleDescriptorPayloadCodec");
        string[] encoded = CodecHalves(codec, "Encode");
        string[] decoded = CodecHalves(codec, "Decode");
        RequireSameSet(encoded, decoded,
            "an entity descriptor payload codec lost one of its two directions");
        Require(encoded.Length >= 2,
            "the entity descriptor payload codec no longer covers the families"
            + " this contract was written against");
    }

    /// <summary>
    /// Session work stays on the game thread. The one worker retires old files.
    /// </summary>
    /// <remarks>
    /// Not a style rule -- an invariant several owners are built on. The
    /// clearest case is ProductionSessionActivationOwner.PollAdmissionDeadline,
    /// which claims the deadline under its gate and then calls FailSession
    /// outside it. That is safe because every other FailSession caller does the
    /// same and because SetState retakes the gate on the way down, and it is
    /// only safe while there is one thread: transport events arrive on explicit
    /// polls (LiteNetLib runs with UnsyncedEvents off, Steam on RunCallbacks),
    /// UI actions arrive on Update, and the deadline poll is itself an Update.
    /// A worker may not enter these transitions. The sole exception below is
    /// an explicitly verified file-retirement callback with no Unity/session
    /// access; it cannot turn into a general scheduler for game work.
    /// </remarks>
    private static void ProductionStaysOnOneThread()
    {
        const string retirementOwner =
            "Multiplayer/GameBridge/Native/NativeWorldLoadOperationSlot.cs";
        VerifyFileRetirementWorkerIsIsolated(retirementOwner);
        string[] forbidden =
        [
            "new Thread(", "Task.Run(", "ThreadPool.", "Task.Factory",
            "UnsyncedEvents = true"
        ];
        var offenders = new List<string>();
        foreach (string path in Directory.EnumerateFiles(
                     Path.Combine(FindRepositoryRoot(), "ONI_Together"),
                     "*.cs", SearchOption.AllDirectories))
        {
            if (path.Contains(Path.DirectorySeparatorChar + "obj"
                    + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || path.Contains(Path.DirectorySeparatorChar + "bin"
                    + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                continue;
            string text = File.ReadAllText(path);
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(Path.Combine(
                    FindRepositoryRoot(), "ONI_Together", retirementOwner)),
                    StringComparison.Ordinal))
            {
                // Remove only the validated scheduling invocation, not this
                // file from the scan. A second worker here still fails.
                InvocationExpressionSyntax invocation = Parse(text).DescendantNodes()
                    .OfType<InvocationExpressionSyntax>()
                    .Single(node => node.Expression.ToString() == "ThreadPool.QueueUserWorkItem");
                text = text.Remove(invocation.SpanStart, invocation.Span.Length);
            }
            foreach (string token in forbidden)
                if (text.Contains(token, StringComparison.Ordinal))
                    offenders.Add(Path.GetFileName(path) + ": " + token);
        }
        Require(offenders.Count == 0,
            "the mod started a thread of its own, which invalidates the ungated"
            + " session-owner transitions: " + string.Join(", ", offenders));
    }

    private static void VerifyFileRetirementWorkerIsIsolated(string ownerPath)
    {
        CompilationUnitSyntax owner = Parse(Source(ownerPath));
        ObjectCreationExpressionSyntax retirement = owner.DescendantNodes()
            .OfType<ObjectCreationExpressionSyntax>()
            .Single(node => node.Type.ToString() == "SessionWorldDirectoryRetirement");
        Require(retirement.Ancestors().OfType<MethodDeclarationSyntax>().Single()
                .Identifier.ValueText == "RetireEarlierSessionWorlds",
            "the file-retirement worker moved outside the scoped cleanup entry point");
        SeparatedSyntaxList<ArgumentSyntax> arguments = retirement.ArgumentList!.Arguments;
        Require(arguments.Count == 2, "file-retirement callback contract changed");
        Require(Compact(arguments[0].Expression) ==
                "work=>{if(gameThread==null)work();elseThreadPool.QueueUserWorkItem(_=>work());}",
            "the sole worker schedules something other than the file-retirement delegate");
        Require(Compact(arguments[1].Expression) ==
                "warning=>{if(gameThread==null)Diagnostics.ProductionLog.LogWarning(warning);"
                + "elsegameThread.Post(_=>Diagnostics.ProductionLog.LogWarning(warning),null);}",
            "file-retirement warnings must return through the game-thread context");
        Require(owner.DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(node =>
                node.Identifier.ValueText == "gameThread"
                && node.Initializer != null
                && Compact(node.Initializer.Value) == "SynchronizationContext.Current"),
            "file-retirement lost the caller's game-thread context");

        string worker = Source("Multiplayer/GameBridge/Native/SessionWorldDirectoryRetirement.cs");
        RequireFileRetirementHasOnlyFileOperations(worker);
        // Keep the exception adversarial: neither a session mutation nor a
        // Unity property read is allowed to hide inside its otherwise pure IO.
        foreach (string forbiddenWorker in new[]
                 {
                     worker.Replace("Directory.Delete(retired, recursive: true);",
                         "Directory.Delete(retired, recursive: true); owner.SetState();",
                         StringComparison.Ordinal),
                     worker.Replace("Directory.Delete(retired, recursive: true);",
                         "Directory.Delete(retired, recursive: true); var game = Game.Instance;",
                         StringComparison.Ordinal)
                 })
        {
            bool refused = false;
            try { RequireFileRetirementHasOnlyFileOperations(forbiddenWorker); }
            catch (InvalidOperationException) { refused = true; }
            Require(refused, "the file-retirement exception admitted game work on its worker");
        }
    }

    private static void RequireFileRetirementHasOnlyFileOperations(string source)
    {
        CompilationUnitSyntax worker = Parse(source);
        string[] allowedMembers =
        [
            "Path.GetFullPath", "folders.Count", "captured.Length", "string.Equals",
            "StringComparison.Ordinal", "Directory.Exists", "Path.Combine",
            "Path.GetDirectoryName", "Guid.NewGuid", "Guid.NewGuid().ToString",
            "Directory.Move", "Directory.Delete", "error.GetBaseException",
            "error.GetBaseException().Message"
        ];
        foreach (MemberAccessExpressionSyntax access in worker.DescendantNodes()
                     .OfType<MemberAccessExpressionSyntax>())
            Require(allowedMembers.Contains(Compact(access), StringComparer.Ordinal),
                "file-retirement worker accessed a non-IO member: " + access);
        string[] allowedCalls = allowedMembers.Concat(
            new[] { "nameof", "_schedule", "Retire", "_warning" }).ToArray();
        foreach (InvocationExpressionSyntax call in worker.DescendantNodes()
                     .OfType<InvocationExpressionSyntax>())
            Require(allowedCalls.Contains(Compact(call.Expression), StringComparer.Ordinal),
                "file-retirement worker invoked a non-IO operation: " + call.Expression);
        foreach (ObjectCreationExpressionSyntax creation in worker.DescendantNodes()
                     .OfType<ObjectCreationExpressionSyntax>())
            Require(creation.Type.ToString() is "object" or "ArgumentNullException",
                "file-retirement worker constructed a non-IO type: " + creation.Type);
    }

    private static string Compact(SyntaxNode node)
        => string.Concat(node.DescendantTokens().Select(token => token.Text));

    private static string[] CodecHalves(
        TypeDeclarationSyntax codec, string direction)
        => codec.Members.OfType<MethodDeclarationSyntax>()
            .Select(method => method.Identifier.ValueText)
            .Where(name => name.StartsWith(direction, StringComparison.Ordinal)
                && name.Length > direction.Length)
            .Select(name => name.Substring(direction.Length))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

    private static IEnumerable<string> ReferencedAdmissionFlags(string source)
    {
        const string marker = "NativeMutationAdmission.";
        for (int index = source.IndexOf(marker, StringComparison.Ordinal);
             index >= 0;
             index = source.IndexOf(marker, index + 1, StringComparison.Ordinal))
        {
            int start = index + marker.Length;
            int end = start;
            while (end < source.Length
                && (char.IsLetterOrDigit(source[end]) || source[end] == '_'))
                end++;
            if (end > start) yield return source.Substring(start, end - start);
        }
    }

    private static string[] EnumMembers(CompilationUnitSyntax root, string name)
        => root.DescendantNodes().OfType<EnumDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == name)
            .Members.Select(member => member.Identifier.ValueText)
            .OrderBy(member => member, StringComparer.Ordinal)
            .ToArray();

    private static void RequireSameSet(
        string[] left, string[] right, string detail)
    {
        if (!left.OrderBy(v => v, StringComparer.Ordinal)
                .SequenceEqual(right.OrderBy(v => v, StringComparer.Ordinal),
                    StringComparer.Ordinal))
            throw new InvalidOperationException(
                detail + ": [" + string.Join(", ", left)
                + "] vs [" + string.Join(", ", right) + "]");
    }

    private static TypeDeclarationSyntax Declaration(string source, string typeName)
        => Parse(source).DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName);

    private static CompilationUnitSyntax Parse(string source)
        => CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in
                 new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start);
                 current != null;
                 current = current.Parent)
            {
                if (Directory.Exists(Path.Combine(current.FullName, "Shared"))
                    && Directory.Exists(
                        Path.Combine(current.FullName, "ONI_Together")))
                    return current.FullName;
            }
        }
        throw new InvalidOperationException(
            "ONI_Together repository root was not found");
    }
}
