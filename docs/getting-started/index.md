---
navigation_title: Getting started
description: Install Curb, format a folder, and configure it with the .editorconfig you already have.
---

# Getting started

## Install

As a global tool:

```sh
dotnet tool install -g curb-cli
```

Ships as a native-AOT binary for `linux-x64`, `linux-arm64`, `win-x64`, `win-arm64` and `osx-arm64`,
with a portable fallback for everything else. About 10 ms to start. Installing requires the .NET 10 SDK or later
(.NET 11 for the portable fallback).

To have your build do the formatting instead — which is usually what you want — see
[the build integration](../workflow/msbuild.md).

## Format something

```sh
curb format ./src     # rewrite files in place
curb check ./src      # exit non-zero if anything would change
```

Out of the box {{product}} uses Roslyn's defaults, which are the same defaults Visual Studio and Rider
use. On a repository that is already IDE0055-clean, `curb format` should change nothing.

{{product}} also formats project and solution files, on by default ([Project and solution
files](../workflow/xml.md)). It formats F# when your tool manifest declares Fantomas, through the version
the manifest pins; it never installs Fantomas, and skips F# files without it ([F# through
Fantomas](../workflow/fsharp.md)). And, experimentally, it formats the C# in Razor `@code` and `@functions`
blocks when an `.editorconfig` section for Razor files opts in, leaving the markup alone ([Razor code
blocks](../workflow/razor.md)).

## Turn on reflow

Reflow is opt-in. Add `max_line_length = 120` to your `.editorconfig` and {{product}} wraps long
lines; omit it and line lengths are never changed. The first run on an existing repository is a large
commit. See [Reflow](../design-principles/reflow.md) for what the key does, what each mode costs, and
which ReSharper wrapping keys need a width.

## Configure it

There is no second config file to learn. {{product}} reads your `.editorconfig`:

```ini
[*.cs]
indent_style = tab
max_line_length = 120                      # omit, or set `off`, for no reflow and preserved line breaks
csharp_new_line_before_open_brace = all
csharp_space_after_cast = false
csharp_preserve_single_line_blocks = true
csharp_prefer_braces = true
csharp_style_namespace_declarations = file_scoped
```

All 39 IDE0055 formatting options are supported, plus the 8 core EditorConfig keys, plus a set of
syntax-level code style and wrapping options — 116 C# keys in total, and a handful more for project
files and Razor.

Unrecognised or not-yet-implemented keys are **reported, not silently ignored**, with a "did you mean"
suggestion for likely typos. Semantic code style keys are passed over deliberately, because they belong
to a tool that loads a compilation.

## See what it resolved

When output surprises you, this is the first thing to run:

```sh
curb print-config Program.cs
```

It prints every resolved option for that specific file, the value in force, and any diagnostics — so you
can see what your `.editorconfig` cascade actually produced rather than what you expected. Options are
resolved per file, not per directory, because a section can discriminate on filename.

## Commands

| Command | What it does |
|---|---|
| `curb format [<path>...]` | Format files in place. One directory to walk, or any number of files. |
| `curb check [<path>...]` | Exit non-zero if anything would change. Writes nothing. Takes paths like `format`. |
| `curb print-config <file>` | Show every resolved option for a file, and any diagnostics. |
| `curb doc-tree <file>` | Dump the internal document IR. A debugging aid. |
| `curb --version` | |

| Flag | Applies to | What it does |
|---|---|---|
| `-f`, `--files <path>` | `format`, `check` | Work on only these files, instead of walking a directory. Repeatable. |
| `--msbuild-list-file <path>` | `format`, `check` | Work on the paths listed in this file, one per line, instead of walking a directory. What the build integration passes, since a compile set can be too long for a command line. |
| `-c`, `--cache <path>` | `format`, `check` | Skip files a previous run watched format to themselves. The caller names the path — there is no ambient cache. The build integration uses `obj/curb.cache`; a pre-commit hook uses `.git/curb.cache`. Ignored with `--coverage`. |
| `--lang-version <version>` | `format`, `check` | The C# version the files compile as, such as `7.3`. A rewrite that needs a newer one (a file-scoped namespace needs C# 10) is skipped. Takes any value `LangVersion` does. Repeatable; the lowest applies. The build integration passes it for you, see [Language version](../workflow/msbuild.md#language-version). |
| `--coverage` | `check` | Report which syntax kinds are still emitted verbatim, and how often. |
| `--no-verify` | `format`, `check` | Skip re-parsing the output to prove the token stream is unchanged. Not recommended — see [Safety](../design-principles/safety.md). |

`obj/` and `bin/` are skipped automatically.

## Exit codes

| Code | Meaning |
|---|---|
| `0` | Success. |
| `1` | `check` found files that would change. |
| `2` | Unknown command. |
| `3` | A file failed verification, or a named path did not exist. |

Only `1` means "your code needs formatting". Anything else means {{product}} did not do its job, which
is why the build integration treats them differently.

## Where next

- [Why {{product}}](../why.md) — why it's fast, why it doesn't fight `dotnet format`, and why running inside the build matters.
- [The two passes](../design-principles/syntax-and-semantic.md) — what {{product}} will and will not touch.
- [Integrations](../workflow/integrations.md) — the argument for putting this in
  your build rather than in your agent's instructions.
