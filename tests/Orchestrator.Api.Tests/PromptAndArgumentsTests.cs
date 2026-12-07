using Orchestrator.Api.Copilot;
using Orchestrator.Api.Pipeline;

namespace Orchestrator.Api.Tests;

public class PromptAndArgumentsTests
{
    [Fact]
    public void First_step_prompt_is_the_subagent_text()
    {
        var prompt = PromptBuilder.Build("  Describe the task.  ", null);

        Assert.Equal("Describe the task.", prompt);
        Assert.DoesNotContain(PromptBuilder.PreviousOutputHeading, prompt);
    }

    [Fact]
    public void Later_step_prompt_appends_the_previous_output()
    {
        var prompt = PromptBuilder.Build("List the actions.", "ALPHA");

        Assert.Equal(
            "List the actions.\n\nPrevious step output\n\nALPHA",
            prompt);
    }

    [Fact]
    public void Cli_arguments_resume_the_given_session()
    {
        var arguments = CopilotArguments.ForPrompt("session-123", "hello");

        Assert.Equal(
            ["--resume=session-123", "--silent", "--no-color", "--stream=off", "-p", "hello"],
            arguments);
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("--session-id", StringComparison.Ordinal));
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("--name", StringComparison.Ordinal));
        Assert.DoesNotContain(arguments, argument => argument.StartsWith("--agent", StringComparison.Ordinal));
    }

    [Fact]
    public void Cli_arguments_require_a_session_id()
    {
        Assert.Throws<ArgumentException>(() => CopilotArguments.ForPrompt("  ", "hello"));
    }
}
