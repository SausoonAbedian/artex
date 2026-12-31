# Artex

Artex reads a requirements document, drafts a tree of tasks from it, and lets a project manager review them.

| Folder | What's in it |
| --- | --- |
| `backend` | The API: ASP.NET Core on .NET 11, PostgreSQL |
| `frontend` | The website: Next.js, TypeScript, Tailwind |

## Run it

You need Docker, the .NET 11 SDK and Node.js 26.

1. Do the steps in `.env.example`: the database password, the connection strings and the tables.
2. Start the API: `dotnet run --project backend/Artex.Api --launch-profile http`
3. Start the website: `cd frontend`, then `npm ci` and `npm run dev`
4. Open http://localhost:3000 and sign in with any name. This sign-in is for development only.

If port 3000 is taken, use `npm run dev -- -p 3001`. If the API is not on http://localhost:5073, set `BACKEND_URL` before you start or build the website.

## Test it

```
dotnet test backend/Artex.slnx
cd frontend && npm run typecheck && npm run lint && npm test
```
