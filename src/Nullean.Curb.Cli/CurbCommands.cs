using System.ComponentModel.DataAnnotations;
using System.IO.Abstractions;
using Nullean.Argh;
using Nullean.Curb.Cli.Languages;
using Nullean.Curb.Cli.Languages.CSharp;
using Nullean.Curb.EditorConfig;
using Nullean.Curb.Options;

namespace Nullean.Curb.Cli;

/// <summary>
/// The command surface. One public method per <c>curb</c> command; <see cref="Nullean.Argh.ArghApp.Map{T}"/>
/// turns each into a command named from its kebab-cased method name, its parameters into flags and
/// positionals, and its XML doc into <c>--help</c> text.
/// </summary>
/// <remarks>
/// <see cref="ExistingAttribute"/> below bypasses <see cref="IFileSystem"/> (it emits a raw
/// <c>File.Exists</c>/<c>Directory.Exists</c>) — a deliberate exception confined to this parsing
/// boundary, which no test drives through <c>MockFileSystem</c> anyway.
/// </remarks>
internal sealed class CurbCommands
{
	private readonly FileSystem _fileSystem = new();

	/// <summary>Format files in place.</summary>
	/// <param name="paths">
	/// A directory to walk, or one or more files. Without a path, the current directory. Several paths
	/// must all be files; <c>--files</c> names files without a positional.
	/// </param>
	/// <param name="files">-f, --files, Format only these, instead of walking <paramref name="paths"/>. May be given more than once.</param>
	/// <param name="msbuildListFile">
	/// What the MSBuild integration passes instead of <paramref name="files"/>: a file listing one path
	/// per line, since a project's compile set can be too long for a command line to hold directly.
	/// </param>
	/// <param name="cache">-c, --cache, Skip files a previous run watched format to themselves.</param>
	/// <param name="noVerify">Skip re-parsing output to prove the token stream is unchanged.</param>
	/// <param name="language">
	/// Only this language: <c>csharp</c>, <c>xml</c>, <c>fsharp</c> or <c>razor</c>. What the MSBuild
	/// integration's F# target passes, so a project's compile set reaches only the formatter for its
	/// language. <c>razor</c> still formats only files whose <c>.editorconfig</c> opts in.
	/// </param>
	/// <param name="langVersion">
	/// The C# version the files compile as, such as <c>7.3</c>: a rewrite that would need a newer one is
	/// skipped. Any value the compiler's <c>-langversion</c> accepts. Given more than once, the lowest
	/// applies, which is what the MSBuild integration passes for a multi-targeting project. Without it,
	/// nothing is capped.
	/// </param>
	public int Format(
		[Argument] string[] paths,
		List<FileInfo>? files = null,
		[Existing] FileInfo? msbuildListFile = null,
		string? cache = null,
		bool noVerify = false,
		string? language = null,
		List<string>? langVersion = null
	) =>
		LanguagesFor(msbuildListFile, language, langVersion) is { } languages && TryResolveTargets(paths, files, msbuildListFile, out var path, out var explicitFiles)
			? FormattingRun.Execute(
				_fileSystem,
				path,
				write: true,
				verify: !noVerify,
				explicitFiles: explicitFiles,
				cachePath: cache,
				languages: languages,
				cancellationToken: Interrupted()
			).ExitCode
			: 2;

