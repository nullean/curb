using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Nullean.Curb.Documents;

namespace Nullean.Curb.Printing.CSharp;

/// <summary>
/// Emits a token together with the trivia attached to it.
/// </summary>
/// <remarks>
/// <para>
/// All trivia handling lives here rather than being sprinkled through the node printers. That is the
/// single most important structural decision in a formatter: comments, blank lines and preprocessor
/// directives attach to tokens, and every formatter that handles them ad hoc in node printers ends
/// up losing or duplicating them somewhere.
/// </para>
/// <para>
/// Whitespace trivia is dropped, because layout is the printer's job. Everything else is preserved:
/// comments keep their text, disabled <c>#if</c> branches pass through untouched, and directives are
/// emitted but excluded from width measurement so they cannot push real code into wrapping.
/// </para>
/// </remarks>
internal static class TokenPrinter
{
	public static void Print(SyntaxToken token, PrintContext context)
	{
		PrintLeadingTrivia(token, context);

		var span = token.Span;
		if (span.Length > 0)
			context.Arena.SourceText(span.Start, span.Length);

		PrintTrailingTrivia(token, context);
		context.PrintedTokens++;
		context.PreviousToken = token;
	}

	/// <summary>Emits a token and its trailing trivia, but not its leading trivia.</summary>
	/// <remarks>
	/// For callers that need the leading trivia printed at a different indent than the token, which
	/// is the case for a comment sitting just above a closing brace: the comment belongs with the
	/// block's contents, the brace does not.
	/// </remarks>
	public static void PrintWithoutLeadingTrivia(SyntaxToken token, PrintContext context)
	{
		var span = token.Span;
		if (span.Length > 0)
			context.Arena.SourceText(span.Start, span.Length);

		PrintTrailingTrivia(token, context);
		context.PrintedTokens++;
		context.PreviousToken = token;
	}

	/// <summary>True when a token carries a comment or directive ahead of it.</summary>
	public static bool HasLeadingContent(SyntaxToken token)
	{
		foreach (var trivia in token.LeadingTrivia)
		{
			if (trivia.Kind() is not (SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia))
				return true;
		}
		return false;
	}

	/// <summary>True when a token carries a comment or directive on either side of it.</summary>
	/// <remarks>
	/// Asked of a trailing comma the printer is considering dropping. Dropping the token drops its
	/// trivia with it, and a comma either side of a comment is not worth losing the comment for, so
	/// such a separator is printed exactly as written instead.
	/// </remarks>
	public static bool HasAnyContent(SyntaxToken token)
	{
		if (HasLeadingContent(token))
			return true;

		foreach (var trivia in token.TrailingTrivia)
		{
			if (trivia.Kind() is not (SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia))
				return true;
		}
		return false;
	}

	/// <summary>Emits a token only if it is actually present, for optional syntax like a trailing semicolon.</summary>
	public static void PrintIfPresent(SyntaxToken token, PrintContext context)
	{
		if (token.RawKind != 0)
			Print(token, context);
	}

