import type { Metadata } from "next";
import { TaskView } from "@/components/task-view";

export const metadata: Metadata = { title: "Task" };

export default async function TaskPage({ params }: PageProps<"/tasks/[id]">) {
  const { id } = await params;
  return <TaskView key={id} id={id} />;
}
