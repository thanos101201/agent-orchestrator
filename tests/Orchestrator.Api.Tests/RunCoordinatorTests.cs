using Orchestrator.Api.Copilot;
using Orchestrator.Api.Runs;

namespace Orchestrator.Api.Tests;

public class RunCoordinatorTests
{
    [Fact]
    public async Task Second_step_receives_the_first_step_output()
    {
        var directory = CreatePipeline();
        var copilot = new FakeCopilot();
        copilot.Results.Enqueue(new CopilotCliResult(0, "ALPHA\n", ""));
        copilot.Results.Enqueue(new CopilotCliResult(0, "BETA", ""));
        var coordinator = new RunCoordinator(copilot);

        var started = coordinator.Start(new CreateRunRequest("session-123", directory, "pipeline.md"));
        await coordinator.WaitAsync(started.Id);
        var run = Get(coordinator, started.Id);

        Assert.Equal("completed", run.Status);
        Assert.Equal("done", run.Steps[0].Status);
        Assert.Equal("ALPHA", run.Steps[0].Output);
        Assert.Equal("done", run.Steps[1].Status);
        Assert.Equal("BETA", run.Steps[1].Output);
        Assert.Equal("Describe the task.", copilot.Prompts[0]);
        Assert.Equal("List the actions.\n\nPrevious step output\n\nALPHA", copilot.Prompts[1]);
        Assert.Equal(directory, copilot.WorkingDirectories[0]);
        Assert.Equal("session-123", copilot.SessionIds[0]);
    }

    [Fact]
    public async Task A_failed_copilot_exit_stops_the_pipeline()
    {
        var directory = CreatePipeline();
        var copilot = new FakeCopilot();
        copilot.Results.Enqueue(new CopilotCliResult(1, "", "No session found"));
        var coordinator = new RunCoordinator(copilot);

        var started = coordinator.Start(new CreateRunRequest("missing-session", directory, "pipeline.md"));
        await coordinator.WaitAsync(started.Id);
        var run = Get(coordinator, started.Id);

        Assert.Equal("failed", run.Status);
        Assert.Equal("failed", run.Steps[0].Status);
        Assert.Contains("No session found", run.Steps[0].Error);
        Assert.Equal("queued", run.Steps[1].Status);
        Assert.Single(copilot.Prompts);
    }

    [Fact]
    public async Task Cancel_stops_the_run_before_the_next_step()
    {
        var directory = CreatePipeline();
        var copilot = new FakeCopilot { WaitForCancel = true };
        var coordinator = new RunCoordinator(copilot);

        var started = coordinator.Start(new CreateRunRequest("session-123", directory, "pipeline.md"));
        await copilot.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var cancel = coordinator.Cancel(started.Id);
        await coordinator.WaitAsync(started.Id);
        var run = Get(coordinator, started.Id);

        Assert.Equal(CancelResult.Cancelled, cancel);
        Assert.Equal("cancelled", run.Status);
        Assert.Equal("failed", run.Steps[0].Status);
        Assert.Equal("Cancelled", run.Steps[0].Error);
        Assert.Equal("queued", run.Steps[1].Status);
        Assert.Equal(CancelResult.NotRunning, coordinator.Cancel(started.Id));
    }

    [Fact]
    public void Missing_agent_file_is_rejected_before_copilot_starts()
    {
        var directory = Directory.CreateTempSubdirectory("orchestrator-tests-").FullName;
        File.WriteAllText(Path.Combine(directory, "pipeline.md"),
            """
            ---
            steps:
              - id: understand
                agent: agents/missing.md
            ---
            """);
        var copilot = new FakeCopilot();
        var coordinator = new RunCoordinator(copilot);

        var error = Assert.Throws<RunRejectedException>(() =>
            coordinator.Start(new CreateRunRequest("session-123", directory, "pipeline.md")));

        Assert.Equal("Agent file for step 'understand' was not found.", error.Message);
        Assert.Empty(copilot.Prompts);
    }

    private static RunSnapshot Get(RunCoordinator coordinator, Guid id)
    {
        Assert.True(coordinator.TryGet(id, out var run));
        return run;
    }

    private static string CreatePipeline()
    {
        var directory = Directory.CreateTempSubdirectory("orchestrator-tests-").FullName;
        Directory.CreateDirectory(Path.Combine(directory, "agents"));
        File.WriteAllText(Path.Combine(directory, "agents", "understand.md"), "Describe the task.\n");
        File.WriteAllText(Path.Combine(directory, "agents", "plan.md"), "List the actions.\n");
        File.WriteAllText(Path.Combine(directory, "pipeline.md"),
            """
            ---
            steps:
              - id: understand
                agent: agents/understand.md
              - id: plan
                agent: agents/plan.md
            ---
            """);
        return directory;
    }

    private sealed class FakeCopilot : ICopilotCli
    {
        public List<string> Prompts { get; } = [];
        public List<string> SessionIds { get; } = [];
        public List<string> WorkingDirectories { get; } = [];
        public Queue<CopilotCliResult> Results { get; } = new();
        public bool WaitForCancel { get; init; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<CopilotCliResult> RunAsync(CopilotCliRequest request, CancellationToken cancellationToken)
        {
            Prompts.Add(request.Prompt);
            SessionIds.Add(request.SessionId);
            WorkingDirectories.Add(request.WorkingDirectory);
            Started.TrySetResult();
            if (WaitForCancel)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return Results.Dequeue();
        }
    }
}
