namespace ONI_Together.HeadlessTests;

internal static class SyncCatalogClassificationTests
{
    private static readonly SyncBuildVariant DebugMac = new(
        "Debug", "OS_MAC", new HashSet<string>(["DEBUG", "OS_MAC"]));

    private static readonly SyncBuildVariant ReleaseMac = new(
        "Release", "OS_MAC", new HashSet<string>(["OS_MAC"]));

    private static readonly SyncBuildVariant[] AllVariants =
    [
        DebugMac,
        new("Debug", "OS_WINDOWS", new HashSet<string>(["DEBUG", "OS_WINDOWS"])),
        new("Debug", "OS_LINUX", new HashSet<string>(["DEBUG", "OS_LINUX"])),
        new("Debug", "OS_FREEBSD", new HashSet<string>(["DEBUG", "OS_FREEBSD"])),
        ReleaseMac,
        new("Release", "OS_WINDOWS", new HashSet<string>(["OS_WINDOWS"])),
        new("Release", "OS_LINUX", new HashSet<string>(["OS_LINUX"])),
        new("Release", "OS_FREEBSD", new HashSet<string>(["OS_FREEBSD"]))
    ];

    private const string ClassificationSupport = """
        using System;
        public interface IPacket { }
        public interface IPacketSkipsRegistration { }
        public sealed class HarmonyPatchAttribute : Attribute
        {
            public HarmonyPatchAttribute() { }
            public HarmonyPatchAttribute(Type type, string method) { }
        }
        public sealed class HarmonyPostfixAttribute : Attribute { }
        public sealed class HarmonyPrefixAttribute : Attribute { }
        public static class PacketSender
        {
            public static void Send(IPacket packet) { }
        }
        public static class Target
        {
            public static void Receive() { }
        }
        """;

    public static void CatalogClassifiesPathOwnership()
    {
        var sources = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Shared/ClassificationSupport.cs"] = ClassificationSupport,
            ["DebugTools/UnitTests/UnitOnlyPatch.cs"] = Patch("UnitOnlyPatch"),
            ["Tests/TestsOnlyPatch.cs"] = Patch("TestsOnlyPatch"),
            ["UI/lib/VendorOnlyPatch.cs"] = Patch("VendorOnlyPatch"),
            ["Networking/ProductionPatch.cs"] = Patch("ProductionPatch")
        };
        SyncCatalogScan catalog = SyncSurfaceScanner.ScanCatalogSources(
            sources, new[] { DebugMac });

        EqualStatus(catalog, "UnitOnlyPatch", SyncEntryStatus.TestOnly);
        EqualStatus(catalog, "TestsOnlyPatch", SyncEntryStatus.TestOnly);
        EqualStatus(catalog, "VendorOnlyPatch", SyncEntryStatus.Vendor);
        EqualStatus(catalog, "ProductionPatch", SyncEntryStatus.Active);

        var first = new SyncVariantInput(DebugMac,
            new Dictionary<string, string>
            {
                ["Networking/StatusConflictPatch.cs"] = Patch("StatusConflictPatch")
            }, Array.Empty<string>());
        var second = new SyncVariantInput(ReleaseMac,
            new Dictionary<string, string>
            {
                ["Tests/StatusConflictPatch.cs"] = Patch("StatusConflictPatch")
            }, Array.Empty<string>());
        SyncCatalogScan conflict = SyncSurfaceScanner.ScanCatalogVariants([first, second]);
        SyncEntry[] matches = conflict.Entries.Where(entry =>
            entry.FullyQualifiedSymbol.Contains("StatusConflictPatch", StringComparison.Ordinal))
            .ToArray();
        bool separated = matches.Select(entry => entry.Status).Distinct().Count() > 1;
        bool rejected = conflict.Errors.Any(error =>
            error.Code.Contains("status", StringComparison.OrdinalIgnoreCase) ||
            error.Code.Contains("classification", StringComparison.OrdinalIgnoreCase));
        True(separated || rejected,
            "incompatible path statuses were silently merged across variants");

