# Issue tracker: Local Markdown

Issues and specs live in `.scratch/<feature-slug>/`. Keep skill tracker operations local.

## Conventions

- Spec: `.scratch/<feature-slug>/spec.md`.
- Tickets: one file each at `.scratch/<feature-slug>/issues/<NN>-<slug>.md`, numbered from `01` within the feature.
- Triage: write `Category: bug` or `Category: enhancement` and one `Status:` from [triage labels](triage-labels.md) near the top of the ticket. `wontfix` closes a ticket without deleting its file.
- Comments: append under `## Comments` in the ticket file.

## Publish or fetch

- Publish a spec or ticket at its path above, creating parent directories as needed.
- Fetch by file path. For a ticket number, use its feature directory to resolve the file; ask for the feature if the number is ambiguous.

## Wayfinding operations

- Map: `.scratch/<effort>/map.md` with Notes, Decisions-so-far, and Fog sections.
- Child tickets: `.scratch/<effort>/issues/<NN>-<slug>.md` with one question per file and a `Type:` of `research`, `prototype`, `grilling`, or `task`.
- Blocking: record dependencies as `Blocked by: NN, NN`. A ticket is unblocked when every listed ticket has `Wayfinding: resolved`.
- Frontier: choose the lowest-numbered unblocked child without `Wayfinding: claimed` or `Wayfinding: resolved`.
- Claim: set `Wayfinding: claimed` before working on the ticket.
- Resolve: append under `## Answer`, set `Wayfinding: resolved`, and add a summary and link to Decisions-so-far in the map.
