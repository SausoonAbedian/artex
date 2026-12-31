"use client";

import Link from "next/link";
import { useState } from "react";
import { api, DUPLICATE_CHOICES, getAll, LINKS, type Batch, type Document, type Draft, type Project } from "@/lib/api";
import { byParent } from "@/lib/tree";
import { useLoad } from "@/lib/use-load";
import { Alert } from "./alert";
import { JobStatus } from "./documents";
import { SendForm } from "./send-form";
import { optionalFields, TaskOptions } from "./task-tree";
import { EditForm } from "./task-view";

async function load(id: string) {
  const batch = await api<Batch>(`/batches/${id}?pageSize=100`);
  const { items: drafts, total } = batch.drafts;
  for (let page = 2; drafts.length < total; page++) {
    const { items } = (await api<Batch>(`/batches/${id}?pageSize=100&page=${page}`)).drafts;
    if (items.length === 0) break;
    drafts.push(...items);
  }
  const [project, documents] = await Promise.all([api<Project>(`/projects/${batch.projectId}`), getAll<Document>(`/projects/${batch.projectId}/documents`)]);
  const version = documents.flatMap((document) => document.versions).find((other) => other.id === batch.documentVersionId);
  return { batch, drafts, project, version };
}

/** The drafts from one uploaded file, to change and then approve. */
export function BatchView({ id }: { id: string }) {
  const { data, error, reload } = useLoad(() => load(id));
  if (!data) return error ? <Alert>{error}</Alert> : <p>Loading…</p>;
  const { batch, drafts, project, version } = data;
  const children = byParent(drafts);

  async function approve() {
    if (!confirm("Approve these drafts? They become tasks of the project, without what you typed but did not save. This cannot be undone.")) return;
    await api(`/batches/${id}/approve`, { method: "POST" });
  }

  const level = (parentId: string | null) => {
    const here = children.get(parentId);
    return (
      here && (
        <ul className="list-disc space-y-3 pl-6">
          {here.map((draft) => (
            <li key={draft.id} className="space-y-1">
              <DraftItem draft={draft} drafts={drafts} project={project} approved={!!batch.approvedAt} onSent={reload} />
              {level(draft.id)}
            </li>
          ))}
        </ul>
      )
    );
  };

  return (
    <>
      <nav aria-label="Where these drafts are">
        <Link href={`/projects/${project.id}`}>{project.name}</Link>
      </nav>
      <h1>Drafts</h1>
      <Alert>{error}</Alert>
      {version && (
        <p>
          From {version.fileName}, version {version.number}
        </p>
      )}
      {batch.approvedAt ? (
        <p>
          Approved by {batch.approvedBy?.name}, {new Date(batch.approvedAt).toLocaleString()}. The drafts are tasks now and stay here as they were.
        </p>
      ) : (
        <>
          {/* The newest job: after a redo is asked for, that is the redo. The key starts following it. */}
          {version?.jobId && <JobStatus key={version.jobId} id={version.jobId} onDone={reload} />}
          {!batch.duplicatesChecked && <p>These drafts are not compared with the tasks of the project yet, so a duplicate may have no mark.</p>}
        </>
      )}
      {drafts.length ? level(null) : <p>No drafts.</p>}
      {!batch.approvedAt && (
        <>
          <h2>New draft</h2>
          <SendForm
            clear
            send={(form) => api(`/batches/${id}/drafts`, { method: "POST", json: { title: form.get("title"), parentId: form.get("parentId") || null } })}
            onSent={reload}
          >
            <label>
              Title <input name="title" required maxLength={200} />
            </label>
            <label>
              Under{" "}
              <select name="parentId">
                <option value="">No parent</option>
                <TaskOptions tasks={drafts} />
              </select>
            </label>
            <button>Add</button>
          </SendForm>
          <h2>Approve</h2>
          <SendForm send={approve} onSent={reload}>
            <button>Approve the drafts</button>
          </SendForm>
        </>
      )}
    </>
  );
}

type ItemProps = { draft: Draft; drafts: Draft[]; project: Project; approved: boolean; onSent: () => void };

function DraftItem({ draft, drafts, project, approved, onSent }: ItemProps) {
  // Each form lists every draft as a parent, so only the ones in use are there.
  const [open, setOpen] = useState(false);
  const path = `/drafts/${draft.id}`;

  async function remove() {
    if (!confirm(`Remove the draft “${draft.title}”? What is under it moves one level up. There is no button to bring it back.`)) return;
    await api(path, { method: "DELETE" });
  }

  return (
    <>
      <p>
        {draft.title} <small>{[draft.sourceLine && `Line ${draft.sourceLine}`, ...optionalFields(draft)].filter(Boolean).join(" · ")}</small>
      </p>
      {draft.description && <p className="max-h-40 overflow-auto whitespace-pre-wrap">{draft.description}</p>}
      {draft.links.length > 0 && <p>{draft.links.map((link) => `${LINKS[link.type]} “${link.draft.title}”`).join(" · ")}</p>}
      {draft.looksLike && <Duplicate path={path} title={draft.title} looksLike={draft.looksLike} approved={approved} onSent={onSent} />}
      {!approved && (
        <details onToggle={(event) => setOpen(event.currentTarget.open)}>
          <summary aria-label={`Edit, redo or remove ${draft.title}`}>Edit, redo or remove</summary>
          {open && (
            <div className="space-y-3 py-3">
              <EditForm path={path} task={draft} project={project} tasks={drafts} onSent={onSent} />
              <SendForm clear send={(form) => api(`${path}/redo`, { method: "POST", json: { note: form.get("note") } })} onSent={onSent}>
                <label>
                  Let the AI redo this draft and everything under it. What should change? <input name="note" required maxLength={2000} placeholder="Split this smaller" />
                </label>
                <button>Redo</button>
              </SendForm>
              <SendForm send={remove} onSent={onSent}>
                <button>Remove</button>
              </SendForm>
            </div>
          )}
        </details>
      )}
    </>
  );
}

type DuplicateProps = { path: string; title: string; looksLike: NonNullable<Draft["looksLike"]>; approved: boolean; onSent: () => void };

function Duplicate({ path, title, looksLike: { task, certainty, reason, choice }, approved, onSent }: DuplicateProps) {
  return (
    <>
      <p>
        {certainty === "SameTask" ? "Looks like the same task as " : "Maybe related to "}
        <Link href={`/tasks/${task.id}`}>{task.title}</Link>: {reason}
        {approved && choice && ` · ${DUPLICATE_CHOICES[choice]}`}
      </p>
      {!approved && (
        <SendForm send={(form) => api(path, { method: "PATCH", json: { duplicateChoice: form.get("duplicateChoice") || null } })} onSent={onSent}>
          <select key={choice} name="duplicateChoice" aria-label={`What to do with ${title}`} defaultValue={choice ?? ""}>
            <option value="">Not decided yet</option>
            {Object.entries(DUPLICATE_CHOICES).map(([value, label]) => (
              <option key={value} value={value}>
                {label}
              </option>
            ))}
          </select>
          <button>Save choice</button>
        </SendForm>
      )}
    </>
  );
}
