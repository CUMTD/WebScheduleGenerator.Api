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


## License

Copyright 2024 Champaign-Urbana Mass Transit District

Licensed under the Apache License, Version 2.0 (the "License");
you may not use this file except in compliance with the License.
You may obtain a copy of the License at

   http://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied. See the License for the specific language governing permissions
and limitations under the License.
