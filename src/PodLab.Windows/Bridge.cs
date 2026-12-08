using System.Diagnostics;
using System.Text.RegularExpressions;
namespace PodLab.Windows;

internal sealed record Bridge(string Transport = "", string Target = "", string AirPods = "")
{
    private static readonly Regex SshHost = new(@"\A[A-Za-z0-9_][A-Za-z0-9_.-]{0,31}@[A-Za-z0-9][A-Za-z0-9.-]{0,252}\z");
    private static readonly Regex Distro = new(@"\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z");
    private static readonly Regex Mac = new(@"\A(?:[0-9A-Fa-f]{2}:){5}[0-9A-Fa-f]{2}\z");
    public bool Valid => !string.IsNullOrEmpty(AirPods) && !string.IsNullOrEmpty(Target) && Mac.IsMatch(AirPods) && (Transport switch {
        "SSH" => SshHost.IsMatch(Target), "WSL" => Distro.IsMatch(Target), _ => false
    });
    public static bool IsMode(string mode) => mode is "anc" or "transparency" or "adaptive" or "off";

    public async Task<string> SendAsync(string mode, CancellationToken token)
    {
        if (!Valid || !IsMode(mode)) throw new ArgumentException("Invalid bridge settings or mode.");
        var program = Transport == "SSH" ? "OpenSSH/ssh.exe" : "wsl.exe";
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, program)) {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        string[] args = Transport == "SSH"
            ? ["-T", "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes",
               "-o", "ConnectTimeout=5", "--", Target, "podlab-noise", AirPods, mode]
            : ["--distribution", Target, "--exec", "/usr/local/bin/podlab-noise", AirPods, mode];
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        using var process = Process.Start(info) ?? throw new IOException("Could not start the Linux bridge.");
        var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
        try {
            await process.WaitForExitAsync(timeout.Token);
            var output = (await stdout).Trim();
            var errors = (await stderr).Trim();
            if (process.ExitCode != 0)
                throw new IOException(Limit(errors.Length > 0 ? errors : "The Linux bridge failed."));
            return output == "CONFIRMED" ? "AirPods confirmed the mode." :
                output == "SENT" ? "Command sent; AirPods didn’t confirm it." : "Unexpected bridge response.";
        } catch (OperationCanceledException) {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            if (token.IsCancellationRequested) throw;
            throw new TimeoutException("Linux bridge timed out.");
        }
    }

    private static string Limit(string value) => new(value.Take(250).Select(c => char.IsControl(c) ? ' ' : c).ToArray());
}
