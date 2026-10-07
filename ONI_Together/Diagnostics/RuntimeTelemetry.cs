using System;
using System.Diagnostics;
using System.Threading;

namespace ONI_Together.Diagnostics
{
    /// <summary>
    /// Rolls the per-packet transport log up into one periodic line, and puts
    /// the tick rate, the journal size and the managed-heap counters on it.
    /// Debug builds retain these diagnostics; Release keeps only the rolling
    /// frame-time measurement required for peer pacing.
    /// </summary>
    /// <remarks>
    /// The per-packet line was 99.5% of a 6.5-hour Player.log -- 60782 of 61169
    /// lines -- and was also the only record of how fast the session ticked.
    /// Both facts matter, so this summarises rather than deletes.
    ///
    /// The tick counter is what makes the measurement possible without a second
    /// machine: a host with no peer still ticks and still appends to the
    /// journal (HostSimulationLoop gates only on the hold gate and an armed
    /// plan), it just never sends, so packet counts alone would report nothing.
    ///
    /// Rate, journal size and GC counters sit on one row on purpose. The
    /// measured decay fits rate = 1/(a + b*n) against accumulated ticks n with
    /// 2.5% error, and n is the journal's frame ordinal; carrying all three
    /// together is what lets that relation be confirmed or refuted from a
    /// single run instead of inferred across two.
    /// </remarks>
    public static class RuntimeTelemetry
    {
        // These measurements are part of peer pacing, including in Release.
        // Keep them independent of the optional diagnostic counters below.
        private static long _frameAverageMicros;
        private static long _lastFrameStamp;

        public const int PhaseTickStart = 0;
        public const int PhaseExecute = 1;
        public const int PhaseStateHash = 2;
        public const int PhaseCompletion = 3;
        public const int PhaseNativeSim = 4;

        public static void RecordFrame()
        {
#if DEBUG
            Interlocked.Increment(ref _frameCount);
#endif
            long now = Stopwatch.GetTimestamp();
            long previous = Interlocked.Exchange(ref _lastFrameStamp, now);
            if (previous <= 0) return;
            long micros = (now - previous) * 1_000_000L / Stopwatch.Frequency;
            long previousAverage = Interlocked.Read(ref _frameAverageMicros);
            Interlocked.Exchange(ref _frameAverageMicros,
                previousAverage <= 0 ? micros : (previousAverage + micros) / 2);
#if DEBUG
            RecordDiagnosticFrame(micros);
#endif
        }

        /// <summary>This peer's recent average frame time, used by host pacing in every build.</summary>
        public static long ReadAverageFrameMicroseconds()
            => Interlocked.Read(ref _frameAverageMicros);

#if DEBUG
        /// <summary>
        /// Restores the old per-packet lines. Off by default; a decaying tick
        /// rate is visible in the summary and does not need them.
        /// </summary>
        public static bool VerbosePackets;

        private const long WindowMs = 30_000;

        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        private static long _windowStartMs;
        private static long _tickCount;
        private static long _frameCount;
        private static long _frameSlowCount;
        private static long _frameWorstMicros;
        private static long _peerWorstBehind = -1;
        private static long _journalFrames;
        private static long _journalFramesObserved;
        private static long _sentCount;
        private static long _sentBytes;
        private static long _receivedCount;
        private static long _receivedBytes;
        private static int _lastGen0;
        private static int _reporting;

        /// <summary>Phase slots, in the order they run within one tick.</summary>
        private const int PhaseCount = 5;
        private static readonly string[] PhaseNames =
            { "start", "exec", "hash", "commit", "nativeSim" };

        private static readonly long[] PhaseTicks = new long[PhaseCount];

        /// <summary>
        /// Adds one phase's elapsed Stopwatch ticks. Which phase grows with the
        /// journal is the whole question: GC was ruled out by a flat collection
        /// count and a flat heap, so the linear term is inside one of these.
        /// </summary>
        [Conditional("DEBUG")]
        public static void RecordPhase(int phase, long startTimestamp)
        {
            if (phase < 0 || phase >= PhaseCount) return;
            Interlocked.Add(
                ref PhaseTicks[phase], Stopwatch.GetTimestamp() - startTimestamp);
        }

        private static readonly System.Collections.Generic.Dictionary<string, long>
            ContributorTicks = new System.Collections.Generic.Dictionary<string, long>();

        /// <summary>
        /// Attributes state-hash time to one contributor. The hash is ~99% of a
        /// tick, so which contributor owns that is the actionable question.
        /// </summary>
        [Conditional("DEBUG")]
        public static void RecordContributor(string id, long startTimestamp)
        {
            if (string.IsNullOrEmpty(id)) return;
            long elapsed = Stopwatch.GetTimestamp() - startTimestamp;
            lock (ContributorTicks)
            {
                ContributorTicks.TryGetValue(id, out long total);
                ContributorTicks[id] = total + elapsed;
            }
        }

