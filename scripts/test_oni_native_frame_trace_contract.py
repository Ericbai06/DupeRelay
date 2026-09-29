"""Native-frame instrumentation must stay observational and Debug-only."""
from pathlib import Path
import re
import unittest

ROOT = Path(__file__).resolve().parents[1] / 'ONI_Together/DebugTools/AgentControl'


class NativeFrameTraceBoundaryTests(unittest.TestCase):
    def test_native_trace_is_debug_only_and_binds_exact_managed_boundaries(self):
        source = (ROOT / 'AgentNativeFrameTrace.cs').read_text()
        self.assertTrue(source.lstrip().startswith('#if DEBUG'))
        self.assertTrue(source.rstrip().endswith('#endif'))
        self.assertIn('SimMessages.NewGameFrame', source)
        self.assertIn('Sim.HandleMessage', source)
        self.assertIn('SimMessageHashes.PrepareGameData', source)
        self.assertIn('Marshal.ReadInt32', source)
        self.assertIn('postfix', source.lower())
        self.assertNotRegex(source, r'\bref\s+IntPtr\s+__result')
        self.assertNotRegex(source, r'\b__result\s*=(?!=)')
        self.assertNotRegex(source, r'\b(?:Thread\.Sleep|WaitForSeconds|WriteInt32)\s*\(')
        self.assertNotRegex(source, r'\b(?:SimMessages\.NewGameFrame|Sim\.HandleMessage)\s*\(')

    def test_sample_contains_native_frame_context(self):
        watch = (ROOT / 'AgentCellSampleWatch.cs').read_text()
        self.assertIn('"nativeFrames"', watch)
        self.assertIn('AgentNativeFrameTrace.Capture()', watch)

    def test_clock_scheduler_probe_reads_the_registered_entry_without_mutation(self):
        source = (ROOT / 'AgentNativeFrameTrace.cs').read_text()
        match = re.search(r'private static JObject CaptureClockScheduler\(\)\s*\{(.*?)\n        \}',
                          source, re.DOTALL)
        self.assertIsNotNone(match)
        body = match.group(1)
        self.assertIn('manager.updaterHandles.TryGetValue(GameClock.Instance', body)
        self.assertIn('bucket.entries.GetData(handle.handle)', body)
        self.assertIn('UpdateRate.SIM_33ms', body)
        for field in ('bucketName', 'bucketFrame', 'lastUpdateTime',
                      'nextUpdateIndex', 'frameTime', 'accumulatedTime'):
            self.assertIn('"' + field + '"', body)
        self.assertIn('["registered"] = false', body)
        self.assertNotRegex(body, r'\b(?:for|foreach|while)\s*\(')
        self.assertNotRegex(body, r'\b(?:SetValue|SetData|AddBucket|SetTime|AddTime)\s*\(')
        self.assertNotRegex(body, r'\.(?:lastUpdateTime|nextUpdateIndex|frame|accumulatedTime)\s*=(?!=)')
        self.assertIn('["scheduler"] = CaptureClockScheduler()', source)
        self.assertIn('_submittedClock = CaptureClock()', source)
        self.assertIn('["currentClock"] = CaptureClock()', source)

    def test_initial_submissions_keep_only_first_eight_with_independent_json(self):
        source = (ROOT / 'AgentNativeFrameTrace.cs').read_text()
        self.assertRegex(source, r'const int InitialSubmissionLimit\s*=\s*8\s*;')
        callback = self._method_body(source, 'NewFramePostfix')
        self.assertIn('if (!_enabled) return;', callback)
        self.assertRegex(callback, r'if\s*\(_initialSubmissions.Count < InitialSubmissionLimit\)\s*'
                                  r'_initialSubmissions.Add\(new JObject')
        self.assertEqual(1, callback.count('_initialSubmissions.Add('))
        self.assertNotIn('_initialSubmissions.Remove', source)
        self.assertIn('["dt"] = elapsed_seconds', callback)
        self.assertIn('["clock"] = _submittedClock.DeepClone()', callback)
        self.assertIn('["regions"] = _regions.DeepClone()', callback)
        # The two initial blocks belong to the once-per-capture read, never to
        # a per-sample one: cloning them into all 256 samples pushed the
        # cell_samples response past the 1 MiB control ceiling in about
        # fifteen minutes and stopped sustained sampling outright.
        per_sample = self._method_body(source, 'Capture')
        self.assertNotIn('_initialSubmissions', per_sample)
        self.assertNotIn('_initialClockUpdates', per_sample)
        start = self._method_body(source, 'CaptureSessionStart')
        self.assertIn('["initialSubmissions"] = _initialSubmissions.DeepClone()', start)
        self.assertIn('["initialClockUpdates"] = _initialClockUpdates.DeepClone()', start)
        watch = (ROOT / 'AgentCellSampleWatch.cs').read_text()
        self.assertIn('AgentNativeFrameTrace.CaptureSessionStart()', watch)
        reset = self._method_body(source, 'Reset')
        self.assertIn('_initialSubmissions = new JArray();', reset)
        # Three since the clock probe joined the submission and readback
        # patches: GameClock.Sim33ms is the callback that receives the dt each
        # peer's clock actually advances by, and its prefix is read-only.
        self.assertEqual(3, source.count('harmony.Patch('))
        self.assertIn('nameof(GameClock.Sim33ms)', source)
        clock = self._method_body(source, 'ClockUpdatePrefix')
        self.assertIn('if (!_enabled || _initialClockUpdates.Count'
                      ' >= InitialSubmissionLimit) return;', clock)
        self.assertNotRegex(clock, r'\b(?:SetValue|SetData|AddTime)\s*\(')

    @staticmethod
    def _method_body(source, name):
        found = re.search(r'\b' + name + r'\([^)]*\)\s*\{(.*?)\n        \}',
                          source, re.DOTALL)
        if found is None:
            raise AssertionError('missing method body: ' + name)
        return found.group(1)


if __name__ == '__main__':
    unittest.main()
