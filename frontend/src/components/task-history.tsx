import { STATUSES, type HistoryRow, type TaskRow } from "@/lib/api";

const TASK_FIELDS = ["parentId", "supersededById", "blockedBy", "blocks", "relatedTo"];

/** Who did what, newest first. */
export function TaskHistory({ rows, tasks, people }: { rows: HistoryRow[]; tasks: TaskRow[]; people: Map<string, string> }) {
  function show(field: string, value: unknown): string {
    if (value === null || value === undefined || value === "") return "nothing";
    if (typeof value === "boolean") return value ? "yes" : "no";
    const text = String(value);
    if (field === "status") return STATUSES[text as TaskRow["status"]] ?? text;
    if (field === "assignedToId") return people.get(text) ?? "someone else";
    if (TASK_FIELDS.includes(field)) return tasks.find((task) => task.id === text)?.title ?? "another task";
    return text;
  }
  return (
    <ul className="space-y-2">
      {rows.map(({ id, user, time, action, oldValue, newValue }) => (
        <li key={id}>
          {new Date(time).toLocaleString()} · {user.name} · {action}
          {/* A new task has no old values, and its first ones are on the page. */}
          {oldValue && (
            <ul className="pl-6">
              {Object.keys(newValue).map((field) => (
                <li key={field} className="max-h-40 overflow-auto whitespace-pre-wrap">
                  {`${fieldName(field)}: ${show(field, oldValue[field])} → ${show(field, newValue[field])}`}
                </li>
              ))}
            </ul>
          )}
        </li>
      ))}
    </ul>
  );
}

/** "supersededById" becomes "superseded by". */
const fieldName = (field: string) => field.replace(/Id$/, "").replace(/[A-Z]/g, (letter) => ` ${letter.toLowerCase()}`);
