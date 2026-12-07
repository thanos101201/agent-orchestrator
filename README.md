# Agent Orchestrator

Local app that runs a pipeline of subagents through the GitHub Copilot CLI session already on this machine. It does not log in to Copilot and it does not create a session.

The UI is a React app. The API is ASP.NET Core on .NET 9. Run state is kept in memory and is lost when the API process stops.

## What a run does

1. You provide an existing Copilot session id, an absolute working directory, and a path to a pipeline file.
2. The API reads the pipeline and checks that every subagent file exists.
3. For each step, in order, it starts `copilot` in that working directory and resumes the session you named.
4. The prompt is the subagent file. From the second step on, the previous step’s output is appended under the heading `Previous step output`.
5. Standard output from that Copilot process is stored as the step output and passed to the next step.
6. If Copilot exits with a non-zero code, returns an empty response, or cannot be started, that step is marked failed and later steps stay queued.
7. Cancel kills the current `copilot` process and marks the run cancelled.

The CLI invocation is:

```text
copilot --resume=<session-id> --silent --no-color --stream=off -p "<prompt>"
```

`--silent`, `--no-color`, and `--stream=off` keep the captured text to the agent response so the next step does not receive usage stats or color codes. The API does not pass `--session-id`, `--name`, `--agent`, or `--continue`. A new `--session-id` value that is a UUID would create a session, so that flag is never used. The process inherits the environment of the API, including the Copilot login already stored for the CLI.

The session id can be a full id, an id prefix, or the exact session name, because that is what `copilot --resume=` accepts. It cannot contain line breaks. Find the id in an interactive Copilot CLI session with `/session info`, or from the resume command Copilot prints when you exit a session.

## Requirements

- .NET 9 SDK
- Node.js 22 or newer, with npm
- GitHub Copilot CLI installed and available as `copilot` on the PATH of the shell that starts the API
- A Copilot session that already exists locally. Start one yourself with `copilot` before using this app.

## Run it

From the repository root, start the API:

```shell
dotnet run --project src/Orchestrator.Api/Orchestrator.Api.csproj --launch-profile http
```

The API listens on http://localhost:5080.

In a second terminal, start the UI:

```shell
npm install --prefix web
npm run dev --prefix web
```

Open http://localhost:5173. The dev server proxies `/runs` to the API. CORS also allows that origin if the page calls the API directly.

## Sample pipeline

Set the working directory to the `samples` folder in this repository, and set the pipeline file to `pipeline.md`.

```text
samples/pipeline.md
samples/agents/understand.md
samples/agents/plan.md
```

`understand` runs first. Its output is passed into `plan`. Both sample instructions tell Copilot not to edit files.

## Pipeline file

The pipeline is chosen at run time. Nothing in the build embeds a fixed set of agents.

The file is markdown with YAML frontmatter. Text after the closing `---` is ignored. Steps run from top to bottom. Each step needs a unique `id` and an `agent` path.

```yaml
---
steps:
  - id: understand
    agent: agents/understand.md
  - id: plan
    agent: agents/plan.md
---
```

The working directory must be an absolute path and must exist. A relative pipeline path or agent path is resolved from that directory. An absolute path is used as given. The subagent file body, including any frontmatter it may contain, is the instruction text. The API does not select a Copilot custom agent with `--agent`.

An empty subagent file fails that step before Copilot is started. A missing pipeline file, a missing agent file, a duplicate step id, or invalid frontmatter rejects the run before any step starts.

## API

| Method | Path | Result |
| --- | --- | --- |
| `POST` | `/runs` | Start a run. `201` with the run, or `400` with `{ "error": "..." }` when the request or the markdown is rejected. |
| `GET` | `/runs/{id}` | Current run. `404` when the id is unknown. |
| `POST` | `/runs/{id}/cancel` | Stop the current Copilot process. `200` with the run, `404` when the id is unknown, `409` when the run is not running. |

`POST /runs` body:

```json
{
  "sessionId": "existing-session-id",
  "workingDirectory": "/absolute/path/to/samples",
  "pipelinePath": "pipeline.md"
}
```

Run `status` is `running`, `completed`, `failed`, or `cancelled`.

Each step has `id`, `agent` (the path as written in the pipeline), `status` (`queued`, `running`, `done`, or `failed`), `output`, and `error`. `currentStepId` is the step in progress, or the step that failed.

While a run is `running`, the UI polls `GET /runs/{id}` once a second. Cancel is available only while the run is `running`. A cancelled step is stored as `failed` with the error `Cancelled`, because step status has no separate cancelled value. Steps that had not started stay `queued`.

## UI

One page:

- Copilot session id
- Working directory
- Pipeline file, relative to that directory or absolute
- Start and cancel
- Run status, the current step while the run is active, each step’s status, and the output that will be passed to the next step

The form stays disabled while a run is `running`.

## Layout

```text
src/Orchestrator.Api/     ASP.NET API
  Pipeline/               Frontmatter parser and prompt builder
  Copilot/                Argument list and process runner
  Runs/                   In-memory run coordinator
web/                      React UI (Vite)
samples/                  Example pipeline and two subagent files
tests/Orchestrator.Api.Tests/
```

## Tests

```shell
dotnet test Orchestrator.sln
```

The tests cover pipeline parsing, prompt handoff, the resume-only argument list, a failed Copilot exit stopping the pipeline, cancel before the next step, rejection of a missing agent file, and killing a process on cancel. They do not call a real Copilot session.
