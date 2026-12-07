using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Orchestrator.Api.Pipeline;

public sealed class PipelineException : Exception
{
    public PipelineException(string message) : base(message)
    {
    }
}

public sealed record PipelineStep(string Id, string Agent);

public sealed class PipelineDefinition
{
    public PipelineDefinition(IReadOnlyList<PipelineStep> steps)
    {
        Steps = steps;
    }

    public IReadOnlyList<PipelineStep> Steps { get; }
}

public static class PipelineParser
{
    public static PipelineDefinition ParseFile(string path)
    {
        if (!File.Exists(path))
        {
            throw new PipelineException("Pipeline file was not found.");
        }

        return Parse(File.ReadAllText(path));
    }

    public static PipelineDefinition Parse(string markdown)
    {
        var yaml = ReadFrontmatter(markdown);
        PipelineDocument document;
        try
        {
            var deserializer = new DeserializerBuilder()
                .WithNamingConvention(CamelCaseNamingConvention.Instance)
                .IgnoreUnmatchedProperties()
                .Build();
            document = deserializer.Deserialize<PipelineDocument>(yaml) ?? new PipelineDocument();
        }
        catch (YamlException ex)
        {
            throw new PipelineException($"Pipeline frontmatter is not valid YAML: {ex.Message}");
        }

        if (document.Steps is null || document.Steps.Count == 0)
        {
            throw new PipelineException("Pipeline has no steps.");
        }

        var steps = new List<PipelineStep>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < document.Steps.Count; index++)
        {
            var step = document.Steps[index];
            var id = step?.Id?.Trim() ?? "";
            var agent = step?.Agent?.Trim() ?? "";
            if (id.Length == 0 || agent.Length == 0)
            {
                throw new PipelineException($"Step {index + 1} needs an id and an agent file.");
            }

            if (!seen.Add(id))
            {
                throw new PipelineException($"Duplicate step id '{id}'.");
            }

            steps.Add(new PipelineStep(id, agent));
        }

        return new PipelineDefinition(steps);
    }

    private static string ReadFrontmatter(string text)
    {
        text = text.TrimStart('\uFEFF');
        var lines = text.Split(["\r\n", "\n"], StringSplitOptions.None);
        if (lines.Length == 0 || lines[0].Trim() != "---")
        {
            throw new PipelineException("Pipeline file is missing YAML frontmatter.");
        }

        var yaml = new System.Text.StringBuilder();
        for (var i = 1; i < lines.Length; i++)
        {
            if (lines[i].Trim() == "---")
            {
                return yaml.ToString();
            }

            yaml.AppendLine(lines[i]);
        }

        throw new PipelineException("Pipeline file is missing the closing frontmatter marker.");
    }

    private sealed class PipelineDocument
    {
        public List<StepDocument>? Steps { get; set; }
    }

    private sealed class StepDocument
    {
        public string? Id { get; set; }
        public string? Agent { get; set; }
    }
}