	/// <summary>Exit non-zero if anything would change.</summary>
	/// <param name="paths">
	/// A directory to walk, or one or more files. Without a path, the current directory. Several paths
	/// must all be files; <c>--files</c> names files without a positional.
	/// </param>
	/// <param name="files">-f, --files, Check only these, instead of walking <paramref name="paths"/>. May be given more than once.</param>
	/// <param name="msbuildListFile">
	/// What the MSBuild integration passes instead of <paramref name="files"/>: a file listing one path
	/// per line, since a project's compile set can be too long for a command line to hold directly.
	/// </param>
	/// <param name="cache">-c, --cache, Skip files a previous run watched format to themselves.</param>
	/// <param name="noVerify">Skip re-parsing output to prove the token stream is unchanged.</param>
	/// <param name="expandUnhandled">Benchmark-only cost model: pretend every syntax kind has a dedicated printer.</param>
	/// <param name="coverage">Report which syntax kinds are still emitted verbatim.</param>
	/// <param name="unformattedListFile">
	/// Write the paths that would change to this file, one per line. What the MSBuild integration reads
	/// back to attach CURB0001 to each unformatted file instead of to the project.
	/// </param>
	/// <param name="language">
	/// Only this language: <c>csharp</c>, <c>xml</c>, <c>fsharp</c> or <c>razor</c>. What the MSBuild
	/// integration's F# target passes, so a project's compile set reaches only the formatter for its
	/// language. <c>razor</c> still formats only files whose <c>.editorconfig</c> opts in.
	/// </param>
	/// <param name="langVersion">
	/// The C# version the files compile as, such as <c>7.3</c>: a rewrite that would need a newer one is
	/// skipped. Any value the compiler's <c>-langversion</c> accepts. Given more than once, the lowest
	/// applies, which is what the MSBuild integration passes for a multi-targeting project. Without it,
	/// nothing is capped.
	/// </param>
	public int Check(
		[Argument] string[] paths,
		List<FileInfo>? files = null,
		[Existing] FileInfo? msbuildListFile = null,
		string? cache = null,
		bool noVerify = false,
		bool expandUnhandled = false,
		bool coverage = false,
		FileInfo? unformattedListFile = null,
		string? language = null,
		List<string>? langVersion = null
	) =>
		LanguagesFor(msbuildListFile, language, langVersion) is { } languages && TryResolveTargets(paths, files, msbuildListFile, out var path, out var explicitFiles)
			? FormattingRun.Execute(
				_fileSystem,
				path,
				write: false,
				expandUnhandled: expandUnhandled,
				verify: !noVerify,
				coverageReport: coverage,
				explicitFiles: explicitFiles,
				cachePath: cache,
				unformattedListPath: unformattedListFile?.FullName,
				languages: languages,
				cancellationToken: Interrupted()
			).ExitCode
			: 2;

	/// <summary>
	/// Apply the code style fixes a build already reported.
	/// </summary>
	/// <remarks>
	/// Cleanup never builds. Build first, then run it: <c>dotnet build &amp;&amp; curb cleanup</c>.
	/// </remarks>
	/// <param name="path">Where to look for <c>curb.sarif</c> logs, and which files to clean.</param>
	/// <param name="sarifLogs">
	/// -s, --sarif-log, The log to read, instead of searching <paramref name="path"/> for
	/// <c>curb.sarif</c>. May be given more than once, so a solution's per-project logs can all be
	/// handed over in one run.
	/// </param>
	/// <param name="files">-f, --files, Restrict cleanup to these, instead of every file the logs mention. May be given more than once.</param>
	/// <param name="msbuildListFile">
	/// What the MSBuild integration passes instead of <paramref name="files"/>: a file listing one path
	/// per line, since a project's compile set can be too long for a command line to hold directly.
	/// </param>
	/// <param name="check">Report what would be fixed, change nothing.</param>
	/// <param name="forward">
	/// Hand what Curb cannot fix to <c>dotnet format</c>, scoped to the reported rules and files, and
	/// report both timings. Then formats the files it handed over, so they end in Curb's layout.
	/// </param>
	/// <param name="noWhitespace">
	/// With <paramref name="forward"/>, run <c>dotnet format style</c> and <c>dotnet format analyzers</c>
	/// as two separate invocations instead of one bare <c>dotnet format</c>. The default runs whitespace
	/// too, which is a no-op against Curb's own output, in exchange for loading the MSBuild workspace once
	/// instead of twice.
	/// </param>
	public int Cleanup(
		[Argument] string path = ".",
		List<string>? sarifLogs = null,
		List<FileInfo>? files = null,
		[Existing] FileInfo? msbuildListFile = null,
		bool check = false,
		bool forward = false,
		bool noWhitespace = false
	) =>
		CleanupRun.Execute(
			_fileSystem,
			path,
			write: !check,
			logs: sarifLogs?.ToArray(),
			explicitFiles: ResolveExplicitFiles(files, msbuildListFile),
			forward: forward,
			separateWhitespace: noWhitespace
		);

