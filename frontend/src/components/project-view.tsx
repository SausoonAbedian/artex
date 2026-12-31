"use client";

import { useRouter } from "next/navigation";
import { Fragment } from "react";
import { api, changes, getAll, type Project, type TaskRow } from "@/lib/api";
import { useLoad } from "@/lib/use-load";
import { Alert } from "./alert";
import { Documents } from "./documents";
import { ProjectFields, readProject } from "./project-fields";
import { SendForm } from "./send-form";
import { TaskOptions, TaskTree } from "./task-tree";

export function ProjectView({ id }: { id: string }) {
  const router = useRouter();
  const { data, error, reload } = useLoad(async () => {
    const [project, tasks] = await Promise.all([api<Project>(`/projects/${id}`), getAll<TaskRow>(`/projects/${id}/tasks`)]);
    return { project, tasks };
  });
  if (!data) return error ? <Alert>{error}</Alert> : <p>Loading…</p>;
  const { project, tasks } = data;

  async function remove() {
    if (!confirm(`Delete the project “${project.name}” with all its tasks? There is no button to bring it back.`)) return;
    await api(`/projects/${id}`, { method: "DELETE" });
    router.push("/");
  }

  return (
    <>
      <h1>{project.name}</h1>
      <Alert>{error}</Alert>
      <details>
        <summary>Project settings</summary>
        <div className="space-y-3 py-3">
          <SendForm send={(form) => api(`/projects/${id}`, { method: "PATCH", json: changes(project, readProject(form)) })} onSent={reload}>
            {/* The key puts newly loaded values into the fields. */}
            <Fragment key={JSON.stringify(project)}>
              <ProjectFields project={project} />
            </Fragment>
            <button>Save</button>
          </SendForm>
          <p>A field that is off is only hidden. Its data stays.</p>
          <SendForm send={remove}>
            <button>Delete project</button>
          </SendForm>
        </div>
      </details>

      <Documents projectId={id} />

      <h2>Tasks</h2>
      {tasks.length ? <TaskTree tasks={tasks} /> : <p>No tasks yet.</p>}
      <h2>New task</h2>
      <SendForm
        clear
        send={(form) => api(`/projects/${id}/tasks`, { method: "POST", json: { title: form.get("title"), parentId: form.get("parentId") || null } })}
        onSent={reload}
      >
        <label>
          Title <input name="title" required maxLength={200} />
        </label>
        <label>
          Under{" "}
          <select name="parentId">
            <option value="">No parent</option>
            <TaskOptions tasks={tasks} />
          </select>
        </label>
        <button>Add</button>
      </SendForm>
    </>
  );
}
