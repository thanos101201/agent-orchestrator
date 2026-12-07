using System.Diagnostics;
using System.Text;

namespace Orchestrator.Api.Copilot;

public sealed class CopilotCliException : Exception
{
    public CopilotCliException(string message) : base(message)
    {
    }
}

public sealed record CopilotCliRequest(string SessionId, string WorkingDirectory, string Prompt);

public sealed record CopilotCliResult(int ExitCode, string Stdout, string Stderr);

public interface ICopilotCli
{
    Task<CopilotCliResult> RunAsync(CopilotCliRequest request, CancellationToken cancellationToken);
}

public static class CopilotArguments
{
    // Resume only. Passing a new --session-id UUID creates a session.
    public static IReadOnlyList<string> ForPrompt(string sessionId, string prompt)
    {
        var id = sessionId.Trim();
        if (id.Length == 0)
        {
            throw new ArgumentException("Session id is required.", nameof(sessionId));
        }

        if (id.Contains('\r') || id.Contains('\n'))
        {
            throw new ArgumentException("Session id cannot contain line breaks.", nameof(sessionId));
        }

        return
        [
            "--resume=" + id,
            "--silent",
            "--no-color",
            "--stream=off",
            "-p",
            prompt
        ];
    }
}

public sealed record ProcessRequest(string FileName, string WorkingDirectory, IReadOnlyList<string> Arguments);

public sealed record ProcessResult(int ExitCode, string Stdout, string Stderr);

public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken);
}

public sealed class ProcessRunner : IProcessRunner
{
    public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using var process = new Process();
        process.StartInfo.FileName = request.FileName;
        process.StartInfo.WorkingDirectory = request.WorkingDirectory;
        process.StartInfo.RedirectStandardOutput = true;
        process.StartInfo.RedirectStandardError = true;
        process.StartInfo.UseShellExecute = false;
        process.StartInfo.CreateNoWindow = true;
        process.StartInfo.StandardOutputEncoding = Encoding.UTF8;
        process.StartInfo.StandardErrorEncoding = Encoding.UTF8;
        foreach (var argument in request.Arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 2)
        {
            throw new CopilotCliException($"'{request.FileName}' was not found on PATH.");
        }

        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            await Drain(stdoutTask, stderrTask);
            throw;
        }

        return new ProcessResult(process.ExitCode, await stdoutTask, await stderrTask);
    }

    private static async Task Drain(Task<string> stdoutTask, Task<string> stderrTask)
    {
        try
        {
            await Task.WhenAll(stdoutTask, stderrTask).WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception)
        {
            // The process was killed. Leave the original cancellation in place.
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }
}

public sealed class CopilotCliRunner : ICopilotCli
{
    private readonly IProcessRunner _processes;

    public CopilotCliRunner(IProcessRunner processes)
    {
        _processes = processes;
    }

    public async Task<CopilotCliResult> RunAsync(CopilotCliRequest request, CancellationToken cancellationToken)
    {
        var arguments = CopilotArguments.ForPrompt(request.SessionId, request.Prompt);
        var result = await _processes.RunAsync(
            new ProcessRequest("copilot", request.WorkingDirectory, arguments),
            cancellationToken);
        return new CopilotCliResult(result.ExitCode, result.Stdout, result.Stderr);
    }
}
