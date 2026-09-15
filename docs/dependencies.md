# Dependencies

Checked against the official Unity registry, NuGet flat-container index, and GitHub releases on **2026-09-14**. Stable releases are used. Unity built-in packages belong to the pinned Editor and cannot be independently upgraded like registry packages.

## Runtime and tests

| Dependency | Version | Purpose / source |
|---|---|---|
| Unity Editor | 6000.6.0f1 | Installed development and test baseline |
| Netcode for GameObjects | 2.13.2 | [Official registry](https://packages.unity.com/com.unity.netcode.gameobjects); RPCs and connection lifecycle |
| Collections / Transport | 6.6.0 / 6.6.0 | Built into this Editor; serialization buffers and loopback networking tests |
| MemoryPack / Core / Generator | 1.21.4 | [Upstream release](https://github.com/Cysharp/MemoryPack/releases/tag/1.21.4); snapshots and source generation |
| System.Collections.Immutable | 10.0.12 | [NuGet](https://www.nuget.org/packages/System.Collections.Immutable/10.0.12); MemoryPack dependency |
| System.Runtime.CompilerServices.Unsafe | 6.1.2 | [NuGet](https://www.nuget.org/packages/System.Runtime.CompilerServices.Unsafe/6.1.2); MemoryPack dependency |
| NSubstitute | 6.2.0 | [NuGet](https://www.nuget.org/packages/NSubstitute/6.2.0); test doubles |
| Castle.Core | 5.2.1 | [NuGet](https://www.nuget.org/packages/Castle.Core/5.2.1); NSubstitute dependency |
| System.Diagnostics.EventLog | 10.0.12 | [NuGet](https://www.nuget.org/packages/System.Diagnostics.EventLog/10.0.12); Castle assembly reference |
| Unity Test Framework | 1.8.0 | Built-in NUnit and Unity test runner |
| Code Coverage | 1.3.0 | [Official registry](https://packages.unity.com/com.unity.testtools.codecoverage); instrumented runtime tests |
| NuGetForUnity / CLI | 4.5.0 | [Upstream release](https://github.com/GlitchEnzo/NuGetForUnity/releases/tag/v4.5.0); reproducible NuGet restore |
| Unity MCP | 10.2.0 | [Upstream release](https://github.com/CoplayDev/unity-mcp/releases/tag/v10.2.0); supported open-Editor test runner |
| CSharpier | 1.3.0 | [NuGet](https://www.nuget.org/packages/CSharpier/1.3.0); development formatter |

The Unity lockfile contains the full resolved UPM dependency graph, including modules needed by the test bridge and package tools. Framework assemblies already supplied by Unity's .NET Standard 2.1 runtime are not duplicated as plugins. Test-only NuGet assemblies disable automatic references and are referenced explicitly by the Editor test assembly.

## Restore and installation

The old MemoryPack Git package bundled source and its generator in a layout no longer used upstream. MemoryPack now distributes its core and generator through NuGet. Follow [upstream's Unity instructions](https://github.com/Cysharp/MemoryPack#unity), using **1.21.4**. Remove the old `com.cysharp.memorypack` Git dependency and manually copied Unsafe DLL before installing the replacement, to avoid duplicate assembly identities.

For this repository, `.config/dotnet-tools.json`, `Assets/NuGet.config`, and `Assets/packages.config` define the restore:

```powershell
dotnet tool restore --configfile Assets/NuGet.config
dotnet nugetforunity restore .
```

Use a .NET SDK supported by the pinned tools (this environment uses SDK 10.0.401). Restored NuGet files in `Assets/Packages` are ignored; the first Unity import configures their plugin metadata and the source generator's `RoslynAnalyzer` label. Restore before opening Unity on a fresh checkout. In an existing Editor, **NuGet > Restore Packages** can reimport the restored packages.

The obsolete NSubstitute Unity wrapper is replaced by its current upstream NuGet release. Git-based development tools are pinned to releases rather than floating branches. No scoped registry or private consumer is required.

## Updating

Check direct and transitive releases against their official registry. Update manifests and `packages.config`, restore, let Unity resolve `packages-lock.json`, then run both test modes and a fresh coverage report. Keep historical verification receipts unchanged. Changes to a serializer or DTO schema require matching peer versions and a new verification receipt; do not infer wire compatibility from semantic version numbers alone.
