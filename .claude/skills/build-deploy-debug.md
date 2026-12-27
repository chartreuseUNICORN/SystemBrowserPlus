---
description: "Build commands, post-build deploy, Revit debugging, and CI configuration"
---

# Build, Deploy & Debug

## Build Commands

```powershell
# One Revit year: R24, R25 or R26. SkipAddinDeploy keeps the build out of Revit's Addins folder.
dotnet build src/SbPlus.Revit/SbPlus.Revit.csproj -c Debug.R24 -p:SkipAddinDeploy=true

# Full solution build
dotnet build SystemBrowserPlus.sln -c Debug.R25 -p:SkipAddinDeploy=true

# Core tests only, on net8.0 and net48 (no Revit required)
dotnet test tests/SbPlus.Core.Tests/SbPlus.Core.Tests.csproj

# Release build
dotnet build SystemBrowserPlus.sln -c Release.R25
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

## Revit Years

| Year | Target | Configurations |
|---|---|---|
| 2024 | `net48` | `Debug.R24`, `Release.R24` |
| 2025 | `net8.0-windows` | `Debug.R25`, `Release.R25` |
| 2026 | `net8.0-windows` | `Debug.R26`, `Release.R26` |

- A Debug build without `-p:SkipAddinDeploy=true` installs the add-in for the year of its configuration.
- The build needs the .NET 10 SDK, because the compatibility code uses C# 14 extension members.
- `hotreload.json` names `Debug.R{rv}`, so it needs no entry for each year. Its `revitVersion` is the default year.

## Revit 2024 Loads Every Add-in Together

Revit 2024 loads all add-ins into one AppDomain, without binding redirects for them.

- `App/DependencyResolver.cs` answers for our own libraries, from our own folder. Without it, System.Text.Json does not
  find System.Memory. It does not answer for other add-ins.
- Do not add an unsigned package that other add-ins also ship. .NET Framework ignores the version of an unsigned
  assembly, so the copy that was loaded first wins. That is why 2024 does not use the Nice3point toolkit.
- The MSAGL libraries are signed, but every release has version 0.0.0.0. An add-in that loads another release first
  makes us use it.
