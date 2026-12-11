using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Nullean.Curb.Options;

namespace Nullean.Curb.Printing.CSharp;

/// <summary>
/// Reorders a file's <c>using</c> directives.
/// </summary>
/// <remarks>
/// <para>
/// The only transform in the printer: everything else Curb does is layout, and this moves tokens.
/// Order has no effect on C# semantics — aliases, static usings and extension-method lookup are all
/// order-independent — so the risk is not correctness of the program but of the edit.
/// </para>
/// <para>
/// It therefore refuses far more than it accepts. One preprocessor directive anywhere in the file
/// and it does nothing at all, which is what dotnet format does too: a <c>#if</c> around one
/// directive makes the whole list unorderable, not just that entry.
/// </para>
/// </remarks>
/// <summary>A run of a container's using directives, or all of them.</summary>
/// <remarks>
/// A struct over the syntax list rather than a copy, so the common case — every directive of one container —
/// costs nothing. A run is needed only when <c>csharp_using_directive_placement</c> moves the non-global
/// directives inside the namespace and leaves the global ones, which cannot move, where they are.
/// </remarks>
/// <param name="list">The container's directives.</param>
/// <param name="start">The first directive in the run.</param>
/// <param name="count">How many directives the run holds.</param>
internal readonly struct UsingRange(SyntaxList<UsingDirectiveSyntax> list, int start, int count)
{
	/// <summary>How many directives the run holds.</summary>
	public int Count => count;

	/// <summary>The run's <paramref name="index"/>th directive.</summary>
	public UsingDirectiveSyntax this[int index] => list[start + index];

	/// <summary>
	/// How many of the first directive's leading trivia entries were already printed elsewhere: the file
	/// banner, kept at the top of the file when the run moved into the namespace. Zero otherwise.
	/// </summary>
	public int HoistedBanner { get; init; }

	/// <summary>Every directive of a container.</summary>
	public static implicit operator UsingRange(SyntaxList<UsingDirectiveSyntax> list) => new(list, 0, list.Count);
}

internal static class UsingOrganiser
{
	/// <summary>
	/// Returns the directives in the order they should be printed, or null to print them as written.
	/// </summary>
	/// <remarks>
	/// Null rather than a copy of the input, so the caller can take the allocation-free path — which
	/// is every file, on every repository that has not opted in.
	/// </remarks>
	public static UsingDirectiveSyntax[]? Order(SyntaxNode container, UsingRange usings, in FormatOptions options)
	{
		if (options.SortUsings == UsingOrder.AsWritten || usings.Count < 2)
			return null;

		// Any preprocessor directive anywhere and the file is left alone, which is what dotnet
		// format does. Checking the directives themselves is not enough: a using inside an inactive
		// `#if` is parsed as disabled text rather than as a directive node, so it is invisible here
		// while still being a using that must not be sorted past. A #region around part of the
		// block is the same hazard. The whole-file test is the only one that catches both.
		if (container.ContainsDirectives)
			return null;

		// A banner with a comment after it would have to be split from the directive's own trivia to
		// pin one half and move the other. Rather than cut trivia in two, leave the file alone.
		if (HasContentAfterBanner(usings[0]))
			return null;

		var ordered = new UsingDirectiveSyntax[usings.Count];
		for (var i = 0; i < ordered.Length; i++)
			ordered[i] = usings[i];

		var systemFirst = options.SortUsings == UsingOrder.SystemFirst;
		Array.Sort(ordered, (left, right) => Compare(left, right, systemFirst));

		// A list already in order is not a reorder. Saying so matters: the caller treats any reorder
		// as needing the re-parse verification, and on a repository whose usings are already sorted
		// — which is every repository that has this option set — that would be a second parse of
		// almost every file to confirm nothing moved.
		if (options.SeparateImportDirectiveGroups)
			return ordered;

		for (var i = 0; i < ordered.Length; i++)
		{
			if (ordered[i] != usings[i])
				return ordered;
		}

		return null;
	}

