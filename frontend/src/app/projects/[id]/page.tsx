import type { Metadata } from "next";
import { ProjectView } from "@/components/project-view";

export const metadata: Metadata = { title: "Project" };

export default async function ProjectPage({ params }: PageProps<"/projects/[id]">) {
  const { id } = await params;
  return <ProjectView key={id} id={id} />;
}
