#if DEBUG
using System;
using System.IO;
using System.Linq;
using System.Text;
using ONI_Together.Diagnostics;

namespace ONI_Together.DebugTools.AgentControl
{
	internal sealed class AgentControlMailbox
	{
		private static readonly Encoding Utf8 = new UTF8Encoding(false);
		private readonly AgentControlMailboxPaths _paths;
		private readonly AgentControlOperations _operations;
		private bool _initialized;
		private string _lastPollFailure;

		internal AgentControlMailbox(string root, Func<string, AgentControlOperations> operations)
		{
			_paths = new AgentControlMailboxPaths(root);
			_operations = operations?.Invoke(_paths.Artifacts)
			              ?? throw new ArgumentNullException(nameof(operations));
		}

		internal string Root => _paths.Root;

		internal void Poll()
		{
			try
			{
				EnsureInitialized();
				if (TryClaimNext(out string workPath))
					ProcessClaim(workPath);
				_lastPollFailure = null;
			}
			catch (Exception exception)
			{
				LogPollFailure(exception);
			}
		}

		private void EnsureInitialized()
		{
			if (_initialized)
				return;
			_paths.CreateDirectories();
			RecoverOrphans();
			_initialized = true;
			ProductionLog.Log($"[AgentControl] mailbox={_paths.Root}");
		}

		private void RecoverOrphans()
		{
			foreach (string workPath in OrderedJsonFiles(_paths.Work))
				RecoverOrphan(workPath);
		}

		private void RecoverOrphan(string workPath)
		{
			string fileName = Path.GetFileName(workPath);
			string responsePath = Path.Combine(_paths.Responses, fileName);
			if (File.Exists(responsePath))
			{
				File.Delete(workPath);
				return;
			}

			if (!TryReadRequest(workPath, out AgentControlRequest request, out AgentControlResponse error))
			{
				if (TryWriteResponse(responsePath, error))
					File.Delete(workPath);
				return;
			}
			if (AgentControlOperations.IsReplaySafe(request.Operation))
			{
				RequeueReplaySafe(workPath, fileName);
				return;
			}
			AgentControlResponse interrupted = AgentControlResponse.Fail(
				request.Id,
				request.Operation,
				AgentControlError.NonRetryable(
					"interrupted_unknown_outcome",
					"The game stopped before this mutation wrote its response."));
			if (TryWriteResponse(responsePath, interrupted))
				File.Delete(workPath);
		}

		private void RequeueReplaySafe(string workPath, string fileName)
		{
			string requestPath = Path.Combine(_paths.Requests, fileName);
			if (File.Exists(requestPath))
			{
				File.Delete(workPath);
				return;
			}
			File.Move(workPath, requestPath);
		}

		private bool TryClaimNext(out string workPath)
		{
			workPath = null;
			string requestPath = OrderedJsonFiles(_paths.Requests).FirstOrDefault();
			if (requestPath == null)
				return false;
			workPath = Path.Combine(_paths.Work, Path.GetFileName(requestPath));
			if (File.Exists(workPath))
				return false;
			File.Move(requestPath, workPath);
			return true;
		}

		private void ProcessClaim(string workPath)
		{
			string fileName = Path.GetFileName(workPath);
			string responsePath = Path.Combine(_paths.Responses, fileName);
			if (File.Exists(responsePath))
			{
				File.Delete(workPath);
				return;
			}
			if (!TryReadRequest(workPath, out AgentControlRequest request, out AgentControlResponse error))
			{
				Complete(workPath, responsePath, error);
				return;
			}
			if (!string.Equals(Path.GetFileNameWithoutExtension(fileName), request.Id, StringComparison.Ordinal))
			{
				string fileId = Path.GetFileNameWithoutExtension(fileName);
				Complete(workPath, responsePath, AgentControlResponse.Fail(
					fileId,
					request.Operation,
					AgentControlError.NonRetryable(
						"request_id_mismatch",
						"Request id must match its filename.")));
				return;
			}
			Execute(workPath, responsePath, request);
		}

