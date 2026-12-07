using Orchestrator.Api.Pipeline;

namespace Orchestrator.Api.Tests;

public class PipelineParserTests
{
    [Fact]
    public void Parse_reads_steps_in_order_and_ignores_text_after_frontmatter()
    {
        var pipeline = PipelineParser.Parse(
            """
            ---
            steps:
              - id: understand
                agent: agents/understand.md
              - id: plan
                agent: agents/plan.md
            ---

            This note is not part of the pipeline.
            """);

        Assert.Equal(
            [new PipelineStep("understand", "agents/understand.md"), new PipelineStep("plan", "agents/plan.md")],
            pipeline.Steps);
    }

    [Fact]
    public void Parse_rejects_a_duplicate_step_id()
    {
        var error = Assert.Throws<PipelineException>(() => PipelineParser.Parse(
            """
            ---
            steps:
              - id: understand
                agent: agents/understand.md
              - id: understand
                agent: agents/plan.md
            ---
            """));

        Assert.Equal("Duplicate step id 'understand'.", error.Message);
    }

    [Fact]
    public void Parse_rejects_a_missing_closing_marker()
    {
        var error = Assert.Throws<PipelineException>(() => PipelineParser.Parse(
            """
            ---
            steps:
              - id: understand
                agent: agents/understand.md
            """));

        Assert.Equal("Pipeline file is missing the closing frontmatter marker.", error.Message);
    }
}
