using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// Pins the per-band cell census: what it names, where it is read, and that
/// its budgets are spent in the canonical order rather than in the order this
/// process happened to reach its seals in.
/// </summary>
/// <remarks>
/// The grid residue is one band. Band 12 of 16 differs by a flat 102.20 kg,
/// median over 37 paired seals, 1.3 kg of drift across all of them, with the
/// band's occupied-cell count equal on both peers -- so the same cells are
/// occupied and their masses sum to a constant apart. That is either a handful
/// of cells differing by a lot or every cell differing by a little, and those
/// are different defects. A band total reads identically in both cases, which
/// is why the band instrument has gone as far as it can.
///
/// The census names each band's heaviest movable cells so an offline diff of
/// two peers' reports can separate them, and it rides its own query because
/// the sample response it would otherwise ride is projected at 912,082 bytes
/// against a 1 MiB cap with a 128 KiB reserve -- 5,422 bytes of headroom for a
/// payload of about 5 KB per seal, paid 128 times over.
///
/// Two things here are worth more than the payload. The row budget is spent by
/// the shared canonical rank, not by a per-process counter: that defect has now
/// been found three times in this probe and each time it filled one peer's
/// payload and emptied the other's. And the selection is a total order, so two
/// peers holding equal grids report equal rows and a difference in the rows is
/// a difference in the grid rather than in how the two tables were evicted.
/// </remarks>
internal static class GridCellCensusRegressionTests
{
    internal static void Verify()
    {
        VerifyTheCensusIsRegisteredAndReadOnItsOwnQuery();
        VerifyTheBudgetsAreSpentInCanonicalOrder();
        VerifyEveryPayloadBudgetIsRespent();
        VerifyTheNamedCellsAreATotalOrder();
        VerifyTheCensusResponseFitsItsOwnBudget();
        VerifyTheGridIsWalkedOnce();
        VerifyTheBandElementReadingCarriesNoFloat();
        VerifyTheTwoElementSourcesAreComparedAndReported();
        VerifySealedElementCells();
        VerifyScalarDigests();
    }

    private static void VerifyScalarDigests()
    {
        string source = DebugTool(ProbeFile);
        SyntaxNode syntax = DebugSyntax(source);
        var members = new List<string>();
        foreach (string name in new[] { "Bands", "FnvOffsetBasis", "FnvPrime" })
            members.Add(syntax.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(field => field.Declaration.Variables.Any(variable =>
                    variable.Identifier.ValueText == name)).ToString());
        foreach (string name in new[] { "NewScalarDigest", "MixCellValue", "Mix", "ScalarRecord" })
            members.Add(Method(source, name));
        Type probe = Compile("ScalarDigests", "namespace ONI_Together.DebugTools.AgentControl {"
            + "public static class Probe {" + string.Join("\n", members) + ScalarDriver + "}}");
        Require((bool)probe.GetMethod("Exercise")!.Invoke(null, [])!,
            "scalar digests lost position, bit precision, or component isolation");
        Type budget = CompileBudget();
        SpendBudget(budget, 900L, 30L, 30L, 2100L);
        Require((int)budget.GetMethod("ComponentsHeld")!.Invoke(null, [])! == 32,
            "scalar digests were stripped with the first-four-seal row budget");
    }

    private const string ScalarDriver = """
        private static ulong Digest(int[] cells, uint[] values) {
            ulong hash = NewScalarDigest()[0];
            for (int i = 0; i < cells.Length; i++) MixCellValue(ref hash, cells[i], values[i]);
            return hash;
        }
        private static uint Bits(float value) => (uint)BitConverter.SingleToInt32Bits(value);
        public static bool Exercise() {
            int[] cells = { 10, 11 };
            // Equal sums, different cells: both redistribution and permutation.
            ulong mass = Digest(cells, new[] { Bits(1f), Bits(3f) });
            ulong redistributed = Digest(cells, new[] { Bits(2f), Bits(2f) });
            ulong temp = Digest(cells, new[] { Bits(300f), Bits(302f) });
            ulong permuted = Digest(cells, new[] { Bits(302f), Bits(300f) });
            if (mass == redistributed || temp == permuted) return false;
            if (Digest(new[] { 11, 12 }, new[] { Bits(1f), Bits(3f) }) == mass) return false;
            if (Digest(cells, new uint[] { 0, 0 }) == Digest(cells, new uint[] { 0, 0x80000000 })) return false;
            ulong idx = Digest(cells, new uint[] { 0, 255 });
            ulong count = Digest(cells, new uint[] { 4, 8 });
            ulong world = Digest(cells, new uint[] { 0, 1 });
            ulong[] original = { mass, temp, idx, count, world };
            ulong[] changed = { redistributed, permuted, Digest(cells, new uint[] { 255, 0 }),
                Digest(cells, new uint[] { 6, 6 }), Digest(cells, new uint[] { 1, 0 }) };
            string[] names = { "massBitsDigest", "temperatureBitsDigest", "diseaseIdxDigest",
                "diseaseCountDigest", "worldIdxDigest" };
            var baseline = ScalarRecord(original[0], original[1], original[2], original[3], original[4]);
            for (int component = 0; component < names.Length; component++) {
                var values = (ulong[])original.Clone(); values[component] = changed[component];
                var record = ScalarRecord(values[0], values[1], values[2], values[3], values[4]);
                for (int key = 0; key < names.Length; key++)
                    if (((string)record[names[key]] != (string)baseline[names[key]]) != (key == component))
                        return false;
            }
            return true;
        }
        """;

