namespace Orchestrator.Api.Pipeline;

public static class PromptBuilder
{
    public const string PreviousOutputHeading = "Previous step output";

    public static string Build(string agentInstructions, string? previousOutput)
    {
        var instructions = agentInstructions.Trim();
        if (string.IsNullOrEmpty(previousOutput))
        {
            return instructions;
        }

        return instructions + "\n\n" + PreviousOutputHeading + "\n\n" + previousOutput.Trim();
    }
}
