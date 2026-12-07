using Orchestrator.Api.Copilot;
using Orchestrator.Api.Runs;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
            .AllowAnyHeader()
            .AllowAnyMethod());
});
builder.Services.AddSingleton<IProcessRunner, ProcessRunner>();
builder.Services.AddSingleton<ICopilotCli, CopilotCliRunner>();
builder.Services.AddSingleton<RunCoordinator>();

var app = builder.Build();

app.UseCors();

app.MapPost("/runs", (CreateRunRequest request, RunCoordinator runs) =>
{
    try
    {
        var run = runs.Start(request);
        return Results.Created($"/runs/{run.Id}", run);
    }
    catch (RunRejectedException ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

app.MapGet("/runs/{id:guid}", (Guid id, RunCoordinator runs) =>
    runs.TryGet(id, out var run) ? Results.Ok(run) : Results.NotFound());

app.MapPost("/runs/{id:guid}/cancel", (Guid id, RunCoordinator runs) =>
    runs.Cancel(id) switch
    {
        CancelResult.NotFound => Results.NotFound(),
        CancelResult.NotRunning => Results.Conflict(new { error = "Run is not running." }),
        _ => runs.TryGet(id, out var run) ? Results.Ok(run) : Results.NotFound()
    });

app.Run();