    private static void VerifySealedElementCells()
    {
        string source = DebugTool(ProbeFile);
        var syntax = DebugSyntax(source);
        var members = new List<string>();
        foreach (string name in new[] { "Bands", "ElementBandCellLimit" })
            members.Add(syntax.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(field => field.Declaration.Variables.Any(variable =>
                    variable.Identifier.ValueText == name)).ToString());
        foreach (string name in new[] { "ElementBandStart", "ElementBandSlots",
                     "StoreElement", "SealedElementBand", "StoreTemperature", "SealedTemperatureBand" })
            members.Add(Method(source, name));
        members.Add(DebugSyntax(DebugTool(CensusFile)).DescendantNodes()
            .OfType<FieldDeclarationSyntax>().Single(field =>
                field.Declaration.Variables.Any(variable => variable.Identifier.ValueText
                    == "CensusResponseBudgetBytes")).ToString());
        Type codec = Compile("SealedElements", "namespace ONI_Together.DebugTools.AgentControl {"
            + "public static class Probe {" + string.Join("\n", members) + ElementDriver + "}}");
        Require((bool)codec.GetMethod("Exercise")!.Invoke(null, [])!,
            "sealed element codec or irregular band mapping failed");
        int maxBytes = (int)codec.GetMethod("MaxBytes")!.Invoke(null, [])!;
        Require(4 * maxBytes + 64 * 1024 < (int)codec.GetMethod("Budget")!.Invoke(null, [])!,
            "four exact element bands exceed the response budget");
        Require((bool)codec.GetMethod("TemperatureExercise")!.Invoke(null, [])!,
            "sealed temperature bits lost byte order, last-bit precision, or mask mapping");
        int temperatureBytes = (int)codec.GetMethod("MaxTemperatureBytes")!.Invoke(null, [])!;
        Require(4 * temperatureBytes + 4096 < (int)codec.GetMethod("Budget")!.Invoke(null, [])!,
            "four maximum temperature bands exceed the response budget");
        var censusSyntax = DebugSyntax(DebugTool(CensusFile));
        // Look at identifiers and calls, not diagnostic strings containing API
        // names. Interpolated expressions still contain real identifier nodes.
        Require(!HasGridReference(censusSyntax), "census must not directly read live Grid state");
        Require(!HasGridReference(DebugSyntax("class C { string A() => \"Grid.Temperature[0]\"; }"))
                && HasGridReference(DebugSyntax("class C { string A() => $\"{Grid.Temperature[0]}\"; }")),
            "Grid reference guard must distinguish literal text from executable interpolation");
        foreach (string name in new[] { "ReadTemperatures", "ReadElements" })
        {
            var reader = censusSyntax.DescendantNodes().OfType<MethodDeclarationSyntax>()
                .Single(method => method.Identifier.ValueText == name);
            Require(!reader.DescendantNodes().OfType<InvocationExpressionSyntax>()
                    .Any(call => call.Expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
                        .Any(identifier => identifier.Identifier.ValueText.StartsWith("Capture", StringComparison.Ordinal))),
                name + " must project retained seals without recapturing live state");
        }
        Type budget = CompileBudget();
        SpendBudget(budget, 900L, 30L, 30L, 2100L);
        Require((string)budget.GetMethod("ElementsHeld")!.Invoke(null, [])!
                == "900,930,960,990",
            "exact elements must retain the same first four post-anchor seals as rows");
        Require((string)budget.GetMethod("TemperaturesHeld")!.Invoke(null, [])!
                == "900,930,960,990",
            "temperatures must retain the same first four canonical seals");
        budget.GetMethod("Capture")!.Invoke(null, [2L, 3000L, 3000L]);
        Require((string)budget.GetMethod("ElementsHeld")!.Invoke(null, [])! == "3000",
            "exact elements from an old generation leaked into a new one");
        Require((string)budget.GetMethod("TemperaturesHeld")!.Invoke(null, [])! == "3000",
            "exact temperatures from an old generation leaked into a new one");
    }

    private static bool HasGridReference(Microsoft.CodeAnalysis.SyntaxNode syntax)
        => syntax.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>()
            .Any(identifier => identifier.Identifier.ValueText == "Grid");

    private const string ElementDriver = """
        public static bool Exercise() {
            // Height not divisible by 16, and a cell count ending mid-row.
            for (int height = 1; height <= 39; height++) {
                int width = 7, cells = width * height - 3;
                int seen = 0;
                for (int band = 0; band < Bands; band++) {
                    int first = ElementBandStart(width, height, band);
                    int slots = ElementBandSlots(width, height, cells, band);
                    for (int offset = 0; offset < slots; offset++) {
                        int cell = first + offset;
                        if (cell / width * Bands / height != band || cell >= cells)
                            return false;
                        seen++;
                    }
                }
                if (seen != cells) return false;
            }
            var bytes = new byte[20]; var valid = new byte[2];
            StoreElement(bytes, valid, 0, 0);
            StoreElement(bytes, valid, 8, 0xFEDC);
            StoreElement(bytes, valid, 9, 65535);
            StoreElement(bytes, valid, 10, 42); // truncated: cannot corrupt last entry
            var seal = SealedElementBand(10, 16, 160, 0, bytes, valid, "table");
            bytes[0] = 42; // retained text must not alias the capture buffers
            var decoded = Convert.FromBase64String((string)seal["indices"]);
            var mask = Convert.FromBase64String((string)seal["valid"]);
            return decoded[0] == 0 && decoded[16] == 0xDC && decoded[17] == 0xFE
                && decoded[18] == 255 && decoded[19] == 255
                && mask[0] == 1 && mask[1] == 3
                && (int)seal["droppedSlots"] == 0;
        }
        public static bool TemperatureExercise() {
            int[] values = { 0, unchecked((int)0x80000000), 0x43960000, 0x43960001, 0x7FC12345 };
            var bytes = new byte[values.Length * 4];
            var valid = new byte[] { 0x1D }; // offset 1 invalid, including explicit -zero bits
            for (int i = 0; i < values.Length; i++)
                StoreTemperature(bytes, i, BitConverter.Int32BitsToSingle(values[i]));
            StoreTemperature(bytes, values.Length, 999f);
            var seal = SealedTemperatureBand(values.Length, 16, values.Length * 16,
                0, bytes, valid);
            bytes[0] = 255; valid[0] = 0;
            var decoded = Convert.FromBase64String((string)seal["bits"]);
            var mask = Convert.FromBase64String((string)seal["valid"]);
            for (int i = 0; i < values.Length; i++) {
                int bits = decoded[i*4] | decoded[i*4+1] << 8
                    | decoded[i*4+2] << 16 | decoded[i*4+3] << 24;
                if (bits != values[i]) return false;
            }
            return decoded[8] == 0 && decoded[9] == 0 && decoded[10] == 0x96 && decoded[11] == 0x43
                && decoded[12] == 1 && mask[0] == 0x1D
                && (int)seal["capturedSlotCount"] == values.Length
                && (int)seal["droppedSlots"] == 0;
        }
        public static int MaxTemperatureBytes() {
            var seal = SealedTemperatureBand(ElementBandCellLimit + 1, 16,
                (ElementBandCellLimit + 1) * 16, 0,
                new byte[ElementBandCellLimit * 4], new byte[(ElementBandCellLimit + 7) / 8]);
            if ((int)seal["droppedSlots"] != 1) throw new Exception("lost temperature truncation");
            return System.Text.Encoding.UTF8.GetByteCount(seal.ToString());
        }
        public static int Budget() => CensusResponseBudgetBytes;
        public static int MaxBytes() {
            var seal = SealedElementBand(ElementBandCellLimit + 1, 16,
                (ElementBandCellLimit + 1) * 16, 0,
                new byte[ElementBandCellLimit * 2],
                new byte[(ElementBandCellLimit + 7) / 8], "FFFFFFFFFFFFFFFF");
            if ((int)seal["droppedSlots"] != 1) throw new Exception("lost truncation");
            return System.Text.Encoding.UTF8.GetByteCount(seal.ToString());
        }
        """;

