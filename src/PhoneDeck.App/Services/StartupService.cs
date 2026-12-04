using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace PhoneDeck.App.Services;

/// <summary>
/// Per-user auto-start. Normally the Run key. When PhoneDeck runs elevated (for example with
/// "Run as administrator" set in the exe's compatibility settings), Windows silently skips Run-key
/// entries that need elevation at sign-in, so a logon task with highest privileges is used instead.
/// </summary>
public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // Deliberately the same value the CLI's --install-autostart writes: only one PhoneDeck
    // peripheral may own the radio, so enabling one has to displace the other.
    private const string RunValue = "PhoneDeck";

    private const string TaskName = "PhoneDeck";

    public const string TrayArgument = "--tray";

    /// <summary>Null when the app is running through `dotnet run`, where there is no exe to register.</summary>
    public static string? ExePath
    {
        get
        {
            var exe = Environment.ProcessPath;
            return exe is null || exe.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase) ? null : exe;
        }
    }

    public static string? Command => ExePath is { } exe ? $"\"{exe}\" {TrayArgument}" : null;

    public static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    public static Action<string>? Log { get; set; }

    public static bool IsEnabled() => RunValueExists() || TaskExists();

    public static void Set(bool enabled)
    {
        if (!enabled)
        {
            DeleteRunValue();
            if (TaskExists()) DeleteTask();
            return;
        }

        if (IsElevated && ExePath is { } exe && CreateTask(exe))
        {
            // The Run entry would be skipped at sign-in anyway; one owner is enough.
            DeleteRunValue();
            return;
        }

        if (Command is { } command)
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKey);
            key.SetValue(RunValue, command);
        }
    }

    /// <summary>
    /// Auto-start turned on before this fix wrote only the Run key, which an elevated PhoneDeck never
    /// gets started from. Converts it once the app is seen running elevated, and refreshes the task's
    /// path if the exe has moved.
    /// </summary>
    public static void RepairIfNeeded()
    {
        try
        {
            if (!IsElevated || ExePath is not { } exe) return;
            var hasTask = TaskExists();
            if (RunValueExists() && !hasTask)
            {
                if (CreateTask(exe))
                {
                    DeleteRunValue();
                    Log?.Invoke("start with Windows: moved to a logon task, since PhoneDeck runs as administrator");
                }
            }
            else if (hasTask && !TaskPointsTo(exe))
            {
                if (CreateTask(exe)) Log?.Invoke("start with Windows: logon task updated to this exe");
            }
        }
        catch (Exception ex)
        {
            Log?.Invoke($"start with Windows: could not check: {ex.Message}");
        }
    }

    private static bool RunValueExists()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(RunValue) is string value && value.Length > 0;
    }

    private static void DeleteRunValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(RunValue, throwOnMissingValue: false);
    }

    private static bool TaskExists() => Schtasks($"/Query /TN \"{TaskName}\"", out _) == 0;

    private static bool TaskPointsTo(string exe) =>
        Schtasks($"/Query /TN \"{TaskName}\" /XML", out var xml) == 0 &&
        xml.Contains(SecurityElement.Escape(exe), StringComparison.OrdinalIgnoreCase);

    private static void DeleteTask()
    {
        if (Schtasks($"/Delete /TN \"{TaskName}\" /F", out var output) != 0)
            Log?.Invoke($"start with Windows: could not remove the logon task: {output.Trim()}");
    }

    private static bool CreateTask(string exe)
    {
        var file = Path.Combine(Path.GetTempPath(), $"PhoneDeck-task-{Environment.ProcessId}.xml");
        try
        {
            File.WriteAllText(file, TaskXml(exe), Encoding.Unicode);
            if (Schtasks($"/Create /TN \"{TaskName}\" /XML \"{file}\" /F", out var output) == 0) return true;
            Log?.Invoke($"start with Windows: could not create the logon task: {output.Trim()}");
            return false;
        }
        finally
        {
            try { File.Delete(file); } catch (IOException) { }
        }
    }

    /// <summary>
    /// At sign-in of this user only, with highest privileges, no time limit, on battery too, and a
    /// short delay so the Bluetooth stack is up before the peripheral starts.
    /// </summary>
    internal static string TaskXml(string exe)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var user = SecurityElement.Escape(identity.Name);
        var command = SecurityElement.Escape(exe);
        var folder = SecurityElement.Escape(Path.GetDirectoryName(exe) ?? string.Empty);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>Starts PhoneDeck in the notification area at sign-in.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{user}</UserId>
                  <Delay>PT10S</Delay>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
                <Enabled>true</Enabled>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{command}</Command>
                  <Arguments>{TrayArgument}</Arguments>
                  <WorkingDirectory>{folder}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    private static int Schtasks(string arguments, out string output)
    {
        var info = new ProcessStartInfo("schtasks.exe", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        try
        {
            using var process = Process.Start(info)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(10_000))
            {
                process.Kill();
                output = "schtasks timed out";
                return -1;
            }
            output = stdout.Result + stderr.Result;
            return process.ExitCode;
        }
        catch (Exception ex)
        {
            output = ex.Message;
            return -1;
        }
    }
}