        LocalPresentationCallbacksAreNotSyncEventSubscriptions();
    }

    private static void LocalPresentationCallbacksAreNotSyncEventSubscriptions()
    {
        SyncCatalogScan catalog = SyncSurfaceScanner.ScanCatalogSources(
            new Dictionary<string, string>
            {
                ["Shared/KButton.cs"] = KButtonFixture,
                ["Multiplayer/Integration/Presentation/Widgets/LobbyButton.cs"] =
                    LobbyButtonFixture,
                ["Multiplayer/Integration/Presentation/MultiplayerLobbyDialog.cs"] =
                    PresentationCallbackFixture,
                ["Multiplayer/Integration/Transport/Native/Lan/LiteNetNativeTransportLifecycle.cs"] =
                    LiteNetSubscriptionFixture
            }, new[] { DebugMac });
        SyncEntry[] subscriptions = catalog.Entries
            .Where(entry => entry.Kind == SyncEntryKind.EventSubscribe).ToArray();

        True(subscriptions.Any(entry => entry.FullyQualifiedSymbol.Contains(
                "Multiplayer.Integration.Transport.Native.Lan.LiteNetNativeTransportLifecycle",
                StringComparison.Ordinal)),
            "LiteNet native transport event subscription was not catalogued");
        True(!subscriptions.Any(entry => EntryText(entry).Contains(
                "Multiplayer.Integration.Presentation.Widgets.LobbyButton.OnClick",
                StringComparison.Ordinal)),
            "local LobbyButton.OnClick callback was catalogued as EventSubscribe");
        True(!subscriptions.Any(entry => EntryText(entry).Contains(
                "KButton.onClick", StringComparison.Ordinal)),
            "local KButton.onClick callback was catalogued as EventSubscribe");
        True(!subscriptions.Any(entry => EntryText(entry).Contains(
                "KButton.onPointerEnter", StringComparison.Ordinal)),
            "local KButton.onPointerEnter callback was catalogued as EventSubscribe");
    }

    private const string KButtonFixture = """
        public sealed class KButton
        {
            public event System.Action onClick = delegate { };
            public event System.Action onPointerEnter = delegate { };
        }
        """;

    // Synthetic sources only: the scanner is fed this text directly and never
    // reads these paths from disk. The shape that matters is a UI widget whose
    // event lives in a *different* namespace from its subscriber -- that must
    // still classify as a local callback, not a sync EventSubscribe.
    private const string LobbyButtonFixture = """
        namespace ONI_Together.Multiplayer.Integration.Presentation.Widgets
        {
            public sealed class LobbyButton
            {
                public event System.Action OnClick = delegate { };
            }
        }
        """;

    private const string PresentationCallbackFixture = """
        using ONI_Together.Multiplayer.Integration.Presentation.Widgets;
        namespace ONI_Together.Multiplayer.Integration.Presentation
        {
            public sealed class MultiplayerLobbyDialog
            {
                public void Bind(LobbyButton button) => button.OnClick += OnClick;
                public static void OpenFromMainMenu() { }
                private void OnClick() { }
            }
            public static class MainMenuEntryPoint
            {
                public static void BindMultiplayerButton(KButton button)
                {
                    button.onPointerEnter += MarkMultiplayerButtonEntered;
                    button.onClick += MultiplayerLobbyDialog.OpenFromMainMenu;
                }
                private static void MarkMultiplayerButtonEntered() { }
            }
        }
        """;

    private const string LiteNetSubscriptionFixture = """
        namespace LiteNetLib
        {
            public sealed class EventBasedNetListener
            {
                public event System.Action PeerConnectedEvent = delegate { };
            }
        }
        namespace ONI_Together.Multiplayer.Integration.Transport.Native.Lan
        {
            public sealed class LiteNetNativeTransportLifecycle
            {
                public void Bind(LiteNetLib.EventBasedNetListener listener) =>
                    listener.PeerConnectedEvent += OnHostPeerConnected;
                private void OnHostPeerConnected() { }
            }
        }
        """;

    public static void RegisteredDisabledPropagatesToPacketSend()
    {
        SyncCatalogScan catalog = SyncSurfaceScanner.ScanCatalogSources(
            new Dictionary<string, string>
            {
                ["Networking/DisabledFixture.cs"] = ClassificationSupport + DisabledFixture
            }, new[] { DebugMac });

        SyncEntry disabledPatch = Find(catalog, "DisabledPatch.Postfix", SyncEntryKind.HarmonyPatch);
        SyncEntry disabledSend = Find(catalog, "DisabledPatch.Postfix", SyncEntryKind.PacketSend);
        Equal(SyncEntryStatus.RegisteredDisabled, disabledPatch.Status);
        Equal(SyncEntryStatus.RegisteredDisabled, disabledSend.Status);

        SyncEntry conditionalPatch = Find(catalog, "ConditionalPatch.Postfix", SyncEntryKind.HarmonyPatch);
        SyncEntry conditionalSend = Find(catalog, "ConditionalPatch.Postfix", SyncEntryKind.PacketSend);
        Equal(SyncEntryStatus.Active, conditionalPatch.Status);
        Equal(SyncEntryStatus.Active, conditionalSend.Status);
    }

    public static void CatalogRecordsReflectionPacketRegistrations()
    {
        SyncCatalogScan catalog = SyncSurfaceScanner.ScanCatalogSources(
            new Dictionary<string, string>
            {
                ["Networking/Packets/ReflectionPackets.cs"] = ReflectionPacketFixture
            }, new[] { DebugMac });
        SyncEntry[] registrations = catalog.Entries
            .Where(entry => entry.Kind == SyncEntryKind.PacketRegistration).ToArray();

        foreach (string packet in new[] { "ConcretePacket", "IndirectPacket" })
        {
            SyncEntry entry = registrations.SingleOrDefault(item =>
                item.FullyQualifiedSymbol.Contains(packet, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"missing PacketRegistration for {packet}");
            True(entry.Bootstrap.Contains("RegisterDefaults", StringComparison.Ordinal) ||
                entry.Bootstrap.Contains("AutoRegisterPackets", StringComparison.Ordinal),
                $"{packet} registration has no reflection bootstrap chain");
        }

        foreach (string excluded in new[] { "AbstractPacket", "InterfacePacket", "SkippedPacket" })
            True(!registrations.Any(item => item.FullyQualifiedSymbol.Contains(
                excluded, StringComparison.Ordinal)), $"excluded packet {excluded} was registered");
    }

    public static void PacketRegistrationNamesAreExact()
    {
        SyncCatalogScan catalog = SyncSurfaceScanner.ScanCatalogSources(
            new Dictionary<string, string>
            {
                ["Networking/Packets/FingerprintFixture.cs"] = FingerprintFixture
            }, new[] { DebugMac });
        SyncEntry[] registrations = catalog.Entries
            .Where(entry => entry.Kind == SyncEntryKind.PacketRegistration).ToArray();

        True(registrations.Any(entry => EntryText(entry).Contains(
            "RegisterDefaults", StringComparison.Ordinal)),
            "RegisterDefaults bootstrap was not catalogued");
        True(registrations.Any(entry => EntryText(entry).Contains(
            "AutoRegisterPackets", StringComparison.Ordinal)),
            "AutoRegisterPackets bootstrap was not catalogued");
        True(!registrations.Any(entry => EntryText(entry).Contains(
            "GetRegisteredPacketFingerprint", StringComparison.Ordinal)),
            "GetRegisteredPacketFingerprint was misclassified as PacketRegistration");
    }

    public static void ActualOniCatalogStatusClassification()
    {
        string root = FindRepositoryRoot();
        string gameLibs = ModAssemblyFixture.ResolveGameLibs();
        True(Directory.Exists(gameLibs), $"GameLibsFolder is unavailable: {gameLibs}");
        string project = Path.Combine(root, "ONI_Together", "ONI_Together.csproj");
        // Shared with the project-catalog audit, which scans the same project,
        // the same variants and the same game libs; see ActualOniCatalogFixture.
        (_, SyncCatalogScan catalog) =
            ActualOniCatalogFixture.Load(project, AllVariants, gameLibs);

        True(catalog.Entries.All(entry => entry.Status == SyncEntryStatus.Active),
            "actual catalog contains a non-active production entry");
        SyncEntry[] releaseEntries = catalog.Entries
            .Where(entry => entry.Variants.Any(variant =>
                variant.Configuration == "Release"))
            .ToArray();
        True(releaseEntries.Length > 0,
            "actual catalog contains no Release entries");
        // 21 with the loaded clothing callback transpiler; see the note in
        // ProductionCatalogCommandTests for what the scanner counts, for why
        // three targets patched from one loop are one entry, and for why
        // neither the entry stamp beside the wall-clock transpilers nor the
        // draw counter's PatchPrefix is one of them.
        // Exactly two paired worker-clock Patch sites, one dispatch-view Patch
        // site, and one stable entombed-item dispatch site were added; retain
        // exact counting and signature checks.
        // Two explicit research effects, speed refresh, and spawn defaults add four sites.
        // Preview isolation adds the factory and exact instantiation call sites.
        // Exact skill mastery installation adds one more production call site.
        // Assignment capture and its three execution-only effects add four.
        // Filter selection and suit-dock inputs/effects add seven exact sites.
        // Read-only thermal census adds four exact hook targets, verified by
        // VerifySharedMechanismHooks rather than exempted from ABI resolution.
        Equal(88, releaseEntries.Count(entry =>
            entry.Kind == SyncEntryKind.HarmonyPatch));
        ProductionCatalogCommandTests.VerifySharedMechanismHooks(catalog);
        Equal(1, releaseEntries.Count(entry =>
            entry.Kind == SyncEntryKind.EventPublish));
        SyncEntry[] coroutines = releaseEntries
            .Where(entry => entry.Kind == SyncEntryKind.Coroutine).ToArray();
        True(coroutines.Length > 0,
            "actual catalog has no production coroutine entry");
        // Both entries defer work off a world spawn, which is the only reason
        // production is allowed a coroutine at all: the host has to begin its
        // pending activation a frame after an unclaimed load, and a joiner has
        // to wait for the live bucket graph to finish registering before its
        // deterministic restore reads it.
        string[] permittedCoroutines =
        {
            "ProductionSessionActivationOwner.OnUnclaimedWorldSpawned",
            "NativeWorldLifecycleAdapter.GameOnSpawnPostfix",
        };
        True(coroutines.All(entry => permittedCoroutines.Any(permitted =>
                entry.FullyQualifiedSymbol.Contains(
                    permitted, StringComparison.Ordinal))),
            "actual catalog contains an unexpected active coroutine: " +
            string.Join(", ", coroutines.Select(entry => entry.FullyQualifiedSymbol)));
        True(releaseEntries.All(entry =>
                entry.Kind is SyncEntryKind.HarmonyPatch
                    or SyncEntryKind.EventPublish
                    or SyncEntryKind.EventSubscribe
                    or SyncEntryKind.Coroutine),
            "actual catalog contains an entry outside the current production boundary");
        // The transport's own carrier events, and one diagnostic that is not a
        // game event at all: Application.wantsToQuit/quitting is the only hook
        // that can distinguish a process asked to exit from outside (window
        // close, AppleScript, SIGTERM) from one that quit itself. Without it a
        // session whose process is simply gone is indistinguishable in the
        // evidence from one that deadlocked, and a two-machine run costs ten
        // minutes per attempt to guess between them.
        string[] permittedSubscriptions =
        {
            "Multiplayer.Integration.Transport.Native.Lan.LiteNetNativeTransportLifecycle",
            "Diagnostics.ProcessExitTrace",
        };
        True(releaseEntries
                .Where(entry => entry.Kind == SyncEntryKind.EventSubscribe)
                .All(entry => permittedSubscriptions.Any(permitted =>
                    entry.FullyQualifiedSymbol.Contains(
                        permitted, StringComparison.Ordinal))),
            "actual catalog contains an unexpected active event subscription: "
            + string.Join(", ", releaseEntries
                .Where(entry => entry.Kind == SyncEntryKind.EventSubscribe)
                .Select(entry => entry.FullyQualifiedSymbol)));
        True(catalog.Entries
                .Where(entry => entry.Variants.All(variant =>
                    variant.Configuration == "Debug"))
                .All(entry => entry.FullyQualifiedSymbol.StartsWith(
                        "ONI_Together.DebugTools.", StringComparison.Ordinal)
                    || entry.FullyQualifiedSymbol.StartsWith(
                        "ONI_Together.Diagnostics.FrameProbe.",
                        StringComparison.Ordinal)),
            "actual catalog contains an unexpected Debug-only sync entry");
    }

    private const string DisabledFixture = """
        [HarmonyPatch(typeof(Target), nameof(Target.Receive))]
        public static class DisabledPatch
        {
            [HarmonyPostfix]
            public static void Postfix()
            {
                return;
                PacketSender.Send(new DisabledPacket());
            }
        }
        public sealed class DisabledPacket : IPacket { }
        [HarmonyPatch(typeof(Target), nameof(Target.Receive))]
        public static class ConditionalPatch
        {
            [HarmonyPostfix]
            public static void Postfix(bool enabled)
            {
                if (enabled) return;
                PacketSender.Send(new ConditionalPacket());
            }
        }
        public sealed class ConditionalPacket : IPacket { }
        """;

    private const string ReflectionPacketFixture = """
        public interface IPacket { }
        public interface IPacketSkipsRegistration { }
        public interface IInheritedPacket : IPacket { }
        public sealed class ConcretePacket : IPacket { }
        public sealed class IndirectPacket : IInheritedPacket { }
        public abstract class AbstractPacket : IPacket { }
        public interface InterfacePacket : IPacket { }
        public sealed class SkippedPacket : IPacket, IPacketSkipsRegistration { }
        public static class PacketRegistry
        {
            public static void RegisterDefaults() { }
        }
        public static class PacketRegistrationHelper
        {
            public static void AutoRegisterPackets() { }
        }
        public static class ReflectionBootstrap
        {
            public static void Start()
            {
                PacketRegistry.RegisterDefaults();
                PacketRegistrationHelper.AutoRegisterPackets();
            }
        }
        """;

    private const string FingerprintFixture = """
        public interface IPacket { }
        public sealed class FingerprintPacket : IPacket { }
        public static class PacketRegistry
        {
            public static void RegisterDefaults() { }
            public static int GetRegisteredPacketFingerprint() => 0;
        }
        public static class PacketRegistrationHelper
        {
            public static void AutoRegisterPackets() { }
        }
        public static class FingerprintBootstrap
        {
            public static void Start()
            {
                PacketRegistry.RegisterDefaults();
                PacketRegistrationHelper.AutoRegisterPackets();
                _ = PacketRegistry.GetRegisteredPacketFingerprint();
            }
        }
        """;

    private static string Patch(string name)
    {
        return $$"""
            [HarmonyPatch(typeof(Target), nameof(Target.Receive))]
            public static class {{name}}
            {
                [HarmonyPostfix]
                public static void Postfix()
                {
                    PacketSender.Send(new {{name}}Packet());
                }
            }
            public sealed class {{name}}Packet : IPacket { }
            """;
    }

    private static SyncEntry Find(SyncCatalogScan catalog, string symbol, SyncEntryKind kind)
    {
        return catalog.Entries.Single(entry => entry.Kind == kind &&
            entry.FullyQualifiedSymbol.Contains(symbol, StringComparison.Ordinal));
    }

    private static void EqualStatus(
        SyncCatalogScan catalog, string symbol, SyncEntryStatus expected)
    {
        SyncEntry[] entries = catalog.Entries
            .Where(entry => EntryText(entry).Contains(symbol, StringComparison.Ordinal))
            .ToArray();
        True(entries.Length > 0, $"{symbol} has no catalog entries");
        True(entries.All(entry => entry.Status == expected),
            $"{symbol} expected all entries {expected}, actual " +
            string.Join(", ", entries.Select(entry => entry.Status)));
    }

    private static string EntryText(SyncEntry entry)
    {
        return string.Join("\n", entry.FullyQualifiedSymbol,
            entry.ResolvedTargetSignature, entry.Bootstrap);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            DirectoryInfo? directory = new(start);
            while (directory is not null)
            {
                if (Directory.Exists(Path.Combine(directory.FullName, "Shared")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "ONI_Together")))
                    return directory.FullName;
                directory = directory.Parent;
            }
        }
        throw new InvalidOperationException("ONI Together repository root was not found");
    }

    private static void True(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private static void Equal<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"expected {expected}, actual {actual}");
    }
}