    /// <summary>
    /// The per-band element reading cannot be moved by a mass difference.
    /// </summary>
    /// <remarks>
    /// This is the whole reason it exists. Every other whole-band and
    /// whole-grid quantity in the probe is mass, temperature or a count of
    /// cells carrying mass, and the band digest that does mix
    /// <c>Grid.ElementIdx</c> mixes the exact float bits of mass and
    /// temperature alongside it -- so it differs on a last-bit rounding and can
    /// never say that two peers' elements agree. Two peers could differ on
    /// thousands of cells' elements and every number this project reports would
    /// be identical, provided the mass and the occupancy matched.
    ///
    /// So the element digest has to be over the element indices alone, the
    /// phase counts have to come from the element rather than from
    /// <c>Grid.Solid</c>, and both have to be taken before the walk's
    /// <c>mass &lt;= 0</c> branch -- a relabelled vacuum cell carries no mass
    /// and is exactly the case the mass instruments are blind to.
    /// </remarks>
    private static void VerifyTheBandElementReadingCarriesNoFloat()
    {
        string capture = Uncommented(Method(DebugTool(ProbeFile), "Capture"));
        int mix = capture.IndexOf("Mix(ref bandElement[band]",
            StringComparison.Ordinal);
        Require(mix > 0,
            "the per-band element digest is gone: the band digests mix the "
            + "float bits of mass and temperature, so without this nothing in "
            + "this project can say that two peers' elements agree");
        int massBranch = capture.IndexOf("if (mass <= 0f) continue;",
            StringComparison.Ordinal);
        Require(massBranch > 0 && mix < massBranch,
            "the element reading moved behind the walk's mass branch, so a "
            + "cell relabelled without gaining mass -- which is the case every "
            + "other quantity here is blind to -- is no longer counted");
        Require(capture.IndexOf("bandPhase[band * PhaseCount",
                    StringComparison.Ordinal) is int phase
                && phase > 0 && phase < massBranch,
            "the per-band phase counts are gone or sit behind the mass "
            + "branch, so a band's empty cells are no longer counted and the "
            + "five buckets no longer cover the band");
        // The element digest is a separate accumulator on purpose. Mixing it
        // into the band digest would put the float bits back into it.
        int digestLine = capture.IndexOf("Mix(ref bandElement[band]",
            StringComparison.Ordinal);
        int digestEnd = capture.IndexOf(';', digestLine);
        string mixed = capture.Substring(digestLine, digestEnd - digestLine);
        foreach (string forbidden in new[]
                 { "SingleToInt32Bits", "Mass", "Temperature" })
            Require(!mixed.Contains(forbidden, StringComparison.Ordinal),
                "the per-band element digest mixes " + forbidden
                + ", which makes it differ on a last-bit rounding and unable "
                + "to say the elements agree: " + mixed);
        // The walk's phase increment has to come off the per-element table.
        // Reading Grid.Solid there instead compiles, counts every cell, keeps
        // the five buckets summing, and quietly answers a question about
        // element identity with the contents of a second mass-derived buffer.
        int elementBlock = capture.IndexOf("int elementIdx = Grid.ElementIdx[cell];",
            StringComparison.Ordinal);
        string block = capture.Substring(
            elementBlock, massBranch - elementBlock);
        Require(block.Contains("phases[elementIdx]", StringComparison.Ordinal),
            "the walk no longer files a cell by its element's own phase, so "
            + "the per-band phase counts are a second reading of a mass buffer "
            + "rather than a reading of what the cells are made of");
        foreach (string forbidden in new[] { "Grid.Solid", "Grid.Mass" })
            Require(!block.Contains(forbidden, StringComparison.Ordinal),
                "the walk's element block reads " + forbidden + ", which folds "
                + "the element reading back into the buffers it exists to be "
                + "independent of");
        string phases = Uncommented(Method(DebugTool(ProbeFile), "ElementPhases"));
        Require(!phases.Contains("Grid.", StringComparison.Ordinal),
            "the phase table is built from the grid rather than from the "
            + "loaded element table, which folds the element reading back into "
            + "the buffers it is meant to be independent of");
        foreach (string asked in new[]
                 { "IsVacuum", "IsSolid", "IsLiquid", "IsGas" })
            Require(phases.Contains(asked, StringComparison.Ordinal),
                "the phase table no longer asks the element for " + asked
                + ", so a band's disagreement can no longer be shaped");
        Require(phases.IndexOf("IsVacuum", StringComparison.Ordinal)
                < phases.IndexOf("IsGas", StringComparison.Ordinal),
            "vacuum is tested after gas, so every empty cell in the world is "
            + "filed as gas and the vacuum bucket reads as zero");
    }

    /// <summary>
    /// The two element sources are compared, and both are reported.
    /// </summary>
    /// <remarks>
    /// Driven rather than asserted about. The comparison and the spelling are
    /// arithmetic over a table and two references, so they can be lifted out
    /// and exercised here instead of waiting for a two-machine run to disagree
    /// about them -- which is the only other way this would ever be checked,
    /// and it costs ten minutes an attempt.
    ///
    /// The four cases are the four readings a row can carry: the sources agree
    /// and the row is an id; they disagree and the row is both coordinates; the
    /// mirror holds an element the table does not carry at all, which is -1;
    /// and the index resolves to nothing, which is the null slot
    /// <c>ElementLoader.FinaliseElementsTable</c> leaves behind rather than
    /// removing.
    /// </remarks>
    private static void VerifyTheTwoElementSourcesAreComparedAndReported()
    {
        Type probe = CompileElementSources();
        string Sources(int index, int mirror)
            => (string)probe.GetMethod("Sources")!.Invoke(null, [index, mirror])!;
        Require(Sources(1, 1) == "Oxygen",
            "two sources naming the same element no longer report the id");
        Require(Sources(1, 2) == "1!=2",
            "two sources naming different elements no longer report both "
            + "coordinates, which is the reading that separates a stale mirror "
            + "from a real divergence");
        Require(Sources(1, -1) == "1!=-1",
            "a cell whose mirror slot is empty no longer reports as one");
        Require(Sources(2, -2) == "2!=-1",
            "a mirror holding an element the loaded table does not carry no "
            + "longer reports as -1, which is the strongest statement about "
            + "the mirror this row can make");
        Require(Sources(3, 3) == "3!=-1",
            "an index resolving to a null table slot reported agreement: "
            + "FinaliseElementsTable skips a null rather than removing it, so "
            + "an in-range index can hand back nothing");
        Require(Sources(9, 1) == "9!=1",
            "an out-of-range element index reported agreement");
        Require(Sources(5, 5) == "LiquidCarbonDioxide",
            "an element id at the declared width was clamped: "
            + Sources(5, 5));
        Require(Sources(7, 7) == "VeryLongModdedEleme",
            "the element id is no longer clamped to the width the response "
            + "projection multiplies, so the priced field is a hope rather "
            + "than a bound: " + Sources(7, 7));
        Require(((string)probe.GetMethod("Phases")!.Invoke(null, [])!)
                == "4,0,1,2,3,4",
            "the phase table no longer files a null slot, vacuum, a solid, a "
            + "liquid, a gas and an element with no phase into the five "
            + "declared buckets in that order: "
            + probe.GetMethod("Phases")!.Invoke(null, []));
        Require(((string)probe.GetMethod("Record")!.Invoke(null, [])!)
                == "000000000000002A|7,8,9,10,11|3|10:1!=2;11:2!=-1",
            "the band element record no longer assembles its five counts, its "
            + "skew count and its skew rows into the keys they are named and "
            + "priced by: " + probe.GetMethod("Record")!.Invoke(null, []));
        Require(((string)probe.GetMethod("Skew")!.Invoke(null, [])!)
                == "10,11,12,13",
            "a band's skew rows are no longer the first few in ascending cell "
            + "order, so two peers holding the same skew name different rows: "
            + probe.GetMethod("Skew")!.Invoke(null, []));
    }