        private static string ComposeContributors(long ticks)
        {
            if (ticks <= 0) return null;
            var text = new System.Text.StringBuilder("[telemetry/hash] ");
            double perTick = 1000.0 / (Stopwatch.Frequency * (double)ticks);
            lock (ContributorTicks)
            {
                if (ContributorTicks.Count == 0) return null;
                bool first = true;
                foreach (var pair in ContributorTicks)
                {
                    if (!first) text.Append(' ');
                    first = false;
                    text.Append(pair.Key).Append('=')
                        .Append((pair.Value * perTick).ToString("F2"));
                }
                ContributorTicks.Clear();
            }
            return text.Append("ms/tick").ToString();
        }

        /// <param name="journalFrameOrdinal">
        /// The host journal's head ordinal -- the n that the decay is fitted
        /// against. Passed in because the journal is private to the authority.
        /// </param>
        private static long _planDtMicros;

        /// <summary>The step the plan forces on SimEveryTick, in microseconds.</summary>
        [Conditional("DEBUG")]
        public static void NotePlanDelta(float seconds)
            => Interlocked.Exchange(ref _planDtMicros, (long)(seconds * 1_000_000f));

        /// <summary>
        /// The worst lag the host is pacing for, so the back-pressure it
        /// applies is visible rather than inferred.
        /// </summary>
        /// <remarks>
        /// Without this the only evidence the gate exists is the line it prints
        /// when it fires; the two peers' tick counters cannot be subtracted,
        /// because their telemetry windows are not aligned and the skew alone
        /// is larger than the thresholds being watched.
        /// </remarks>
        [Conditional("DEBUG")]
        public static void NotePeerLag(long worstTicksBehind)
            => Interlocked.Exchange(ref _peerWorstBehind, worstTicksBehind);

        [Conditional("DEBUG")]
        public static void RecordTick(long journalFrameOrdinal)
        {
            Interlocked.Exchange(ref _journalFramesObserved, 1);
            Interlocked.Exchange(ref _journalFrames, journalFrameOrdinal);
            RecordTick();
        }

        /// <summary>
        /// Counts a tick in a process that owns no journal -- a client.
        /// </summary>
        /// <remarks>
        /// The ordinal overload is the host's. A client's nearest number is the
        /// authority sequence it has executed through, which is a different
        /// quantity entirely; printing it under `journalFrames` reported a
        /// 5-figure host journal as a single digit. Left unset, the field is
        /// omitted rather than shown as zero.
        /// </remarks>
        [Conditional("DEBUG")]
        public static void RecordTick()
        {
            Interlocked.Increment(ref _tickCount);
            ReportIfWindowElapsed();
        }

        private static long _gameUpdateTicks;

        /// <summary>
        /// Whole-of-Game.Update elapsed time, stamped in its Harmony prefix.
        /// </summary>
        /// <remarks>
        /// Reported per *frame*, not per tick, and deliberately not a phase
        /// slot: the phase slots divide the tick, and the tick was never the
        /// problem. 4.2ms of tick and 1.9ms of native sim accounted for 6ms of
        /// a 127ms frame; this is the bisection that says whether the missing
        /// 120ms is inside the game loop or in rendering behind it.
        /// </remarks>
        [Conditional("DEBUG")]
        public static void RecordGameUpdate(long startTimestamp)
        {
            Interlocked.Add(
                ref _gameUpdateTicks, Stopwatch.GetTimestamp() - startTimestamp);
            NoteUpdateEnd();
        }

        private static long _stampUpdateEnd;
        private static long _stampLate;
        private static long _stampEnd;
        private static long _segUpdateToLate;
        private static long _segLateToEnd;
        private static long _segEndToUpdate;

        /// <summary>Closes the Game.Update segment and opens the LateUpdate one.</summary>
        private static void NoteUpdateEnd()
            => Volatile.Write(ref _stampUpdateEnd, Stopwatch.GetTimestamp());

        public static void RecordLateUpdate()
        {
            long now = Stopwatch.GetTimestamp();
            long previous = Volatile.Read(ref _stampUpdateEnd);
            if (previous > 0) Interlocked.Add(ref _segUpdateToLate, now - previous);
            Volatile.Write(ref _stampLate, now);
        }

        public static void RecordEndOfFrame()
        {
            long now = Stopwatch.GetTimestamp();
            long previous = Volatile.Read(ref _stampLate);
            if (previous > 0) Interlocked.Add(ref _segLateToEnd, now - previous);
            Volatile.Write(ref _stampEnd, now);
        }

