# Issue tracker: tasklog MCP

Issues live in the **tasklog** MCP server (`mcp__tasklog__*` tools), stored as markdown under `.tasklog/` in this repo. Use the MCP tools; never hand-edit files under `.tasklog/`. Do not use `gh issue`.

## Model

- **Effort** = a body of work (kebab-case name, e.g. `billing-v2`). Created with `create_effort`; gets `<effort>/map.md` (Destination, Notes, Decisions so far, Not yet specified, Out of scope) and `<effort>/spec.md`.
- **Ticket** = an issue inside an effort, ID `effort/NN`. Optional `type`: `research | prototype | grilling | task` (omitted = implementation ticket). Has a `## Question`, `blocked_by`, tags, and acceptance criteria (ACs).
- Status: `open` → `claimed` → `resolved` / `closed`.

## Conventions

- **Create a PRD/spec**: `create_effort` (title, destination), then write the spec into `<effort>/spec`.
- **Create an issue**: `create_item` (requires an existing `effort`; use `blocked_by` for dependencies).
- **Find work**: `frontier` (ready / claimed / blocked tickets), `overview` for an effort summary, `list_items` to filter or search.
- **Read an issue**: `get_item` with the ID (`sections` or `meta_only` to keep it small).
- **Edit**: pass the item's current `hash` to write tools (`replace_section`, `set_fields`, ACs); on `stale_hash` re-read and retry. `append_to_section` (e.g. `Comments`) needs no hash.
- **Work an issue**: `claim` before starting; when done `resolve` (writes `## Answer`; with a `gist` it adds a line to the map's Decisions so far). Rule out with `close` (optionally `out_of_scope_gist`).
- **Triage**: `triage` sets exactly one state tag (`needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`, `wontfix`) and optionally a category (`bug`, `enhancement`). `wontfix` also closes the ticket.

## When a skill says "publish to the issue tracker"

Create a tasklog effort (if none fits) and `create_item` tickets in it.

## When a skill says "fetch the relevant ticket"

`get_item` with the ticket ID (`effort/NN`).
