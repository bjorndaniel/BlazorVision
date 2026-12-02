# BlazorVision

BlazorVision is a standalone Blazor WebAssembly app that uses [Azure AI Custom Vision](https://customvision.ai) to identify images. The browser previews an uploaded image, sends its bytes to the configured prediction endpoint, and displays the highest-confidence prediction when its confidence exceeds 75%. The original project is described in [Planes, trains and automobiles](https://codetoself.bjorndaniel.se/planes-trains/).

## Prerequisite

Install a stable .NET 10 SDK. [`global.json`](global.json) governs SDK selection for this repository (currently .NET SDK `10.0.404` with `latestPatch` roll-forward), so use an SDK that satisfies that file.

## Restore, build, and test

Run these commands in order from the repository root:

```bash
dotnet restore BlazorVision.sln
dotnet build BlazorVision.sln --configuration Release --no-restore
dotnet test BlazorVision.sln --configuration Release --no-build
node BlazorVision.Tests/js/site.lifecycle.test.js
```

## Run locally

From the repository root, run:

```bash
dotnet run --project BlazorVision/BlazorVision.csproj
```

Open the local URL printed by the command and press `Ctrl+C` to stop the app. Starting and viewing the app does not require Custom Vision credentials; predictions cannot succeed while the placeholder configuration remains in place.

## Publish

After restoring, publish the static WebAssembly app from the repository root:

```bash
dotnet publish BlazorVision/BlazorVision.csproj --configuration Release --no-restore --output artifacts/BlazorVision-publish
```

The deployable static site is written to `artifacts/BlazorVision-publish/wwwroot`.

## Selected-image operational limits

This browser demo accepts JPEG, PNG, GIF, and BMP uploads. The encoded image file must be no larger than 4 MiB, each decoded dimension must be no larger than 8,192 pixels, and the decoded image must contain no more than 40 megapixels. Invalid or over-limit selections show the same safe invalid-image message and preserve the last valid preview.

These limits bound browser memory and processing for typical Custom Vision inputs; they are not a substitute for trusted-server validation in a production architecture.

## Custom Vision configuration and security

The placeholder prediction endpoint and key are currently defined in [`BlazorVision/Configuration.cs`](BlazorVision/Configuration.cs). Do not commit a real prediction key or any other secret.

> **Critical trust-boundary warning:** Blazor WebAssembly runs in the user's browser. Any prediction key included in the app—whether in source, configuration, or the compiled output—is downloadable and user-visible. Production deployments must keep the prediction key on a trusted server and proxy prediction calls through a trusted server/API instead of calling Custom Vision directly from the browser.

## Continuous integration

[`.github/workflows/ci.yml`](.github/workflows/ci.yml) validates pushes and pull requests using the SDK selected by `global.json`. It restores dependencies, builds Release with warnings treated as errors, runs the test suite, fails on known vulnerabilities in direct or transitive packages, and verifies that the app publishes successfully.