    /// <summary>
    /// The element comparison and its spelling, lifted out of the probe.
    /// </summary>
    /// <remarks>
    /// The game types are stubbed down to what the lifted code actually
    /// touches: an element's id and its four phase questions, the loader's
    /// table, and the grid's element buffer. Everything that decides an answer
    /// -- the clamp, the null guards, the id comparison, the -1 -- is the
    /// production source's own text.
    /// </remarks>
    private static Type CompileElementSources()
    {
        SyntaxNode syntax = DebugSyntax(DebugTool(ProbeFile));
        var members = new List<string>();
        foreach (string name in new[]
                 {
                     "ElementIdCharacterLimit", "MirrorSkewRowsPerBand",
                     "PhaseVacuum", "PhaseSolid", "PhaseLiquid", "PhaseGas",
                     "PhaseUnresolved", "PhaseCount",
                 })
            members.Add(syntax.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(field => field.Declaration.Variables
                    .Any(variable => variable.Identifier.ValueText == name))
                .ToString());
        foreach (string name in new[]
                 {
                     "ElementSources", "SameElement", "ElementAt", "IndexOf",
                     "ElementTable", "ElementPhases", "OfferSkew",
                     "ElementRecord", "SkewRow",
                 })
            members.Add(Method(DebugTool(ProbeFile), name));
        return Compile("ElementSources", ElementStubs
            + "namespace ONI_Together.DebugTools.AgentControl {\n"
            + "public static class Probe {\n" + string.Join("\n", members) + "\n"
            + ElementSourceDriver + "}}");
    }

    private const string ElementStubs = """
        public enum SimHashes { Void, Oxygen, ContaminatedOxygen, Vacuum,
            Water, LiquidCarbonDioxide, Creature, VeryLongModdedElementId,
            Unobtainium }
        public sealed class Element {
            public SimHashes id;
            public bool IsVacuum, IsSolid, IsLiquid, IsGas;
        }
        public static class ElementLoader {
            public static System.Collections.Generic.List<Element> elements;
        }
        public static class Grid { public static ushort[] ElementIdx; }
        """;

    /// <summary>
    /// A six-slot element table with every shape the guards are written for.
    /// </summary>
    /// <remarks>
    /// Index 3 is null on purpose: <c>FinaliseElementsTable</c> skips a null
    /// entry rather than removing it, so an in-range index can resolve to
    /// nothing and a bounds check alone is not a guard. Index 6 is an element
    /// answering to no phase, and index 4 is one the mirror can hold while the
    /// table does not, which is what -1 is for.
    /// </remarks>
    private const string ElementSourceDriver = """
        private static Element Make(SimHashes id, string phase) => new Element {
            id = id, IsVacuum = phase == "vacuum", IsSolid = phase == "solid",
            IsLiquid = phase == "liquid", IsGas = phase == "gas" };
        private static void Load() {
            ElementLoader.elements = new System.Collections.Generic.List<Element> {
                Make(SimHashes.Vacuum, "vacuum"), Make(SimHashes.Oxygen, "gas"),
                Make(SimHashes.Water, "liquid"), null,
                Make(SimHashes.ContaminatedOxygen, "solid"),
                Make(SimHashes.LiquidCarbonDioxide, "liquid"),
                Make(SimHashes.Creature, "none"),
                Make(SimHashes.VeryLongModdedElementId, "solid") };
        }
        public static string Sources(int elementIdx, int mirrorIdx) {
            Load();
            Element held = mirrorIdx == -2
                ? Make(SimHashes.Unobtainium, "solid")
                : mirrorIdx < 0 || mirrorIdx >= ElementLoader.elements.Count
                    ? null : ElementLoader.elements[mirrorIdx];
            return ElementSources(elementIdx, held);
        }
        public static string Phases() {
            Load();
            Element[] table = ElementTable();
            byte[] phases = ElementPhases(new Element[] { null, table[0],
                table[4], table[2], table[1], table[6] });
            return string.Join(",", phases);
        }
        public static string Record() {
            Load();
            Grid.ElementIdx = new ushort[16];
            Grid.ElementIdx[10] = 1;
            Grid.ElementIdx[11] = 2;
            int[] bandPhase = new int[PhaseCount] { 7, 8, 9, 10, 11 };
            int[] cells = new int[MirrorSkewRowsPerBand];
            Element[] held = new Element[MirrorSkewRowsPerBand];
            cells[0] = 10; held[0] = ElementLoader.elements[2];
            cells[1] = 11; held[1] = null;
            JObject record = ElementRecord(0, 42UL, bandPhase, 3, cells, held, 2);
            return record["digest"] + "|" + record["vacuum"] + ","
                + record["solid"] + "," + record["liquid"] + ","
                + record["gas"] + "," + record["unresolved"] + "|"
                + record["mirrorSkew"] + "|"
                + string.Join(";", ((JArray)record["mirrorSkewCells"])
                    .Select(row => (string)row));
        }
        public static string Skew() {
            int[] cells = new int[MirrorSkewRowsPerBand];
            Element[] held = new Element[MirrorSkewRowsPerBand];
            int[] kept = new int[1];
            for (int cell = 10; cell < 10 + MirrorSkewRowsPerBand + 3; cell++)
                OfferSkew(cells, held, kept, 0, cell, null);
            return string.Join(",", cells);
        }
        """;

    private const string CensusFile = "AgentControl/AgentGridCellCensus.cs";
    private const string ProbeFile = "AgentControl/AgentGridDigestProbe.cs";
    private const string TraceFile = "AgentControl/AgentSolidWriteTrace.cs";

    /// <summary>
    /// Recorded inside the canonical seal, read through <c>grid_cells</c>.
    /// </summary>
    /// <remarks>
    /// Both halves matter and they have failed separately. A payload recorded
    /// and never read is evidence nobody can claim -- that happened here when
    /// the bucket snapshots left the sample response without arriving anywhere.
    /// A payload read but recorded outside the seal is worse: the two peers
    /// claim a query at different instants, so an unaligned read cannot tell a
    /// real divergence from having looked a moment apart.
    /// </remarks>
    private static void VerifyTheCensusIsRegisteredAndReadOnItsOwnQuery()
    {
        string queries = Uncommented(File.ReadAllText(Path.Combine(
            Directory.GetCurrentDirectory(),
            "ONI_Together/DebugTools/DebugMenu.AgentQueries.cs")));
        Require(queries.Contains("\"grid_cells\", ", StringComparison.Ordinal)
                || queries.Contains("\"grid_cells\",\n", StringComparison.Ordinal),
            "the grid_cells query is routed but not advertised in the "
            + "capability catalog, so an agent cannot discover it");
        Require(queries.Contains(
                "AgentGridCellCensus.Read(request, args)",
                StringComparison.Ordinal),
            "nothing reads the per-band cell census, so the canonical "
            + "recording is evidence nobody can claim");
        // Routed ahead of the guard that refuses parameters, not behind it.
        // The band selector is the whole point of the solid dump, and a query
        // routed after that guard answers `--args '{\"band\": 12}'` with
        // invalid_selector no matter what its own parsing does.
        Require(queries.IndexOf("if (name == \"grid_cells\")",
                       StringComparison.Ordinal)
                < queries.IndexOf("does not accept parameters",
                       StringComparison.Ordinal),
            "grid_cells is routed behind the no-parameter guard, so its band "
            + "selector can never be reached");
        string watch = Uncommented(DebugTool("AgentControl/AgentCellSampleWatch.cs"));
        Require(watch.Contains("AgentGridCellCensus.Record(", StringComparison.Ordinal),
            "the census is no longer recorded inside the seal the cells are "
            + "sampled at, so the two peers' reports are not comparable");
        Require(watch.Contains("AgentGridCellCensus.Reset();", StringComparison.Ordinal),
            "arming the watch no longer clears the census, so a second "
            + "session reads the first one's seals");
        // The census is filled by the same grid walk. A second walk of every
        // cell in the world, inside the canonical tick, for a payload that is a
        // function of the same reads, is the shape that once cost this mod
        // thirty-three frames a second.
        Require(watch.Contains("AgentGridDigestProbe.Capture(bandCells)",
                StringComparison.Ordinal),
            "the census no longer rides the grid walk that was already "
            + "happening, which makes it a second whole-world scan on the "
            + "canonical path");
    }