        /// <summary>Closes the inter-frame segment; called from Game.Update's prefix.</summary>
        [Conditional("DEBUG")]
        public static void NoteUpdateStart(long startTimestamp)
        {
            long previous = Volatile.Read(ref _stampEnd);
            if (previous > 0) Interlocked.Add(ref _segEndToUpdate, startTimestamp - previous);
        }

        private static long _ourPostfixTicks;

        /// <summary>
        /// Just the mod's own Game.Update postfix body, so that a large
        /// gameUpdate can be pinned on us or on ONI without another restart.
        /// </summary>
        [Conditional("DEBUG")]
        public static void RecordOurPostfix(long startTimestamp)
            => Interlocked.Add(
                ref _ourPostfixTicks, Stopwatch.GetTimestamp() - startTimestamp);

        /// <summary>
        /// One render frame. Distinct from a tick: ONI simulates at ~5 ticks/s
        /// while rendering at the display rate, so a tick rate says nothing
        /// about whether the game feels smooth. Counted from Game.Update's
        /// postfix, which runs once per frame.
        /// </summary>
        private static void RecordDiagnosticFrame(long micros)
        {
            // 16.7ms is the 60fps budget; count and keep the worst overrun.
            if (micros > 16_700)
            {
                Interlocked.Increment(ref _frameSlowCount);
                long worst = Interlocked.Read(ref _frameWorstMicros);
                if (micros > worst)
                    Interlocked.Exchange(ref _frameWorstMicros, micros);
            }
            // Frames alone must be able to trigger a report: a world loaded
            // with no session ticks nothing and sends nothing, and that is
            // exactly the baseline the session's fps has to be compared to.
            ReportIfWindowElapsed();
        }

        [Conditional("DEBUG")]
        public static void RecordSent(int bytes)
        {
            Interlocked.Increment(ref _sentCount);
            Interlocked.Add(ref _sentBytes, bytes);
            if (VerbosePackets)
                ProductionLog.Log("[/LiteNet] sent " + bytes + " bytes.");
            ReportIfWindowElapsed();
        }

        [Conditional("DEBUG")]
        public static void RecordReceived(int bytes)
        {
            Interlocked.Increment(ref _receivedCount);
            Interlocked.Add(ref _receivedBytes, bytes);
            if (VerbosePackets)
                ProductionLog.Log("[/LiteNet] received " + bytes + " bytes.");
            ReportIfWindowElapsed();
        }

        private static void ReportIfWindowElapsed()
        {
            long now = Clock.ElapsedMilliseconds;
            if (now - Interlocked.Read(ref _windowStartMs) < WindowMs)
                return;
            // Whichever thread trips the window first owns the report; the
            // others keep counting into the window that this one opens.
            if (Interlocked.CompareExchange(ref _reporting, 1, 0) != 0)
                return;
            try
            {
                long openedAt = Interlocked.Exchange(ref _windowStartMs, now);
                double elapsedSeconds = (now - openedAt) / 1000.0;
                if (elapsedSeconds <= 0) return;
                long ticks = Interlocked.Exchange(ref _tickCount, 0);
                long frames = Interlocked.Exchange(ref _frameCount, 0);
                long slow = Interlocked.Exchange(ref _frameSlowCount, 0);
                long worst = Interlocked.Exchange(ref _frameWorstMicros, 0);
                long sent = Interlocked.Exchange(ref _sentCount, 0);
                long sentBytes = Interlocked.Exchange(ref _sentBytes, 0);
                long received = Interlocked.Exchange(ref _receivedCount, 0);
                long receivedBytes = Interlocked.Exchange(ref _receivedBytes, 0);
                if (ticks == 0 && sent == 0 && received == 0 && frames == 0) return;
                ProductionLog.Log(Compose(
                    elapsedSeconds, ticks, sent, sentBytes, received, receivedBytes)
                    + " | planDt=" + (Interlocked.Read(ref _planDtMicros) / 1000.0)
                        .ToString("F1") + "ms"
                    + " fps=" + (frames / elapsedSeconds).ToString("F1")
                    + " slow=" + slow
                    + " worst=" + (worst / 1000.0).ToString("F1") + "ms"
                    + ComposeGameUpdate(frames, elapsedSeconds));
                string contributors = ComposeContributors(ticks);
                if (contributors != null) ProductionLog.Log(contributors);
            }
            catch
            {
                // RecordTick is called from inside the tick's try block, where
                // an escaping exception would terminalize the host authority.
                // Losing a diagnostic line is never worth killing the session.
            }
            finally
            {
                Volatile.Write(ref _reporting, 0);
            }
        }