	/// <summary>Show which code style rules Curb fixes, and which it does not.</summary>
	/// <param name="cleanupIds">Print only the ids <c>curb cleanup</c> fixes, space separated, for scripting.</param>
	public static int Rules(bool cleanupIds = false)
	{
		if (cleanupIds)
		{
			// Machine-readable, so the build scripts do not carry a second copy of the list that can
			// drift from the catalog.
			Console.WriteLine(string.Join(' ', RuleCatalog.All.Where(entry => entry.Owner == RuleOwner.Cleanup).Select(entry => entry.Id)));

			return 0;
		}

		// Driven by the catalog rather than a hand-written list, for the same reason print-config is:
		// a rule Curb stops fixing, or starts fixing, should change this output without anyone
		// remembering to edit it.
		var groups = new (RuleOwner Owner, string Heading)[]
		{
			(RuleOwner.Cleanup, "fixed by `curb cleanup`, from a diagnostic your build reported"),
			(RuleOwner.Formatting, "already satisfied by `curb format`, before the compiler looks"),
			(RuleOwner.Never, "never fixed by Curb — `--forward` still hands on the ones another tool may do"),
			(RuleOwner.DotnetFormatStyle, "not Curb's — use `dotnet format style`"),
		};

		foreach (var (owner, heading) in groups)
		{
			var entries = RuleCatalog.All.Where(entry => entry.Owner == owner).ToArray();
			Console.WriteLine($"# {entries.Length} rule(s) {heading}");

			foreach (var entry in entries)
			{
				Console.WriteLine($"  {entry.Id}  {entry.Title}");
				if (entry.Refusal is { } refusal)
				{
					// The scope is the part that decides what --forward does with it, so it is said out
					// loud rather than left for someone to infer from the wording.
					var scope = entry.Scope == RefusalScope.AnyTool ? "no tool, unattended" : "not Curb";
					Console.WriteLine($"            [{scope}] {refusal}");
				}
			}

			Console.WriteLine();
		}

		return 0;
	}

	/// <summary>Show which .editorconfig keys Curb implements.</summary>
	/// <param name="listKeys">Print only the implemented keys, space separated, for scripting.</param>
	public static int Options(bool listKeys = false)
	{
		// Driven by the catalog rather than a hand-written list, for the same reason `rules --cleanup-ids`
		// is: a key that starts or stops being implemented should change this output without anyone
		// remembering to edit a second copy of the list — the build's per-option conformance coverage
		// check reads it this way rather than carrying its own.
		var keys = OptionCatalog.ImplementedKeys.Order(StringComparer.Ordinal).ToArray();

		if (listKeys)
		{
			Console.WriteLine(string.Join(' ', keys));
			return 0;
		}

		Console.WriteLine($"# {keys.Length} key(s) implemented");
		foreach (var key in keys)
			Console.WriteLine($"  {key}");

		return 0;
	}

	/// <summary>Dump the document IR for a file.</summary>
	/// <param name="path">The C# file to dump.</param>
	public int DocTree([Argument][Existing][FileExtensions(Extensions = CSharpLanguage.ExtensionList)] FileInfo path)
	{
		var full = _fileSystem.Path.GetFullPath(path.FullName);
		var options = EditorConfigOptionsBinder.Bind(new CurbEditorConfig(_fileSystem).For(full));
		using var formatter = new CSharpFormatter();
		Console.WriteLine(formatter.DumpDocumentTree(_fileSystem.File.ReadAllText(full), options));
		return 0;
	}

	/// <summary>Show the resolved options and any diagnostics for a file.</summary>
	/// <param name="path">The C# file to resolve options for.</param>
	public int PrintConfig([Argument][Existing][FileExtensions(Extensions = CSharpLanguage.ExtensionList)] FileInfo path)
	{
		var full = _fileSystem.Path.GetFullPath(path.FullName);
		var config = new CurbEditorConfig(_fileSystem).For(full);

		var diagnostics = new List<CurbDiagnostic>();
		var options = EditorConfigOptionsBinder.Bind(config, diagnostics);

		// Driven by the catalog rather than a hand-written list, so the command reports every
		// option Curb implements and cannot quietly fall behind as more are onboarded.
		var keys = OptionCatalog.ImplementedKeys.Order(StringComparer.Ordinal).ToArray();
		var width = keys.Max(key => key.Length);

		Console.WriteLine($"# {full}");
		Console.WriteLine();
		var implementedFormatting = OptionCatalog.FormattingKeys.Count(OptionCatalog.IsImplemented);
		Console.WriteLine(
			$"# resolved — {implementedFormatting} of {OptionCatalog.FormattingKeys.Count} IDE0055 options " +
				$"implemented, plus the {OptionCatalog.CoreKeys.Count} core keys"
		);
		Console.WriteLine();

		// Capped, so one long list value does not push every comment off to the right.
		var valueWidth = Math.Min(22, keys.Max(key => (OptionValues.Of(options, key) ?? "").Length));
		foreach (var key in keys)
		{
			var value = OptionValues.Of(options, key) ?? "";
			// A value someone actually set is the one worth looking at, so mark the rest.
			var origin = config.Properties.ContainsKey(key) ? "" : "  # default";
			Console.WriteLine($"{key.PadRight(width)} = {value.PadRight(origin.Length > 0 ? valueWidth : 0)}{origin}");
		}

		var unimplemented = OptionCatalog.FormattingKeys.Where(key => !OptionCatalog.IsImplemented(key)).Order(StringComparer.Ordinal).ToArray();

		if (unimplemented.Length > 0)
		{
			Console.WriteLine();
			Console.WriteLine($"# {unimplemented.Length} known option(s) not implemented yet");
			foreach (var key in unimplemented)
			{
				Console.WriteLine($"# {key}");
			}
		}

		if (diagnostics.Count > 0)
		{
			Console.WriteLine();
			Console.WriteLine($"# {diagnostics.Count} diagnostic(s)");
			foreach (var diagnostic in diagnostics.OrderBy(d => d.Id, StringComparer.Ordinal))
			{
				Console.WriteLine(diagnostic.ToString());
			}
		}

		return 0;
	}

