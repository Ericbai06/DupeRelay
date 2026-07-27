using System.Collections.Generic;

namespace ONI_Together.Networking.Determinism
{
	internal static class DeterministicSaveCoordinator
	{
		private readonly struct Request
		{
			internal readonly SaveLoader Loader;
			internal readonly string Filename;
			internal readonly bool IsAutoSave;
			internal readonly bool UpdateSavePointer;

			internal Request(
				SaveLoader loader, string filename,
				bool isAutoSave, bool updateSavePointer)
			{
				Loader = loader;
				Filename = filename;
				IsAutoSave = isAutoSave;
				UpdateSavePointer = updateSavePointer;
			}
		}

		private static readonly Queue<Request> Pending = new();
		private static bool _executing;

		internal static bool IsExecuting => _executing;

		internal static void Enqueue(
			SaveLoader loader, string filename,
			bool isAutoSave, bool updateSavePointer)
		{
			Pending.Enqueue(new Request(
				loader, filename, isAutoSave, updateSavePointer));
		}

		internal static void RunReady()
		{
			if (Pending.Count == 0
			    || DeterministicBaselineReadiness.IsBusy)
				return;
			Request request = Pending.Dequeue();
			_executing = true;
			try
			{
				request.Loader.Save(
					request.Filename, request.IsAutoSave,
					request.UpdateSavePointer);
			}
			finally
			{
				_executing = false;
			}
		}

		internal static void Reset()
		{
			Pending.Clear();
			_executing = false;
		}
	}
}
