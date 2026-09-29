#if DEBUG
using System;
using Newtonsoft.Json.Linq;

namespace ONI_Together.DebugTools.AgentControl
{
    /// <summary>
    /// A digest of the live world grid, taken at the same canonical point on
    /// both peers so the two can be compared directly.
    /// </summary>
    /// <remarks>
    /// This is the measurement the grid investigation kept lacking. The
    /// snapshot's `native.world-grid/v1` seal is taken once, at capture, and
    /// the joiner's restore compares against a payload that the simulation has
    /// since moved past -- so every count taken that way is confounded, and two
    /// wrong verdicts came out of reading one as if it were not. Two peers
    /// digesting their own live grids at the same generation, tick and phase
    /// have no such confound: equal digests mean equal grids, and unequal ones
    /// mean the peers are holding different worlds at a shared instant.
    ///
    /// The bands exist to say *where*. A round trip that loses the last bits of
    /// a float loses them everywhere, so every band disagrees at once; a
    /// divergence that grows out of one duplicant doing one different thing
    /// starts in the band that duplicant is standing in. One is a transport
    /// problem and the other is a simulation-order problem, and the whole-grid
    /// digest alone cannot tell them apart.
    ///
    /// Debug-only and armed explicitly: it walks every cell, which belongs
    /// nowhere near the canonical path.
    /// </remarks>
    internal static class AgentGridDigestProbe
    {
        internal const int Bands = 16;
        private const ulong FnvOffsetBasis = 14695981039346656037UL;
        private const ulong FnvPrime = 1099511628211UL;

        /// <summary>
        /// The phase buckets a band counts its cells into, by element.
        /// </summary>
        /// <remarks>
        /// Five, and the fifth is not a phase. An element index the loaded
        /// table cannot resolve -- out of range, or a slot
        /// <c>ElementLoader.FinaliseElementsTable</c> skipped rather than
        /// removed -- is not a vacuum cell and must not be counted as one, or
        /// a peer whose table is short would read as a peer holding empty
        /// space. It is counted, named and expected to be zero.
        ///
        /// The five buckets cover every valid cell of the band exactly once,
        /// including the cells with no mass, so their sum is the band's valid
        /// cell count and a reader can check it on one peer alone. That is the
        /// difference between this and <c>bandOccupied</c>, which counts only
        /// cells carrying mass: a relabelled vacuum cell moves nothing that
        /// <c>bandOccupied</c> can see.
        /// </remarks>
        private const int PhaseVacuum = 0;
        private const int PhaseSolid = 1;
        private const int PhaseLiquid = 2;
        private const int PhaseGas = 3;
        private const int PhaseUnresolved = 4;
        internal const int PhaseCount = 5;

        /// <summary>
        /// How many mirror-skewed cells a band names per seal.
        /// </summary>
        /// <remarks>
        /// Four, because the count beside them is what carries the magnitude
        /// and these only have to say where to look. They are the first four
        /// in ascending cell order, which is the order the walk visits in, so
        /// two peers holding the same skew report the same four rows.
        ///
        /// Not stripped by the row budget the way the heaviest-cell rows are.
        /// A skew that first appears twenty seals into a capture is the whole
        /// finding, and a payload that had already been stripped by then would
        /// report it as a number with nowhere to go. Four rows on sixteen bands
        /// of all thirty-two retained seals is 75,776 bytes of the 276,022 the
        /// grid_cells retained half had free.
        /// </remarks>
        internal const int MirrorSkewRowsPerBand = 4;

        /// <summary>
        /// How many characters of an element id a report will carry.
        /// </summary>
        /// <remarks>
        /// The longest id in the installed element yaml is
        /// <c>LiquidCarbonDioxide</c> at nineteen characters, and a mod can
        /// declare a longer one. The cell-sample response has priced this field
        /// at thirty-two bytes since it existed, which is exactly nineteen
        /// characters plus the key, the quotes and the comma -- so the bound
        /// was already being assumed. Declaring it turns that assumption into
        /// a clamp the response projection multiplies, at no cost, and it is
        /// also the ceiling the <c>simIdx!=mirrorIdx</c> form has to fit
        /// inside: two five-digit indices and a separator is twelve.
        /// </remarks>
        internal const int ElementIdCharacterLimit = 19;

        /// <summary>
        /// How many of a band's heaviest movable cells are named per seal.
        /// </summary>
        /// <remarks>
        /// Eight, because the question these answer is a two-way one and eight
        /// rows settle it either way. A band whose mass differs by a constant
        /// is either a few cells differing by a lot or every cell differing by
        /// a little, and those need different repairs: the first is one body of
        /// fluid that settled differently, the second is a systematic loss --
        /// and the band totals, which is all this probe had, read identically
        /// in both cases.
        ///
        /// Diffed offline between two peers' reports, the rows separate them
        /// outright. Rows that differ in mass by kilograms name the cells; rows
        /// that are equal to the last reported milligram say the difference is
        /// not in the band's heaviest movable cells at all, and then
        /// <c>fluidMass</c> against <c>fluidCells</c> says whether it is in
        /// movable mass at all or in the terrain.
        ///
        /// These rows do not ride the cell-sample response. They are recorded
        /// inside the same canonical seal and read through the
        /// <c>grid_cells</c> query, for the same reason the retained bucket
        /// snapshots were split out of it: that response is projected from its
        /// declared constants against a 1 MiB cap with about 30 KB to spare,
        /// and 128 copies of sixteen bands of rows is not affordable there at
        /// any row width.
        /// </remarks>
        private const int TopCellsPerBand = 8;