        private static string Compose(
            double elapsedSeconds,
            long ticks,
            long sent,
            long sentBytes,
            long received,
            long receivedBytes)
        {
            // Unity's Mono uses Boehm, which is not generational: CollectionCount
            // returns the same number for 0/1/2. One counter is all there is.
            int gen0 = GC.CollectionCount(0);
            int deltaGen0 = gen0 - _lastGen0;
            _lastGen0 = gen0;
            double heapMb = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
            return "[telemetry] window=" + elapsedSeconds.ToString("F1") + "s"
                + " ticks=" + ticks
                + " (" + (ticks / elapsedSeconds).ToString("F2") + "/s)"
                + (Interlocked.Read(ref _journalFramesObserved) == 0
                    ? string.Empty
                    : " journalFrames=" + Interlocked.Read(ref _journalFrames))
                + (Interlocked.Read(ref _peerWorstBehind) < 0
                    ? string.Empty
                    : " peerBehind=" + Interlocked.Read(ref _peerWorstBehind))
                + " | " + ComposePhases(ticks)
                + " | tx=" + sent + " (" + Kb(sentBytes) + ")"
                + " rx=" + received + " (" + Kb(receivedBytes) + ")"
                + " | gc=+" + deltaGen0
                + " heap=" + heapMb.ToString("F1") + "MB"
                + " | uptime=" + Clock.Elapsed.ToString(@"hh\:mm\:ss");
        }

        /// <summary>Mean milliseconds per tick for each phase this window.</summary>
        private static string ComposePhases(long ticks)
        {
            var text = new System.Text.StringBuilder();
            double perTick = ticks > 0
                ? 1000.0 / (Stopwatch.Frequency * (double)ticks)
                : 0.0;
            for (int phase = 0; phase < PhaseCount; phase++)
            {
                long elapsed = Interlocked.Exchange(ref PhaseTicks[phase], 0);
                if (phase > 0) text.Append(' ');
                text.Append(PhaseNames[phase]).Append('=')
                    .Append((elapsed * perTick).ToString("F2"));
            }
            return text.Append("ms").ToString();
        }

        /// <summary>
        /// Splits the frame in two: time inside Game.Update, and the rest --
        /// rendering, other MonoBehaviours, Unity itself. Whichever side holds
        /// the missing milliseconds is where to look next.
        /// </summary>
        private static string ComposeGameUpdate(long frames, double elapsedSeconds)
        {
            long elapsed = Interlocked.Exchange(ref _gameUpdateTicks, 0);
            long ours = Interlocked.Exchange(ref _ourPostfixTicks, 0);
            if (frames <= 0) return string.Empty;
            double perFrame = 1000.0 / (Stopwatch.Frequency * (double)frames);
            double insideMs = elapsed * perFrame;
            double frameMs = elapsedSeconds * 1000.0 / frames;
            // The three segments come from FrameProbe, which is Debug-only.
            // Printing them in a release build would report a flat 0.0ms and
            // read as "no time spent there" rather than "not measured".
            string segments = " lateUpd=" + (Interlocked.Exchange(ref _segUpdateToLate, 0) * perFrame)
                    .ToString("F1") + "ms"
                + " render=" + (Interlocked.Exchange(ref _segLateToEnd, 0) * perFrame)
                    .ToString("F1") + "ms"
                + " interFrame=" + (Interlocked.Exchange(ref _segEndToUpdate, 0) * perFrame)
                    .ToString("F1") + "ms";
            return " | gameUpdate=" + insideMs.ToString("F1") + "ms"
                + " (ourPostfix=" + (ours * perFrame).ToString("F1") + "ms)"
                + segments
                + " outside=" + (frameMs - insideMs).ToString("F1") + "ms"
                + " frame=" + frameMs.ToString("F1") + "ms";
        }

        private static string Kb(long bytes)
            => (bytes / 1024.0).ToString("F1") + "KB";
#else
        // Keep the call-site contract while removing the call and all argument
        // evaluation from Release. These bodies also remain harmless when a
        // separately compiled Debug caller references a Release mod assembly.
        [Conditional("DEBUG")] public static void RecordPhase(int phase, long startTimestamp) { }
        [Conditional("DEBUG")] public static void RecordContributor(string id, long startTimestamp) { }
        [Conditional("DEBUG")] public static void NotePlanDelta(float seconds) { }
        [Conditional("DEBUG")] public static void NotePeerLag(long worstTicksBehind) { }
        [Conditional("DEBUG")] public static void RecordTick(long journalFrameOrdinal) { }
        [Conditional("DEBUG")] public static void RecordTick() { }
        [Conditional("DEBUG")] public static void RecordGameUpdate(long startTimestamp) { }
        [Conditional("DEBUG")] public static void NoteUpdateStart(long startTimestamp) { }
        [Conditional("DEBUG")] public static void RecordOurPostfix(long startTimestamp) { }
        [Conditional("DEBUG")] public static void RecordSent(int bytes) { }
        [Conditional("DEBUG")] public static void RecordReceived(int bytes) { }
#endif
    }
}
