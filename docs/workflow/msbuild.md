---
navigation_title: The build integration
description: curb rewrites your source before the compiler reads it. How it works and every property it exposes.
---

# The build integration

```xml
<PackageReference Include="curb" Version="*" PrivateAssets="all" />
```

That is the whole setup. From then on `dotnet build` formats the project's source before compiling it:
the C# a C# project compiles, and the F# an F# project compiles when its tool manifest declares Fantomas
(see [F#](fsharp.md)), and the C# in the Razor components of a Razor project whose `.editorconfig` opts in
(see [Razor](razor.md)). Project and solution files are only formatted by `curb format` and `curb check`
(see [project and solution files](xml.md)).

The package is build-only — `netstandard2.0`, no library, `DevelopmentDependency`, nothing added to your
output. Put it in `Directory.Build.props` to apply it across a solution.

## Why it runs before the compiler

The target is `BeforeTargets="CoreCompile"`, and the ordering is the entire point. From the targets file:

> {{product}} runs before the compiler, not after it.
>
> The point of this ordering is `EnforceCodeStyleInBuild`. With that property set, the IDE analysers run
> inside `CoreCompile` and report IDE0055 and the code style rules as build diagnostics. A target at
> `BeforeTargets="CoreCompile"` has already rewritten the files by then, so the compiler reads formatted
> source and the only style diagnostics left are the ones that genuinely need a compilation to decide.
> Someone — or something — building the project gets the mechanical offences fixed underneath them and
> only has to think about the semantic remainder.
>
> Running after the build, or as a separate command someone has to remember, would not do that.

Running *after* the compiler would still report every mechanical offence as a diagnostic first, which is
precisely the cost this is meant to remove. Running as a separate command means someone has to remember,
and eventually someone does not.

## Rewrite or check

The default depends on configuration, because the two situations want opposite behaviour: a developer
wants their file fixed, and a release or CI build wants to be told, not edited.

| Configuration | Default behaviour |
|---|---|
| `Debug` (and anything not `Release`) | rewrite the file |
| `Release` | check only; fail the build if anything would change |

Override with `Curb_Check` when you want the other one.

```sh
dotnet build -c Release -p:Curb_Check=false   # rewrite even in Release
dotnet build -p:Curb_Check=true               # check without rewriting
```

## Properties

| Property | Default | What it does |
|---|---|---|
| `Curb_Check` | `true` in `Release`, else `false` | Check instead of rewriting. A check that finds unformatted files raises CURB0001. |
| `Curb_Bypass` | `false` | Skip {{product}} entirely — no process start, no stamp file, nothing. The single escape hatch for a build that must not be touched. |
| `Curb_UnformattedAsWarnings` | `false` | Report CURB0001 as a warning instead of an error. Off by default, because a check that does not fail the build is a check nobody notices. |
| `Curb_LogLevel` | `low` | MSBuild message importance for {{product}}'s own output: `high`, `normal` or `low`. Errors and warnings are raised as diagnostics regardless. |
| `Curb_Exe` | *unset* | Path to a native {{product}} binary. Roughly a hundred times faster to start than the framework-dependent build the package carries. |
| `Curb_Dll` | the bundled CLI | The framework-dependent build shipped in the package, run on the SDK doing the build: the net10.0 build on a .NET 10 SDK, the net11.0 build on .NET 11 or later. |
| `Curb_StampFile` | `$(IntermediateOutputPath)curb.stamp` | Incrementality stamp. |
| `Curb_Cache` | `true` | Reuse the previous run's verdict for files that have not changed. Set `false` to build without a cache. |
| `Curb_CacheFile` | `$(IntermediateOutputPath)curb.cache` | Where that cache lives. |
| `Curb_FileList` | `$(IntermediateOutputPath)curb.files` | The compile set handed to the CLI. Whenever {{product}} writes `curb.sarif`, it also writes the compile set to `curb.files` beside it, whatever this property says, so `curb cleanup` can tell which target frameworks compiled a file (see [Cleanup](cleanup.md#target-frameworks-must-agree)). |
| `Curb_LangVersion` | *unset* | The C# version {{product}} caps its rewrites at, overriding the one it reads from the project. See [Language version](#language-version). |
| `Curb_FSharp` | `true` | Format F# projects through the Fantomas their tool manifest pins. Set `false` to leave them alone; the C# target is unaffected. See [F#](fsharp.md). |
| `Curb_Razor` | `true` | Format the `.razor` and `.cshtml` files of a Razor project, where the `.editorconfig` opts in with `curb_razor_format_code_blocks`. Set `false` to leave them alone; the C# target is unaffected. See [Razor](razor.md). |
| `Curb_UnformattedFile` | `$(IntermediateOutputPath)curb.unformatted` | The paths `check` reports back as unformatted, one per line — what the target reads to attach CURB0001 to each of them. |

## Language version

The build tells {{product}} which C# version the project compiles as, so a rewrite never writes syntax the
compiler rejects. A project that targets `netstandard2.0` or .NET Framework compiles as C# 7.3 unless it sets
`LangVersion`, and C# 7.3 has no file-scoped namespaces: converting one fails the build with CS8370.

| Rewrite | Needs |
|---|---|
| `csharp_style_namespace_declarations = file_scoped` | C# 10 |
| Expression bodies on methods, operators, and get-only properties and indexers | C# 6 |
| Expression bodies on constructors and accessors, and any body that only throws | C# 7 |

Below that version the rewrite is skipped and the rest of the file is formatted as usual. The target reads
`$(LangVersion)`, which the SDK has already filled in from the target framework when the project left it
unset, and passes it to the CLI as `--lang-version`.

A multi-targeting project compiles each file once per framework, so every inner build passes the version of
each framework and {{product}} applies the lowest. A `net8.0;netstandard2.0` project is formatted for C# 7.3
in both builds. Set `LangVersion` (to `latest`, say) to lift the cap, or `Curb_LangVersion` to give
{{product}} a version of its own.

## Diagnostics

| Code | Severity | Meaning |
|---|---|---|
| `CURB0001` | error, or warning with `Curb_UnformattedAsWarnings` | A file is not formatted. Only `check` can produce this, and it is raised once per unformatted file, attached to that file — not to the project — so a GitHub Actions annotation names the file a reviewer needs to look at. |
| `CURB0002` | error, always | {{product}} itself failed. This is an error whatever the warnings setting says — a formatter that could not run has verified nothing, and saying so quietly would be worse than not running at all. |

## How incrementality works

There are two layers, and the first one matters more.

### Defence 1 — MSBuild stamp

The target declares `Inputs="@(Compile);@(EditorConfigFiles);$(MSBuildProjectFullPath)"` against an
output stamp. When none of those changed, MSBuild skips the target entirely — no process start, no
directory walk, no file reads.

The project file is an input because changing it can change which files are compiled. `.editorconfig`
files are inputs because changing one changes the answer for every file they govern.

This is the common case on every build after the first.

### Defence 2 — formatting cache

Once the target does run — because one file changed — the cache decides how much work {{product}} does.
Without it, a project where one file out of eight hundred changed re-parses the other seven hundred and
ninety-nine only to conclude they were already formatted. With it, those files cost a hash comparison
rather than a parse.

The cache lives at `$(IntermediateOutputPath)curb.cache` and is passed to the CLI as `--cache`. It
records, per file, that {{product}} ran the formatter over exactly those bytes under exactly those
resolved options and got them back unchanged. A file whose bytes moved, or whose `.editorconfig` answer
moved, is not in it and gets formatted normally.

It earns the most with `Curb_Check=true`. A failing check never stamps, so the target re-runs on every
build until someone formats the file. With the cache, those re-runs cost one file rather than the whole
project.

The cache is in `FileWrites`, so `dotnet clean` removes it along with the stamp.

Two things it does not do. It never records a file {{product}} just rewrote — only one it was watched to
leave alone — so an idempotency bug still shows up as a file that keeps changing. And it does not skip
reading source: the key is the file's content, so every file is still read, just not parsed.

{{product}} has no ambient cache under a user profile directory. The caller names the path or there is no
cache — one nobody named is one nobody can find, clear, or reason about.

## Cross-platform line endings

Leave `end_of_line` unset. Its default, `auto`, resolves to `Environment.NewLine` on whatever platform
is running {{product}} — the same default Roslyn itself falls back to when `end_of_line` is unset, so
this is what keeps {{product}} agreeing with the IDE out of the box.

That matters on a CI matrix with no `.gitattributes`: `git core.autocrlf` defaults to `true` on Windows
and `input`/`false` elsewhere, so a Windows checkout expands committed LF line endings to CRLF before
{{product}} ever runs, while a Linux or macOS checkout leaves them as LF. With `end_of_line` unset,
{{product}}'s own output tracks that same split automatically — CRLF on the Windows runner, LF
everywhere else — so `curb check` agrees with what git already put on disk on every platform, with no
`.editorconfig` entry at all.

Setting `end_of_line` explicitly fights that. Forcing `lf` (or `crlf`) only matches an `autocrlf`-expanded
checkout by coincidence, and once it doesn't, `check` fails permanently on the platform where it
disagrees — there is no source-preserving fallback once a value is named. If a repository genuinely
needs one line ending on disk regardless of platform, that is a job for `.gitattributes`
(`* text eol=lf`), which controls what git itself checks out before {{product}} runs. Once that pins the
checked-out bytes, pairing it with the matching explicit `end_of_line` in `.editorconfig` is safe — the
two agree instead of fighting.

## Making it faster

The package bundles a framework-dependent build of the CLI rather than five native binaries, because
carrying all of them would be roughly 60 MB of which any given machine needs a fifth.

If the per-build process start matters to you — in a large solution it can — install the native tool and
point at it:

```xml
<PropertyGroup>
  <Curb_Exe>$(HOME)/.dotnet/tools/curb</Curb_Exe>
</PropertyGroup>
```

## Turning it off

```sh
dotnet build -p:Curb_Bypass=true
```

One property, honoured everywhere, so a build that must not be touched has a single thing to set.
{{product}} also skips design-time builds and restore-only invocations automatically, so your IDE is
never fighting you as you type.