        /// <summary>
        /// The mass at or above which a movable cell is counted as heavy.
        /// </summary>
        /// <remarks>
        /// One hundred kilograms sits between a gas cell, which carries about
        /// one, and a liquid cell, which carries about a thousand. So the count
        /// is a liquid-cell count with the gas excluded, and two peers whose
        /// liquid bodies cover different numbers of cells differ in it even
        /// when the band's occupied count -- which counts a one-kilogram gas
        /// cell the same as a tonne of water -- is equal, which is exactly the
        /// reading band 12 currently gives.
        /// </remarks>
        private const float HeavyCellMassKilograms = 100f;

        /// <summary>
        /// Digests and measures the live grid, and names each band's heaviest
        /// movable cells into <paramref name="bandCells"/>.
        /// </summary>
        /// <remarks>
        /// One walk, two consumers. The census could be its own pass, and that
        /// would be a second walk of every cell in the world inside the
        /// canonical tick's critical path for a payload that is a strict
        /// function of the same reads -- so it rides this one and is handed
        /// back through the argument rather than through a field, because a
        /// field holding the last capture is the shape this project has been
        /// bitten by five times.
        ///
        /// It is handed back rather than added to the returned object because
        /// the returned object is the one priced against the control response
        /// cap, and these rows go to a different query.
        /// </remarks>
        internal static JObject Capture(JArray bandCells)
        {
            int width = Grid.WidthInCells;
            int height = Grid.HeightInCells;
            int cells = Grid.CellCount;
            if (width <= 0 || height <= 0 || cells <= 0) return null;
            var bands = new ulong[Bands];
            for (int band = 0; band < Bands; band++) bands[band] = FnvOffsetBasis;
            ulong whole = FnvOffsetBasis;
            var massBits = NewScalarDigest();
            var temperatureBits = NewScalarDigest();
            var diseaseIndices = NewScalarDigest();
            var diseaseCounts = NewScalarDigest();
            var worlds = NewScalarDigest();
            // Element identity, over every cell, with no float in it.
            //
            // Everything else this walk reports is mass, temperature or a count
            // of cells carrying mass, and the band digest above mixes the exact
            // float bits of both -- so it differs on a last-bit mass difference
            // and can never say that two peers' elements agree. Two peers could
            // differ on thousands of cells' elements and every other quantity
            // in this file would read identically, provided the mass and the
            // occupancy matched. The first divergence this project ever
            // recorded was exactly that: cell 144483, Oxygen against
            // ContaminatedOxygen, a relabel that moves no mass at all.
            //
            // So this digest mixes the element index and nothing else. It
            // cannot be perturbed by a rounding, which means a difference in it
            // is a difference in what the cells are made of, and equality in it
            // is the statement that a band's elements agree everywhere.
            var bandElement = new ulong[Bands];
            for (int band = 0; band < Bands; band++)
                bandElement[band] = FnvOffsetBasis;
            // What the disagreement is made of when there is one. A digest is
            // one bit of information; these say whether a band's cells are
            // solid, liquid, gas or empty, counted from the element rather than
            // from Grid.Solid, which is a second buffer and would fold this
            // reading back into the one it is meant to be independent of.
            var bandPhase = new int[Bands * PhaseCount];
            // The one reading that says whether this instrument can be
            // believed. Grid.Element is a managed mirror of the sim's element
            // buffer, and until now it had exactly one reader in this whole
            // chain -- the sampled cells' `element` field -- with nothing
            // checking it against Grid.ElementIdx, which is what every other
            // reader here uses. If the mirror is stale, every element mismatch
            // this project has ever reported is an instrument artifact.
            var bandSkew = new int[Bands];
            var skewCell = new int[Bands * MirrorSkewRowsPerBand];
            var skewHeld = new Element[Bands * MirrorSkewRowsPerBand];
            var skewKept = new int[Bands];
            // Both lifted out of the walk, because both are per-element rather
            // than per-cell: about two hundred entries built once a seal
            // against ninety thousand cells visited. The phase table turns the
            // walk's phase classification into one array read.
            Element[] declared = ElementTable();
            byte[] phases = ElementPhases(declared);
            Element[] mirror = Grid.Element;
            // Kept separately from the digests: a digest says whether two grids
            // differ, and these say by how much, which is what separates a
            // last-bits difference from a real one without needing a second run.
            double massTotal = 0d;
            double temperatureTotal = 0d;
            int occupied = 0;
            // Per band as well as whole. A digest says a band differs and
            // nothing more, and by the time an event of interest starts every
            // band is already differing in its last bits -- which is how a
            // measured one-sided release of 1577 kg into 390 cells went
            // unlocalised: the totals showed it plainly and the digests could
            // not say where. A band's mass and occupancy can.
            var bandMass = new double[Bands];
            var bandTemperature = new double[Bands];
            var bandOccupied = new int[Bands];
            // Where inside the band the fluid sits, as a mass-weighted mean
            // row. The bands localise the residue to a sixteenth of the grid
            // and stop: the last one reads as mass conserved and misplaced,
            // band 1 against band 2, hundreds to about two thousand kilograms
            // swapped while the whole-world total stays under a kilogram, and
            // 1 to 7 occupied cells different out of about 150,000. That is one
            // body of liquid whose surface sits a row or two different on the
            // two peers, and a band is 24 rows tall, so the band alone cannot
            // say which.
            //
            // Non-solid only, and that is the whole reason this is sensitive
            // enough to be worth its bytes. A band's total mass is dominated by
            // rock -- five thousand cells at about 1800 kg -- so a two-tonne
            // difference moves a mass-weighted mean row taken over everything
            // by about five ten-thousandths of a row, which no reportable
            // precision would show. Taken over the cells the sim can move, the
            // same two tonnes is a percent-scale share of the band's fluid and
            // moves this by hundredths of a row. Gas rides along and does not
            // matter: a gas cell carries about a kilogram against a liquid
            // cell's thousand, so this is a liquid centroid with a rounding
            // error attached.
            var bandFluidMass = new double[Bands];
            var bandFluidRowMass = new double[Bands];
            // The same centroid along the other axis, and the reason it is
            // worth its 24 KB of the retained ring is that a band is a
            // horizontal strip: it already says which twenty-four rows, and it
            // says nothing at all about which of the two hundred and forty
            // columns. Band 12's offset is flat -- 102 kg on every one of 37
            // paired seals, 1.3 kg of drift across all of them, with the band's
            // occupied-cell count equal on both peers -- so it is not a body
            // sloshing, and a column that differs while the row does not names
            // a place on the map a reader can go and look at.
            var bandFluidColumnMass = new double[Bands];
            // Cells rather than mass, because the two answer different
            // questions and the pair is what discriminates. Equal fluid cell
            // counts with unequal fluid mass is a body of the same shape
            // holding a different amount; unequal counts is a body of a
            // different shape.
            var bandFluidCells = new int[Bands];
            var bandHeavyCells = new int[Bands];
            // The other side of the Solid branch, measured rather than
            // deduced. Until now a band's solid mass was read as
            // `bandMass - fluidMass`, which is a subtraction of two reported
            // numbers and therefore carries both their roundings; the reading
            // it had to carry -- band 12 stepping by 74.2 kg once and never
            // again, with fluid mass agreeing to 0.015 kg over the whole world
            // -- deserves the direct measurement. It also makes the pair
            // checkable: fluidMass + solidMass must equal bandMass exactly,
            // and fluidCells + solidCells must equal bandOccupied.
            var bandSolidMass = new double[Bands];
            var bandSolidCells = new int[Bands];
            // The heaviest movable cells of each band, tracked in place: a flat
            // slot table with the weakest kept slot per band, so a cell that
            // does not beat the band's weakest costs one float compare and
            // nothing else. That is the common case by a wide margin -- a
            // band's first eight liquid cells fill its table at about a tonne
            // each and almost nothing after that beats them.
            var topCell = new int[Bands * TopCellsPerBand];
            var topMass = new float[Bands * TopCellsPerBand];
            var topKept = new int[Bands];
            var topWeakest = new int[Bands];
            var elementBytes = new byte[Bands][];
            var temperatureBytes = new byte[Bands][];
            var validBytes = new byte[Bands][];
            for (int band = 0; band < Bands; band++)
            {
                int slots = ElementBandSlots(width, height, cells, band);
                int kept = Math.Min(slots, ElementBandCellLimit);
                elementBytes[band] = new byte[kept * 2];
                temperatureBytes[band] = new byte[kept * 4];
                validBytes[band] = new byte[(kept + 7) / 8];
            }
            for (int cell = 0; cell < cells; cell++)
            {
                if (!Grid.IsValidCell(cell)) continue;
                int band = cell / width * Bands / height;
                if (band < 0 || band >= Bands) continue;
                float mass = Grid.Mass[cell];
                float temperature = Grid.Temperature[cell];
                StoreTemperature(temperatureBytes[band],
                    cell - ElementBandStart(width, height, band), temperature);
                int elementIdx = Grid.ElementIdx[cell];
                StoreElement(elementBytes[band], validBytes[band],
                    cell - ElementBandStart(width, height, band), elementIdx);
                // Three reads and three writes on top of the walk that was
                // already happening, all of them before the mass branch below,
                // because an element is a property of a cell whether or not the
                // cell carries any mass. A vacuum cell relabelled to oxygen is
                // invisible to every other quantity in this file.
                //
                // Measured on the rig's 240x380 grid, 91,200 cells, against a
                // stand-in of this walk with the same arrays and the same
                // branch shape: 966 microseconds without these and 1,171 with
                // them, so 205 microseconds and 2.2 nanoseconds a cell, +21%.
                // Under .NET 8 on arm64 rather than the game's Mono, so the
                // ratio is the reading and the absolute is not. This walk runs
                // once every thirty canonical ticks, which at the rig's rate is
                // once every six seconds, and it is armed by hand.
                Mix(ref bandElement[band], (uint)elementIdx);
                bandPhase[band * PhaseCount + (elementIdx < phases.Length
                    ? phases[elementIdx] : PhaseUnresolved)]++;
                Element held = mirror == null ? null : mirror[cell];
                if (!SameElement(held, elementIdx < declared.Length
                        ? declared[elementIdx] : null))
                {
                    bandSkew[band]++;
                    OfferSkew(skewCell, skewHeld, skewKept, band, cell, held);
                }
                Mix(ref bands[band], (uint)cell);
                // The same five per-cell quantities the snapshot's
                // native.world-grid/v1 payload carries, plus the world index it
                // also carries. Hashing a subset would let a difference in the
                // omitted ones read as agreement, and the two instruments would
                // then disagree with no way to tell which was right.
                Mix(ref bands[band], Grid.WorldIdx[cell]);
                Mix(ref bands[band], (uint)elementIdx);
                Mix(ref bands[band], (uint)BitConverter.SingleToInt32Bits(mass));
                Mix(ref bands[band], (uint)BitConverter.SingleToInt32Bits(temperature));
                Mix(ref bands[band], Grid.DiseaseIdx[cell]);
                Mix(ref bands[band], (uint)Grid.DiseaseCount[cell]);
                MixCellValue(ref massBits[band], cell, (uint)BitConverter.SingleToInt32Bits(mass));
                MixCellValue(ref temperatureBits[band], cell, (uint)BitConverter.SingleToInt32Bits(temperature));
                MixCellValue(ref diseaseIndices[band], cell, Grid.DiseaseIdx[cell]);
                MixCellValue(ref diseaseCounts[band], cell, (uint)Grid.DiseaseCount[cell]);
                MixCellValue(ref worlds[band], cell, Grid.WorldIdx[cell]);
                Mix(ref whole, bands[band]);
                if (mass <= 0f) continue;
                if (!Grid.Solid[cell])
                {
                    bandFluidMass[band] += mass;
                    bandFluidRowMass[band] += (double)(cell / width) * mass;
                    bandFluidColumnMass[band] += (double)(cell % width) * mass;
                    bandFluidCells[band]++;
                    if (mass >= HeavyCellMassKilograms) bandHeavyCells[band]++;
                    Offer(topCell, topMass, topKept, topWeakest, band, cell, mass);
                }
                else
                {
                    bandSolidMass[band] += mass;
                    bandSolidCells[band]++;
                }
                occupied++;
                massTotal += mass;
                temperatureTotal += temperature;
                bandOccupied[band]++;
                bandMass[band] += mass;
                bandTemperature[band] += temperature;
            }
            var banded = new JArray();
            var bandedMass = new JArray();
            var bandedTemperature = new JArray();
            var bandedOccupied = new JArray();
            // Hundredths of a row and of a column, as integers, because that
            // is a quarter of the bytes a double costs and every field here is
            // paid once per retained sample; -1 where a band holds no movable
            // mass at all, which is a band of solid rock and not a band whose
            // centroid is coordinate zero.
            var bandedFluidRow = new JArray();
            var bandedFluidColumn = new JArray();
            string tableDigest = ElementTableDigest(declared);
            for (int band = 0; band < Bands; band++)
            {
                banded.Add(bands[band].ToString("X16"));
                bandedMass.Add(bandMass[band]);
                bandedTemperature.Add(bandTemperature[band]);
                bandedOccupied.Add(bandOccupied[band]);
                bandedFluidRow.Add(Centroid(
                    bandFluidRowMass[band], bandFluidMass[band]));
                bandedFluidColumn.Add(Centroid(
                    bandFluidColumnMass[band], bandFluidMass[band]));
                bandCells.Add(Named(band, bandFluidMass[band],
                    bandFluidCells[band], bandHeavyCells[band],
                    bandSolidMass[band], bandSolidCells[band],
                    topCell, topMass, topKept[band],
                    ElementRecord(band, bandElement[band], bandPhase,
                        bandSkew[band], skewCell, skewHeld, skewKept[band]),
                    ScalarRecord(massBits[band], temperatureBits[band],
                        diseaseIndices[band], diseaseCounts[band], worlds[band])));
                AttachElementBand(bandCells, width, height, cells, band, elementBytes[band],
                    validBytes[band], tableDigest);
                AttachTemperatureBand(bandCells, width, height, cells, band,
                    temperatureBytes[band], validBytes[band]);
            }
            AttachElementTable(bandCells, declared);
            return new JObject
            {
                ["digest"] = whole.ToString("X16"),
                ["bands"] = banded,
                ["bandMass"] = bandedMass,
                ["bandTemperature"] = bandedTemperature,
                ["bandOccupied"] = bandedOccupied,
                ["bandFluidRow"] = bandedFluidRow,
                ["bandFluidColumn"] = bandedFluidColumn,
                ["occupiedCells"] = occupied,
                ["massTotal"] = massTotal,
                ["temperatureTotal"] = temperatureTotal,
            };
        }