    /// <summary>
    /// Two peers that armed sampling at different ticks keep the same seals
    /// and the same rows.
    /// </summary>
    /// <remarks>
    /// This is the falsifiable form of the rule. A budget spent on a
    /// per-process capture index does not fail any assertion about one peer --
    /// it fails only when two peers are compared, which is why it survived
    /// three times here. So the check drives two arming histories through the
    /// production budget and compares the answers.
    /// </remarks>
    private static void VerifyTheBudgetsAreSpentInCanonicalOrder()
    {
        Type probe = CompileBudget();
        const long joinPoint = 900L;
        string early = SpendBudget(probe, joinPoint, 30L, 30L, 2100L);
        string late = SpendBudget(probe, joinPoint, 30L, 810L, 2100L);
        string atJoin = SpendBudget(probe, joinPoint, 30L, 900L, 2100L);
        Require(early == late && late == atJoin,
            "two peers that armed sampling at different ticks kept different "
            + "seals or different rows:\n  armed at 30:  " + early
            + "\n  armed at 810: " + late + "\n  armed at 900: " + atJoin);
        // And the answer is the earliest post-anchor seals, not merely a
        // consistent one: an equal-but-wrong rule would pass the line above.
        Require(early.StartsWith("retained=900,930,960,", StringComparison.Ordinal),
            "the retained seals no longer start at the join point: " + early);
        Require(early.Contains("top=900,930,960,990", StringComparison.Ordinal),
            "the named rows are not on the four earliest seals at or after "
            + "the join point: " + early);
    }

    /// <summary>
    /// Runs one peer's sampling history through the extracted budget.
    /// </summary>
    private static string SpendBudget(
        Type probe, long joinPoint, long cadence, long armedAt, long until)
    {
        probe.GetMethod("Reset")!.Invoke(null, null);
        for (long tick = armedAt; tick <= until; tick += cadence)
            // The anchor is 0 until the join-point tick has been executed, and
            // both peers learn it at the same canonical tick.
            probe.GetMethod("Capture")!.Invoke(null,
                [1L, tick, tick >= joinPoint ? joinPoint : 0L]);
        return (string)probe.GetMethod("Held")!.Invoke(null, null)!;
    }

    /// <summary>
    /// The row payload is taken away by a pass that is re-run, not decided once
    /// at capture, and no per-process count reaches the decision.
    /// </summary>
    private static void VerifyEveryPayloadBudgetIsRespent()
    {
        string census = DebugTool(CensusFile);
        string record = Uncommented(Method(census, "Record"));
        string respend = Uncommented(Method(census, "RespendRowBudget"));
        Require(respend.Contains("band[\"top\"] = null", StringComparison.Ordinal),
            "the named rows are decided once, at capture, and never revisited "
            + "-- the anchor moves when a join point lands, and a budget that "
            + "is not re-spent stays spent on the seals this process reached "
            + "first");
        Require(respend.Contains("CensusRowLimit", StringComparison.Ordinal)
                && respend.Contains("Rank(anchor", StringComparison.Ordinal),
            "the row budget is re-spent by something other than the shared "
            + "canonical rank");
        Require(!Uncommented(census).Contains("_captures", StringComparison.Ordinal)
                && !record.Contains("_retained.Count >", StringComparison.Ordinal)
                && !record.Contains("_retained.Count <", StringComparison.Ordinal),
            "a per-process capture count reached the census budget, which is "
            + "the defect this probe has produced three times");
        Require(record.Contains("DropForeignGenerations(canonicalGeneration);",
                    StringComparison.Ordinal)
                && record.Contains("DropSealsBeforeAnchor(anchor);",
                    StringComparison.Ordinal)
                && record.IndexOf("DropSealsBeforeAnchor(anchor);",
                       StringComparison.Ordinal)
                   < record.IndexOf("Rank(anchor, tick)", StringComparison.Ordinal),
            "the capture ranks a seal against a retained set it has not yet "
            + "narrowed to this generation and this anchor");
        // The three lines the extracted driver repeats. Everything else it
        // spends is the production source's own, so these are what tie the
        // driver's answer to the capture's behaviour.
        Require(record.Contains(
                    "if (Rank(anchor, tick) >= CanonicalCensusLimit) return;",
                    StringComparison.Ordinal)
                && record.Contains("EvictBeyondBudget(anchor);",
                    StringComparison.Ordinal)
                && record.Contains("RespendRowBudget(anchor);",
                    StringComparison.Ordinal),
            "the capture no longer admits, evicts and re-spends the way the "
            + "extracted driver does, so the driver is answering for code "
            + "that is not running");
        // The ranking rule itself has exactly one definition, and this is now
        // its third spender.
        Require(Uncommented(census).Contains("CanonicalSealDistance.RowRank(",
                    StringComparison.Ordinal)
                && Uncommented(census).Contains("CanonicalSealDistance.Of(",
                    StringComparison.Ordinal)
                && !Uncommented(census).Contains("Math.Abs(", StringComparison.Ordinal),
            "the census carries its own copy of the distance arithmetic, and "
            + "two copies of a ranking rule are two rules");
    }

    /// <summary>
    /// The named cells are selected and ordered by a total order.
    /// </summary>
    /// <remarks>
    /// Without one, two peers holding identical grids can report the same eight
    /// cells in different orders, or a different eight out of a set of equal
    /// masses, purely from the order their tables were evicted in -- and an
    /// offline diff would then read a difference that is not in the world.
    /// </remarks>
    private static void VerifyTheNamedCellsAreATotalOrder()
    {
        Type probe = CompileSelection();
        Require(Select(probe, [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11],
                    [12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1])
                == "0@12,1@11,2@10,3@9,4@8,5@7,6@6,7@5",
            "descending offers did not keep the heaviest eight");
        Require(Select(probe, [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11],
                    [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12])
                == "11@12,10@11,9@10,8@9,7@8,6@7,5@6,4@5",
            "ascending offers -- the worst case for the table -- did not keep "
            + "the heaviest eight");
        // Ties keep the lowest cell indices, because the table fills in
        // ascending cell order and eviction goes to the later of two equals.
        Require(Select(probe, [0, 1, 2, 3, 4, 5, 6, 7, 8, 9],
                    [5, 5, 5, 5, 5, 5, 5, 5, 5, 5])
                == "0@5,1@5,2@5,3@5,4@5,5@5,6@5,7@5",
            "a band of equal-mass cells reported a set that depends on how "
            + "many equal cells followed rather than on the grid");
        // Which of two equally-light slots is evicted decides which cell
        // survives, and a table that evicts the earlier one keeps the higher
        // cell index -- so two peers reporting the same masses would name
        // different cells. Nothing above this line separates the two: it takes
        // a band whose lightest mass is held by more than one cell.
        Require(Select(probe, [0, 1, 2, 3, 4, 5, 6, 7, 8],
                    [5, 5, 9, 9, 9, 9, 9, 9, 6])
                == "2@9,3@9,4@9,5@9,6@9,7@9,8@6,0@5",
            "the table evicted the earlier of two equally-light slots, so the "
            + "cell it keeps depends on insertion order rather than on the "
            + "grid");
        Require(Select(probe, [10, 11, 12, 13], [5, 9, 5, 9])
                == "11@9,13@9,10@5,12@5",
            "equal masses were not ordered by ascending cell, so two peers "
            + "with equal grids can report the same cells in different orders");
        Require(Select(probe, [4], [7]) == "4@7",
            "a band holding fewer cells than the row budget reported padding");
        Require(Select(probe, [], []) == "",
            "a band with no movable mass reported rows");
    }

