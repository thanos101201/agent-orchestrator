using System.Collections.Concurrent;
using Orchestrator.Api.Copilot;
using Orchestrator.Api.Pipeline;

namespace Orchestrator.Api.Runs;

public sealed class RunRejectedException : Exception
{
    public RunRejectedException(string message) : base(message)
    {
    }
}

public sealed record CreateRunRequest(string? SessionId, string? WorkingDirectory, string? PipelinePath);

public sealed record StepSnapshot(string Id, string Agent, string Status, string? Output, string? Error);

public sealed record RunSnapshot(
    Guid Id,
    string Status,
    string? Error,
    string? CurrentStepId,
    IReadOnlyList<StepSnapshot> Steps);

public enum CancelResult
{
    Cancelled,
    NotFound,
    NotRunning
}

public sealed class RunCoordinator
{
    private readonly ICopilotCli _copilot;
    private readonly ConcurrentDictionary<Guid, RunState> _runs = new();
    private readonly ConcurrentDictionary<Guid, Task> _executions = new();

    public RunCoordinator(ICopilotCli copilot)
    {
        _copilot = copilot;
    }

    public RunSnapshot Start(CreateRunRequest request)
    {
        var sessionId = request.SessionId?.Trim() ?? "";
        if (sessionId.Length == 0)
        {
            throw new RunRejectedException("Session id is required.");
        }

        if (sessionId.Contains('\r') || sessionId.Contains('\n'))
        {
            throw new RunRejectedException("Session id cannot contain line breaks.");
        }

        var workingDirectoryInput = request.WorkingDirectory?.Trim() ?? "";
        if (!Path.IsPathRooted(workingDirectoryInput))
        {
            throw new RunRejectedException("Working directory must be an absolute path.");
        }

        string workingDirectory;
        try
        {
            workingDirectory = Path.GetFullPath(workingDirectoryInput);
        }
        catch (Exception)
        {
            throw new RunRejectedException("Working directory is not a valid path.");
        }

        if (!Directory.Exists(workingDirectory))
        {
            throw new RunRejectedException("Working directory does not exist.");
        }

        var pipelinePath = ResolvePath(workingDirectory, request.PipelinePath, "Pipeline path");
        PipelineDefinition pipeline;
        try
        {
            pipeline = PipelineParser.ParseFile(pipelinePath);
        }
        catch (PipelineException ex)
        {
            throw new RunRejectedException(ex.Message);
        }

        var steps = new List<StepState>();
        foreach (var step in pipeline.Steps)
        {
            var agentPath = ResolvePath(workingDirectory, step.Agent, $"Agent path for step '{step.Id}'");
            if (!File.Exists(agentPath))
            {
                throw new RunRejectedException($"Agent file for step '{step.Id}' was not found.");
            }

            steps.Add(new StepState(step.Id, step.Agent, agentPath));
        }

        var run = new RunState(Guid.NewGuid(), sessionId, workingDirectory, steps);
        _runs[run.Id] = run;
        _executions[run.Id] = ExecuteAsync(run);
        return run.Snapshot();
    }

    public bool TryGet(Guid id, out RunSnapshot snapshot)
    {
        if (_runs.TryGetValue(id, out var run))
        {
            snapshot = run.Snapshot();
            return true;
        }

        snapshot = null!;
        return false;
    }

    public CancelResult Cancel(Guid id)
    {
        if (!_runs.TryGetValue(id, out var run))
        {
            return CancelResult.NotFound;
        }

        lock (run.Gate)
        {
            if (run.Status != "running")
            {
                return CancelResult.NotRunning;
            }

            run.Status = "cancelled";
            var current = run.Steps.FirstOrDefault(step => step.Status == "running");
            if (current is not null)
            {
                current.Status = "failed";
                current.Error = "Cancelled";
            }

            run.Cancellation.Cancel();
            return CancelResult.Cancelled;
        }
    }

    public Task WaitAsync(Guid id)
    {
        return _executions[id];
    }

