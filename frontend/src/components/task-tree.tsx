import Link from "next/link";
import { STATUSES, type Draft, type TaskRow } from "@/lib/api";
import { byParent } from "@/lib/tree";

/** The whole tree, or the part under one task. */
export function TaskTree({ tasks, under = null }: { tasks: TaskRow[]; under?: string | null }) {
  const children = byParent(tasks);
  const level = (parentId: string | null) => {
    const here = children.get(parentId);
    return (
      here && (
        <ul className="list-disc space-y-1 pl-6">
          {here.map((task) => (
            <li key={task.id}>
              <Link href={`/tasks/${task.id}`}>{task.title}</Link> <small>{summary(task)}</small>
              {level(task.id)}
            </li>
          ))}
        </ul>
      )
    );
  };
  return level(under);
}

/** The reason stands next to the status, so that a list shows why work was dropped. */
const summary = (task: TaskRow) =>
  [
    STATUSES[task.status] + (task.cancelReason ? `: ${task.cancelReason}` : ""),
    task.accepted && "Accepted",
    task.superseded && "Superseded",
    task.assignedTo?.name,
    ...optionalFields(task),
  ]
    .filter(Boolean)
    .join(" · ");

export const optionalFields = (task: TaskRow | Draft) => [
  task.estimateHours !== null && `Estimate ${task.estimateHours} h`,
  task.deadline && `Due ${task.deadline}`,
  task.priority && `Priority ${task.priority}`,
  task.difficulty && `Difficulty ${task.difficulty}`,
];

/** The tree as options of a select. The task that is being edited cannot be picked. */
export function TaskOptions({ tasks, self }: { tasks: (TaskRow | Draft)[]; self?: string }) {
  const children = byParent(tasks);
  const level = (parentId: string | null, depth: number): React.ReactNode =>
    children.get(parentId)?.flatMap((task) => [
      <option key={task.id} value={task.id} disabled={task.id === self}>
        {"– ".repeat(depth) + task.title}
      </option>,
      level(task.id, depth + 1),
    ]);
  return level(null, 0);
}