    private static string Select(Type probe, int[] cells, float[] masses)
        => (string)probe.GetMethod("Select")!.Invoke(null, [cells, masses])!;

    /// <summary>
    /// The census response fits its own budget with room to spare.
    /// </summary>
    /// <remarks>
    /// Unlike the retained bucket snapshots, this one is projectable: every
    /// term is a declared constant read out of the production source, and every
    /// field is priced by name against the key set the code actually writes.
    /// The budget stays in the production code anyway, because a projection is
    /// a claim about the source and the budget is a measurement of the bytes --
    /// and when they disagree the reader gets a shorter answer with a count of
    /// what was dropped rather than a refused response.
    /// </remarks>
    private static void VerifyTheCensusResponseFitsItsOwnBudget()
    {
        SyntaxNode census = CellSampleWatchRegressionTests.DebugFile(CensusFile);
        SyntaxNode probe = CellSampleWatchRegressionTests.DebugFile(ProbeFile);
        SyntaxNode writes = CellSampleWatchRegressionTests.DebugFile(TraceFile);
        int seals = CellSampleWatchRegressionTests.Constant(
            census, "CanonicalCensusLimit");
        int rowSeals = CellSampleWatchRegressionTests.Constant(
            census, "CensusRowLimit");
        int budget = (int)CompileBudget().GetMethod("Budget")!.Invoke(null, [])!;
        Require(budget <= 960 * 1024,
            "census budget no longer leaves at least 64 KiB below the 1 MiB wire cap");
        int bands = CellSampleWatchRegressionTests.Constant(probe, "Bands");
        int perBand = CellSampleWatchRegressionTests.Constant(
            probe, "TopCellsPerBand");
        int dumpRows = CellSampleWatchRegressionTests.Constant(
            probe, "SolidDumpRowLimit");
        int writeRows = CellSampleWatchRegressionTests.Constant(
            writes, "RetainedRowLimit");
        int burstRows = CellSampleWatchRegressionTests.Constant(
            writes, "BurstRowLimit");
        int legend = CellSampleWatchRegressionTests.Constant(
            writes, "ElementLegendLimit");
        int elementName = CellSampleWatchRegressionTests.Constant(
            writes, "ElementNameLimit");

        // `"<cell>:<element>:<milligrams>:<millikelvin>",` -- seven digits of
        // cell index, three of element, nine and nine of the two quantities,
        // three colons, two quotes and a comma. Priced at forty-eight.
        const int NamedCellBytes = 48;
        // `"<cell>:<simIdx>!=<mirrorIdx>",` -- seven digits of cell index,
        // five and five of the two table coordinates, a colon, the separator,
        // two quotes and a comma. Priced at thirty-two.
        const int SkewRowBytes = 32;
        int skewRows = CellSampleWatchRegressionTests.Constant(
            probe, "MirrorSkewRowsPerBand");
        int phases = CellSampleWatchRegressionTests.Constant(
            probe, "PhaseCount");
        // A band is CellCount / 16 cells, so five digits covers every world the
        // game ships and the five counts together cover every cell of the band
        // exactly once.
        int elements = CellSampleWatchRegressionTests.SumPrices(
            "a band element record",
            CellSampleWatchRegressionTests.Body(probe, "ElementRecord"),
        [
            // Sixteen hex digits, two quotes, the key and a comma.
            ("digest", 30),
            ("vacuum", 18), ("solid", 17), ("liquid", 18), ("gas", 15),
            ("unresolved", 22),
            ("mirrorSkew", 22),
            ("mirrorSkewCells", 20 + skewRows * SkewRowBytes),
        ]);
        Require(phases == 5,
            "the band element record no longer counts five phase buckets, so "
            + "the five priced counts and the code have drifted apart: "
            + phases);
        // The same row with a canonical tick and an operation code in front:
        // seven more digits, one more, and two more colons. Priced at sixty.
        const int WriteRowBytes = 60;
        int components = CellSampleWatchRegressionTests.SumPrices(
            "independent scalar digests",
            CellSampleWatchRegressionTests.Body(probe, "ScalarRecord"),
        [
            // Key + 16 hex digits + quotes, colon and comma; SumPrices also
            // reserves separators/braces. Every field is tied to production.
            ("massBitsDigest", 36), ("temperatureBitsDigest", 43),
            ("diseaseIdxDigest", 38), ("diseaseCountDigest", 40),
            ("worldIdxDigest", 36),
        ]);
        int band = CellSampleWatchRegressionTests.SumPrices(
            "a band census record",
            CellSampleWatchRegressionTests.Body(probe, "Named"),
        [
            ("band", 12), ("fluidMass", 34), ("fluidCells", 22),
            ("heavyCells", 22),
            // The other side of the Solid branch, measured rather than
            // deduced. Paid on every band of every retained seal, which is why
            // it is priced here and not waved through.
            ("solidMass", 34), ("solidCells", 22),
            // Element identity, which every other key in this record is blind
            // to: they are all mass, temperature or a count of cells carrying
            // mass, and a relabel that moves no mass moves none of them. Paid
            // on every band of every retained seal and never stripped, because
            // a skew that first appears twenty seals in is the whole finding
            // and a stripped payload would report it as a number with nowhere
            // to go.
            ("elements", elements),
            ("components", 15 + components),
            // The rows are priced separately: they ride only the earliest
            // ranked seals, and this key is `null` on every other one.
            ("top", 10),
        ]);
        int dump = CellSampleWatchRegressionTests.SumPrices(
            "the band solid dump",
            CellSampleWatchRegressionTests.Body(probe, "CaptureBandSolidDump"),
        [
            ("band", 12), ("firstRow", 18), ("lastRow", 17),
            ("solidMass", 34), ("solidCells", 22), ("dropped", 18),
            // Priced below against the declared row limit.
            ("rows", 10),
        ]) + dumpRows * NamedCellBytes;
        // The busiest tick's own rows, kept beside the capped stream because a
        // count of 930 refused writes names no cell. Priced against its own
        // declared limit, and it is the reason the per-tick cap did not have
        // to be widened: this record is paid once, that cap is paid on every
        // retained tick.
        //
        // Paid twice over, because the response carries two of these records
        // over two windows -- the ticks at or after the anchor, which two peers
        // can pair, and the whole generation, which carries the pre-anchor
        // event the first is required to discard. One method, two calls, so one
        // price and a multiplier rather than two lists to keep in step.
        const int BurstRecords = 2;
        int burst = CellSampleWatchRegressionTests.SumPrices(
            "the solid write burst record",
            CellSampleWatchRegressionTests.Body(writes, "CaptureBurst"),
        [
            // `"scope":"atOrAfterAnchor",` -- the longer of the two window
            // names, which is what a bound has to be priced at.
            ("scope", 30),
            ("tick", 18), ("count", 20), ("rowLimit", 20), ("truncated", 21),
            ("comparable", 26),
            // Priced below against the declared row limit.
            ("rows", 10),
        ]) + burstRows * WriteRowBytes;
        int rowPayload = (writeRows + BurstRecords * burstRows) * WriteRowBytes
                         + dumpRows * NamedCellBytes;
        // `"29": "SlimeMold",` -- three digits of index, up to the declared
        // name limit of characters, four quotes, a colon, a comma and a space.
        int legendEntry = 11 + elementName;
        int trace = CellSampleWatchRegressionTests.SumPrices(
            "the solid write trace",
            CellSampleWatchRegressionTests.Body(writes, "Capture"),
        [
            ("enabled", 18), ("error", 96), ("canonicalGeneration", 26),
            ("anchorTick", 26), ("sealedTick", 26), ("rowLimit", 20),
            ("perTickLimit", 24), ("dropped", 22),
            ("saturatedTicks", 30), ("saturatedTick", 29),
            ("saturatedRows", 29), ("unstamped", 24),
            // What an absent row means on this peer. Without these, "no rows
            // at tick 120" is a peer that never ran that tick, a peer that ran
            // it with no grid, and a peer that ran it and wrote nothing, all
            // at once -- and the first two are the instrument rather than the
            // colony.
            ("firstSealedTick", 32), ("gridLiveTick", 28),
            // The index in a row is a coordinate in this installation's loaded
            // element set, and the legend is what turns it into a name. Named
            // beside the rows rather than inside them because the same handful
            // of elements repeat: one entry per distinct element against 24
            // bytes on each of the retained and burst rows.
            ("elements", legend * legendEntry), ("elementsDropped", 34),
            ("count", 16),
            // Priced above and below against their declared row limits.
            ("burstSinceAnchor", burst), ("burstWholeGeneration", burst),
            ("rows", 10),
        ]) + writeRows * WriteRowBytes;
        int seal = CellSampleWatchRegressionTests.SumPrices("a census seal",
            CellSampleWatchRegressionTests.Body(census, "Record"),
        [
            ("canonicalGeneration", 26), ("tick", 18), ("phase", 26),
            ("anchorTick", 26), ("anchorDistance", 30),
            ("bands", bands * band),
            ("thermalObjects", 24),
        ]);
        int envelope = CellSampleWatchRegressionTests.SumPrices(
            "the grid_cells response",
            CellSampleWatchRegressionTests.Body(census, "Read"),
        [
            ("count", 16), ("dropped", 18), ("budgetBytes", 26),
            // Priced above, because these are what the guard is for.
            ("seals", 0), ("solidDump", 0), ("solidWrites", 0),
        ]);
        // Two halves, because the response has two kinds of payload and only
        // one of them gives way. The retained seals are the flatness reading
        // and the trim drops them whole, farthest from the anchor first, so a
        // seal set sized to just fit loses span rather than losing a field.
        // The dump and the write trace are what the reader asked for, and they
        // are bounded by their own declared row limits.
        //
        // Holding each under half is stronger than holding the sum under the
        // whole: it says the read-time payloads can never push a seal out, so
        // the trim is a measurement backstop rather than a working part.
        int retained = envelope + seals * seal
            + rowSeals * bands * perBand * NamedCellBytes
            + rowSeals * CellSampleWatchRegressionTests.Constant(
                DebugSyntax(DebugTool("AgentControl/AgentThermalProbe.cs")), "MaximumSnapshotBytes");
        Require(retained < budget / 2,
            "the retained seals are over half the " + budget + "-byte "
            + "grid_cells budget at " + retained + " bytes, which leaves the "
            + "read-time trim deciding how much span the reading gets");
        Require(dump + trace < budget / 2,
            "the band solid dump and the solid write trace together claim "
            + (dump + trace) + " bytes of the " + budget + "-byte grid_cells "
            + "budget, which is more than the half the retained seals do not "
            + "use -- a full dump would then drop the seals the flatness "
            + "reading is taken over");
        // Every declared row limit has to reach the arithmetic. The three
        // ceilings below only catch a projection that is too *large*: a term
        // dropped from the sum makes the projection smaller and every ceiling
        // pass, while the response goes on spending the bytes. So the payload
        // the row limits describe is added up once more, independently, and
        // the projection has to cover it.
        Require(dump + trace >= rowPayload,
            "the projection lost a row-limit term: " + (dump + trace)
            + " bytes against " + rowPayload + " of declared rows alone. A "
            + "projection that understates itself passes every ceiling here "
            + "and the response still spends the bytes.");
        int projected = retained + dump + trace;
        Require(projected < budget,
            "the grid_cells response would exceed its own " + budget
            + "-byte budget at a full retained set: " + projected
            + " bytes. The read-time trim would then silently drop seals the "
            + "reading needs.");
    }