	/// <summary>
	/// True when sorting is configured and structurally eligible for this compilation unit's using
	/// block, regardless of whether the directives happen to already be in order.
	/// </summary>
	/// <remarks>
	/// Unlike <see cref="Order"/>, this does not shortcut when sorting would not visibly move
	/// anything — a caller deciding whether a leading comment counts as the sort's "banner" (and so
	/// is off limits to rewrite some other way) needs an answer that holds before and after sorting
	/// normalises the block. Answering with <see cref="Order"/> directly would say "eligible" while
	/// the block is out of order and "not eligible" once a first run has sorted it, so whatever the
	/// caller declined to touch on the first run it would happily touch on the second — a formatter
	/// that is not idempotent on its own output.
	/// </remarks>
	public static bool IsEligible(SyntaxNode container, UsingRange usings, in FormatOptions options) =>
		options.SortUsings != UsingOrder.AsWritten && usings.Count >= 2 && !container.ContainsDirectives && !HasContentAfterBanner(usings[0]);

	/// <summary>How many of a container's directives lead it as <c>global using</c>s.</summary>
	public static int GlobalCount(SyntaxList<UsingDirectiveSyntax> usings)
	{
		var count = 0;
		while (count < usings.Count && usings[count].GlobalKeyword.RawKind != 0)
			count++;
		return count;
	}

	/// <summary>True when a blank line belongs between these two directives.</summary>
	/// <remarks>
	/// A group is a run sharing a first namespace segment, which is only meaningful once the list is
	/// sorted — hence <c>dotnet_separate_import_directive_groups</c> implying a sort.
	/// </remarks>
	public static bool StartsNewGroup(UsingDirectiveSyntax previous, UsingDirectiveSyntax next)
	{
		// Plain, `using static` and alias directives are three groups, whatever their namespaces. Only
		// plain directives split further, by first segment: dotnet format leaves `using static X.A;` and
		// `using static Y.B;` together, and an alias after its target's namespace still gets its own
		// group (nullean/curb#395). Measured against `dotnet format whitespace`, not read from Roslyn.
		var rank = Rank(next);
		if (Rank(previous) != rank)
			return true;

		return rank == 0 && !FirstSegment(previous).Equals(FirstSegment(next), StringComparison.Ordinal);
	}

	/// <summary>
	/// Splits a file banner off the first directive's leading trivia.
	/// </summary>
	/// <remarks>
	/// <para>
	/// A licence header sits in the leading trivia of whatever comes first, so sorting would carry
	/// it away with that directive. Everything up to and including the last blank line is treated as
	/// belonging to the file rather than to the directive, and stays where it is.
	/// </para>
	/// <para>
	/// This is a deliberate divergence. dotnet format pins the whole of the first directive's
	/// leading trivia, blank line or not, so a comment written immediately above the first using is
	/// left behind when that using moves and silently reads as a comment on whatever sorts to the
	/// top instead. Requiring the blank line keeps a comment with the directive it describes.
	/// </para>
	/// </remarks>
	public static int BannerEnd(UsingDirectiveSyntax first)
	{
		var end = first.FullSpan.Start;
		var blankLines = 0;

		foreach (var trivia in first.GetLeadingTrivia())
		{
			if (trivia.IsKind(SyntaxKind.EndOfLineTrivia))
			{
				blankLines++;
				// Two consecutive line endings with nothing between them close the banner.
				if (blankLines >= 2)
					end = trivia.FullSpan.End;
				continue;
			}

			if (!trivia.IsKind(SyntaxKind.WhitespaceTrivia))
				blankLines = 0;
		}

		return end;
	}