    private async Task ExecuteAsync(RunState run)
    {
        try
        {
            string? previousOutput = null;
            foreach (var step in run.Steps)
            {
                lock (run.Gate)
                {
                    if (run.Status != "running")
                    {
                        return;
                    }

                    step.Status = "running";
                    run.CurrentStepId = step.Id;
                }

                string instructions;
                try
                {
                    instructions = File.ReadAllText(step.AgentPath);
                }
                catch (Exception ex)
                {
                    Fail(run, step, ex.Message);
                    return;
                }

                if (string.IsNullOrWhiteSpace(instructions))
                {
                    Fail(run, step, $"Subagent file for step '{step.Id}' is empty.");
                    return;
                }

                var prompt = PromptBuilder.Build(instructions, previousOutput);
                CopilotCliResult result;
                try
                {
                    result = await _copilot.RunAsync(
                        new CopilotCliRequest(run.SessionId, run.WorkingDirectory, prompt),
                        run.Cancellation.Token);
                }
                catch (OperationCanceledException)
                {
                    MarkCancelled(run);
                    return;
                }

                if (result.ExitCode != 0)
                {
                    Fail(run, step, DescribeFailure(result));
                    return;
                }

                var output = result.Stdout.Trim();
                if (output.Length == 0)
                {
                    Fail(run, step, "copilot returned an empty response.");
                    return;
                }

                lock (run.Gate)
                {
                    if (run.Status != "running")
                    {
                        return;
                    }

                    step.Status = "done";
                    step.Output = output;
                    previousOutput = output;
                }
            }

            lock (run.Gate)
            {
                if (run.Status == "running")
                {
                    run.Status = "completed";
                }
            }
        }
        catch (OperationCanceledException)
        {
            MarkCancelled(run);
        }
        catch (Exception ex)
        {
            lock (run.Gate)
            {
                if (run.Status == "cancelled")
                {
                    return;
                }

                run.Status = "failed";
                run.Error = ex.Message;
                var current = run.Steps.FirstOrDefault(step => step.Status == "running");
                if (current is not null)
                {
                    current.Status = "failed";
                    current.Error = ex.Message;
                }
            }
        }
    }

    private static void Fail(RunState run, StepState step, string error)
    {
        lock (run.Gate)
        {
            if (run.Status != "running")
            {
                return;
            }

            step.Status = "failed";
            step.Error = error;
            run.Status = "failed";
            run.Error = error;
            run.CurrentStepId = step.Id;
        }
    }

    private static void MarkCancelled(RunState run)
    {
        lock (run.Gate)
        {
            if (run.Status == "cancelled")
            {
                return;
            }

            run.Status = "cancelled";
            var current = run.Steps.FirstOrDefault(step => step.Status == "running");
            if (current is not null)
            {
                current.Status = "failed";
                current.Error = "Cancelled";
            }
        }
    }

    private static string DescribeFailure(CopilotCliResult result)
    {
        var parts = new List<string> { $"copilot exited with code {result.ExitCode}." };
        if (!string.IsNullOrWhiteSpace(result.Stderr))
        {
            parts.Add(result.Stderr.Trim());
        }

        if (!string.IsNullOrWhiteSpace(result.Stdout))
        {
            parts.Add(result.Stdout.Trim());
        }

        return string.Join("\n", parts);
    }

    private static string ResolvePath(string workingDirectory, string? path, string label)
    {
        var value = path?.Trim() ?? "";
        if (value.Length == 0)
        {
            throw new RunRejectedException($"{label} is required.");
        }

        try
        {
            var combined = Path.IsPathRooted(value) ? value : Path.Combine(workingDirectory, value);
            return Path.GetFullPath(combined);
        }
        catch (Exception)
        {
            throw new RunRejectedException($"{label} is not a valid path.");
        }
    }

    private sealed class RunState
    {
        public RunState(Guid id, string sessionId, string workingDirectory, List<StepState> steps)
        {
            Id = id;
            SessionId = sessionId;
            WorkingDirectory = workingDirectory;
            Steps = steps;
        }

        public Guid Id { get; }
        public string SessionId { get; }
        public string WorkingDirectory { get; }
        public List<StepState> Steps { get; }
        public object Gate { get; } = new();
        public CancellationTokenSource Cancellation { get; } = new();
        public string Status { get; set; } = "running";
        public string? Error { get; set; }
        public string? CurrentStepId { get; set; }

        public RunSnapshot Snapshot()
        {
            lock (Gate)
            {
                return new RunSnapshot(
                    Id,
                    Status,
                    Error,
                    CurrentStepId,
                    Steps.Select(step => new StepSnapshot(step.Id, step.Agent, step.Status, step.Output, step.Error)).ToList());
            }
        }
    }

    private sealed class StepState
    {
        public StepState(string id, string agent, string agentPath)
        {
            Id = id;
            Agent = agent;
            AgentPath = agentPath;
        }

        public string Id { get; }
        public string Agent { get; }
        public string AgentPath { get; }
        public string Status { get; set; } = "queued";
        public string? Output { get; set; }
        public string? Error { get; set; }
    }
}
