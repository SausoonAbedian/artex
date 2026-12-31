import type { TaskRow } from "./api";

/** The tasks under each parent. Top tasks are under null, and so is a task whose parent is not in the list, so that none goes missing. */
export function byParent(tasks: TaskRow[]): Map<string | null, TaskRow[]> {
  const ids = new Set(tasks.map((task) => task.id));
  return Map.groupBy(tasks, ({ parentId }) => (parentId && ids.has(parentId) ? parentId : null));
}
