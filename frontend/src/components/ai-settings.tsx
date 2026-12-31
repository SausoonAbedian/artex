"use client";

import { api, type AiModel, type AiSetting } from "@/lib/api";
import { useLoad } from "@/lib/use-load";
import { Alert } from "./alert";
import { SendForm } from "./send-form";

const JOBS = { RequirementsCheck: "Check whether a document holds requirements", Drafting: "Draft the task tree" };

export function AiSettings() {
  // shortcut: shows at most 100 models, because this list comes without a total; read more pages when someone needs more.
  const { data, error, reload } = useLoad(async () => {
    const [models, settings] = await Promise.all([api<AiModel[]>("/ai-models?pageSize=100"), api<AiSetting[]>("/ai-settings")]);
    return { models, settings };
  });
  if (!data) return error ? <Alert>{error}</Alert> : <p>Loading…</p>;
  const { models, settings } = data;
  return (
    <>
      <h1>AI settings</h1>
      <Alert>{error}</Alert>
      <h2>Which model each job uses</h2>
      {settings.map(({ job, modelId }) => (
        <SendForm key={job} send={(form) => api(`/ai-settings/${job}`, { method: "PUT", json: Object.fromEntries(form) })} onSent={reload}>
          <label>
            {JOBS[job]}{" "}
            {/* The key puts a newly loaded choice into the field. */}
            <select key={modelId} name="modelId" defaultValue={modelId}>
              {models.map((model) => (
                <option key={model.id} value={model.id}>
                  {model.name}
                </option>
              ))}
            </select>
          </label>
          <button aria-label={`Save: ${JOBS[job]}`}>Save</button>
        </SendForm>
      ))}
      <p>A change counts from the next AI job.</p>

      <h2>Models</h2>
      <ul className="space-y-2">
        {models.map((model) => (
          <li key={model.id}>
            <SendForm send={() => api(`/ai-models/${model.id}`, { method: "DELETE" })} onSent={reload}>
              <span>{model.name}</span>
              {settings.some((setting) => setting.modelId === model.id) ? <small>In use</small> : <button aria-label={`Remove ${model.name}`}>Remove</button>}
            </SendForm>
          </li>
        ))}
      </ul>
      <SendForm clear send={(form) => api("/ai-models", { method: "POST", json: Object.fromEntries(form) })} onSent={reload}>
        <label>
          New model <input name="name" required maxLength={100} pattern="claude-[a-z0-9\-]+" title="An Anthropic model ID, such as claude-sonnet-5-6" />
        </label>
        <button>Add</button>
      </SendForm>
    </>
  );
}
