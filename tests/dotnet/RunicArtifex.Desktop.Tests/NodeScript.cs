using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json.Nodes;
using TUnit.Core;

namespace RunicArtifex.Desktop.Tests;

// Runs a host's injected script in Node under a harness that shims the page, and returns what the harness writes as JSON.
// Skips the test when Node is not installed.
internal static class NodeScript
{
    internal static async Task<JsonNode> RunAsync(string harness, string script, params string[] arguments)
    {
        var directory = Directory.CreateTempSubdirectory("rax-injected-script-");
        try
        {
            var scriptPath = Path.Combine(directory.FullName, "script.js");
            var harnessPath = Path.Combine(directory.FullName, "harness.js");
            await File.WriteAllTextAsync(scriptPath, script);
            await File.WriteAllTextAsync(harnessPath, harness);
            var start = new ProcessStartInfo("node")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                WorkingDirectory = directory.FullName,
            };
            foreach (var argument in (string[])[harnessPath, scriptPath, .. arguments]) start.ArgumentList.Add(argument);
            Process process;
            try { process = Process.Start(start) ?? throw new InvalidOperationException("Node did not start."); }
            catch (Win32Exception)
            {
                Skip.Test("Node.js is not installed: the injected scripts cannot run.");
                throw;
            }
            using (process)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var error = process.StandardError.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                Assert.True(process.ExitCode == 0, $"Node exited with {process.ExitCode}: {await error}");
                return JsonNode.Parse(await output)!;
            }
        }
        finally
        {
            try { directory.Delete(recursive: true); }
            catch (IOException) { }
        }
    }
}