    /// <summary>
    /// The census costs no second pass over the world.
    /// </summary>
    /// <remarks>
    /// The probe already walks every cell of the grid inside the canonical
    /// tick's critical path. A second walk for the census would double that,
    /// and this project has lost thirty-three frames a second once to a
    /// per-frame whole-scene scan. The rows are therefore selected during the
    /// walk and built once per band afterwards, never per cell.
    /// </remarks>
    private static void VerifyTheGridIsWalkedOnce()
    {
        string capture = Uncommented(Method(DebugTool(ProbeFile), "Capture"));
        Require(Count(capture, "for (int cell = 0; cell < cells; cell++)") == 1,
            "the grid probe no longer walks the cells exactly once");
        int walk = capture.IndexOf("for (int cell = 0; cell < cells; cell++)",
            StringComparison.Ordinal);
        int emit = capture.IndexOf("for (int band = 0; band < Bands; band++)",
            walk, StringComparison.Ordinal);
        Require(emit > walk,
            "the per-band records are no longer built after the walk");
        Require(capture.IndexOf("Named(", StringComparison.Ordinal) > emit,
            "a band record is built inside the per-cell walk, which pays a "
            + "per-band cost ninety thousand times over");
        // One compare for a cell that does not make the table, which is what
        // nearly every cell does. Ordering on insert would pay the ordering
        // cost per cell instead of per band.
        string offer = Uncommented(Method(DebugTool(ProbeFile), "Offer"));
        Require(!offer.Contains("Order(", StringComparison.Ordinal),
            "the heaviest-cell table is ordered on every insert, which moves "
            + "a per-band cost onto the per-cell path");
    }

    private static int Count(string text, string needle)
    {
        int total = 0;
        for (int index = text.IndexOf(needle, StringComparison.Ordinal);
             index >= 0;
             index = text.IndexOf(needle, index + 1, StringComparison.Ordinal))
            total++;
        return total;
    }

