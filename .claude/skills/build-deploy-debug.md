---
description: "Build commands, post-build deploy, Revit debugging, and CI configuration"
---

# Build, Deploy & Debug

## Build Commands

```powershell
# Full solution build
dotnet build SystemBrowserPlus.sln -c Debug

# Core tests only (no Revit required)
dotnet test tests/SbPlus.Core.Tests/SbPlus.Core.Tests.csproj

# Release build
dotnet build SystemBrowserPlus.sln -c Release
```

## Post-Build Copy Target

Add to `SbPlus.Revit.csproj` to auto-deploy on Debug builds:

```xml
<Target Name="CopyToRevitAddins" AfterTargets="Build" Condition="'$(Configuration)' == 'Debug'">
  <PropertyGroup>
    <RevitAddinDir>$(AppData)\Autodesk\Revit\Addins\2025</RevitAddinDir>
  </PropertyGroup>
  <Copy SourceFiles="$(TargetPath)" DestinationFolder="$(RevitAddinDir)" />
  <Copy SourceFiles="$(TargetDir)$(TargetName).addin" DestinationFolder="$(RevitAddinDir)" />
  <Copy SourceFiles="@(ReferenceCopyLocalPaths)" DestinationFolder="$(RevitAddinDir)" />
</Target>
```

## .addin Manifest Location

The `.addin` file must be placed in:
```
%AppData%\Autodesk\Revit\Addins\2025\
```
The post-build target copies it automatically during Debug builds.

## Launching Revit Under Debugger

For SDK-style projects, create `Properties/launchSettings.json` in `SbPlus.Revit`:

```json
{
  "profiles": {
    "Revit 2025": {
      "commandName": "Executable",
      "executablePath": "C:\\Program Files\\Autodesk\\Revit 2025\\Revit.exe"
    }
  }
}
```

Then `dotnet run` or F5 in IDE launches Revit with debugger attached.

## Reading Journal Files

Revit journals record all API calls and exceptions:
```
%LocalAppData%\Autodesk\Revit\Autodesk Revit 2025\Journals\
```

Look for:
- `' API_SUCCESS` / `' API_ERROR` lines
- Exception stack traces
- Add-in load failures (`' Jrn.Directive "LoadAddin"`)
- Timing of events relative to your add-in's operations

## Revit-Free CI

Use Nice3point's NuGet packages so CI builds without a local Revit install. When using `Nice3point.Revit.Sdk` as the project SDK, the API packages are compile-only by default (Revit provides them at runtime):

```xml
<PackageReference Include="Nice3point.Revit.Api.RevitAPI" Version="$(RevitVersion).*" />
<PackageReference Include="Nice3point.Revit.Api.RevitAPIUI" Version="$(RevitVersion).*" />
<PackageReference Include="Nice3point.Revit.Toolkit" Version="$(RevitVersion).*" />
<PackageReference Include="Nice3point.Revit.Extensions" Version="$(RevitVersion).*" />
```

`$(RevitVersion)` is derived automatically by the Nice3point SDK from the configuration token (e.g., `Debug.R25` → `RevitVersion=2025`). For projects using standard `Microsoft.NET.Sdk`, add `PrivateAssets="all"` to the API packages to keep them compile-only.

## Directory.Build.props

Place at solution root for shared settings across all projects:

```xml
<Project>
  <PropertyGroup>
    <LangVersion>latest</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
</Project>
```

## Build Fails While Revit Is Running

`dotnet build` on `SbPlus.Revit` fails with `MSB3027`/`MSB3021` ("process cannot access the
file... locked by: Autodesk Revit") during the post-build add-in-copy step whenever a Revit
session has the deployed DLLs loaded. This is **not a compile error** — grep the output for
`CS\d+`; if there are none and every error is `MSB3027`/`MSB3021`, compilation succeeded and
only the deploy copy failed. Fix: close all Revit processes, rebuild. Or build without deploying:
`dotnet build SystemBrowserPlus.sln -p:SkipAddinDeploy=true` — the `SbPlus.Revit` csproj skips the post-build
copy when that property is set (`rvtharness reload-run` already passes it). `dotnet test tests\SbPlus.Core.Tests`
never needs it — it does not build `SbPlus.Revit`.

## Version Pinning

- Lock to Revit 2025 SDK initially (net8.0-windows TFM)
- When Autodesk ships .NET 10 update for 2025/2026, test on preview builds
- Adjust TFM if needed; SDK-style projects make this a one-line change
- Add `net48` target only if multi-version support (Revit 2024 and earlier) is confirmed
