using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Curb.Printing.CSharp;

/// <summary>
/// The regions a file has asked Curb to leave alone with
/// <c>#pragma warning disable format</c> or <c>#pragma warning disable IDE0055</c>.
/// </summary>
/// <remarks>
/// <para>
/// This is the region-level opt-out, and it is .NET's own rather than one Curb invented. Roslyn
/// honours the pragma in Format Document — issue 38587, closed as fixed — so a hand-aligned table
/// or a generated block wrapped in it stays as written. There is no ignore comment to learn.
/// </para>
/// <para>
/// <c>format</c> is the id Roslyn's formatter itself looks for, and <c>IDE0055</c> is the rule that
/// reports its findings. <c>dotnet format whitespace</c> and the analyzer leave a region alone under
/// either spelling, so both count here.
/// </para>
/// <para>
/// A bare <c>#pragma warning disable</c> with no rule ids disables everything, IDE0055 included, so
/// it counts too.
/// </para>
/// <para>
/// A region can start or end in the middle of a statement or member. Printing works on whole
/// statements and members, so such a region is widened to the outermost one it cuts through: the
/// suppressed tokens come out as written, and no unit is left half formatted.
/// </para>
/// </remarks>
internal static class FormattingSuppression
{
	/// <summary>The rule that names formatting.</summary>
	private const string FormattingRule = "IDE0055";

	/// <summary>The id Roslyn's formatter reads to switch itself off for a region.</summary>
	private const string FormattingControl = "format";

	/// <summary>
	/// Finds the suppressed spans in a file, or null when there are none.
	/// </summary>
	/// <remarks>
	/// Uses a two-phase approach to avoid walking the full directive chain. Phase one is a plain text
	/// scan that collects the source offsets of every <c>#pragma warning</c> occurrence — files with
	/// none pay only this scan. Phase two calls <c>root.FindTrivia(offset)</c> for each collected
	/// offset; <c>FindTrivia</c> is O(depth), not O(all directives), so it reaches each pragma
	/// directly without visiting unrelated <c>#if</c>, <c>#region</c>, or <c>#nullable</c> nodes.
	/// A false-positive offset (e.g. the text inside a string literal) is harmlessly rejected by the
	/// <c>is not PragmaWarningDirectiveTriviaSyntax</c> guard.
	/// </remarks>
	public static List<TextSpan>? Scan(SyntaxNode root, ReadOnlySpan<char> source)
	{
		// Fast text scan: collect offsets of all #pragma warning occurrences.
		// Files with none pay only this scan.
		var offsets = CollectPragmaOffsets(source);
		if (offsets is null)
			return null;
		if (!root.ContainsDirectives)
			return null;

		List<TextSpan>? spans = null;
		SyntaxTrivia? opened = null;

		foreach (var offset in offsets)
		{
			// FindTrivia is O(depth) — walks only the tree path to this offset, not all directives.
			var trivia = root.FindTrivia(offset);
			if (trivia.GetStructure() is not PragmaWarningDirectiveTriviaSyntax pragma)
				continue;
			if (!MentionsFormatting(pragma))
				continue;

			if (pragma.DisableOrRestoreKeyword.IsKind(SyntaxKind.DisableKeyword))
			{
				// Nested disables are not a thing; the first one opens the region.
				opened ??= trivia;
			}
			else if (opened is { } start)
			{
				var region = TextSpan.FromBounds(start.FullSpan.Start, pragma.FullSpan.End);
				(spans ??= []).Add(Widen(Widen(region, region, start), region, trivia));
				opened = null;
			}
		}

		// A disable never restored runs to the end of the file, which is what the compiler does too.
		if (opened is { } unrestored)
		{
			var region = TextSpan.FromBounds(unrestored.FullSpan.Start, root.FullSpan.End);
			(spans ??= []).Add(Widen(region, region, unrestored));
		}

		return spans;
	}