    /// <summary>
    /// The census budget arithmetic, lifted out of the probe and out of the
    /// shared ranking rule, with a driver that spends it as the capture does.
    /// </summary>
    /// <remarks>
    /// The driver repeats the admission check and nothing else: the ranking,
    /// the eviction, the re-spending and the constants are the production
    /// source's own, and the admission sequence is pinned textually in
    /// VerifyEveryPayloadBudgetIsRespent. Everything that needs a game type --
    /// the anchor lookup -- stays behind, because none of it decides which seal
    /// is kept.
    /// </remarks>
    private static Type CompileBudget()
    {
        SyntaxNode syntax = DebugSyntax(DebugTool(CensusFile));
        var members = new List<string>();
        foreach (string name in new[] { "CanonicalCensusLimit", "CensusRowLimit", "CensusResponseBudgetBytes" })
            members.Add(syntax.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(field => field.Declaration.Variables
                    .Any(variable => variable.Identifier.ValueText == name))
                .ToString());
        members.Add("private static JArray _retained = new JArray();");
        foreach (string name in new[]
                 {
                     "Rank", "DropForeignGenerations", "DropSealsBeforeAnchor",
                     "EvictBeyondBudget", "RespendRowBudget",
                 })
            members.Add(Method(DebugTool(CensusFile), name));
        string shared = DebugSyntax(DebugTool("AgentControl/CanonicalSealDistance.cs"))
            .DescendantNodes().OfType<ClassDeclarationSyntax>().Single().ToString()
            .Replace("internal static", "public static", StringComparison.Ordinal);
        return Compile("CensusBudget",
            "namespace ONI_Together.DebugTools.AgentControl {\n" + shared + "\n"
            + "public static class Probe {\n" + string.Join("\n", members) + "\n"
            + BudgetDriver + "}}");
    }

    private const string BudgetDriver = """
        public static int Budget() => CensusResponseBudgetBytes;
        public static int ComponentsHeld() => _retained.Count(seal => seal["bands"][0]["components"] != null);
        public static void Reset() { _retained = new JArray(); }
        public static void Capture(long generation, long tick, long anchor) {
            DropForeignGenerations(generation);
            DropSealsBeforeAnchor(anchor);
            if (Rank(anchor, tick) >= CanonicalCensusLimit) return;
            _retained.Add(new JObject {
                ["canonicalGeneration"] = generation, ["tick"] = tick,
                ["anchorTick"] = anchor,
                ["anchorDistance"] = CanonicalSealDistance.Of(anchor, tick),
                ["bands"] = new JArray(new JObject {
                    ["band"] = 0, ["top"] = new JArray("row"),
                    ["elementCells"] = new JObject { ["indices"] = "AAA=" },
                    ["temperatureCells"] = new JObject { ["bits"] = "AAAAAA==" },
                    ["components"] = new JObject { ["massBitsDigest"] = "0000000000000000" } }),
            });
            EvictBeyondBudget(anchor);
            RespendRowBudget(anchor);
        }
        public static string TemperaturesHeld() {
            return string.Join(",", _retained
                .Where(seal => seal["bands"][0]["temperatureCells"] != null)
                .Select(seal => (long)seal["tick"]).OrderBy(tick => tick));
        }
        public static string ElementsHeld() {
            return string.Join(",", _retained
                .Where(seal => seal["bands"][0]["elementCells"] != null)
                .Select(seal => (long)seal["tick"]).OrderBy(tick => tick));
        }
        public static string Held() {
            return "retained=" + string.Join(",", _retained
                    .Select(seal => (long)seal["tick"]).OrderBy(tick => tick))
                + ";top=" + string.Join(",", _retained
                    .Where(seal => seal["bands"][0]["top"] != null
                        && seal["bands"][0]["top"].Type != JTokenType.Null)
                    .Select(seal => (long)seal["tick"])
                    .OrderBy(tick => tick));
        }
        """;

    /// <summary>
    /// The heaviest-cell selection, lifted out of the grid walk.
    /// </summary>
    /// <remarks>
    /// Three methods and one constant, none of which touches a game type: the
    /// selection is arithmetic over two arrays, and that is exactly why it can
    /// be driven here rather than asserted about on a two-machine run.
    /// </remarks>
    private static Type CompileSelection()
    {
        SyntaxNode syntax = DebugSyntax(DebugTool(ProbeFile));
        var members = new List<string>
        {
            syntax.DescendantNodes().OfType<FieldDeclarationSyntax>()
                .Single(field => field.Declaration.Variables.Any(variable =>
                    variable.Identifier.ValueText == "TopCellsPerBand"))
                .ToString(),
        };
        foreach (string name in new[] { "Offer", "Weakest", "Order" })
            members.Add(Method(DebugTool(ProbeFile), name));
        return Compile("CensusSelection",
            "namespace ONI_Together.DebugTools.AgentControl {\n"
            + "public static class Probe {\n" + string.Join("\n", members) + "\n"
            + SelectionDriver + "}}");
    }

    private const string SelectionDriver = """
        public static string Select(int[] cells, float[] masses) {
            int[] topCell = new int[TopCellsPerBand];
            float[] topMass = new float[TopCellsPerBand];
            int[] kept = new int[1];
            int[] weakest = new int[1];
            for (int index = 0; index < cells.Length; index++)
                Offer(topCell, topMass, kept, weakest, 0, cells[index], masses[index]);
            Order(topCell, topMass, 0, kept[0]);
            return string.Join(",", Enumerable.Range(0, kept[0])
                .Select(rank => topCell[rank] + "@" + topMass[rank]));
        }
        """;

    private static Type Compile(string label, string body)
    {
        string source = "using System; using System.Linq; "
            + "using System.Collections.Generic; using Newtonsoft.Json.Linq;\n"
            + body;
        string game = System.Xml.Linq.XDocument.Load("Directory.Build.props.user")
            .Descendants("GameLibsFolder").Single().Value;
        string json = Path.Combine(game, "Newtonsoft.Json.dll");
        Assembly.LoadFrom(json);
        var trusted = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator).Append(json).Distinct();
        var compilation = CSharpCompilation.Create(label + "_" + Guid.NewGuid(),
            [CSharpSyntaxTree.ParseText(source)],
            trusted.Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, label + " extraction failed: "
            + string.Join("; ", result.Diagnostics.Where(
                diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));
        return Assembly.Load(bytes.ToArray())
            .GetType("ONI_Together.DebugTools.AgentControl.Probe")!;
    }

    private static string Method(string source, string name)
        => DebugSyntax(source).DescendantNodes()
            .OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == name)
            .ToString();

    private static string DebugTool(string relative)
        => File.ReadAllText(Path.Combine(Directory.GetCurrentDirectory(),
            "ONI_Together/DebugTools", relative));

    private static SyntaxNode DebugSyntax(string source)
        => CSharpSyntaxTree.ParseText(
            source, new CSharpParseOptions(preprocessorSymbols: ["DEBUG"]))
            .GetRoot();

    /// <summary>
    /// The same source with every comment replaced by whitespace.
    /// </summary>
    /// <remarks>
    /// Every negative assertion here reads this rather than the raw file: the
    /// remarks in the probe files quote the identifiers being asserted absent.
    /// One line, forwarding to <see cref="SourceCommentBlanking"/>, which is
    /// the only copy of the stripper and carries the reasoning.
    /// </remarks>
    private static string Uncommented(string source)
        => SourceCommentBlanking.Uncommented(source);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