	/// <param name="token">The token whose leading trivia to emit.</param>
	/// <param name="context">Per-file printing state.</param>
	/// <param name="trailingBreak">
	/// Emit a break after each comment. Every comment is already preceded by a conditional break, so
	/// a run of them stays correct without this; it exists for the caller that supplies its own break
	/// afterwards — a closing brace, whose comment belongs at the inner indent but whose own line
	/// must be at the outer one. Emitting both breaks would insert a blank line, and the next run
	/// would then preserve it and add another.
	/// </param>
	/// <param name="start">The first trivia entry to emit; the ones before it were printed elsewhere.</param>
	/// <param name="end">
	/// One past the last trivia entry to emit. A using block's file banner is printed by itself, ahead
	/// of the directives (<see cref="UsingOrganiser.BannerEnd"/>), and the rest of that trivia later
	/// with its directive; both halves go through this walk, so the banner comes out exactly as it
	/// would have had the block not moved, and a second run that leaves the block where it is agrees.
	/// </param>
	internal static void PrintLeadingTrivia(SyntaxToken token, PrintContext context, bool trailingBreak = true, int start = 0, int end = int.MaxValue)
	{
		var leading = token.LeadingTrivia;
		var count = Math.Min(leading.Count, end);

		// A file-header replacement or blank-line skip pending for exactly this token. See
		// PrintContext.HeaderSkipTokenPosition for why this cannot be a simple "skip the next call".
		var skip = start;
		if (context.HeaderSkipCount > 0 && token.SpanStart == context.HeaderSkipTokenPosition)
		{
			skip = Math.Max(skip, context.HeaderSkipCount);
			context.HeaderSkipCount = 0;
		}

		// A blank line a separator wrote in front of this token parts its comments from a trailing comment
		// above them, whatever the source had.
		var separated = context.BlankLineBeforeTrivia;
		context.BlankLineBeforeTrivia = false;

		if (count <= skip)
			return;

		var arena = context.Arena;

		// The first token of a continuation line in a broken binary chain: its comments sit at its
		// column, where dotnet format puts them, rather than at the ambient indent.
		var aligned = context.TryTakeLeadingTriviaAlignment(token, out var alignRegister, out var alignOffset, out var alignElement, out var alignAsWritten);

		// Where dotnet format measures that continuation line's comments from: the line the statement,
		// member or element holding the token starts on. Found at the first comment, since most tokens
		// have none.
		var shapeBase = default(SyntaxToken);
		var keepsAtBase = false;
		var unshaped = false;
		var shapeBaseFound = false;

		// Blank lines are only preserved *between* things, never introduced at the start of a run,
		// and never more than one however many the source had.
		var pendingNewLines = 0;
		var emittedAnything = false;

		// True while emitting a run of comments that began aligned under a trailing comment.
		var alignedRun = false;

		// True after a /* */ comment that keeps what follows it on its line: the next comment, or the
		// token itself (see GluesToNext).
		var glued = false;

		// True immediately after a documentation comment, false again once anything else follows —
		// used at the final flush below to keep a doc comment glued to whatever it documents. Unlike
		// an ordinary comment, a blank line here reads as the comment having come loose from its
		// target rather than as deliberate spacing, so this is not gated by an option the way the
		// blank_lines_around_* family is; every formatter with an opinion on this agrees.
		var lastWasDocComment = false;

		// How many blank lines a #region/#endregion's "after" gap (csharp_blank_lines_inside_region or
		// _around_region) just forced directly, rather than through pendingNewLines — which only ever
		// produces at most one blank line (see FlushBlankLine), too coarse for an arbitrary forced
		// count. Null once nothing is pending. Read (and cleared) by whatever comes next, rather than
		// cleared eagerly at the top of the loop: two region markers back to back — an inner region
		// opening right inside an outer one, say — would otherwise have the outer's "after" force and
		// the inner's "before" force both fire and stack into two blank lines where jb (and every
		// reasonable reading of the two settings) keeps exactly one; measured directly against jb to
		// confirm before relying on it.
		int? forcedGapPending = null;

		// True when the last thing written is a stretch of trivia inside a suppressed region, which ends
		// where the token begins and must not be followed by a break of ours.
		var endsInSuppressedRun = false;
		var suppressed = context.Suppressed;

		for (var i = skip; i < count; i++)
		{
			var trivia = leading[i];

			// Inside a `#pragma warning disable format` region the gap between two tokens is the author's,
			// as it is to Roslyn's formatter: a comment, a blank line, an indent stays as written. The
			// null check carries every file that has no such pragma.
			if (suppressed is not null && FormattingSuppression.IsSuppressedTrivia(suppressed, trivia))
			{
				var last = i;
				while (last + 1 < count && FormattingSuppression.IsSuppressedTrivia(suppressed, leading[last + 1]))
					last++;

				var runStart = trivia.FullSpan.Start;
				var runEnd = leading[last].FullSpan.End;
				// Nothing breaks the line before the end of the file, so the previous token's own line ending is the run's to supply.
				if (token.IsKind(SyntaxKind.EndOfFileToken))
					arena.LiteralLine(DocFlags.OnlyIfNotAtLineStart);

				// The break in front of the run supplied an indent, and the run brings the one it was written with.
				arena.Trim();
				EmitVerbatimRange(context, runStart, runEnd - runStart);
				pendingNewLines = 0;
				endsInSuppressedRun = true;
				i = last;
				continue;
			}

			endsInSuppressedRun = false;

			switch (trivia.Kind())
			{
				case SyntaxKind.WhitespaceTrivia:
					break;

				case SyntaxKind.EndOfLineTrivia:
					if (forcedGapPending is null)
						pendingNewLines++;
					break;

				case SyntaxKind.SingleLineCommentTrivia:
				case SyntaxKind.MultiLineCommentTrivia:
				case SyntaxKind.SingleLineDocumentationCommentTrivia:
				case SyntaxKind.MultiLineDocumentationCommentTrivia:
					if (glued)
					{
						// On the line of the /* */ comment before it, where the author wrote it.
						EmitLeadingComment(leading, i, count, token, context, trailingBreak, ref pendingNewLines, ref glued);
						emittedAnything = true;
						lastWasDocComment = false;
						break;
					}

					// Roslyn puts everything up to and including the end of a line into the *trailing*
					// trivia of the token before it, so anything reaching leading trivia genuinely
					// starts a fresh line and must be emitted at one. Without this the comment glues
					// onto whatever the enclosing printer emitted last, and the next run then reads it
					// back as trailing trivia — so the output never settles.
					// Captured before the flush, which zeroes it — the old check read it afterwards
					// and so was always true.
					var priorNewLines = pendingNewLines;

					// Without trailing breaks the comment before this one has not ended its line, so the blank
					// line between them came out as that line's ending and was lost: a closing brace dropped
					// every blank line between the comments above it. Ending it here leaves the state a
					// trailing break would have.
					if (!trailingBreak && emittedAnything)
						arena.HardLine(DocFlags.OnlyIfNotAtLineStart);

					bool blankLineBefore;
					if (forcedGapPending is int pendingBeforeComment)
					{
						// A region's forced "after" gap already settled the spacing in front of this
						// comment — emitted here directly (FlushBlankLine only ever produces at most
						// one) rather than also run alongside it, which is what stops the two from
						// stacking.
						context.BlankLines(pendingBeforeComment);
						forcedGapPending = null;
						priorNewLines = pendingBeforeComment;
						pendingNewLines = 0;
						blankLineBefore = pendingBeforeComment > 0;
					}
					else
					{
						// csharp_blank_lines_before_single_line_comment is a floor under whatever the
						// author wrote, the same shape as Block's before_block_statements — not an
						// exact force, so it only ever raises pendingNewLines to what FlushBlankLine's
						// own at-most-one check already reads (2 EndOfLineTrivia = one blank line), not
						// past it. `//` specifically, matching the key's own name: a `/* */` or doc
						// comment is not what it is documented to reach.
						//
						// Reads context.PreviousToken rather than emittedAnything, the same fix (and for
						// the same reason) as the region force above: "Call1();\n// a comment" prints
						// Call1() through the statement printer, so this comment is the very first thing
						// in *this* PrintLeadingTrivia call, where emittedAnything starts false
						// regardless of the real content immediately before it.
						var commentHasRealPredecessor = context.PreviousToken.RawKind != 0 && !context.PreviousToken.IsKind(SyntaxKind.OpenBraceToken);
						if (
							trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) &&
							commentHasRealPredecessor && context.Options.BlankLinesBeforeSingleLineComment > 0
						)
						{
							pendingNewLines = Math.Max(pendingNewLines, 2);
							FlushBlankLine(arena, ref pendingNewLines, emittedAnything: true);
							blankLineBefore = true;
						}
						else
						{
							blankLineBefore = pendingNewLines > 1 && emittedAnything;
							FlushBlankLine(arena, ref pendingNewLines, emittedAnything);
						}
					}

					// dotnet format aligns a comment sitting directly under a trailing comment to
					// that comment's column, and normalises every other comment to the statement
					// indent. Curb used to normalise both, which pulled hand-aligned continuations
					// back to the left.
					//
					// The whole run aligns, not only the comment that starts it. Aligning the first
					// and dropping the rest to the statement indent is neither what dotnet format
					// writes nor stable: the ragged result read back differently on the next run.
					//
					// Only a // comment aligns, and only under a trailing //. A block or doc comment, or
					// anything under a trailing /* */, goes to the statement indent as usual. Nor
					// between collection or initializer elements, where dotnet format leaves the
					// comment on the element's line.
					//
					// What counts is the output: a blank line the source had but Curb drops, after an
					// opening brace say, leaves the comment directly under the trailing one.
					//
					// On a continuation line, that indent is the statement's, not the token's column: a comment
					// at the operator's column under `? "a" // because` is out of shape, and dotnet format aligns
					// it under the trailing comment, while one at the statement's column is in shape and stays.
					if (!shapeBaseFound)
					{
						shapeBase = ContinuationShapeBase(token, context, out unshaped);
						keepsAtBase = shapeBase.RawKind != 0 && TriviaIsInShape(token, shapeBase, context);
						shapeBaseFound = true;
					}

					var isLineComment = trivia.IsKind(SyntaxKind.SingleLineCommentTrivia);
					var startsAligned = isLineComment && !emittedAnything && !blankLineBefore && !separated &&
						!(aligned && alignElement) && AlignsUnderTrailingComment(token, trivia, shapeBase, unshaped, context);

					// Between a collection's elements the comment keeps its own column, not the element's.
					var commentOffset = aligned && alignAsWritten ? context.SourceIndent(trivia.SpanStart) : alignOffset;

					if (startsAligned || (alignedRun && isLineComment && priorNewLines <= 1))
					{
						arena.AlignedLine(TrailingCommentAnchor);
						alignedRun = true;
					}
					else if (aligned && alignAsWritten)
					{
						arena.AlignedLine(alignRegister, commentOffset);
						alignedRun = false;
					}
					else if (keepsAtBase)
					{
						// Comments already at the statement's column stay at it, wherever its line was printed.
						var register = context.EnterContinuation();
						arena.ContainingLineAnchor(register, shapeBase.SpanStart);
						arena.AlignedLine(register);
						context.ExitContinuation();
						alignedRun = false;
					}
					else if (aligned)
					{
						arena.AlignedLine(alignRegister, alignOffset);
						alignedRun = false;
					}
					else
					{
						arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
						alignedRun = false;
					}

					if (trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
					{
						pendingNewLines = EmitDocumentationLines(trivia, context, aligned, alignRegister, commentOffset);
						if (trailingBreak)
							arena.HardLine();
					}
					else
						EmitLeadingComment(leading, i, count, token, context, trailingBreak, ref pendingNewLines, ref glued);
					emittedAnything = true;
					lastWasDocComment = trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) || trivia.IsKind(
						SyntaxKind.MultiLineDocumentationCommentTrivia
					);
					break;

				case SyntaxKind.DisabledTextTrivia:
					// Code inside a false #if branch is never reformatted; it is not even parsed.
					if (forcedGapPending is int pendingBeforeDisabled)
					{
						context.BlankLines(pendingBeforeDisabled);
						forcedGapPending = null;
						pendingNewLines = 0;
					}
					else
						FlushBlankLine(arena, ref pendingNewLines, emittedAnything);
					arena.Trim();
					arena.LiteralLine(DocFlags.OnlyIfNotAtLineStart);
					// The line endings the block trims off its end are the gap to whatever follows —
					// a directive inside the same false branch, say. Dropping them lost a blank line
					// in front of it. The first one only ends the block's last line, so it is emitted
					// here; carrying the count lets FlushBlankLine keep one blank line, as it would
					// anywhere.
					pendingNewLines = EmitVerbatimBlock(trivia, context);
					if (pendingNewLines > 0)
						arena.HardLine();
					emittedAnything = true;
					lastWasDocComment = false;
					break;

				default:
					if (!trivia.IsDirective)
						break;

					// #region's own "before" gap is csharp_blank_lines_around_region, #endregion's is
					// csharp_blank_lines_inside_region — forced to an exact count rather than through
					// FlushBlankLine's usual at-most-one, and only when something real precedes it.
					// Deliberately reads context.PreviousToken rather than the local emittedAnything:
					// the content this needs to see is not always inside the same PrintLeadingTrivia
					// call — "First();\n#region Setup" prints First() through the statement printer,
					// then reaches #region as the very first leading trivia of the *next* statement's
					// own call, where emittedAnything starts false regardless. PreviousToken tracks the
					// true last token printed anywhere, which is what actually answers "is this the
					// start of a run". A run still starts fresh right after an opening brace, though —
					// jb does not add a blank line between `{` and a #region immediately inside it —
					// so that one case is excluded even though a real token (the brace) precedes it.
					// Every other directive keeps the ordinary at-most-one treatment.
					//
					// A region inside a false #if branch is still lexed as a directive, but the code
					// around it is disabled text printed verbatim, blank lines and all. Forcing a gap
					// there stacks on the blank lines the verbatim text already carries, so each run
					// adds one more; an inactive region keeps the gaps it was written with.
					var isRegionBoundary = trivia.IsKind(SyntaxKind.RegionDirectiveTrivia) || trivia.IsKind(SyntaxKind.EndRegionDirectiveTrivia);
					var forcesRegionGap = isRegionBoundary && trivia.GetStructure() is DirectiveTriviaSyntax { IsActive: true };
					var before = forcesRegionGap
						? (trivia.IsKind(SyntaxKind.RegionDirectiveTrivia) ? context.Options.BlankLinesAroundRegion : context.Options.BlankLinesInsideRegion)
						: 0;
					// emittedAnything catches what PreviousToken cannot: a comment earlier in this same
					// walk (`// grouped for readability` right above the #region, say) is real content
					// jb still wants a blank line after, but a comment is trivia, not a token, so it
					// never touches PreviousToken at all.
					var hasRealPredecessor = emittedAnything ||
						(context.PreviousToken.RawKind != 0 && !context.PreviousToken.IsKind(SyntaxKind.OpenBraceToken));

					if (forcesRegionGap && hasRealPredecessor)
					{
						arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
						// A gap the previous region marker's "after" force already settled does not
						// also get this marker's "before" force added on top of it — the larger of the
						// two wins, not the sum, matching jb's own behaviour: an empty region still
						// gets exactly one blank line between #region and #endregion (both sides want
						// one, coalescing to one), and two markers back to back — an inner region
						// opening right inside an outer one, say — also settle at one, not two.
						var toEmit = forcedGapPending is int pendingBeforeRegion ? Math.Max(before, pendingBeforeRegion) : before;
						context.BlankLines(toEmit);
						forcedGapPending = null;
					}
					else if (forcedGapPending is int pendingBeforeDirective)
					{
						context.BlankLines(pendingBeforeDirective);
						forcedGapPending = null;
						pendingNewLines = 0;
					}
					else
					{
						// A directive must be the first non-whitespace on its line, so break first
						// unless we are already at a line start. It is emitted but never counted
						// against the width of the code around it.
						FlushBlankLine(arena, ref pendingNewLines, emittedAnything);
					}

					// Regions are indented with the code they wrap; conditional-compilation
					// directives are not, and sit at column 0.
					if (isRegionBoundary)
					{
						arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
					}
					else
					{
						arena.Trim();
						arena.LiteralLine(DocFlags.OnlyIfNotAtLineStart);
					}

					pendingNewLines = EmitTriviaText(trivia, context, DocFlags.IsDirective);
					arena.HardLine();
					emittedAnything = true;
					lastWasDocComment = false;

					// The "after" half of the same exact count — #region's is csharp_blank_lines_
					// inside_region (the gap to its own content), #endregion's is csharp_blank_lines_
					// around_region (the gap to whatever follows the region entirely) — forced directly
					// the same way AfterUsingList forces the gap after a using list. Recorded rather
					// than emitted outright: the next thing along consumes it (and, for another region
					// marker immediately following, only tops it up to the larger of the two — see
					// forcedGapPending above) instead of also adding its own gap on top.
					if (forcesRegionGap)
					{
						forcedGapPending = trivia.IsKind(SyntaxKind.RegionDirectiveTrivia)
							? context.Options.BlankLinesInsideRegion
							: context.Options.BlankLinesAroundRegion;
						pendingNewLines = 0;
					}
					break;
			}
		}