	private static List<int>? CollectPragmaOffsets(ReadOnlySpan<char> source)
	{
		const string needle = "#pragma warning";
		List<int>? offsets = null;
		var remaining = source;
		var baseOffset = 0;
		while (true)
		{
			var idx = remaining.IndexOf(needle, StringComparison.Ordinal);
			if (idx < 0)
				break;
			(offsets ??= []).Add(baseOffset + idx);
			var advance = idx + needle.Length;
			remaining = remaining[advance..];
			baseOffset += advance;
		}
		return offsets;
	}

	/// <summary>
	/// Extends a span over the outermost statement or member that a region cuts through at one of
	/// its two pragmas.
	/// </summary>
	/// <remarks>
	/// A directive is leading trivia of the token after it, so the pragma sits between that token and
	/// the one before it. Every statement or member that holds both straddles the pragma. One of
	/// those is cut when it also has a token of its own inside the region, as opposed to tokens that
	/// belong to a nested statement or member. A class around a suppressed member straddles both
	/// pragmas and is not cut: none of its own tokens are in the region.
	/// </remarks>
	private static TextSpan Widen(TextSpan span, TextSpan region, SyntaxTrivia pragma)
	{
		var next = pragma.Token;
		var previous = next.GetPreviousToken();
		if (previous.RawKind == 0 || next.RawKind == 0)
			return span;

		for (var node = next.Parent; node is not null; node = node.Parent)
		{
			if (!IsUnit(node) || !node.Span.Contains(previous.Span))
				continue;
			if (HasOwnTokenIn(node, region))
				span = TextSpan.FromBounds(Math.Min(span.Start, node.SpanStart), Math.Max(span.End, node.Span.End));
		}

		return span;
	}

	private static bool IsUnit(SyntaxNode node) => node is MemberDeclarationSyntax or StatementSyntax;

	private static bool HasOwnTokenIn(SyntaxNode unit, TextSpan region)
	{
		foreach (var token in unit.DescendantTokens(region, node => node == unit || !IsUnit(node)))
		{
			if (token.Span.Length > 0 && region.Contains(token.Span))
				return true;
		}

		return false;
	}

	/// <summary>True when the tokens of a node sit wholly inside a suppressed region.</summary>
	/// <remarks>
	/// Takes the node's span without its trivia. The leading trivia of a suppressed node starts before
	/// the pragma whenever a blank line or a comment precedes it, and is printed as usual either way.
	/// </remarks>
	public static bool Covers(List<TextSpan> spans, TextSpan node)
	{
		foreach (var span in spans)
		{
			if (span.Contains(node))
				return true;
		}

		return false;
	}

	/// <summary>
	/// True when a piece of leading trivia is one the file asked Curb to leave as written: it sits
	/// wholly inside a suppressed region and is not one of the pragmas that bound it.
	/// </summary>
	/// <remarks>
	/// Roslyn's formatter skips the whitespace between two tokens when that gap is inside a disabled
	/// region, so a comment, a blank line or an indent there stays as the author wrote it. The pragma
	/// lines themselves still go through the directive path, which keeps them at column 0.
	/// </remarks>
	public static bool IsSuppressedTrivia(List<TextSpan> spans, SyntaxTrivia trivia)
	{
		if (!Covers(spans, trivia.FullSpan))
			return false;

		return !trivia.IsDirective || trivia.GetStructure() is not PragmaWarningDirectiveTriviaSyntax pragma || !MentionsFormatting(pragma);
	}

	private static bool MentionsFormatting(PragmaWarningDirectiveTriviaSyntax pragma)
	{
		// No ids at all means every rule, so formatting with it.
		if (pragma.ErrorCodes.Count == 0)
			return true;

		foreach (var code in pragma.ErrorCodes)
		{
			if (code is not IdentifierNameSyntax identifier)
				continue;

			var id = identifier.Identifier.ValueText;
			if (id.Equals(FormattingRule, StringComparison.OrdinalIgnoreCase) || id.Equals(FormattingControl, StringComparison.Ordinal))
				return true;
		}

		return false;
	}
}
