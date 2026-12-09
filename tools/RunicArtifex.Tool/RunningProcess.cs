using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using RunicArtifex.CommandLine;

namespace RunicArtifex.Application.Tool;

internal sealed class RunningProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly string _label;
    private readonly TaskCompletionSource<int> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _stopping;
    private WindowsJobObject? _job;

    private RunningProcess(Process process, string label)
    {
        _process = process;
        _label = label;
        _process.EnableRaisingEvents = true;
        _process.Exited += (_, _) => _completion.TrySetResult(_process.ExitCode);
    }

    internal Task<int> Completion => _completion.Task;

    /// <summary>The process ID, read once it started, so it stays known after the process has exited.</summary>
    internal int Id { get; private set; }

    /// <summary>
    /// Waits, for at most <paramref name="timeout"/>, until the output of an exited process has been delivered. A
    /// descendant that still holds the pipes open must not stall the caller.
    /// </summary>
    internal async Task DrainOutputAsync(TimeSpan timeout)
    {
        try
        {
            await _process.WaitForExitAsync().WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
        }
    }

    internal event Action<string>? OutputReceived;

    internal static RunningProcess Start(
        string label,
        string executable,
        string workingDirectory,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string?>? environment = null,
        Func<string, bool>? suppressLine = null,
        Action<string>? observeLine = null,
        bool holdInput = false,
        bool endTreeAtStop = false)
    {
        ProcessStartInfo startInfo = CommandRunner.CreateStartInfo(
            executable,
            workingDirectory,
            arguments);
        // holdInput: a pipe that stays open and empty instead of dev's terminal, for a serve-only Window, which stops
        // serving at a line on its standard input (an Enter in the terminal) but not at its end.
        // With the stop request on dev's standard input (StandardInputStop), every process gets one, so only dev reads it.
        startInfo.RedirectStandardInput = holdInput || StandardInputStop.HoldsChildInput;
        if (environment is not null)
        {
            foreach ((string key, string? value) in environment)
            {
                if (value is null)
                {
                    startInfo.Environment.Remove(key);
                }
                else
                {
                    startInfo.Environment[key] = value;
                }
            }
        }

        var process = new Process { StartInfo = startInfo };
        var running = new RunningProcess(process, label);
        process.OutputDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is not null)
            {
                observeLine?.Invoke(eventArgs.Data);
                running.OutputReceived?.Invoke(eventArgs.Data);
                if (suppressLine?.Invoke(eventArgs.Data) == true) return;
                Console.Out.WriteLine($"[{label}] {eventArgs.Data}");
            }
        };
        process.ErrorDataReceived += (_, eventArgs) =>
        {
            if (eventArgs.Data is not null)
            {
                observeLine?.Invoke(eventArgs.Data);
                running.OutputReceived?.Invoke(eventArgs.Data);
                if (suppressLine?.Invoke(eventArgs.Data) == true) return;
                Console.Error.WriteLine($"[{label}] {eventArgs.Data}");
            }
        };

        try
        {
            if (!process.Start())
            {
                throw new IOException($"Could not start '{executable}'.");
            }

            running.Id = process.Id;
            // endTreeAtStop: on Windows, the process and everything it starts go in a kill-on-close job, which the stop
            // ends even when the process itself has exited first (#1163). Elsewhere, and when Windows refuses, the stop
            // ends the process tree as before.
            running._job = endTreeAtStop ? WindowsJobObject.TryAssign(process) : null;
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return running;
        }
        catch (Exception exception) when (
            exception is System.ComponentModel.Win32Exception
                or InvalidOperationException)
        {
            process.Dispose();
            throw new DevDevelopmentException(
                "RAXDEV1004",
                $"Could not start '{CommandRunner.DescribeProgram(executable, arguments)}'. Ensure it is installed and available on PATH.",
                $"Executable: {executable}\n" + CommandRunner.LocalDetail(workingDirectory, "Run 'dotnet rax doctor' to check prerequisites."), category: CommandExitCategory.Unavailable);
        }
    }

    /// <summary>
    /// Asks the application to stop as Ctrl+C in a terminal would, waits up to <paramref name="grace"/> for it to
    /// exit, then kills whatever remains of the process tree. <paramref name="timeProvider"/> times the grace; tests pass
    /// a fake clock.
    /// </summary>
    internal async Task StopGracefullyAsync(TimeSpan grace, TimeProvider? timeProvider = null)
    {
        if (Interlocked.Exchange(ref _stopping, 1) != 0)
        {
            await Completion.ConfigureAwait(false);
            return;
        }

        using var timeout = new CancellationTokenSource(grace, timeProvider ?? TimeProvider.System);
        try
        {
            if (!Completion.IsCompleted)
            {
                IReadOnlyList<int> targets = await ProcessTreeSignal
                    .RequestStopAsync(_process.Id, timeout.Token, message => Console.Error.WriteLine($"[{_label}] {message}"))
                    .ConfigureAwait(false);
                while (!Completion.IsCompleted && !targets.All(ProcessTreeSignal.HasExited))
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            Console.Error.WriteLine(
                $"[{_label}] The application did not stop within {grace.TotalSeconds:0.#} seconds; ending it.");
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException
            or System.ComponentModel.Win32Exception or DevUsageException)
        {
            Console.Error.WriteLine($"[{_label}] Could not ask the application to stop: {exception.Message}");
        }

        await TerminateAsync().ConfigureAwait(false);
    }

    internal async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _stopping, 1) != 0)
        {
            await Completion.ConfigureAwait(false);
            return;
        }

        await TerminateAsync().ConfigureAwait(false);
    }

    private async Task TerminateAsync()
    {
        _job?.Terminate();
        CommandRunner.TryTerminate(_process);
        try
        {
            await Completion.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new IOException($"Process '{_process.StartInfo.FileName}' did not stop.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await StopAsync().ConfigureAwait(false);
        }
        finally
        {
            _job?.Dispose();
            _process.Dispose();
        }
    }
}
