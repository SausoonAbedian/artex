import { STATUSES, type TaskRow } from "@/lib/api";
import { byParent } from "@/lib/tree";

export function TaskTree({ tasks }: { tasks: TaskRow[] }) {
  const children = byParent(tasks);
  const level = (parentId: string | null) => {
    const here = children.get(parentId);
    return (
      here && (
        <ul className="list-disc space-y-1 pl-6">
          {here.map((task) => (
            <li key={task.id}>
              {task.title} <small>{summary(task)}</small>
              {level(task.id)}
            </li>
          ))}
        </ul>
      )
    );
  };
  return level(null);
}

/** The reason stands next to the status, so that a list shows why work was dropped. */
const summary = (task: TaskRow) =>
  [
    STATUSES[task.status] + (task.cancelReason ? `: ${task.cancelReason}` : ""),
    task.accepted && "Accepted",
    task.superseded && "Superseded",
    task.assignedTo?.name,
    task.estimateHours !== null && `Estimate ${task.estimateHours} h`,
    task.deadline && `Due ${task.deadline}`,
    task.priority && `Priority ${task.priority}`,
    task.difficulty && `Difficulty ${task.difficulty}`,
  ]
    .filter(Boolean)
    .join(" · ");

/** The tree as options of a select. */
export function TaskOptions({ tasks }: { tasks: TaskRow[] }) {
  const children = byParent(tasks);
  const level = (parentId: string | null, depth: number): React.ReactNode =>
    children.get(parentId)?.flatMap((task) => [
      <option key={task.id} value={task.id}>
        {"– ".repeat(depth) + task.title}
      </option>,
      level(task.id, depth + 1),
    ]);
  return level(null, 0);
}
