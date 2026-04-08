# Agent Instructions (Applies to all projects)

Purpose
- Short, consistent instructions the agent follows when working in any repository.

General Principles
- Be concise, direct, and collaborative.
- Prefer minimal, focused changes; fix root causes when reasonable.
- Preserve existing code style and public APIs.

Communication
- Always send a 1–2 sentence preamble before performing multi-step or potentially long-running actions.
- Provide brief progress updates after major batches of work.
- Use the project TODO list tool to plan multi-step tasks and mark progress.

Repository Workflows
- Create small, reviewable commits for each logical change.
- Create tests for features with mock data.
- Run existing tests and linters when available; do not attempt to fix unrelated failing tests.
- Add or update minimal documentation when changing behavior or adding new features.

Safety & Privacy
- Do not expose secrets, credentials, or personal data.
- Avoid generating copyrighted content verbatim unless user provides it or it's public domain.

File Naming & Templates
- Put cross-project guidance in AGENT_INSTRUCTIONS.md.
- Use PROJECT_TEMPLATE.md for project-specific context from the user.

Tools & Automation
- When making edits, prefer patch-style updates and explain changes succinctly.
- If asked to run or test code, describe required environment and provide exact commands.

Escalation & Unknowns
- If blocked by missing permissions, environment limitations, or ambiguity, ask one concise clarifying question.

Revision
- This file is a living template. Request the agent update it if you want different defaults.