		// Blank lines immediately before the token itself — except right after a documentation
		// comment, which never gets one (see lastWasDocComment above), and except when the caller
		// supplies its own trailing break, which per the trailingBreak parameter's own contract means
		// this call is for a closing brace: a #region's "after" gap forcing a blank line directly in
		// front of the very next `}` regressed RegionTests the same way an unguarded
		// csharp_blank_lines_inside_type did earlier, so the region-specific force is dropped here in
		// favour of the ordinary at-most-one treatment, same as every other blank line just before a
		// closing brace.
		if (endsInSuppressedRun)
			return;

		if (forcedGapPending is int pendingBeforeToken && trailingBreak)
			context.BlankLines(pendingBeforeToken);
		else
		{
			if (lastWasDocComment)
				pendingNewLines = Math.Min(pendingNewLines, 1);
			FlushBlankLine(arena, ref pendingNewLines, emittedAnything);
		}

		// The break after the last comment or directive went to the ambient indent; the aligned line
		// reuses it, and moves the token back to its own column.
		if (aligned && emittedAnything && !glued)
			arena.AlignedLine(alignRegister, alignOffset);
	}

	/// <summary>
	/// Emits a leading comment, then either the break after it or, for a <c>/* */</c> comment the author
	/// wrote code after, the gap to that code.
	/// </summary>
	private static void EmitLeadingComment(
		SyntaxTriviaList leading,
		int index,
		int count,
		SyntaxToken token,
		PrintContext context,
		bool trailingBreak,
		ref int pendingNewLines,
		ref bool glued
	)
	{
		var trivia = leading[index];
		pendingNewLines = EmitTriviaText(trivia, context, CommentFlags(trivia));
		var gap = default(SyntaxTrivia);
		glued = trailingBreak && GluesToNext(leading, index, count, token, context, out gap);
		if (!glued)
		{
			if (trailingBreak)
				context.Arena.HardLine();
			return;
		}

		if (gap.RawKind == 0)
			return;
		if (KeepsSpacing(gap, context))
			context.Arena.SourceText(gap.Span);
		else
			context.Arena.Synthetic(SyntheticText.Space);
	}

	/// <summary>
	/// True when a <c>/* */</c> comment in leading trivia keeps what the author wrote after it on its line:
	/// another comment, or the token, unless the token starts a line of its own.
	/// </summary>
	/// <remarks>
	/// dotnet format leaves <c>Foo(a,\n    /* c */ b)</c> as written, and the gap between the two with it. Ending the
	/// comment's line there moved <c>b</c> onto a line of its own in argument and parameter lists, base lists,
	/// binary expressions and chains, which dotnet format never does. Where a token starts its own line, ahead
	/// of a statement or a member say, dotnet format does break after the comment, and so does Curb (see
	/// <see cref="StartsOwnLine"/>).
	/// </remarks>
	/// <param name="leading">The token's leading trivia.</param>
	/// <param name="index">The comment's position in <paramref name="leading"/>.</param>
	/// <param name="count">One past the last trivia entry this call prints.</param>
	/// <param name="token">The token the trivia leads.</param>
	/// <param name="context">Per-file printing state.</param>
	/// <param name="gap">The whitespace between the comment and what follows, or default when there is none.</param>
	private static bool GluesToNext(SyntaxTriviaList leading, int index, int count, SyntaxToken token, PrintContext context, out SyntaxTrivia gap)
	{
		gap = default;
		var trivia = leading[index];
		if (!trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) && !trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia))
			return false;

		// A comment over several lines keeps its own line: with code after it, dotnet format re-indents its
		// lines, and does not leave Curb's layout of them alone.
		var span = trivia.Span;
		for (var i = span.Start; i < span.End; i++)
		{
			if (context.Text[i] is '\n' or '\r')
				return false;
		}

		var next = index + 1;
		if (next < count && leading[next].IsKind(SyntaxKind.WhitespaceTrivia))
			gap = leading[next++];

		if (next < count)
		{
			var kind = leading[next].Kind();
			return kind is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia or SyntaxKind.MultiLineDocumentationCommentTrivia;
		}

		// Trivia past `count` is printed by another call, so the token is not what follows.
		return count == leading.Count && !StartsOwnLine(token);
	}

	/// <summary>
	/// True for a token dotnet format puts on a line of its own after a comment ahead of it.
	/// </summary>
	/// <remarks>
	/// Roslyn's rules put a line break ahead of these tokens, and when a comment is in the way the break goes
	/// after it: the start of a statement, a member, a using directive or an accessor; an <c>else</c>,
	/// <c>catch</c>, <c>finally</c> or case label; a switch expression arm, a query clause, an object or
	/// <c>with</c> initializer's member, a property pattern's subpattern and an anonymous object's member; what
	/// follows a member's attribute list; and a brace other than an array or collection initializer's. Measured
	/// against dotnet format whitespace, construct by construct. Everywhere else, an argument, an operand or a
	/// chain's <c>.</c> say, the comment and the token stay on one line.
	///
	/// Walks the syntax tree, which allocates, so it is asked only of a token with a block comment directly ahead
	/// of it on its line.
	/// </remarks>
	private static bool StartsOwnLine(SyntaxToken token)
	{
		if (token.IsKind(SyntaxKind.CloseBraceToken))
			return true;
		if (token.IsKind(SyntaxKind.OpenBraceToken))
			return token.Parent is not InitializerExpressionSyntax initializer || initializer.IsKind(
				SyntaxKind.ObjectInitializerExpression
			) || initializer.IsKind(SyntaxKind.WithInitializerExpression);

		var previous = token.GetPreviousToken();
		if (
			previous.IsKind(SyntaxKind.CloseBracketToken) &&
			previous.Parent is AttributeListSyntax { Parent: MemberDeclarationSyntax or AccessorDeclarationSyntax or StatementSyntax }
		)
			return true;

		for (var node = token.Parent; node is not null && node.SpanStart == token.SpanStart; node = node.Parent)
		{
			switch (node)
			{
				case StatementSyntax:
				case MemberDeclarationSyntax:
				case AccessorDeclarationSyntax:
				case UsingDirectiveSyntax:
				case ExternAliasDirectiveSyntax:
				case ElseClauseSyntax:
				case CatchClauseSyntax:
				case FinallyClauseSyntax:
				case SwitchLabelSyntax:
				case SwitchExpressionArmSyntax:
				case QueryClauseSyntax:
				case SelectOrGroupClauseSyntax:
				case QueryContinuationSyntax:
				case AnonymousObjectMemberDeclaratorSyntax:
				case SubpatternSyntax { Parent: PropertyPatternClauseSyntax }:
					return true;
				case ExpressionSyntax { Parent: InitializerExpressionSyntax initializer } when initializer.IsKind(
					SyntaxKind.ObjectInitializerExpression
				) || initializer.IsKind(SyntaxKind.WithInitializerExpression):
					return true;
			}
		}

		return false;
	}

	/// <summary>Register holding the column of the most recent trailing comment.</summary>
	private const int TrailingCommentAnchor = 0;

	/// <summary>
	/// True when nothing but line breaks parts this comment from a trailing <c>//</c> comment before it,
	/// and the comments in front of <paramref name="token"/> are not already where dotnet format wants them.
	/// </summary>
	/// <remarks>
	/// Walking to the previous token allocates, so it is asked only of a token that actually carries
	/// a leading comment — which is uncommon, and never in the middle of an expression.
	/// </remarks>
	private static bool AlignsUnderTrailingComment(SyntaxToken token, SyntaxTrivia comment, SyntaxToken shapeBase, bool unshaped, PrintContext context)
	{
		var previous = context.PreviousToken;
		if (previous.RawKind == 0)
			return false;

		var trailing = previous.TrailingTrivia;
		if (trailing.Count == 0)
			return false;

		var last = trailing[^1];
		if (!last.IsKind(SyntaxKind.SingleLineCommentTrivia))
		{
			// A line ending stays in the trailing trivia after the comment, so look past one.
			if (trailing.Count < 2)
				return false;

			last = trailing[^2];
			if (!last.IsKind(SyntaxKind.SingleLineCommentTrivia))
				return false;
		}

		// A brace Curb is about to synthesise would land between the two comments.
		if (Printers.ClosesSynthesisedBlock(previous, context) || Printers.OpensSynthesisedBlock(previous, token, context))
			return false;

		// Whether a blank line between them survives is the caller's to say.
		foreach (var trivia in token.LeadingTrivia)
		{
			if (trivia == comment)
				break;
			if (!trivia.IsKind(SyntaxKind.WhitespaceTrivia) && !trivia.IsKind(SyntaxKind.EndOfLineTrivia))
				return false;
		}

		return unshaped || !TriviaIsInShape(token, shapeBase, context);
	}

	/// <summary>
	/// The first token of the statement, member, switch arm, initializer or collection element, or lambda that a
	/// continuation line starting with <paramref name="token"/> belongs to, when its line's indent is a
	/// column other than the token's; otherwise <c>default</c>.
	/// </summary>
	/// <remarks>
	/// dotnet format checks the trivia ahead of a token against the indentation of the block it sits in,
	/// which a continuation line is not indented by: the trivia ahead of <c>: "b"</c> in a broken ternary is
	/// in shape at the <c>return</c>'s column, not at the colon's. Asked only once the token is known to
	/// carry a comment.
	///
	/// A lambda is measured from the line it starts on, so <c>M(</c> / <c>b => b</c> / <c>? "a" // one</c>
	/// has its comment in shape at the lambda's line, not at the statement's.
	///
	/// A statement that does not start its line, after an <c>if (…)</c> on it say, is indented a level in
	/// from that line, which no column on it gives. With no width the token's own column stands there, as
	/// it always has. With a width that column is not where the token is printed, so
	/// <paramref name="unshaped"/> says no column is in shape and the comment aligns, which is a fixed
	/// point wherever the statement lands. So is an object initializer's brace the author indented on a
	/// continuation line: dotnet format moves the brace and re-lays its trivia wherever it was.
	/// </remarks>
	private static SyntaxToken ContinuationShapeBase(SyntaxToken token, PrintContext context, out bool unshaped)
	{
		unshaped = false;
		for (var node = token.Parent; node is not null; node = node.Parent)
		{
			// A lambda is measured from the line it starts on, wherever on that line it starts.
			if (node is AnonymousFunctionExpressionSyntax)
			{
				var lambdaLine = LineIndentColumn(node.SpanStart, context);
				return lambdaLine == ColumnOf(token, context) ? default : node.GetFirstToken();
			}

			// dotnet format indents a constraint clause and lines a query's clauses up itself, so the
			// trivia in front of one is measured from the clause.
			var measuredFrom = node is StatementSyntax and not BlockSyntax || node is MemberDeclarationSyntax || node is AccessorDeclarationSyntax || node is
				SwitchExpressionArmSyntax || node is TypeParameterConstraintClauseSyntax ||
				node is QueryClauseSyntax or SelectOrGroupClauseSyntax or QueryContinuationSyntax ||
				node.Parent is InitializerExpressionSyntax or CollectionExpressionSyntax;
			if (!measuredFrom)
				continue;

			var first = node.GetFirstToken();
			if (first == token)
				return default;

			var column = ColumnOf(first, context);
			if (column != LineIndentColumn(first.SpanStart, context))
			{
				unshaped = !context.Options.KeepExistingLinebreaks;
				return default;
			}

			if (column == ColumnOf(token, context))
				return default;

			// No column is in shape ahead of an initializer brace dotnet format moves.
			if (
				token.IsKind(SyntaxKind.OpenBraceToken) &&
				(token.Parent.IsKind(SyntaxKind.ObjectInitializerExpression) || token.Parent.IsKind(
					SyntaxKind.WithInitializerExpression
				) || token.Parent.IsKind(SyntaxKind.AnonymousObjectCreationExpression))
			)
			{
				unshaped = true;
				return default;
			}

			return first;
		}

		return default;
	}

	/// <summary>The source column <paramref name="token"/> starts at, in characters from its line's start.</summary>
	private static int ColumnOf(SyntaxToken token, PrintContext context) => token.SpanStart - context.Text.Lines.GetLineFromPosition(token.SpanStart).Start;

	/// <summary>The column, in characters, of the first non-whitespace character on the source line holding <paramref name="position"/>.</summary>
	private static int LineIndentColumn(int position, PrintContext context)
	{
		var text = context.Text;
		var line = text.Lines.GetLineFromPosition(position);
		var i = line.Start;
		while (i < line.End && text[i] is ' ' or '\t')
			i++;

		return i - line.Start;
	}

	/// <summary>
	/// True when dotnet format would leave the trivia in front of <paramref name="token"/> alone, so a
	/// comment at the token's column stays there instead of aligning under the trailing comment.
	/// </summary>
	/// <remarks>
	/// Roslyn's quick check (<c>CodeShapeAnalyzer</c>) gives up on any line indented with a tab and
	/// re-lays the whole trivia, so tab-indented trivia is never in shape: neither tabs in the source,
	/// nor tabs in Curb's own output under <c>indent_style = tab</c>. Leaving the comment at the
	/// token's column there was not a fixed point; dotnet format moved it under the trailing comment.
	///
	/// Aligning is a fixed point at any indent, so <c>indent_style = tab</c> aligns even at a column
	/// shallow enough to need no tab, where dotnet format would have accepted either.
	///
	/// Between the elements of a collection, dotnet format leaves the trivia as written whatever it is
	/// indented with, so there a comment at the token's column stays there under tabs too.
	///
	/// On a continuation line the column that is in shape is <paramref name="shapeBase"/>'s, not the
	/// token's, and a comment found there is printed at whatever column that line ends up at.
	/// </remarks>
	/// <param name="token">The token whose leading trivia is asked about.</param>
	/// <param name="shapeBase">What <see cref="ContinuationShapeBase"/> found for the token.</param>
	/// <param name="context">Per-file printing state.</param>
	private static bool TriviaIsInShape(SyntaxToken token, SyntaxToken shapeBase, PrintContext context) =>
		CommentsSitAtTokenColumn(token, shapeBase, context) &&
			(BetweenCollectionElements(token) || (!context.Options.UseTabs && !IndentsWithATab(token.LeadingTrivia)));

	/// <summary>
	/// True when <paramref name="token"/> starts an element of a collection or array initializer or a
	/// collection expression.
	/// </summary>
	/// <remarks>
	/// Object, indexer and anonymous object initializers are not collections here: dotnet format
	/// re-lays the trivia between their members the way it does between statements.
	/// </remarks>
	private static bool BetweenCollectionElements(SyntaxToken token)
	{
		// The outermost node the token starts is the element; the list holds it.
		var element = token.Parent;
		while (element?.Parent is { } parent && parent.SpanStart == token.SpanStart)
			element = parent;
		var list = element?.Parent;

		return list is CollectionExpressionSyntax || list.IsKind(SyntaxKind.CollectionInitializerExpression) || list.IsKind(
			SyntaxKind.ArrayInitializerExpression
		);
	}

	/// <summary>True when a line in <paramref name="leading"/> is indented with a tab.</summary>
	/// <remarks>Leading trivia starts on a fresh line: the line ending is in the previous token's trailing trivia.</remarks>
	private static bool IndentsWithATab(SyntaxTriviaList leading)
	{
		var atLineStart = true;
		foreach (var trivia in leading)
		{
			if (atLineStart && trivia.IsKind(SyntaxKind.WhitespaceTrivia) && trivia.ToString().Contains('\t'))
				return true;
			atLineStart = trivia.IsKind(SyntaxKind.EndOfLineTrivia);
		}

		return false;
	}

	/// <summary>
	/// True when every comment in front of <paramref name="token"/> starts its line at the column the
	/// token does, or, on a continuation line, at the indent of the line <paramref name="shapeBase"/> is on.
	/// </summary>
	/// <remarks>
	/// dotnet format re-lays the trivia between two tokens only when it is out of shape, and only
	/// then aligns a comment under a trailing one. Trivia whose comments all sit where the token
	/// does is already in shape, so they stay at that column, which is the member or statement
	/// column. Aligning them anyway also failed to settle: inside a list the next run read the
	/// comment as separated from the trailing one and moved it back (issue #110).
	///
	/// Read from the source, so it differs from dotnet format only for a token that is itself
	/// mis-indented, which dotnet format counts as out of shape and Curb does not. Either answer is
	/// a fixed point: once printed, the token sits at its indent and the comments at it or under
	/// the trailing comment.
	///
	/// A label one less than the current indent is the exception: its comments belong a level in,
	/// where the statements are (see <see cref="Printers.LabeledStatement"/>). So is the brace of a
	/// declaration with a <c>where</c> clause, whose comments sit a level in, with the clause.
	/// </remarks>
	private static bool CommentsSitAtTokenColumn(SyntaxToken token, SyntaxToken shapeBase, PrintContext context)
	{
		var lines = context.Text.Lines;
		var tokenStart = token.SpanStart;
		var tokenColumn = shapeBase.RawKind != 0 ? LineIndentColumn(shapeBase.SpanStart, context) : tokenStart - lines.GetLineFromPosition(tokenStart).Start;
		if (Printers.LabelCommentsSitALevelIn(token, context) || Printers.BraceCommentsSitALevelIn(token, context))
			tokenColumn += context.Options.IndentSize;

		foreach (var trivia in token.LeadingTrivia)
		{
			if (
				!trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) && !trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) &&
				!trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia) && !trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia)
			)
				continue;

			var start = trivia.FullSpan.Start;
			if (start - lines.GetLineFromPosition(start).Start != tokenColumn)
				return false;
		}

		return true;
	}

	internal static void PrintTrailingTrivia(SyntaxToken token, PrintContext context)
	{
		var trailing = token.TrailingTrivia;
		if (trailing.Count == 0)
			return;

		// Inside a disabled region dotnet format leaves the gap after the token and the comment as written,
		// trailing whitespace included.
		if (context.Suppressed is { } suppressed && !trailing[0].IsKind(SyntaxKind.EndOfLineTrivia) && FormattingSuppression.Covers(suppressed, trailing.Span))
		{
			PrintSuppressedTrailingTrivia(trailing, context);
			return;
		}

		// Only separate a trailing comment from the token before it if the source did. Otherwise
		// `Call(/* c */ arg)` gains a space after the parenthesis that it never had, while
		// `Call(); // why` still keeps the one it did.
		var separated = false;

		for (var i = 0; i < trailing.Count; i++)
		{
			var trivia = trailing[i];
			switch (trivia.Kind())
			{
				case SyntaxKind.WhitespaceTrivia:
					separated = true;
					continue;

				case SyntaxKind.SingleLineCommentTrivia:
				case SyntaxKind.MultiLineCommentTrivia:
					if (separated && KeepsSpacing(trailing[i - 1], context))
						context.Arena.SourceText(trailing[i - 1].Span);
					else if (separated)
						context.Arena.Synthetic(SyntheticText.Space);
					separated = false;

					// Where this comment starts is where a comment on the next line aligns to.
					context.Arena.Anchor(TrailingCommentAnchor);
					EmitTriviaText(trivia, context, CommentFlags(trivia));

					if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia))
					{
						// A // comment runs to end of line, so whatever follows must start a new one.
						// The break the enclosing printer emits next is merged into this one.
						context.Arena.LineCommentBreak();
					}
					else if (i + 2 == trailing.Count && KeepsSpacing(trailing[i + 1], context) && trailing[i + 1].Span.End < context.Text.Length)
					{
						// The author's own gap to the code after it, which dotnet format leaves as written
						// (issue #148). The printer's space in front of that code is held back by the glue.
						context.Arena.SourceText(trailing[i + 1].Span);
						context.Arena.GlueTo(trailing[i + 1].Span.End);
						break;
					}
					else if (
						i + 1 < trailing.Count && (trailing[i + 1].IsKind(SyntaxKind.WhitespaceTrivia) || trailing[i + 1].IsKind(SyntaxKind.EndOfLineTrivia))
					)
					{
						// A /* */ comment can have code after it on the same line; keep them apart,
						// with the one space the printer may already be about to write.
						context.Arena.Synthetic(SyntheticText.MergingSpace);
					}
					else
					{
						// Written against what follows, which dotnet format leaves alone: `{ /* c */}`.
						context.Arena.GlueTo(trivia.Span.End);
					}
					break;

				default:
					break;
			}
		}
	}

	/// <summary>Emits the trailing trivia of a token inside a disabled region as written, up to its line ending.</summary>
	private static void PrintSuppressedTrailingTrivia(SyntaxTriviaList trailing, PrintContext context)
	{
		var end = trailing.Span.End;
		var endsLine = false;
		var comment = false;
		for (var i = 0; i < trailing.Count; i++)
		{
			var kind = trailing[i].Kind();
			if (kind == SyntaxKind.EndOfLineTrivia)
			{
				end = trailing[i].SpanStart;
				endsLine = true;
				break;
			}

			comment |= kind == SyntaxKind.SingleLineCommentTrivia;
		}

		var start = trailing.Span.Start;
		if (end > start)
			context.Arena.SourceText(start, end - start);

		// A // comment runs to the end of its line, so whatever follows starts a new one. The break keeps the
		// whitespace in front of it, which a break otherwise trims.
		if (comment || endsLine)
			context.Arena.LineCommentBreak(DocFlags.NoTrim);
		else if (end > start)
			context.Arena.GlueTo(end);
	}

	/// <summary>
	/// Emits a token's trailing comments on a line of their own, for a token the printer is not writing.
	/// </summary>
	/// <remarks>
	/// The opening brace of a block namespace made file-scoped has no counterpart in the output, but a
	/// comment written after it does. It goes on the line below the declaration, where Roslyn's own
	/// fixer puts it (issue #182). Each comment takes a line of its own, as it does when the next run
	/// reads them as leading trivia; keeping two on one line was undone by that run.
	/// </remarks>
	/// <returns>True when anything was written.</returns>
	internal static bool PrintTrailingCommentsOnOwnLine(SyntaxToken token, PrintContext context)
	{
		var arena = context.Arena;
		var emitted = false;

		foreach (var trivia in token.TrailingTrivia)
		{
			if (!trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) && !trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
				continue;

			arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
			EmitTriviaText(trivia, context, CommentFlags(trivia));
			arena.HardLine();
			emitted = true;
		}

		return emitted;
	}

	/// <summary>
	/// True when the whitespace beside a comment is wider than the one space the printer would write,
	/// and is written as it stands.
	/// </summary>
	/// <remarks>
	/// dotnet format leaves `x =   /* c */   1` and `Run();      // why` as written, and cutting each gap
	/// to one space was churn it never asked for, which also lost hand-aligned comment columns (issues
	/// #148 and #236). The gap is kept even when the code in front of it moves, as dotnet format keeps it.
	///
	/// Spaces only: dotnet format rewrites a tab there into spaces of its own choosing whenever it re-lays
	/// the line, so a tab still becomes one space, which it leaves alone.
	///
	/// Preservation mode only, where the author owns the layout. Deterministic layout keeps one space, so
	/// a line's text stays a function of its tokens and the width.
	/// </remarks>
	private static bool KeepsSpacing(SyntaxTrivia whitespace, PrintContext context)
	{
		if (!context.Options.KeepExistingLinebreaks || !whitespace.IsKind(SyntaxKind.WhitespaceTrivia))
			return false;

		var span = whitespace.Span;
		if (span.Length < 2)
			return false;

		for (var i = span.Start; i < span.End; i++)
		{
			if (context.Text[i] != ' ')
				return false;
		}

		return true;
	}

	/// <summary>
	/// A <c>//</c> comment swallows the rest of its line, so the printer has to know it wrote one.
	/// </summary>
	private static DocFlags CommentFlags(SyntaxTrivia trivia) =>
		trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
			? DocFlags.LineComment
			: DocFlags.None;

	/// <summary>Emits at most one blank line, and never before anything has been written.</summary>
	private static void FlushBlankLine(DocArena arena, ref int pendingNewLines, bool emittedAnything)
	{
		if (pendingNewLines > 1 && emittedAnything)
			arena.HardLine();
		pendingNewLines = 0;
	}

	/// <summary>Emits trivia text, less any line ending it carries — the printer supplies those.</summary>
	/// <remarks>
	/// Uses <c>FullSpan</c>, not <c>Span</c>. Documentation comments are structured trivia: the
	/// <c>///</c> and <c>/**</c> markers are exterior trivia inside the structure, so <c>Span</c>
	/// begins after them and emitting it would silently strip the marker off every doc comment.
	/// </remarks>
	/// <returns>
	/// The number of line endings the trivia carried and this method trimmed. Directives and
	/// documentation comments hold their own terminating newline inside the span, whereas a <c>//</c>
	/// comment is followed by a separate end-of-line trivia. Blank-line counting has to know which,
	/// or a blank line after a directive is silently swallowed.
	/// </returns>
	private static int EmitTriviaText(SyntaxTrivia trivia, PrintContext context, DocFlags flags)
	{
		var span = trivia.FullSpan;
		var length = TrimTrailingNewLines(context, span.Start, span.Length);
		var emitted = trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) ? CommentLength(context, span.Start, length) : length;
		if (emitted > 0)
			EmitSourceLines(span.Start, emitted, context, flags);

		return CountNewLines(context, span.Start + length, span.Length - length);
	}

	/// <summary>
	/// The length of a <c>//</c> comment as it will be written: without the trailing whitespace Roslyn counts
	/// as part of it, where <c>trim_trailing_whitespace</c> will strip that anyway.
	/// </summary>
	/// <remarks>
	/// The output trimmed it, but a width decision measured it, so a line that fitted only without it broke
	/// on the first run and, with the whitespace gone, joined on the second (issue #188).
	/// </remarks>
	private static int CommentLength(PrintContext context, int start, int length)
	{
		if (!context.Options.TrimTrailingWhitespace)
			return length;

		var source = context.Text;
		while (length > 0 && source[start + length - 1] is ' ' or '\t')
			length--;
		return length;
	}

	/// <summary>
	/// Emits a span of source, re-issuing any line ending inside it through the printer.
	/// </summary>
	/// <remarks>
	/// Roslyn groups consecutive <c>///</c> lines into a single trivia node, so a doc comment arrives
	/// here as one span with its own newlines in it. Emitted verbatim, those keep whatever the source
	/// used while every break Curb writes uses <c>end_of_line</c> — which left files with both, and
	/// cost efcore 3,189 of its fixed points and log4net 322 of theirs.
	///
	/// A literal line is the right break: it carries no indent, so the continuation lines keep the
	/// leading whitespace they already have inside the span. Single-line trivia never finds a newline
	/// and takes the same single call it always did.
	/// </remarks>
	private static void EmitSourceLines(int start, int length, PrintContext context, DocFlags flags)
	{
		var text = context.Text;
		var end = start + length;
		var chunk = start;

		for (var i = start; i < end; i++)
		{
			if (text[i] != '\n')
				continue;

			// Back off a CR so it is not emitted as content; the printer supplies the ending.
			var stop = i > chunk && text[i - 1] == '\r' ? i - 1 : i;
			if (stop > chunk)
				context.Arena.SourceText(chunk, stop - chunk, flags);

			context.Arena.LiteralLine();
			chunk = i + 1;
		}

		if (end > chunk)
			context.Arena.SourceText(chunk, end - chunk, flags);
	}

	/// <summary>
	/// Emits a <c>///</c> doc comment with every line at the indent its first line takes.
	/// </summary>
	/// <remarks>
	/// Roslyn groups consecutive <c>///</c> lines into one trivia, so the whitespace in front of each
	/// later <c>///</c> sits inside the span. Emitted verbatim, it kept the source's indentation while
	/// the first line moved: a file converted from spaces to tabs, or a member moved to another level,
	/// came out with the first line at the new indent and the rest at the old (issue #180). dotnet
	/// format puts every <c>///</c> at the indent of the first, whatever column each had, so the
	/// whitespace in front of the marker is dropped and the break supplies it. Everything after the
	/// marker, trailing whitespace included, stays as written, so indentation inside a
	/// <c>&lt;code&gt;</c> block keeps its shape.
	/// </remarks>
	/// <returns>The number of line endings trimmed off the end, as <see cref="EmitTriviaText"/>.</returns>
	private static int EmitDocumentationLines(SyntaxTrivia trivia, PrintContext context, bool aligned, int alignRegister, int alignOffset)
	{
		var text = context.Text;
		var arena = context.Arena;
		var span = trivia.FullSpan;
		var length = TrimTrailingNewLines(context, span.Start, span.Length);
		var end = span.Start + length;
		var chunk = span.Start;

		for (var i = chunk; i < end; i++)
		{
			if (text[i] != '\n')
				continue;

			// Back off a CR so it is not emitted as content; the printer supplies the ending.
			var stop = i > chunk && text[i - 1] == '\r' ? i - 1 : i;
			if (stop > chunk)
				arena.SourceText(chunk, stop - chunk, DocFlags.LineComment);

			// The same break the first line took. Trailing whitespace on a doc comment line is the
			// comment's own, which dotnet format leaves alone.
			if (aligned)
				arena.AlignedLine(alignRegister, alignOffset);
			else
				arena.HardLine(DocFlags.NoTrim);

			chunk = i + 1;
			while (chunk < end && text[chunk] is ' ' or '\t')
				chunk++;
			i = chunk - 1;
		}

		if (end > chunk)
			arena.SourceText(chunk, end - chunk, DocFlags.LineComment);

		return CountNewLines(context, end, span.Length - length);
	}

	/// <summary>Counts the line endings in a range, treating CRLF as one.</summary>
	private static int CountNewLines(PrintContext context, int start, int length)
	{
		var newLines = 0;
		for (var i = start; i < start + length; i++)
		{
			if (context.Text[i] == '\n')
				newLines++;
		}
		return newLines;
	}

	/// <summary>
	/// Emits a multi-line run verbatim, keeping its own line structure and its own indentation.
	/// </summary>
	/// <returns>The number of line endings trimmed off the end of the run.</returns>
	private static int EmitVerbatimBlock(SyntaxTrivia trivia, PrintContext context)
	{
		var span = trivia.FullSpan;
		var length = TrimTrailingNewLines(context, span.Start, span.Length);
		var trimmedNewLines = CountNewLines(context, span.Start + Math.Max(length, 0), span.Length - Math.Max(length, 0));
		if (length <= 0)
			return trimmedNewLines;

		EmitVerbatimRange(context, span.Start, length);
		return trimmedNewLines;
	}

	/// <summary>
	/// Emits <paramref name="length"/> characters from <paramref name="start"/> exactly as written,
	/// splitting on newlines so that the printer does not re-indent them.
	/// </summary>
	/// <remarks>
	/// <paramref name="preserveLineEndings"/> says the newlines in the range belong to the content
	/// rather than to the layout, which is the case inside a string literal: an interpolated string
	/// is printed as one verbatim run, and its line endings are characters of the value it builds.
	/// Re-issuing them as the configured <c>end_of_line</c> rewrites the literal — an LF raw string
	/// in a file formatted to CRLF came back with its string changed, and the re-parse comparer
	/// reported it as a changed token (issue #85). Comments and disabled <c>#if</c> branches want the
	/// opposite, and leave it false so their endings normalise with everything else.
	/// </remarks>
	internal static void EmitVerbatimRange(PrintContext context, int start, int length, bool preserveLineEndings = false)
	{
		var source = context.Text;
		var arena = context.Arena;
		var lineStart = start;
		var end = start + length;

		for (var i = start; i < end; i++)
		{
			if (source[i] != '\n')
				continue;

			var lineLength = i - lineStart;
			// Drop a \r that belongs to this \n; the printer, not the text leaf, emits the ending.
			var crLf = lineLength > 0 && source[lineStart + lineLength - 1] == '\r';
			if (crLf)
				lineLength--;

			if (lineLength > 0)
				arena.SourceText(lineStart, lineLength);

			if (preserveLineEndings)
				arena.SourceLine(crLf);
			else
				arena.LiteralLine();

			lineStart = i + 1;
		}

		if (end > lineStart)
			arena.SourceText(lineStart, end - lineStart);
	}

	private static int TrimTrailingNewLines(PrintContext context, int start, int length)
	{
		var source = context.Text;
		while (length > 0 && source[start + length - 1] is '\n' or '\r')
			length--;
		return length;
	}
}
