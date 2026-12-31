"use client";

import Link from "next/link";
import { Fragment, useState } from "react";
import { api, changes, getAll, LINKS, STATUSES, type Draft, type HistoryRow, type Project, type Task, type TaskRow, type TimeEntry, type UserRef } from "@/lib/api";
import { useSession } from "@/lib/session";
import { useLoad } from "@/lib/use-load";
import { Alert } from "./alert";
import { SendForm } from "./send-form";
import { TaskHistory } from "./task-history";
import { TaskOptions, TaskTree } from "./task-tree";

async function load(id: string) {
  const task = await api<Task>(`/tasks/${id}?pageSize=100`);
  const [project, tasks, time, history] = await Promise.all([
    api<Project>(`/projects/${task.projectId}`),
    getAll<TaskRow>(`/projects/${task.projectId}/tasks`),
    getAll<TimeEntry>(`/tasks/${id}/time`),
    getAll<HistoryRow>(`/tasks/${id}/history`),
  ]);
  return { task, project, tasks, time, history };
}

export function TaskView({ id }: { id: string }) {
  const session = useSession();
  const { data, error, reload } = useLoad(() => load(id));
  if (!data) return error ? <Alert>{error}</Alert> : <p>Loading…</p>;
  const { task, project, tasks, time, history } = data;
  const parent = tasks.find((other) => other.id === task.parentId);
  const hasChildren = tasks.some((other) => other.parentId === id);
  const dropped = task.status === "Obsolete" || task.status === "Cancelled";
  const post = (path: string, json?: object) => api(`/tasks/${id}/${path}`, { method: "POST", json });

  // shortcut: the API has no list of users, so only people who already did something here can be picked; load them all once it has one.
  const people = new Map(
    [session?.user, task.createdBy, task.assignedTo, ...tasks.map((other) => other.assignedTo), ...time.map((entry) => entry.user), ...history.map((row) => row.user)]
      .filter((user): user is UserRef => !!user)
      .map((user) => [user.id, user.name]),
  );

  return (
    <>
      <nav aria-label="Where this task is">
        <Link href={`/projects/${project.id}`}>{project.name}</Link>
        {parent && (
          <>
            {" / "}
            <Link href={`/tasks/${parent.id}`}>{parent.title}</Link>
          </>
        )}
      </nav>
      <h1>{task.title}</h1>
      <Alert>{error}</Alert>
      <p>
        {STATUSES[task.status]}
        {task.cancelReason && `: ${task.cancelReason}`}
        {task.accepted && " · Accepted"}
        {task.supersededBy && (
          <>
            {` · Superseded: ${task.supersededReason}. Replaced by `}
            <Link href={`/tasks/${task.supersededBy.id}`}>{task.supersededBy.title}</Link>
          </>
        )}
      </p>
      <p>
        Created by {task.createdBy.name}, {new Date(task.createdAt).toLocaleString()}
      </p>

      <EditForm path={`/tasks/${id}`} task={task} project={project} tasks={tasks} people={people} onSent={reload} />

      <h2>Status</h2>
      <StatusForm key={task.status} task={task} onSent={reload} />
      {hasChildren && !task.accepted && !dropped && (
        <SendForm send={() => post("accept")} onSent={reload}>
          <button>Accept the whole result</button>
        </SendForm>
      )}
      {task.status === "Closed" && (
        <SendForm clear send={(form) => post("supersede", Object.fromEntries(form))} onSent={reload}>
          <label>
            Superseded, because <input name="reason" required maxLength={500} />
          </label>
          <label>
            Replaced by <TaskSelect name="replacedById" tasks={tasks} self={id} />
          </label>
          <button>Mark as superseded</button>
        </SendForm>
      )}

      {hasChildren && (
        <>
          <h2>Tasks under this one</h2>
          <TaskTree tasks={tasks} under={id} />
        </>
      )}

      <h2>Links</h2>
      <ul className="space-y-2">
        {task.links.items.map((link) => (
          <li key={link.id}>
            <SendForm send={() => api(`/links/${link.id}`, { method: "DELETE" })} onSent={reload}>
              <span>
                {LINKS[link.type]} <Link href={`/tasks/${link.task.id}`}>{link.task.title}</Link>
              </span>
              <button aria-label={`Remove link: ${LINKS[link.type]} ${link.task.title}`}>Remove</button>
            </SendForm>
          </li>
        ))}
      </ul>
      {task.links.total > task.links.items.length && <p>Only the first {task.links.items.length} of {task.links.total} links are shown.</p>}
      <SendForm clear send={(form) => post("links", Object.fromEntries(form))} onSent={reload}>
        <label>
          This task is{" "}
          <select name="type">
            <option value="BlockedBy">blocked by</option>
            <option value="RelatedTo">related to</option>
          </select>
        </label>
        <TaskSelect name="taskId" label="Other task" tasks={tasks} self={id} />
        <button>Add link</button>
      </SendForm>

      {project.timeSpentOn && (
        <>
          <h2>Time spent</h2>
          <p>
            {task.totalHours} h in total{hasChildren && ", with the tasks under this one"}
          </p>
          <ul className="space-y-2">
            {time.map((entry) => (
              <li key={entry.id} className="flex flex-wrap gap-3">
                <SendForm send={(form) => api(`/time/${entry.id}`, { method: "PATCH", json: changes(entry, readTime(form)) })} onSent={reload}>
                  <span>{entry.user.name}</span>
                  <Fragment key={JSON.stringify(entry)}>
                    <TimeFields hours={entry.hours} workDate={entry.workDate} />
                  </Fragment>
                  <button>Save</button>
                </SendForm>
                <SendForm
                  send={async () => {
                    if (confirm(`Remove the ${entry.hours} h of ${entry.user.name}?`)) await api(`/time/${entry.id}`, { method: "DELETE" });
                  }}
                  onSent={reload}
                >
                  <button>Remove</button>
                </SendForm>
              </li>
            ))}
          </ul>
          <SendForm clear send={(form) => post("time", readTime(form))} onSent={reload}>
            {/* This writes the user's own day as 2027-01-31. */}
            <TimeFields workDate={new Date().toLocaleDateString("en-CA")} />
            <button>Log time</button>
          </SendForm>
        </>
      )}

      <h2>History</h2>
      <TaskHistory rows={history} tasks={tasks} people={people} />
    </>
  );
}

