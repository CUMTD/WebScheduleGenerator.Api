# Web Schedule Generator - API

[![.NET Build and Test](https://github.com/CUMTD/WebScheduleGenerator.Api/actions/workflows/dotnet.yml/badge.svg)](https://github.com/CUMTD/WebScheduleGenerator.Api/actions/workflows/dotnet.yml)
[![CodeQL](https://github.com/CUMTD/WebScheduleGenerator.Api/actions/workflows/codeql.yml/badge.svg)](https://github.com/CUMTD/WebScheduleGenerator.Api/actions/workflows/codeql.yml)

REST API for converting INIT XML exports to JSON data.

Request bodies are limited to 50 MiB.

## Build and API documentation

Install the .NET 10 SDK, Node.js 24 or later, and Corepack. Node.js 25 and
later do not include Corepack; install it with `npm install --global corepack`
if the `corepack` command is unavailable. The project pins its pnpm version in
`Api/SwaggerUI/package.json`; no global pnpm installation is needed.

Run `dotnet build` and `dotnet test` from the repository root. The API build
uses `corepack pnpm install --frozen-lockfile` to install Swagger UI and include
its static assets in builds and published output. The first build needs access
to the npm registry (and Corepack may need to download the pinned pnpm version).

Swagger UI is available at the application root, and the OpenAPI 3.0 document
is available at `/swagger/v1.0/swagger.json`. Both are available in all
environments.

## Schedule conversion behavior

Shelter-board conversion keeps departures for opposite directions in separate
route entries, sorts explicit AM/PM times chronologically, and marks a merged
departure as UI-only only when every journey identifier is UI-only. Unexpected
database failures are returned as server errors rather than successful partial
boards.

`POST /api/pdf/arcgis-bounds` accepts a PDF in multipart field `file` and
returns the bounds from ArcGIS geospatial metadata, including metadata stored
through indirect references or compressed PDF objects. Malformed or out-of-range
coordinates and encrypted PDFs return HTTP 400; uploads over the request limit
return 413.

## Health checks

`/healthz` is a process-only probe and does not check dependencies.
`/healthz/dependencies` reports the overall status and each check's name,
status, and duration in milliseconds, without exposing error details.
It returns HTTP 200 for healthy or degraded status and HTTP 503 for unhealthy.

The dependency endpoint runs a query against the SQL Server configured by
`ConnectionStrings:Stopwatch` and checks `/health` on the Seq server configured
under `Serilog:WriteTo`. Each check has a five-second timeout. SQL Server
failures or missing configuration are unhealthy; Seq failures or missing
configuration are degraded. Azure Key Vault is not checked. These endpoints
are unauthenticated, so restrict network access where necessary. Invalid
logging configuration can prevent the application from starting, in which
case neither endpoint is available.

## GitHub Actions

The required `build` and `Analyze (csharp)` checks run on pull requests to
`main`. They use the .NET 10 SDK selected by `global.json`. GitHub Packages
must grant this repository read access to each required `Mtd.*` package through
the package's **Manage Actions access** settings. The workflows authenticate
using their read-only `GITHUB_TOKEN`; Dependabot uses the same package access
grants. Forked pull requests may still be unable to restore private packages:
do not expose a package credential to untrusted pull request code.

Dependabot checks NuGet, Swagger UI's pnpm dependencies, and GitHub Actions
weekly. It groups minor and patch version updates by ecosystem; major updates
remain for manual review. Actions are pinned to immutable release commits.
Verified Dependabot minor and patch pull requests,
including qualifying security updates, are approved and merged only after the
required checks pass. The merge job waits up to 330 minutes for checks, then
merges the exact verified head; if checks remain failing or pending, rerun the
workflow after resolving them. It does not leave a pending GitHub auto-merge
request that could merge a subsequently changed head.

Automatic merging requires a GitHub App installed on this repository with
**Contents: read and write** and **Pull requests: read and write** permissions.
Set the repository Actions secrets `DEPENDABOT_APP_ID` and
`DEPENDABOT_APP_PRIVATE_KEY` to its app ID and private key. The App token is
used for merging so the resulting push can trigger deployment; missing secrets
cause the merge job to fail instead of bypassing checks. Confirm a real
Dependabot update is approved, passes both required checks, merges, and starts
the deployment workflow after setup.

Pushes to `main` build, test, publish, and deploy to the existing Azure App
Service. Manual deployments must select `main`. Production deployments are
serialized; obsolete revisions are skipped. The deployment fails if the
published app does not return HTTP 200 from `/healthz` within the retry window.
This is a process health check, not an end-to-end dependency check, and a
failed check does not automatically roll back the deployment. Inspect the
workflow and App Service logs; revert the faulty change on `main` and redeploy
as needed.


## License

Copyright 2024 Champaign-Urbana Mass Transit District

Licensed under the Apache License, Version 2.0 (the "License");
you may not use this file except in compliance with the License.
You may obtain a copy of the License at

   http://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied. See the License for the specific language governing permissions
and limitations under the License.
