# AGENTS

Guidance for coding agents working in this repository.

## Project overview

This repository contains a .NET 8 solution for converting INIT MobilePlan XML exports (bus service/schedule data) into a JSON format consumed by external schedule-generating applications. The solution is organized into:

- `Api/` – REST API host.
- `Core/` – shared/domain logic.
- `INIT/` – INIT XML parsing and serialization models/converters.

## Tech stack

- .NET 8
- C#

## Repository layout

- `Api/` – ASP.NET Core web API project.
- `Core/` – core library.
- `INIT/` – INIT conversion library.
- `README.md` – high-level description and license.

## How to build and test

From the repository root:

- Build: `dotnet build`
- Test: `dotnet test`

If you need to run the API locally:

- `dotnet run --project Api/WebScheduleGenerator.Api.csproj`

## Coding guidelines

- Prefer minimal, targeted changes.
- Keep public API surface stable unless the change explicitly requires breaking changes.
- Follow existing naming/style conventions in each project.
- Use nullable reference types appropriately; avoid suppressions unless necessary.
- Avoid adding new dependencies unless justified.

## Conversion-specific guidance

- Treat INIT MobilePlan XML schemas as external contracts.
- When updating XML models in `INIT/Serialization`, ensure:
  - XML element/attribute names remain correct.
  - Serialization/deserialization round-trips as expected.
  - Any schema deviations are handled explicitly (e.g., optional elements).
- Prefer strongly-typed models over ad-hoc parsing.

## Validation checklist for changes

- `dotnet build` succeeds.
- `dotnet test` succeeds (if tests exist for the touched area).
- For conversion changes, validate with representative INIT XML fixtures (if present) and confirm JSON output stability.

## Security and reliability

- Validate and constrain input payload sizes where applicable.
- Treat XML as untrusted input:
  - Use safe XML reader settings (no DTD/external entities).
  - Fail fast with helpful error messages on malformed input.

## Documentation

- Update `README.md` when behavior, configuration, endpoints, or supported INIT export formats change.
- Prefer concise, example-driven docs.