const readTime = (form: FormData) => ({ hours: Number(form.get("hours")), workDate: form.get("workDate") });

function TimeFields({ hours, workDate }: { hours?: number; workDate: string }) {
  return (
    <>
      <label>
        Hours <input name="hours" type="number" min={0.01} max={24} step={0.01} required defaultValue={hours} />
      </label>
      <label>
        Day <input name="workDate" type="date" required defaultValue={workDate} />
      </label>
    </>
  );
}

function TaskSelect({ label, tasks, self, ...props }: { name: string; label?: string; tasks: TaskRow[]; self: string }) {
  return (
    <select {...props} aria-label={label} required>
      <option value="">Pick a task</option>
      <TaskOptions tasks={tasks} self={self} />
    </select>
  );
}

function StatusForm({ task, onSent }: { task: Task; onSent: () => void }) {
  const [status, setStatus] = useState<string>(task.status);
  return (
    <SendForm send={(form) => api(`/tasks/${task.id}/status`, { method: "POST", json: Object.fromEntries(form) })} onSent={onSent}>
      <label>
        Status{" "}
        <select name="status" value={status} onChange={(event) => setStatus(event.target.value)}>
          {Object.entries(STATUSES).map(([value, label]) => (
            <option key={value} value={value}>
              {label}
            </option>
          ))}
        </select>
      </label>
      {status === "Cancelled" && (
        <label>
          Because <input name="cancelReason" required maxLength={500} defaultValue={task.cancelReason ?? ""} />
        </label>
      )}
      <button>Change status</button>
      {task.status === "New" && <span>To drop it, pick Obsolete: nobody has started it.</span>}
      {task.status === "InProgress" && <span>To drop it, pick Cancelled: work on it has started.</span>}
    </SendForm>
  );
}

