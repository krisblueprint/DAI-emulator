using System.Diagnostics;
using System.Text;

namespace DAI.Emulator.Desktop;

/// <summary>Sends plain text to a real printer: through CUPS (<c>lp</c> or <c>lpr</c>) on Linux and macOS, through PowerShell's
/// <c>Out-Printer</c> on Windows. Without a printer name the default printer is used.</summary>
public static class PrinterService
{
    public const string NoProgram = "Geen printerprogramma gevonden (lp of lpr). Installeer CUPS of sla het papier op als tekst.";

    /// <summary>Prints the text. Returns null when it was handed to the printer system, otherwise a (Dutch or system) error message.</summary>
    public static async Task<string?> PrintAsync(string text, string? printerName)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return await PrintWindowsAsync(text, printerName);
            return await PrintUnixAsync(text, printerName);
        }
        catch (Exception ex) { return ex.Message; }
    }

    private static async Task<string?> PrintWindowsAsync(string text, string? printerName)
    {
        string path = Path.Combine(Path.GetTempPath(), "dai-papier-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            await File.WriteAllTextAsync(path, text.Replace("\f", "\n").Replace("\n", Environment.NewLine), new UTF8Encoding(true));
            string quoted = path.Replace("'", "''");
            string command = $"Get-Content -LiteralPath '{quoted}' -Encoding UTF8 | Out-Printer";
            if (!string.IsNullOrWhiteSpace(printerName)) command += " -Name '" + printerName.Replace("'", "''") + "'";
            var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", command }) psi.ArgumentList.Add(a);
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("PowerShell kon niet gestart worden.");
            var error = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode == 0) return null;
            string message = (await error).Trim();
            return message.Length > 0 ? message : $"PowerShell gaf code {process.ExitCode}.";
        }
        finally { try { File.Delete(path); } catch { } }
    }

    private static async Task<string?> PrintUnixAsync(string text, string? printerName)
    {
        foreach (string program in new[] { "lp", "lpr" })
        {
            try
            {
                var psi = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardError = true, StandardInputEncoding = new UTF8Encoding(false) };
                if (!string.IsNullOrWhiteSpace(printerName)) { psi.ArgumentList.Add(program == "lp" ? "-d" : "-P"); psi.ArgumentList.Add(printerName); }
                using var process = Process.Start(psi);
                if (process is null) continue;
                var error = process.StandardError.ReadToEndAsync();
                await process.StandardInput.WriteAsync(text);
                process.StandardInput.Close();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                await process.WaitForExitAsync(timeout.Token);
                if (process.ExitCode == 0) return null;
                string message = (await error).Trim();
                return message.Length > 0 ? message : $"{program} gaf code {process.ExitCode}.";
            }
            catch (System.ComponentModel.Win32Exception) { }                 // this program is not installed: try the next one
        }
        return NoProgram;
    }
}
