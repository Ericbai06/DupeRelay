#if DEBUG
namespace ONI_Together.DebugTools
{
	internal static class SoakTickBarrier
	{
		internal static bool IsNextSegment(
			(int RunId, int SampleId) completed,
			int runId,
			int sampleId)
		{
			return runId > 0 && sampleId > 0
				&& (completed.RunId == 0
					? sampleId == 1
					: runId == completed.RunId
					  && sampleId == completed.SampleId + 1);
		}
	}
}
#endif
