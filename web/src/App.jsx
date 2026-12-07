import { useEffect, useState } from "react";

export default function App() {
  const [sessionId, setSessionId] = useState("");
  const [workingDirectory, setWorkingDirectory] = useState("");
  const [pipelinePath, setPipelinePath] = useState("pipeline.md");
  const [run, setRun] = useState(null);
  const [error, setError] = useState("");
  const [starting, setStarting] = useState(false);

  useEffect(() => {
    if (!run || run.status !== "running") {
      return undefined;
    }

    let cancelled = false;
    const tick = async () => {
      try {
        const response = await fetch(`/runs/${run.id}`);
        if (!response.ok || cancelled) {
          return;
        }

        const next = await response.json();
        if (!cancelled) {
          setRun(next);
        }
      } catch {
        if (!cancelled) {
          setError("The API could not be reached.");
        }
      }
    };

    tick();
    const timer = setInterval(tick, 1000);
    return () => {
      cancelled = true;
      clearInterval(timer);
    };
  }, [run?.id, run?.status]);

  async function startRun(event) {
    event.preventDefault();
    setError("");
    setStarting(true);
    try {
      const response = await fetch("/runs", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          sessionId,
          workingDirectory,
          pipelinePath,
        }),
      });
      const body = await response.json();
      if (!response.ok) {
        setError(body.error ?? "The run could not be started.");
        return;
      }

      setRun(body);
    } catch {
      setError("The API could not be reached.");
    } finally {
      setStarting(false);
    }
  }

  async function cancelRun() {
    if (!run) {
      return;
    }

    setError("");
    const response = await fetch(`/runs/${run.id}/cancel`, { method: "POST" });
    if (response.status === 409) {
      const latest = await fetch(`/runs/${run.id}`);
      if (latest.ok) {
        setRun(await latest.json());
      }
      return;
    }

    if (!response.ok) {
      setError("The run could not be cancelled.");
      return;
    }

    setRun(await response.json());
  }

  const running = run?.status === "running";

  return (
    <main>
      <header className="page-header">
        <p className="eyebrow">Local Copilot orchestrator</p>
        <h1>Agent pipeline</h1>
        <p className="lede">
          Each step resumes the Copilot session id you already have. This app does not create a session.
        </p>
      </header>

      <form onSubmit={startRun}>
        <label>
          Copilot session id
          <input
            value={sessionId}
            onChange={(event) => setSessionId(event.target.value)}
            placeholder="Existing session id or name"
            required
            disabled={running}
          />
        </label>
        <label>
          Working directory
          <input
            value={workingDirectory}
            onChange={(event) => setWorkingDirectory(event.target.value)}
            placeholder="/absolute/path/to/samples"
            required
            disabled={running}
          />
        </label>
        <label>
          Pipeline file
          <input
            value={pipelinePath}
            onChange={(event) => setPipelinePath(event.target.value)}
            placeholder="pipeline.md"
            required
            disabled={running}
          />
        </label>
        <div className="actions">
          <button type="submit" disabled={starting || running}>
            {starting ? "Starting…" : "Start run"}
          </button>
          <button type="button" onClick={cancelRun} disabled={!running}>
            Cancel
          </button>
        </div>
      </form>

      {error && <p className="banner error">{error}</p>}

      {run && (
        <section className="run">
          <div className="run-summary">
            <span className={`status ${run.status}`}>{run.status}</span>
            {running && run.currentStepId && <span>Current step: {run.currentStepId}</span>}
          </div>
          {run.error && <p className="banner error">{run.error}</p>}
          <ol className="steps">
            {run.steps.map((step) => (
              <li key={step.id} className={step.id === run.currentStepId ? "current" : ""}>
                <div className="step-heading">
                  <strong>{step.id}</strong>
                  <span className={`status ${step.status}`}>{step.status}</span>
                </div>
                <p className="agent">{step.agent}</p>
                {step.output && (
                  <>
                    <p className="output-label">Output passed forward</p>
                    <pre>{step.output}</pre>
                  </>
                )}
                {step.error && step.error !== run.error && <p className="step-error">{step.error}</p>}
              </li>
            ))}
          </ol>
        </section>
      )}
    </main>
  );
}
