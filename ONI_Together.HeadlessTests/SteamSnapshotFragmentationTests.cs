using System.Collections;
using System.Reflection;

namespace ONI_Together.HeadlessTests;

internal static class SteamSnapshotFragmentationTests
{
    private const int SteamMessageLimit = 512 * 1024;
    private const int LargePayloadLength = 2_279_877;
    private const string SteamNamespace =
        "ONI_Together.Multiplayer.Integration.Transport.Native.Steam";

    internal static int RunCli()
    {
        try
        {
            ProductionApi api = ProductionApi.Load();
            FragmentsStayWellUnderTheSteamMessageCeiling(api);
            LargePayloadRoundTripsAcrossFragments(api);
            SmallPayloadRoundTripsInOneFragment(api);
            OutOfOrderFragmentIsRejectedAndResetRecovers(api);
            Console.WriteLine("PASS Steam snapshot fragmentation");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL Steam snapshot fragmentation: " + error);
            return 1;
        }
    }

    /// <summary>
    /// A fragment is a fraction of Steam's per-message ceiling, not one byte
    /// under it.
    /// </summary>
    /// <remarks>
    /// This transport used to cut fragments at 512KB minus a header -- one byte
    /// below k_cbMaxSteamNetworkingSocketsMessageSizeSend. Two machines showed
    /// what that costs: the same 2.3MB world snapshot that LiteNetLib hands
    /// over in four seconds took sixty-nine over Steam on the one join that
    /// finished, and never arrived on the two that did not, while the small
    /// unfragmented admission on the very same connection was delivered every
    /// time. Half-megabyte reliable messages are the only thing on that path
    /// that the LAN leg does not also do.
    ///
    /// The pin is the ratio, not a literal: a later change may pick a different
    /// fragment size, but not one that walks back up to the ceiling.
    /// </remarks>
    private static void FragmentsStayWellUnderTheSteamMessageCeiling(
        ProductionApi api)
    {
        int ceiling = api.ReadTransferConstant("MaximumMessageBytes");
        int fragment = api.ReadTransferConstant("FragmentBytes");
        Require(ceiling == SteamMessageLimit,
            $"Steam's per-message ceiling is declared as {ceiling}, "
            + $"expected {SteamMessageLimit}");
        Require(fragment <= ceiling / 4,
            $"fragments are cut at {fragment} bytes, which is not comfortably "
            + $"below Steam's {ceiling}-byte per-message ceiling");

        IReadOnlyList<byte[]> fragments =
            api.Fragment(DeterministicPayload(LargePayloadLength), 0xF00DUL);
        Require(fragments.Count >= LargePayloadLength / fragment,
            "the large payload was cut into fewer fragments than its size allows");
        for (int index = 0; index < fragments.Count; index++)
        {
            Require(fragments[index].Length < fragment,
                $"fragment {index} is {fragments[index].Length} bytes; each "
                + $"fragment must be strictly below the declared {fragment}");
        }
    }

    private static void LargePayloadRoundTripsAcrossFragments(ProductionApi api)
    {
        byte[] payload = DeterministicPayload(LargePayloadLength);
        IReadOnlyList<byte[]> fragments = api.Fragment(payload, 0xA11CEUL);

        Require(fragments.Count > 1,
            "the 2,279,877-byte payload was not split into multiple fragments");
        RequireFragmentsBelowSteamLimit(fragments);

        object reassembler = api.CreateReassembler();
        byte[]? assembled = AcceptInOrder(api, reassembler, fragments);
        RequireBytes(payload, assembled,
            "large payload changed during fragmentation and reassembly");
    }

    private static void SmallPayloadRoundTripsInOneFragment(ProductionApi api)
    {
        byte[] payload = DeterministicPayload(4_093);
        IReadOnlyList<byte[]> fragments = api.Fragment(payload, 0x5A11UL);

        Require(fragments.Count == 1,
            "small payload must produce exactly one fragment");
        RequireFragmentsBelowSteamLimit(fragments);

        object reassembler = api.CreateReassembler();
        bool accepted = api.TryAccept(reassembler, fragments[0], out byte[]? output);
        Require(accepted, "the single small-payload fragment was not accepted");
        RequireBytes(payload, output,
            "small payload changed during fragmentation and reassembly");
    }

    private static void OutOfOrderFragmentIsRejectedAndResetRecovers(
        ProductionApi api)
    {
        byte[] payload = DeterministicPayload(LargePayloadLength);
        IReadOnlyList<byte[]> fragments = api.Fragment(payload, 0x0BADF00DUL);
        Require(fragments.Count > 1,
            "out-of-order test requires multiple fragments");

        object reassembler = api.CreateReassembler();
        bool accepted = api.TryAccept(reassembler, fragments[1], out byte[]? output);
        Require(!accepted && output == null,
            "an out-of-order fragment was accepted");

        api.Reset(reassembler);
        byte[]? assembled = AcceptInOrder(api, reassembler, fragments);
        RequireBytes(payload, assembled,
            "Reset did not restore complete in-order reassembly");
    }

    private static byte[]? AcceptInOrder(
        ProductionApi api,
        object reassembler,
        IReadOnlyList<byte[]> fragments)
    {
        byte[]? completed = null;
        for (int index = 0; index < fragments.Count; index++)
        {
            bool accepted = api.TryAccept(
                reassembler, fragments[index], out byte[]? output);
            bool isLast = index == fragments.Count - 1;
            Require(accepted == isLast,
                $"fragment {index} completion result was {accepted}, expected {isLast}");
            Require(isLast || output == null,
                $"fragment {index} produced output before the final fragment");
            if (isLast)
                completed = output;
        }
        return completed;
    }

