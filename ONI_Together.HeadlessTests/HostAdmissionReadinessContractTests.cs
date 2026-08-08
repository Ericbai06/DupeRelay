using System;

namespace ONI_Together.HeadlessTests;

internal static class HostAdmissionReadinessContractTests
{
    internal static int RunCli()
    {
        try
        {
            FreshHostRestoresBeforeAdmissionAndHostLive();
            Console.WriteLine("PASS host admission readiness contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL host admission readiness contract: " + error);
            return 1;
        }
    }

    private static void FreshHostRestoresBeforeAdmissionAndHostLive()
    {
        string control = Source(
            "Multiplayer/Host/HostCanonicalControlFlow.cs");
        Require(control, "ScheduleRestoreAfterCompletedReload");
        Require(control, "_cut.MarkRestoreScheduled(");
        Require(control, "ControlCommandContracts.RestoreRegistrationId");

        string slot = Source(
            "Multiplayer/Integration/Bootstrap/HostAuthoritySessionSlot.cs");
        Require(slot, "ScheduleRestoreAfterCompletedReload");
        Require(slot, "IsCanonicalLive");

        string ports = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionLifecycleBridge.cs");
        Require(ports, "HostAuthoritySessionSlot HostSession");
        Require(ports, "HostWorldReloadFence HostReloadFence");
        Require(ports, "_hostAuthority.ScheduleRestoreAfterCompletedReload(");
        Require(ports, "if (!_hostAuthority.IsCanonicalLive)");

        int assembled = ports.IndexOf(
            "_activeRuntime = _coordinator.AssembleFreshHost(request);",
            StringComparison.Ordinal);
        int restored = ports.IndexOf(
            "_hostAuthority.ScheduleRestoreAfterCompletedReload(",
            StringComparison.Ordinal);
        RequireCondition(assembled >= 0 && restored > assembled,
            "Fresh-host RESTORE must be scheduled after the exact authority is assembled.");
        RequireCondition(ports.IndexOf(
                "committed?.Invoke();",
                StringComparison.Ordinal) > restored,
            "Host activation callback must remain after fresh-host RESTORE scheduling.");

        string owner = Source(
            "Multiplayer/Integration/Runtime/ProductionSessionActivationOwner.cs");
        int activeRuntime = owner.IndexOf(
            "_runtime = _sessions.ActiveRuntime",
            StringComparison.Ordinal);
        int commit = owner.IndexOf(
            "_root.TryCommitHostWorldActivation()",
            StringComparison.Ordinal);
        RequireCondition(activeRuntime >= 0 && commit > activeRuntime,
            "HostLive publication must still require the active runtime.");
        Require(owner, "_sessions.BindHostActivationCommitted");

        string activation = Source(
            "Multiplayer/Host/HostAuthorityActivation.cs");
        Require(activation, "_cut.IsLive");
        Require(activation, "Host world activation requires a live canonical cut.");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException("Missing production source: " + path);
        return File.ReadAllText(path);
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start);
                 current != null;
                 current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName,
                        "ONI_Together/ONI_Together.csproj")))
                    return current.FullName;
            }
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }

    private static void Require(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            return;
        throw new InvalidOperationException(
            "Host admission readiness contract is missing: " + token);
    }

    private static void RequireCondition(bool condition, string detail)
    {
        if (condition)
            return;
        throw new InvalidOperationException(
            "Host admission readiness contract is missing: " + detail);
    }
}