	/// <summary>
	/// Cancelled by the first Ctrl+C, which stops Fantomas and lets the run report and exit rather than leave a
	/// daemon behind; a second one ends the process as usual.
	/// </summary>
	private static CancellationToken Interrupted()
	{
		var source = new CancellationTokenSource();
		Console.CancelKeyPress += (_, args) =>
		{
			if (source.IsCancellationRequested)
				return;
			args.Cancel = true;
			source.Cancel();
		};
		return source.Token;
	}

	/// <summary>
	/// The one language asked for; else C# alone when the MSBuild integration is calling, which must never
	/// format the project files a build is reading; every language otherwise. Null, after saying why, for a
	/// language Curb does not know, or a <paramref name="langVersion"/> that is not a C# version.
	/// </summary>
	private LanguageRegistry? LanguagesFor(FileInfo? msbuildListFile, string? language, List<string>? langVersion)
	{
		if (!CSharpLanguage.TryResolveLanguageVersion(langVersion, out var version))
			return null;

		var csharp = CSharpLanguage.For(version);

		switch (language?.ToLowerInvariant())
		{
			case null:
				return msbuildListFile is null ? LanguageRegistry.Default(_fileSystem, csharp: csharp) : LanguageRegistry.CSharpOnlyFor(csharp);
			case "csharp":
				return LanguageRegistry.CSharpOnlyFor(csharp);
			case "xml":
				return new LanguageRegistry(Languages.Xml.XmlLanguage.Instance);
			case "fsharp":
				return LanguageRegistry.FSharpOnly(_fileSystem);
			case "razor":
				return LanguageRegistry.RazorOnly;
			default:
				Console.Error.WriteLine($"--language: '{language}' is not one of csharp, xml, fsharp, razor");
				return null;
		}
	}

	/// <summary>
	/// Reads the positional paths. None means the current directory, one is a file or a directory as
	/// before, and several must all be files, which join <c>--files</c> as an explicit list. A directory
	/// among several is refused: a run walks one directory, and silently formatting only some of what was
	/// named is what this guards against.
	/// </summary>
	private bool TryResolveTargets(string[] paths, List<FileInfo>? files, FileInfo? msbuildListFile, out string target, out string[]? explicitFiles)
	{
		var error = ResolveTargets(_fileSystem, paths, ResolveExplicitFiles(files, msbuildListFile), out target, out explicitFiles);
		if (error is not null)
			Console.Error.WriteLine(error);
		return error is null;
	}

	/// <summary>The pure half of <see cref="TryResolveTargets"/>: the error to print, or null.</summary>
	internal static string? ResolveTargets(IFileSystem fileSystem, string[] paths, string[]? explicitFiles, out string target, out string[]? files)
	{
		target = paths.Length == 1 ? paths[0] : ".";
		files = explicitFiles;
		if (paths.Length < 2)
			return null;

		var directory = paths.FirstOrDefault(fileSystem.Directory.Exists);
		if (directory is not null)
			return $"'{directory}' is a directory. Several paths must all be files: pass one directory on its own, or name files with --files.";

		files = [.. explicitFiles ?? [], .. paths.Select(fileSystem.Path.GetFullPath)];
		return null;
	}

	/// <summary>
	/// Merges <c>--files</c> with the contents of <c>--msbuild-list-file</c> (one path per line, blank
	/// lines dropped) into the array <see cref="FormattingRun"/> and <see cref="CleanupRun"/> expect.
	/// <see langword="null"/> when neither was given, which both runs read as "walk the target instead".
	/// </summary>
	private string[]? ResolveExplicitFiles(List<FileInfo>? files, FileInfo? msbuildListFile)
	{
		if (files is null && msbuildListFile is null)
			return null;

		var fromListFile = msbuildListFile is null
			? []
			: _fileSystem
				.File
				.ReadAllLines(msbuildListFile.FullName)
				.Select(line => line.Trim())
				.Where(line => line.Length > 0)
				.Select(_fileSystem.Path.GetFullPath);

		return [.. files?.Select(f => f.FullName) ?? [], .. fromListFile];
	}
}