        // These payloads belong to grid_cells, not Capture's returned
        // cell_samples block. Keep their JSON construction in their own scope
        // so the two response-budget projections price distinct payloads.
        private static ulong[] NewScalarDigest()
        {
            var hashes = new ulong[Bands];
            for (int band = 0; band < Bands; band++) hashes[band] = FnvOffsetBasis;
            return hashes;
        }

        // Position is part of each independent stream: equal totals and value
        // permutations must not conceal a different value at a particular cell.
        private static void MixCellValue(ref ulong hash, int cell, ulong value)
        {
            Mix(ref hash, (uint)cell);
            Mix(ref hash, value);
        }

        private static JObject ScalarRecord(ulong mass, ulong temperature,
            ulong diseaseIdx, ulong diseaseCount, ulong worldIdx)
            => new JObject
            {
                ["massBitsDigest"] = mass.ToString("X16"),
                ["temperatureBitsDigest"] = temperature.ToString("X16"),
                ["diseaseIdxDigest"] = diseaseIdx.ToString("X16"),
                ["diseaseCountDigest"] = diseaseCount.ToString("X16"),
                ["worldIdxDigest"] = worldIdx.ToString("X16"),
            };

        private static void AttachElementBand(JArray bandCells, int width,
            int height, int cells, int band, byte[] bytes, byte[] valid,
            string tableDigest)
        {
            bandCells[band]["elementCells"] = SealedElementBand(
                width, height, cells, band, bytes, valid, tableDigest);
        }