		private void Execute(
			string workPath, string responsePath, AgentControlRequest request)
		{
			AgentControlResponse response;
			try
			{
				response = _operations.Execute(request);
			}
			catch (Exception exception)
			{
				ProductionLog.LogError(
					$"[AgentControl] id={request.Id} op={request.Operation}: {exception}");
				response = AgentControlResponse.Fail(
					request.Id,
					request.Operation,
					AgentControlError.NonRetryable(
						"operation_failed",
						$"{exception.GetType().Name}: {exception.Message}"));
			}
			Complete(workPath, responsePath, response);
		}

		private void Complete(
			string workPath, string responsePath, AgentControlResponse response)
		{
			if (!TryWriteResponse(responsePath, response))
				return;
			File.Delete(workPath);
			string status = response.Success ? "OK" : "FAIL";
			ProductionLog.Log(
				$"[AgentControl][{status}] id={response.Id} op={response.Operation}");
		}

		private static bool TryReadRequest(
			string path,
			out AgentControlRequest request,
			out AgentControlResponse error)
		{
			request = null;
			error = null;
			string fallbackId = Path.GetFileNameWithoutExtension(path);
			try
			{
				var info = new FileInfo(path);
				if (info.Length > AgentControlProtocol.MaxRequestBytes)
					throw new AgentControlProtocolException(
						"request_too_large", "Request exceeds 64 KiB.");
				request = AgentControlProtocol.ParseRequest(File.ReadAllText(path, Utf8));
				return true;
			}
			catch (AgentControlProtocolException exception)
			{
				error = AgentControlResponse.Fail(
					fallbackId,
					string.Empty,
					AgentControlError.NonRetryable(exception.Code, exception.Message));
				return false;
			}
			catch (Exception exception)
			{
				error = AgentControlResponse.Fail(
					fallbackId,
					string.Empty,
					AgentControlError.RetryableError(
						"request_read_failed",
						$"{exception.GetType().Name}: {exception.Message}"));
				return false;
			}
		}

		private static bool TryWriteResponse(
			string responsePath, AgentControlResponse response)
		{
			if (File.Exists(responsePath))
				return true;
			string tempPath = Path.Combine(
				Path.GetDirectoryName(responsePath),
				"." + Path.GetFileName(responsePath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
			try
			{
				File.WriteAllText(
					tempPath, AgentControlProtocol.SerializeResponse(response) + "\n", Utf8);
				File.Move(tempPath, responsePath);
				return true;
			}
			finally
			{
				if (File.Exists(tempPath))
					File.Delete(tempPath);
			}
		}

		private static IOrderedEnumerable<string> OrderedJsonFiles(string directory)
			=> Directory.EnumerateFiles(directory, "*.json", SearchOption.TopDirectoryOnly)
				.OrderBy(Path.GetFileName, StringComparer.Ordinal);

		private void LogPollFailure(Exception exception)
		{
			string failure = exception.GetType().Name + ": " + exception.Message;
			if (string.Equals(failure, _lastPollFailure, StringComparison.Ordinal))
				return;
			_lastPollFailure = failure;
			ProductionLog.LogWarning("[AgentControl] poll failed: " + failure);
		}
	}

	internal sealed class AgentControlMailboxPaths
	{
		internal string Root { get; }
		internal string Requests { get; }
		internal string Work { get; }
		internal string Responses { get; }
		internal string Artifacts { get; }

		internal AgentControlMailboxPaths(string root)
		{
			if (string.IsNullOrWhiteSpace(root))
				throw new ArgumentException("Mailbox root is required.", nameof(root));
			Root = Path.GetFullPath(root);
			Requests = Path.Combine(Root, "requests");
			Work = Path.Combine(Root, "work");
			Responses = Path.Combine(Root, "responses");
			Artifacts = Path.Combine(Root, "artifacts");
		}

		internal void CreateDirectories()
		{
			Directory.CreateDirectory(Requests);
			Directory.CreateDirectory(Work);
			Directory.CreateDirectory(Responses);
			Directory.CreateDirectory(Artifacts);
		}
	}
}
#endif