	/// <summary>How many of the first directive's leading trivia entries make up its file banner.</summary>
	/// <remarks>Zero when there is no banner; see <see cref="BannerEnd"/>.</remarks>
	public static int BannerTriviaCount(UsingDirectiveSyntax first)
	{
		var end = BannerEnd(first);
		if (end == first.FullSpan.Start)
			return 0;

		var count = 0;
		foreach (var trivia in first.GetLeadingTrivia())
		{
			if (trivia.FullSpan.End > end)
				break;
			count++;
		}

		return count;
	}

	/// <summary>True when the first directive carries a comment of its own as well as a file banner.</summary>
	private static bool HasContentAfterBanner(UsingDirectiveSyntax first)
	{
		var bannerEnd = BannerEnd(first);
		if (bannerEnd == first.FullSpan.Start)
			return false;

		foreach (var trivia in first.GetLeadingTrivia())
		{
			if (trivia.FullSpan.Start < bannerEnd)
				continue;
			if (!trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia))
				return true;
		}

		return false;
	}

	private static int Compare(UsingDirectiveSyntax left, UsingDirectiveSyntax right, bool systemFirst)
	{
		// Global usings ahead of everything else, as dotnet format sorts them. It is not taste: one after
		// a directive that is not global does not compile (CS8915), and sorting `using System;` above
		// `global using static ...` used to write exactly that.
		var global = (right.GlobalKeyword.RawKind != 0 ? 1 : 0).CompareTo(left.GlobalKeyword.RawKind != 0 ? 1 : 0);
		if (global != 0)
			return global;

		// Aliases and `using static` sort after plain directives, matching what the IDE produces.
		var rank = Rank(left).CompareTo(Rank(right));
		if (rank != 0)
			return rank;

		if (systemFirst)
		{
			var system = (IsSystem(right) ? 1 : 0).CompareTo(IsSystem(left) ? 1 : 0);
			if (system != 0)
				return system;
		}

		// Case-insensitive, with ordinal only to break a tie. Plain ordinal sorts every upper-case
		// letter before every lower-case one, which puts `Microsoft.CodeAnalysis.CSharp.CodeStyle`
		// ahead of `Microsoft.CodeAnalysis.CodeStyle` — 'S' below 'o'. Verified against the tool
		// rather than against Roslyn's source: `dotnet format` on a project with
		// dotnet_sort_system_directives_first produces the case-insensitive order.
		//
		// It is the largest single source of churn Curb had on the roslyn repository, whose 17,000
		// files are sorted the other way by Roslyn's own tooling.
		//
		// The fold has to be lower-case, not `StringComparison.OrdinalIgnoreCase` — that folds to
		// upper case internally, which leaves '_' (0x5F) above every letter and sorts
		// `Foo._Partials` after `Foo.Infrastructure`. dotnet format puts it before, matching what
		// lower-casing first gets: '_' (0x5F) sits below 'i' (0x69).
		var name = string.CompareOrdinal(Name(left).ToLowerInvariant(), Name(right).ToLowerInvariant());
		return name != 0 ? name : string.CompareOrdinal(Name(left), Name(right));
	}

	private static int Rank(UsingDirectiveSyntax directive)
	{
		if (directive.Alias is not null)
			return 2;
		return directive.StaticKeyword.RawKind != 0 ? 1 : 0;
	}

	private static bool IsSystem(UsingDirectiveSyntax directive)
	{
		var name = Name(directive);
		return name.Equals("System", StringComparison.Ordinal) || name.StartsWith("System.", StringComparison.Ordinal);
	}

	/// <remarks>
	/// Allocates, which the hot-path rules forbid — but this runs only for a file whose
	/// <c>.editorconfig</c> asked for sorting, and only over its using block.
	/// </remarks>
	private static string Name(UsingDirectiveSyntax directive) => directive.NamespaceOrType?.ToString() ?? string.Empty;

	private static ReadOnlySpan<char> FirstSegment(UsingDirectiveSyntax directive)
	{
		var name = Name(directive).AsSpan();
		var dot = name.IndexOf('.');
		return dot < 0 ? name : name[..dot];
	}
}