        private static void AttachTemperatureBand(JArray bandCells, int width,
            int height, int cells, int band, byte[] bytes, byte[] valid)
        {
            bandCells[band]["temperatureCells"] = SealedTemperatureBand(
                width, height, cells, band, bytes, valid);
        }

        private static void StoreTemperature(byte[] bytes, int offset, float temperature)
        {
            if (offset < 0 || offset >= bytes.Length / 4) return;
            int bits = BitConverter.SingleToInt32Bits(temperature);
            for (int octet = 0; octet < 4; octet++)
                bytes[offset * 4 + octet] = (byte)(bits >> (octet * 8));
        }

        private static JObject SealedTemperatureBand(int width, int height, int cells,
            int band, byte[] bytes, byte[] valid)
        {
            int slots = ElementBandSlots(width, height, cells, band);
            return new JObject
            {
                ["band"] = band,
                ["width"] = width,
                ["height"] = height,
                ["gridCellCount"] = cells,
                ["firstCell"] = ElementBandStart(width, height, band),
                ["bandSlotCount"] = slots,
                ["capturedSlotCount"] = bytes.Length / 4,
                ["droppedSlots"] = slots - bytes.Length / 4,
                ["encoding"] = "float32-bits-le-base64",
                ["validEncoding"] = "lsb0-bitset-base64",
                ["bits"] = Convert.ToBase64String(bytes),
                ["valid"] = Convert.ToBase64String(valid),
            };
        }

