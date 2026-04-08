# Project Template

Use this file to give project-specific context so the agent can work effectively.

Project Name:
- animal_treatment_manager

Short Description:
- A C# app to manage animal treatment records, scheduling, and treatments.

Repository Path / Location:
- c:\Users\dx\project\Python\TXHH\animal_treatment_manager

# Project Template

Use this file to give project-specific context so the agent can work effectively.

Project Name:
- animal_treatment_manager

Short Description:
- A C#/.NET project to manage animal treatment records, scheduling, and treatments.

Repository Path / Location:
- c:\Users\dx\project\Python\TXHH\animal_treatment_manager

Primary Language(s):
- C# (.NET)

Runtime / Environment (framework / SDK):
- .NET 10

Setup Steps (commands):

- dotnet restore
- dotnet build

Run Commands:

- dotnet run --project src/AnimalTreatmentManager  # adjust project path/name as needed

Test Commands:

- dotnet test

Important Files / Directories:

- src/ — main source projects (e.g., src/AnimalTreatmentManager)
- tests/ — test projects (e.g., tests/AnimalTreatmentManager.Tests)
- data/ — project data and fixtures
- *.sln — solution file

Access / Secrets Notes:

- Do not store secrets in repository. Use environment variables or secret managers for credentials.

Constraints & Preferences:

- Follow existing project style and .editorconfig. Prefer simple, maintainable changes.

Acceptance Criteria:

- Changes include tests where applicable and update docs/README when behavior changes.

Initial Tasks / Goals for the Agent:

- 1) initialize the dotent project if needed, give me 1-3 choices of template with brief descriptions of pros/cons
- 2) Run `dotnet test` and report failures (do not auto-fix unrelated failing tests).
- 3) Create a small C# reproducible example or unit test for the selected task.
- 4) Update README with setup, build, run, and test instructions for Windows.

Contact / Maintainer:

- Michael Rice <michael@riceclan.org>