    private static void RequireFragmentsBelowSteamLimit(
        IReadOnlyList<byte[]> fragments)
    {
        for (int index = 0; index < fragments.Count; index++)
        {
            Require(fragments[index].Length < SteamMessageLimit,
                $"fragment {index} is {fragments[index].Length} bytes; "
                + $"each fragment must be strictly below {SteamMessageLimit} bytes");
        }
    }

    private static byte[] DeterministicPayload(int length)
    {
        byte[] payload = new byte[length];
        for (int index = 0; index < payload.Length; index++)
            payload[index] = (byte)((index * 31 + index / 251) & 0xFF);
        return payload;
    }

    private static void RequireBytes(
        byte[] expected,
        byte[]? actual,
        string message)
    {
        Require(actual != null, message + ": output was null");
        Require(expected.AsSpan().SequenceEqual(actual), message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class ProductionApi
    {
        private readonly Type _transfer;
        private readonly MethodInfo _fragment;
        private readonly ConstructorInfo _reassemblerConstructor;
        private readonly MethodInfo _tryAccept;
        private readonly MethodInfo _reset;

        private ProductionApi(
            Type transfer,
            MethodInfo fragment,
            ConstructorInfo reassemblerConstructor,
            MethodInfo tryAccept,
            MethodInfo reset)
        {
            _transfer = transfer;
            _fragment = fragment;
            _reassemblerConstructor = reassemblerConstructor;
            _tryAccept = tryAccept;
            _reset = reset;
        }

        internal static ProductionApi Load()
        {
            Assembly assembly = LoadProductionAssembly();
            Type transfer = RequireType(assembly, SteamNamespace + ".SteamWireTransfer");
            Type reassembler = RequireType(
                assembly, SteamNamespace + ".SteamWireReassembler");
            MethodInfo fragment = RequireMethod(
                transfer, "Fragment", BindingFlags.Public | BindingFlags.Static,
                typeof(byte[]), typeof(ulong));
            MethodInfo tryAccept = RequireMethod(
                reassembler, "TryAccept", BindingFlags.Public | BindingFlags.Instance,
                typeof(byte[]), typeof(byte[]).MakeByRefType());
            MethodInfo reset = RequireMethod(
                reassembler, "Reset", BindingFlags.Public | BindingFlags.Instance);
            ConstructorInfo constructor = reassembler.GetConstructor(Type.EmptyTypes)
                ?? throw Missing("public parameterless constructor", reassembler.FullName!);
            return new ProductionApi(
                transfer, fragment, constructor, tryAccept, reset);
        }

        internal IReadOnlyList<byte[]> Fragment(byte[] payload, ulong transferId)
        {
            object? raw = _fragment.Invoke(null, new object[] { payload, transferId });
            if (raw is not IEnumerable enumerable)
                throw new InvalidOperationException(
                    "SteamWireTransfer.Fragment did not return an enumerable of byte arrays");
            List<byte[]> fragments = new();
            foreach (object? item in enumerable)
            {
                if (item is not byte[] fragment)
                    throw new InvalidOperationException(
                        "SteamWireTransfer.Fragment returned a non-byte-array item");
                fragments.Add(fragment);
            }
            Require(fragments.Count > 0,
                "SteamWireTransfer.Fragment returned no fragments");
            return fragments;
        }

        internal object CreateReassembler()
            => _reassemblerConstructor.Invoke(null);

        internal bool TryAccept(
            object reassembler,
            byte[] fragment,
            out byte[]? payload)
        {
            object?[] arguments = { fragment, null };
            object? raw = _tryAccept.Invoke(reassembler, arguments);
            if (raw is not bool accepted)
                throw new InvalidOperationException(
                    "SteamWireReassembler.TryAccept did not return bool");
            payload = arguments[1] as byte[];
            return accepted;
        }

        internal void Reset(object reassembler)
            => _reset.Invoke(reassembler, null);

        internal int ReadTransferConstant(string name)
        {
            FieldInfo field = _transfer.GetField(
                name, BindingFlags.NonPublic | BindingFlags.Public
                    | BindingFlags.Static)
                ?? throw Missing("transfer constant", name);
            object? value = field.GetRawConstantValue();
            if (value is not int declared)
                throw new InvalidOperationException(
                    "SteamWireTransfer." + name + " is not an int constant");
            return declared;
        }

        private static Assembly LoadProductionAssembly()
        {
            try
            {
                return Assembly.Load(new AssemblyName("ONI_Together"));
            }
            catch (Exception error)
            {
                throw new InvalidOperationException(
                    "could not load production assembly ONI_Together", error);
            }
        }

        private static Type RequireType(Assembly assembly, string fullName)
            => assembly.GetType(fullName, throwOnError: false)
               ?? throw Missing("public production type", fullName);

        private static MethodInfo RequireMethod(
            Type type,
            string name,
            BindingFlags flags,
            params Type[] parameters)
            => type.GetMethod(name, flags, binder: null, parameters, modifiers: null)
               ?? throw Missing("required public method", type.FullName + "." + name);

        private static InvalidOperationException Missing(string member, string name)
            => new($"missing {member}: {name}");
    }
}