        private static void AttachElementTable(JArray bandCells, Element[] declared)
        {
            var elementTable = new JArray();
            foreach (Element element in declared)
                elementTable.Add(element == null ? null : element.id.ToString());
            bandCells[0]["elementTable"] = elementTable;
        }

        // Four seals of one selected band remain comfortably below the control
        // transport cap. Oversized worlds expose omitted slots explicitly.
        internal const int ElementBandCellLimit = 32768;

        private static int ElementBandStart(int width, int height, int band)
            => (int)(((long)band * height + Bands - 1) / Bands * width);

        private static int ElementBandSlots(int width, int height, int cells, int band)
            => Math.Max(0, Math.Min(cells, ElementBandStart(width, height, band + 1))
                - ElementBandStart(width, height, band));

        // Called only for Grid.IsValidCell cells, in the canonical grid walk.
        // Zero in the mask means unavailable/invalid, never element index zero.
        private static void StoreElement(byte[] bytes, byte[] valid, int offset, int element)
        {
            if (offset < 0 || offset >= bytes.Length / 2) return;
            bytes[offset * 2] = (byte)element;
            bytes[offset * 2 + 1] = (byte)(element >> 8);
            valid[offset / 8] |= (byte)(1 << (offset % 8));
        }

        private static string ElementTableDigest(Element[] table)
        {
            ulong hash = FnvOffsetBasis;
            Mix(ref hash, (uint)table.Length);
            for (int index = 0; index < table.Length; index++)
            {
                Mix(ref hash, (uint)index);
                Mix(ref hash, table[index] == null ? 0UL : 1UL);
                if (table[index] != null) Mix(ref hash, (uint)table[index].id);
            }
            return hash.ToString("X16");
        }

        private static JObject SealedElementBand(int width, int height, int cells,
            int band, byte[] bytes, byte[] valid, string tableDigest)
        {
            int slots = ElementBandSlots(width, height, cells, band);
            return new JObject
            {
                ["band"] = band,
                ["width"] = width,
                ["height"] = height,
                ["gridCellCount"] = cells,
                ["firstCell"] = ElementBandStart(width, height, band),
                ["bandSlotCount"] = slots,
                ["capturedSlotCount"] = bytes.Length / 2,
                ["droppedSlots"] = slots - bytes.Length / 2,
                ["elementTableDigest"] = tableDigest,
                ["encoding"] = "uint16-le-base64",
                ["validEncoding"] = "lsb0-bitset-base64",
                ["indices"] = Convert.ToBase64String(bytes),
                ["valid"] = Convert.ToBase64String(valid),
            };
        }

        /// <summary>
        /// A mass-weighted mean coordinate in hundredths, or -1 with no mass.
        /// </summary>
        private static long Centroid(double weighted, double mass)
            => mass > 0d ? (long)Math.Round(100d * weighted / mass) : -1L;

        /// <summary>
        /// Offers one movable cell to its band's heaviest-kept table.
        /// </summary>
        /// <remarks>
        /// Costs one array read and one float compare for a cell that does not
        /// make the table, which is what nearly every cell does. A cell that
        /// does costs a further eight compares to find the new weakest slot.
        /// The table is left unordered here and ordered once per band at the
        /// end, because ordering on insert would pay the ordering cost per cell
        /// instead of per band.
        /// </remarks>
        private static void Offer(
            int[] topCell, float[] topMass, int[] topKept, int[] topWeakest,
            int band, int cell, float mass)
        {
            int slot = band * TopCellsPerBand;
            if (topKept[band] < TopCellsPerBand)
            {
                topCell[slot + topKept[band]] = cell;
                topMass[slot + topKept[band]] = mass;
                topKept[band]++;
                if (topKept[band] == TopCellsPerBand)
                    topWeakest[band] = Weakest(topMass, slot, TopCellsPerBand);
                return;
            }
            if (mass <= topMass[slot + topWeakest[band]]) return;
            topCell[slot + topWeakest[band]] = cell;
            topMass[slot + topWeakest[band]] = mass;
            topWeakest[band] = Weakest(topMass, slot, TopCellsPerBand);
        }

        /// <summary>
        /// The offset of the lightest kept slot, ties going to the later slot.
        /// </summary>
        /// <remarks>
        /// Ties to the later slot on purpose: the table fills in ascending cell
        /// order, so evicting the later of two equal masses keeps the lower
        /// cell index, and a band of uniform-mass cells therefore reports its
        /// first eight rather than a set that depends on how many equal cells
        /// followed. Two peers with equal grids then report the same rows, and
        /// a difference in the rows is a difference in the grid.
        /// </remarks>
        private static int Weakest(float[] masses, int slot, int kept)
        {
            int weakest = 0;
            for (int index = 1; index < kept; index++)
                if (masses[slot + index] <= masses[slot + weakest])
                    weakest = index;
            return weakest;
        }

