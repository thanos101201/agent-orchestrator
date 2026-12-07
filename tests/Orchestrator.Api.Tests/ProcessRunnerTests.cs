using Orchestrator.Api.Copilot;

namespace Orchestrator.Api.Tests;

public class ProcessRunnerTests
{
    [Fact(Timeout = 5000)]
    public async Task Cancel_kills_the_process()
    {
        var runner = new ProcessRunner();
        using var cancellation = new CancellationTokenSource();
        var running = runner.RunAsync(new ProcessRequest("/bin/sleep", "/", ["30"]), cancellation.Token);

        await Task.Delay(200);
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
    }
}
