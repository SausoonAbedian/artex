import { getSession, setSession } from "./session";

export type UserRef = { id: string; name: string };

export type Project = {
  id: string;
  name: string;
  estimateOn: boolean;
  deadlineOn: boolean;
  priorityOn: boolean;
  timeSpentOn: boolean;
  difficultyOn: boolean;
  createdBy: UserRef;
  createdAt: string;
};

export const STATUSES = { New: "New", InProgress: "In progress", Closed: "Closed", Obsolete: "Obsolete", Cancelled: "Cancelled" };

/** A task in the list of its project. A field that the project has switched off is null. */
export type TaskRow = {
  id: string;
  parentId: string | null;
  title: string;
  assignedTo: UserRef | null;
  status: keyof typeof STATUSES;
  cancelReason: string | null;
  accepted: boolean;
  superseded: boolean;
  estimateHours: number | null;
  deadline: string | null;
  priority: string | null;
  difficulty: string | null;
};

export type TaskRef = { id: string; title: string };

export const LINKS = { BlockedBy: "Blocked by", Blocks: "Blocks", RelatedTo: "Related to" };

export type Task = Omit<TaskRow, "superseded"> & {
  projectId: string;
  description: string;
  supersededReason: string | null;
  supersededBy: TaskRef | null;
  createdBy: UserRef;
  createdAt: string;
  /** With the hours of every task under it. Null when the project does not use time spent. */
  totalHours: number | null;
  links: { items: { id: string; type: keyof typeof LINKS; task: TaskRef }[]; total: number };
};

export type TimeEntry = { id: string; user: UserRef; hours: number; workDate: string };

export type HistoryRow = { id: string; user: UserRef; time: string; action: string; oldValue: Record<string, unknown> | null; newValue: Record<string, unknown> };

export type Document = {
  id: string;
  name: string;
  /** Newest first. */
  versions: { id: string; number: number; fileName: string; uploadedBy: UserRef; uploadedAt: string; jobId: string | null }[];
};

/** hasRequirements is null while nobody knows yet, and for a redo. */
export type Job = { status: "Waiting" | "Running" | "Done" | "Failed"; error: string | null; hasRequirements: boolean | null; draftBatchId: string | null };

export const DUPLICATE_CHOICES = { UseExistingTask: "Use the existing task", KeepBoth: "Keep both", DropDraft: "Drop the draft" };

/** A field that the project has switched off is null. */
export type Draft = Pick<Task, "id" | "parentId" | "title" | "description" | "estimateHours" | "deadline" | "priority" | "difficulty"> & {
  sourceLine: number | null;
  looksLike: { task: TaskRef; certainty: "SameTask" | "MaybeRelated"; reason: string; choice: keyof typeof DUPLICATE_CHOICES | null } | null;
  links: { type: keyof typeof LINKS; draft: TaskRef }[];
};

/** What the AI drafted from one uploaded file. After it is approved, it never changes again. */
export type Batch = {
  projectId: string;
  documentVersionId: string;
  duplicatesChecked: boolean;
  approvedBy: UserRef | null;
  approvedAt: string | null;
  drafts: { items: Draft[]; total: number };
};

export type AiModel = { id: string; name: string };

export type AiSetting = { job: "RequirementsCheck" | "Drafting"; modelId: string };

type Options = { method?: string; json?: unknown; form?: FormData };

/** Every call goes through here; next.config.ts passes /api on to the back end. An error's message is for the user. */
async function send(path: string, { method = "GET", json, form }: Options = {}): Promise<Response> {
  const token = getSession()?.token;
  const response = await fetch(`/api${path}`, {
    method,
    headers: {
      ...(token && { Authorization: `Bearer ${token}` }),
      ...(json !== undefined && { "Content-Type": "application/json" }),
    },
    body: json !== undefined ? JSON.stringify(json) : form,
    cache: "no-store",
  }).catch(() => {
    throw new Error("The server isn't answering. Try again in a moment.");
  });
  if (response.ok) return response;
  // A late answer to an old token must not end a newer session.
  if (response.status === 401 && getSession()?.token === token) setSession(null);
  throw new Error(await explain(response));
}

async function explain(response: Response): Promise<string> {
  const problem = (await response.json().catch(() => ({}))) as { detail?: string; errors?: Record<string, string[]> };
  return (
    Object.values(problem.errors ?? {}).flat().join(" ") ||
    problem.detail ||
    (response.status === 404 ? "There is no such page, or its project was deleted." : `Something went wrong (${response.status}). Try again in a moment.`)
  );
}

export async function api<T = void>(path: string, options?: Options): Promise<T> {
  const response = await send(path, options);
  return (response.headers.get("Content-Type")?.includes("json") ? await response.json() : undefined) as T;
}

/** A plain link cannot carry the token, so the file is fetched first and then handed to the browser to save. */
export async function download(path: string, name: string) {
  const link = document.createElement("a");
  link.href = URL.createObjectURL(await (await send(path)).blob());
  link.download = name;
  link.click();
  setTimeout(() => URL.revokeObjectURL(link.href), 60_000);
}

/** The API gives at most 100 items at a time, and a tree needs them all. */
export async function getAll<T>(path: string): Promise<T[]> {
  const all: T[] = [];
  for (let page = 1; ; page++) {
    const { items, total } = await api<{ items: T[]; total: number }>(`${path}?pageSize=100&page=${page}`);
    all.push(...items);
    if (items.length === 0 || all.length >= total) return all;
  }
}

/** Only what the user changed, so that saving does not undo what someone else changed in the meantime. */
export function changes(before: object, after: object): object {
  return Object.fromEntries(Object.entries(after).filter(([key, value]) => value !== before[key as keyof typeof before]));
}

/** Development only: the API has this address only there. */
export async function devLogin(user: UserRef) {
  const response = await send(`/dev/login?${new URLSearchParams({ userId: user.id, name: user.name })}`, { method: "POST" });
  setSession({ token: await response.text(), user });
}