        /// <summary>
        /// Orders one band's kept slots heaviest first, ties by lower cell.
        /// </summary>
        /// <remarks>
        /// A total order, and both keys are needed for it to be one: mass alone
        /// leaves equal-mass cells in insertion order, which is a function of
        /// how the table was evicted rather than of the grid, and two peers
        /// would then report the same cells in different orders and read as
        /// disagreeing. In place, over at most eight slots.
        /// </remarks>
        private static void Order(int[] cells, float[] masses, int slot, int kept)
        {
            for (int rank = 0; rank < kept; rank++)
            {
                int best = rank;
                for (int index = rank + 1; index < kept; index++)
                {
                    if (masses[slot + index] < masses[slot + best]) continue;
                    if (masses[slot + index] > masses[slot + best]
                        || cells[slot + index] < cells[slot + best]) best = index;
                }
                if (best == rank) continue;
                int cell = cells[slot + rank];
                float mass = masses[slot + rank];
                cells[slot + rank] = cells[slot + best];
                masses[slot + rank] = masses[slot + best];
                cells[slot + best] = cell;
                masses[slot + best] = mass;
            }
        }

        /// <summary>
        /// One band's census record: what its movable mass adds up to, and
        /// which cells carry the most of it.
        /// </summary>
        /// <remarks>
        /// The keys live here rather than in the capture above so that the
        /// response-cap projection, which prices every field the capture
        /// writes, is not asked to price fields that never reach that
        /// response. They reach the <c>grid_cells</c> query instead, which
        /// answers for its own size at read time.
        ///
        /// Element and temperature are read back from the grid rather than
        /// carried through the walk. Nothing mutates the grid between the walk
        /// and this, both are inside one canonical seal, and two more arrays of
        /// a hundred and twenty-eight entries would buy nothing.
        /// </remarks>
        private static JObject Named(
            int band, double fluidMass, int fluidCells, int heavyCells,
            double solidMass, int solidCells,
            int[] topCell, float[] topMass, int kept, JObject elements, JObject components)
        {
            int slot = band * TopCellsPerBand;
            Order(topCell, topMass, slot, kept);
            var rows = new JArray();
            for (int rank = 0; rank < kept; rank++)
                rows.Add(Row(topCell[slot + rank], topMass[slot + rank]));
            return new JObject
            {
                ["band"] = band,
                ["fluidMass"] = fluidMass,
                ["fluidCells"] = fluidCells,
                ["heavyCells"] = heavyCells,
                // Measured, not deduced. The band-12 step was attributed to
                // solid mass by subtracting the reported fluid mass from the
                // reported total, which is an inference over two roundings;
                // these two are the Solid branch's own tally, so the
                // attribution is read rather than argued. They also close an
                // identity a reader can check on one peer alone:
                // fluidMass + solidMass == bandMass, and
                // fluidCells + solidCells == bandOccupied.
                ["solidMass"] = solidMass,
                ["solidCells"] = solidCells,
                // What the band's cells are made of, which every other key in
                // this record is blind to. Nested rather than flattened so the
                // response projection prices it as one block and so a reader
                // can see at a glance which half of the record is mass and
                // which half is identity.
                ["elements"] = elements,
                ["components"] = components,
                ["top"] = rows,
            };
        }

        /// <summary>
        /// One band's element identity: whether its cells agree, what they are
        /// made of, and whether the managed mirror agrees with the sim buffer.
        /// </summary>
        /// <remarks>
        /// Three answers a reader needs together and cannot get separately.
        ///
        /// The digest says whether two peers' bands hold the same elements at
        /// all, over every cell and with no float in the hash, so a last-bit
        /// mass difference cannot move it and equality is a real statement
        /// rather than an artefact of nothing having rounded yet.
        ///
        /// The five counts say how a disagreement is shaped when there is one.
        /// A band whose digests differ while all five counts agree has the same
        /// number of solid, liquid, gas and empty cells and has moved elements
        /// between them; a band whose gas count differs by 390 has lost or
        /// gained that many gas cells. Those are different defects.
        ///
        /// The skew is the instrument checking itself. It counts the band's
        /// cells where the managed <c>Grid.Element</c> mirror does not name the
        /// element <c>Grid.ElementIdx</c> resolves to, and names the first few.
        /// It has to be zero for any element mismatch this project reports to
        /// mean what it has been read to mean.
        /// </remarks>
        private static JObject ElementRecord(
            int band, ulong digest, int[] bandPhase, int skew,
            int[] skewCell, Element[] skewHeld, int kept)
        {
            int slot = band * PhaseCount;
            var rows = new JArray();
            for (int rank = 0; rank < kept; rank++)
            {
                int index = band * MirrorSkewRowsPerBand + rank;
                rows.Add(SkewRow(skewCell[index], skewHeld[index]));
            }
            return new JObject
            {
                ["digest"] = digest.ToString("X16"),
                ["vacuum"] = bandPhase[slot + PhaseVacuum],
                ["solid"] = bandPhase[slot + PhaseSolid],
                ["liquid"] = bandPhase[slot + PhaseLiquid],
                ["gas"] = bandPhase[slot + PhaseGas],
                // Expected zero on both peers. It is here so that a short or
                // gapped element table reads as a broken table rather than as
                // a band full of vacuum.
                ["unresolved"] = bandPhase[slot + PhaseUnresolved],
                ["mirrorSkew"] = skew,
                ["mirrorSkewCells"] = rows,
            };
        }

        /// <summary>
        /// One mirror-skewed cell: <c>cell:simIdx!=mirrorIdx</c>.
        /// </summary>
        /// <remarks>
        /// The tail is <see cref="ElementSources"/>, which is the same spelling
        /// the sampled cells' <c>element</c> field uses, because the two are
        /// read against each other and two spellings of a disagreement are two
        /// formats. Read back off the grid rather than carried through the
        /// walk, exactly as the heaviest rows' element and temperature are:
        /// nothing mutates the grid between the walk and this, and both are
        /// inside one canonical seal.
        /// </remarks>
        private static string SkewRow(int cell, Element held)
            => cell + ":" + ElementSources(Grid.ElementIdx[cell], held);

