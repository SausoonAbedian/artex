"use client";

import Link from "next/link";
import { api, getAll, type Project } from "@/lib/api";
import { useLoad } from "@/lib/use-load";
import { ProjectFields, readProject } from "./project-fields";
import { SendForm } from "./send-form";

export function Projects() {
  const { data: projects, error, reload } = useLoad(() => getAll<Project>("/projects"));
  return (
    <>
      <h1>Projects</h1>
      <p role="alert" className="text-red-700 empty:hidden">
        {error}
      </p>
      {projects ? (
        <ul className="space-y-2">
          {projects.map((project) => (
            <li key={project.id}>
              <Link href={`/projects/${project.id}`}>{project.name}</Link>{" "}
              <small>
                {project.createdBy.name}, {new Date(project.createdAt).toLocaleDateString()}
              </small>
            </li>
          ))}
          {projects.length === 0 && <li>No projects yet.</li>}
        </ul>
      ) : (
        !error && <p>Loading…</p>
      )}
      <h2>New project</h2>
      <SendForm clear send={(form) => api("/projects", { method: "POST", json: readProject(form) })} onSent={reload}>
        <ProjectFields />
        <button>Create</button>
      </SendForm>
    </>
  );
}