/** For a task, or for a draft of one: nobody is on a draft yet, so it comes without people. */
type EditProps = { path: string; task: Task | Draft; project: Project; tasks: (TaskRow | Draft)[]; people?: Map<string, string>; onSent: () => void };

export function EditForm({ path, task, project, tasks, people, onSent }: EditProps) {
  const before = {
    title: task.title,
    // A text box gives every line end back as \n.
    description: task.description.replace(/\r\n?/g, "\n"),
    parentId: task.parentId,
    assignedToId: ("assignedTo" in task && task.assignedTo?.id) || null,
    estimateHours: task.estimateHours,
    deadline: task.deadline,
    priority: task.priority,
    difficulty: task.difficulty,
  };
  function save(form: FormData) {
    // A field that the project has switched off is not in the form, so it stays null here and is not sent.
    const value = (name: keyof typeof before) => form.get(name) || null;
    const estimate = value("estimateHours");
    const after = {
      title: form.get("title"),
      description: form.get("description"),
      parentId: value("parentId"),
      assignedToId: value("assignedToId"),
      estimateHours: estimate && Number(estimate),
      deadline: value("deadline"),
      priority: value("priority"),
      difficulty: value("difficulty"),
    };
    return api(path, { method: "PATCH", json: changes(before, after) });
  }
  return (
    <SendForm send={save} onSent={onSent} className="space-y-3">
      {/* The key puts newly loaded values into the fields, and keeps what is being typed when something else changed. */}
      <Fragment key={JSON.stringify(before)}>
        <label className="block">
          Title <input name="title" required maxLength={200} defaultValue={before.title} className="block w-full" />
        </label>
        <label className="block">
          Description <textarea name="description" maxLength={20_000} rows={6} defaultValue={before.description} className="block w-full" />
        </label>
        <div className="flex flex-wrap gap-3">
          <label>
            Under{" "}
            <select name="parentId" defaultValue={before.parentId ?? ""}>
              <option value="">No parent</option>
              <TaskOptions tasks={tasks} self={task.id} />
            </select>
          </label>
          {people && (
            <label>
              Assigned to{" "}
              <select name="assignedToId" defaultValue={before.assignedToId ?? ""}>
                <option value="">Nobody</option>
                {[...people].map(([id, name]) => (
                  <option key={id} value={id}>
                    {name}
                  </option>
                ))}
              </select>
            </label>
          )}
          {project.estimateOn && (
            <label>
              Estimate in hours <input name="estimateHours" type="number" min={0} max={100_000} step="any" defaultValue={before.estimateHours ?? ""} />
            </label>
          )}
          {project.deadlineOn && (
            <label>
              Deadline <input name="deadline" type="date" defaultValue={before.deadline ?? ""} />
            </label>
          )}
          {project.priorityOn && <Choice label="Priority" name="priority" options={["Low", "Medium", "High"]} value={before.priority} />}
          {project.difficultyOn && <Choice label="Difficulty" name="difficulty" options={["Easy", "Medium", "Hard"]} value={before.difficulty} />}
        </div>
      </Fragment>
      <button>Save</button>
    </SendForm>
  );
}

function Choice({ label, name, options, value }: { label: string; name: string; options: string[]; value: string | null }) {
  return (
    <label>
      {label}{" "}
      <select name={name} defaultValue={value ?? ""}>
        <option value="">None</option>
        {options.map((option) => (
          <option key={option}>{option}</option>
        ))}
      </select>
    </label>
  );
}