        /// <summary>
        /// One cell's element as both of its sources name it.
        /// </summary>
        /// <remarks>
        /// The id when the sim buffer's index and the managed mirror name the
        /// same element, which is every cell of a working world; otherwise
        /// <c>simIdx!=mirrorIdx</c>, the two sources' own coordinates in the
        /// loaded element table, with -1 for a mirror the table does not carry
        /// at all.
        ///
        /// One field rather than two, and that is arithmetic rather than
        /// taste. The cell-sample response is projected at 912,082 bytes
        /// against a 1 MiB cap with a 128 KiB reserve, which leaves 5,422
        /// bytes; a second key on a sampled cell is paid on eight cells of 128
        /// retained samples, so the cheapest one imaginable is 14,336 bytes and
        /// an honestly priced element name is 37,888. Reporting the agreement
        /// as the shared id and the disagreement as the pair costs nothing at
        /// all: the agreeing form is what the field already carried, and the
        /// disagreeing form -- two five-digit indices and a separator -- is
        /// twelve characters against the nineteen the field was already priced
        /// for.
        ///
        /// What it deliberately does not do is report the mirror's id by name
        /// on a mismatch. That would need thirty-eight characters and there is
        /// no budget for them here. The whole-world version of this reading
        /// carries them instead: every band's <c>mirrorSkew</c> counts the
        /// cells and <c>mirrorSkewCells</c> names them, on the grid_cells
        /// query, which had 276,022 bytes free and covers all ninety thousand
        /// cells rather than the eight this response samples.
        /// </remarks>
        internal static string ElementSources(int elementIdx, Element held)
        {
            Element declared = ElementAt(elementIdx);
            if (SameElement(held, declared) && declared != null)
            {
                string id = declared.id.ToString();
                return id.Length > ElementIdCharacterLimit
                    ? id.Substring(0, ElementIdCharacterLimit)
                    : id;
            }
            return elementIdx + "!=" + IndexOf(held);
        }

        /// <summary>
        /// Whether two element references name the same element.
        /// </summary>
        /// <remarks>
        /// By id rather than by reference. The game assigns
        /// <c>Grid.Element[cell]</c> the very object it indexes out of
        /// <c>ElementLoader.elements</c>, so the two are normally the same
        /// reference -- but a duplicate instance carrying the same id is not
        /// the divergence this is looking for, and reporting it as one would
        /// bury the divergence that is.
        ///
        /// Two nulls agree. A cell whose index the table cannot resolve and
        /// whose mirror slot is empty is a table problem, counted as
        /// <c>unresolved</c>, and calling it a skew as well would report one
        /// fault twice.
        /// </remarks>
        private static bool SameElement(Element held, Element declared)
            => held == null || declared == null
                ? held == null && declared == null
                : held.id == declared.id;

        /// <summary>
        /// The element at one index of the loaded table, or null.
        /// </summary>
        /// <remarks>
        /// <c>ElementLoader.FinaliseElementsTable</c> skips a null entry rather
        /// than removing it, so an in-range index can hand back nothing and a
        /// bounds check alone is not a guard.
        /// </remarks>
        private static Element ElementAt(int elementIdx)
        {
            System.Collections.Generic.List<Element> loaded =
                ElementLoader.elements;
            if (loaded == null || elementIdx < 0 || elementIdx >= loaded.Count)
                return null;
            return loaded[elementIdx];
        }

        /// <summary>
        /// Where one element sits in the loaded table, or -1.
        /// </summary>
        /// <remarks>
        /// Only ever reached on a mismatch, which is why a linear search over
        /// about two hundred entries costs nothing: on a working world it runs
        /// zero times a seal. -1 says the mirror is holding an element the
        /// loaded table does not carry, which is the strongest statement about
        /// the mirror this report can make.
        /// </remarks>
        private static int IndexOf(Element held)
        {
            System.Collections.Generic.List<Element> loaded =
                ElementLoader.elements;
            if (held == null || loaded == null) return -1;
            for (int index = 0; index < loaded.Count; index++)
            {
                Element candidate = loaded[index];
                if (candidate != null && candidate.id == held.id) return index;
            }
            return -1;
        }

        /// <summary>
        /// The loaded element table, copied once per capture.
        /// </summary>
        /// <remarks>
        /// A plain array rather than the game's list, because the walk indexes
        /// it ninety thousand times and a list indexer is a call. Two hundred
        /// references copied once a seal against that is not measurable.
        /// </remarks>
        private static Element[] ElementTable()
        {
            System.Collections.Generic.List<Element> loaded =
                ElementLoader.elements;
            if (loaded == null) return Array.Empty<Element>();
            var table = new Element[loaded.Count];
            for (int index = 0; index < table.Length; index++)
                table[index] = loaded[index];
            return table;
        }

        /// <summary>
        /// Each loaded element's phase, as a bucket index.
        /// </summary>
        /// <remarks>
        /// Vacuum is tested first because it is an identity rather than a
        /// state: the vacuum element also answers to a state test, and asking
        /// in the other order would file every empty cell in the world as gas.
        /// An element that answers to none of the four is filed as unresolved
        /// rather than guessed at.
        /// </remarks>
        private static byte[] ElementPhases(Element[] table)
        {
            var phases = new byte[table.Length];
            for (int index = 0; index < table.Length; index++)
            {
                Element element = table[index];
                phases[index] = element == null ? (byte)PhaseUnresolved
                    : element.IsVacuum ? (byte)PhaseVacuum
                    : element.IsSolid ? (byte)PhaseSolid
                    : element.IsLiquid ? (byte)PhaseLiquid
                    : element.IsGas ? (byte)PhaseGas
                    : (byte)PhaseUnresolved;
            }
            return phases;
        }

