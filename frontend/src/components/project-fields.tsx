import type { Project } from "@/lib/api";

const SWITCHES = { estimateOn: "Estimate", deadlineOn: "Deadline", priorityOn: "Priority", timeSpentOn: "Time spent", difficultyOn: "Difficulty" } as const;
const keys = Object.keys(SWITCHES) as (keyof typeof SWITCHES)[];

export function ProjectFields({ project }: { project?: Project }) {
  return (
    <>
      <label>
        Name <input name="name" required maxLength={200} defaultValue={project?.name} />
      </label>
      <fieldset className="flex flex-wrap gap-x-4">
        <legend>Task fields to use</legend>
        {keys.map((key) => (
          <label key={key}>
            <input type="checkbox" name={key} defaultChecked={project?.[key]} /> {SWITCHES[key]}
          </label>
        ))}
      </fieldset>
    </>
  );
}

export const readProject = (form: FormData) => ({ name: form.get("name"), ...Object.fromEntries(keys.map((key) => [key, form.has(key)])) });