        /// <summary>
        /// Keeps one band's first few mirror-skewed cells.
        /// </summary>
        /// <remarks>
        /// First in ascending cell order, which is the order the walk visits
        /// in and is therefore the same order on both peers -- so two peers
        /// with the same skew name the same rows, and a difference in the rows
        /// is a difference in the skew rather than in how the two tables
        /// filled. Costs one compare on a cell that is not skewed, which on a
        /// working world is every cell.
        /// </remarks>
        private static void OfferSkew(
            int[] skewCell, Element[] skewHeld, int[] skewKept,
            int band, int cell, Element held)
        {
            if (skewKept[band] >= MirrorSkewRowsPerBand) return;
            int slot = band * MirrorSkewRowsPerBand + skewKept[band];
            skewCell[slot] = cell;
            skewHeld[slot] = held;
            skewKept[band]++;
        }

        /// <summary>
        /// How many rows one band's solid dump will name.
        /// </summary>
        /// <remarks>
        /// A band is <c>CellCount / 16</c> cells -- 5,700 on the rig's
        /// 240x380 grid, of which about half are solid -- so this covers the
        /// rig's band even if every cell in it were solid, and covers any
        /// world up to 98,304 cells, which is the largest the game ships.
        ///
        /// A declared bound rather than a derived one, because the response
        /// projection has to be arithmetic over constants: at the census row
        /// price this is 294,912 bytes, which with the write trace fits in
        /// the half of the budget the retained seals do not claim. A world
        /// larger than that saturates and says so in <c>dropped</c>, rather
        /// than returning a short list that reads like a smaller band.
        /// </remarks>
        internal const int SolidDumpRowLimit = 6144;

        /// <summary>
        /// Every solid cell of one band, live, named the same way the seal's
        /// heaviest rows are.
        /// </summary>
        /// <remarks>
        /// Live rather than sealed, and that is a claim about what is being
        /// measured rather than a shortcut. The sealed per-band payload is
        /// taken inside <c>StateHashCollector.Collect</c> because fluid mass
        /// moves every tick and two peers reading a moment apart would read a
        /// difference that is not there. Solid cells do not move every tick:
        /// they change only when a discrete event digs, builds, melts or
        /// freezes one, and the reading this serves is a step that happened
        /// once and never moved again.
        ///
        /// It is not asked to be believed on that, though. The dump carries
        /// its own <c>solidMass</c> and <c>solidCells</c> for the band, and
        /// the seals carry the same two per band at every sealed tick, so a
        /// reader checks the live pair against the newest seal's pair before
        /// trusting the rows. If a dig landed between the two peers' reads,
        /// the live totals no longer match the sealed ones and the dump reads
        /// as stale instead of reading as a divergence.
        ///
        /// Rows are in ascending cell order, which is canonical -- both peers
        /// walk the grid in the same order -- so two peers' lists diff line
        /// for line and the first line that differs is the cell.
        ///
        /// Band membership is computed exactly as the walk computes it,
        /// <c>row * Bands / height</c>, so the dump and the seal cannot
        /// disagree about which rows belong to band 12.
        /// </remarks>
        internal static JObject CaptureBandSolidDump(int band)
        {
            int width = Grid.WidthInCells;
            int height = Grid.HeightInCells;
            int cells = Grid.CellCount;
            if (width <= 0 || height <= 0 || cells <= 0
                || band < 0 || band >= Bands) return null;
            var rows = new JArray();
            double solidMass = 0d;
            int solidCells = 0;
            int dropped = 0;
            int firstRow = -1;
            int lastRow = -1;
            for (int row = 0; row < height; row++)
            {
                if (row * Bands / height != band) continue;
                if (firstRow < 0) firstRow = row;
                lastRow = row;
                for (int column = 0; column < width; column++)
                {
                    int cell = row * width + column;
                    if (cell >= cells || !Grid.IsValidCell(cell)) continue;
                    float mass = Grid.Mass[cell];
                    // The same two conditions the walk's Solid branch applies,
                    // so this list and that band total are the same set of
                    // cells and can be checked against each other.
                    if (mass <= 0f || !Grid.Solid[cell]) continue;
                    solidMass += mass;
                    solidCells++;
                    if (rows.Count >= SolidDumpRowLimit) { dropped++; continue; }
                    rows.Add(Row(cell, mass));
                }
            }
            return new JObject
            {
                ["band"] = band,
                ["firstRow"] = firstRow,
                ["lastRow"] = lastRow,
                ["solidMass"] = solidMass,
                ["solidCells"] = solidCells,
                // Never silent. A truncated list is indistinguishable from a
                // band that holds fewer solid cells, and the two lead to
                // opposite conclusions.
                ["dropped"] = dropped,
                ["rows"] = rows,
            };
        }

        /// <summary>
        /// One named cell: <c>cell:element:milligrams:millikelvin</c>.
        /// </summary>
        /// <remarks>
        /// Integers, so no culture decides the separator and a diff subtracts
        /// rather than parses; milli- because a hundred kilograms spread over
        /// three thousand cells is thirty grams a cell and has to be visible,
        /// and a float carries no more than this anyway.
        ///
        /// One definition for the seal's heaviest rows and for the solid dump,
        /// because the two are diffed against each other and two spellings of
        /// a row are two formats.
        /// </remarks>
        private static string Row(int cell, float mass)
            => cell + ":" + Grid.ElementIdx[cell]
                + ":" + Milli(mass)
                + ":" + Milli(Grid.Temperature[cell]);

        private static long Milli(float value)
            => (long)Math.Round((double)value * 1000d);

        private static void Mix(ref ulong hash, ulong value)
        {
            hash ^= value;
            hash *= FnvPrime;
        }
    }
}
#endif
