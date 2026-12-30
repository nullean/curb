using System.Diagnostics;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Nullean.Curb.Documents;
using Nullean.Curb.Options;

namespace Nullean.Curb.Printing.CSharp;

/// <summary>
/// The syntax printers.
/// </summary>
/// <remarks>
/// Grouped in one file while the set is small; each becomes its own file as coverage grows, so that
/// adding a node type stays an isolated change. Printers never read <see cref="FormatOptions"/>
/// directly — layout choices that an option will eventually govern go through a helper, so wiring
/// that option up later touches one place rather than every call site.
/// </remarks>
internal static partial class Printers
{
	public static void CompilationUnit(CompilationUnitSyntax node, PrintContext context)
	{
		var arena = context.Arena;
		var previousEnd = -1;

		PrintFileHeader(node, context);
		KeepBlankLinesAtStartOfFile(node, context);

		// Source order is externs, then usings, then assembly-level attributes, then members.
		// Emitting the attributes first reorders the file, which the content verifier rightly
		// rejects -- and it moves the licence header that is attached to whatever comes first.
		foreach (var externAlias in node.Externs)
		{
			Separate(context, ref previousEnd, externAlias);
			Node.Print(externAlias, context);
		}

		// Held back when they are to be printed inside the namespace instead. Nothing is added or
		// removed, so the whole region from the first directive to the namespace's opening is a
		// permutation of itself, and that is what the content check is told. A global using never
		// moves: it has to come before everything else in the file, and inside a namespace it does not
		// compile. They lead the list (the compiler requires that too), so the ones that stay are a
		// prefix and the ones that move are the rest.
		var moveInside = MovesUsingsInside(node, context);
		var staying = moveInside ? UsingOrganiser.GlobalCount(node.Usings) : node.Usings.Count;
		if (staying > 0)
			PrintUsings(node, new UsingRange(node.Usings, 0, staying), context, ref previousEnd);
		var nextAfterUsings = node.AttributeLists.Count > 0
			? NextStartsWithDirective(node.AttributeLists[0])
			: node.Members.Count > 0 ? NextStartsWithDirective(node.Members[0]) : NextStartsWithDirective(node.EndOfFileToken);
		var afterUsingsStart = node.AttributeLists.Count > 0
			? node.AttributeLists[0].GetFirstToken().SpanStart
			: node.Members.Count > 0 ? node.Members[0].GetFirstToken().SpanStart : node.EndOfFileToken.SpanStart;
		AfterUsingList(context, ref previousEnd, staying > 0, nextAfterUsings, afterUsingsStart);

		foreach (var attributeList in node.AttributeLists)
		{
			Separate(context, ref previousEnd, attributeList);
			Node.Print(attributeList, context);
		}

		foreach (var member in node.Members)
		{
			var regionStart = 0;
			var banner = 0;
			if (moveInside && member is BaseNamespaceDeclarationSyntax)
			{
				// The file's banner (a licence header, say) belongs to the file, not to whichever
				// directive comes first, so it stays at the top while the directives move. It ends in
				// a blank line by definition, which is the gap to the namespace. With global usings
				// staying, it stays with the first of them and was printed with it already.
				var first = node.Usings[staying];
				banner = staying == 0 ? UsingOrganiser.BannerTriviaCount(first) : 0;
				regionStart = first.FullSpan.Start;
				if (banner > 0)
				{
					if (previousEnd >= 0)
						arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
					TokenPrinter.PrintLeadingTrivia(first.GetFirstToken(includeZeroWidth: true), context, end: banner);
					regionStart = UsingOrganiser.BannerEnd(first);
					previousEnd = -1;
				}
			}

			Separate(context, ref previousEnd, member);

			if (moveInside && member is BaseNamespaceDeclarationSyntax)
			{
				context.UsingsToPlaceInside = new UsingRange(node.Usings, staying, node.Usings.Count - staying) { HoistedBanner = banner };
				context.Reordered(TextSpan.FromBounds(regionStart, InsertionPoint(member)));

				// The token stream genuinely reorders, so the comparer lifts the directives out of the
				// linear walk and checks them as a set — the same handling sorting them already needs.
				context.UsingsReordered = true;
			}

			PrintMember(member, context);
		}

		// Trivia hanging off the end-of-file token is not a member, so no separator ran for it and
		// the blank line above a trailing comment would be dropped. Treat it like an item — except
		// when it is a #region/#endregion, which TokenPrinter.PrintLeadingTrivia already gives its own
		// exact-count treatment; this at-most-one preservation running first would otherwise stack
		// with that force (both agreeing there should be a blank line here does not mean there should
		// be two), the same class of bug PrintTypeBody's closing-brace gap hit earlier.
		if (previousEnd >= 0 && TokenPrinter.HasLeadingContent(node.EndOfFileToken) && !NextStartsWithRegionBoundary(node.EndOfFileToken))
		{
			arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
			if (context.BlankLinesBetween(previousEnd, EffectiveTriviaStart(node.EndOfFileToken)) > 0)
				arena.HardLine();
		}

		TokenPrinter.PrintIfPresent(node.EndOfFileToken, context);
	}

	/// <summary>
	/// Blank lines below the last using directive of a container, forced to an exact count rather than
	/// merely floored — same shape as <c>csharp_blank_lines_inside_type</c> (see <c>PrintTypeBody</c>)
	/// and the existing <c>csharp_blank_lines_after_file_scoped_namespace_directive</c> precedent just
	/// above <see cref="FileScopedNamespace"/>.
	/// </summary>
	/// <remarks>
	/// Called once per container, after every <see cref="PrintUsings"/> call for it has returned — a
	/// container can print two batches (usings moved in from the compilation unit, then its own), and
	/// only the second call's caller knows the whole using block is finished. <paramref name="hadUsings"/>
	/// covers both batches so the gap is forced exactly once when either contributed a directive.
	/// <paramref name="previousEnd"/> resets to the same negative sentinel <see cref="Separate"/> and
	/// <see cref="PrintContext.BlankLinesBetween"/> already treat as "nothing precedes this", so the
	/// immediately following separator adds nothing on top.
	/// <para>
	/// Skipped when <paramref name="nextStartsWithDirective"/> — the same reasoning
	/// <c>PrintTypeBody</c> ended up with for the closing-brace gap: a using block wrapped in its own
	/// <c>#region</c> is common, and forcing a blank line between the last <c>using</c> and
	/// <c>#endregion</c> regressed <c>UsingOrderTests.A_region_around_the_usings_also_stops_it</c>. The
	/// caller computes this rather than handing over a node, because what follows a using list is not
	/// always one — a file of nothing but conditionally-compiled usings ends at
	/// <c>CompilationUnitSyntax.EndOfFileToken</c> instead, which is a token, not a node.
	/// </para>
	/// </remarks>
	private static void AfterUsingList(PrintContext context, ref int previousEnd, bool hadUsings, bool nextStartsWithDirective = false, int nextStart = -1)
	{
		if (!hadUsings || nextStartsWithDirective)
			return;

		context.Arena.HardLine(DocFlags.OnlyIfNotAtLineStart);

		// Inside a suppressed region the gap to what follows is the author's, blank lines included.
		if (!context.GapSuppressed(previousEnd, nextStart))
			context.BlankLines(context.Options.BlankLinesAfterUsingList);
		previousEnd = -1;
	}

	/// <summary>True when the first non-trivial thing about to print is a directive, such as <c>#endregion</c>.</summary>
	private static bool NextStartsWithDirective(SyntaxNode? next) => next is not null && NextStartsWithDirective(next.GetFirstToken(includeZeroWidth: true));

	/// <summary>True when a token's own leading trivia starts with a directive, ignoring whitespace.</summary>
	private static bool NextStartsWithDirective(SyntaxToken token)
	{
		foreach (var trivia in token.LeadingTrivia)
		{
			if (trivia.Kind() is SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia)
				continue;
			return trivia.IsDirective;
		}

		return false;
	}

	/// <summary>
	/// True when a token's first leading trivia is specifically a <c>#region</c> or <c>#endregion</c>
	/// — narrower than <see cref="NextStartsWithDirective(SyntaxToken)"/>, for the one call site that
	/// needs to defer to TokenPrinter.PrintLeadingTrivia's own exact-count region handling rather than
	/// its ordinary at-most-one directive treatment (see CompilationUnit's end-of-file trivia check).
	/// </summary>
	private static bool NextStartsWithRegionBoundary(SyntaxToken token)
	{
		foreach (var trivia in token.LeadingTrivia)
		{
			if (trivia.Kind() is SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia)
				continue;
			return trivia.IsKind(SyntaxKind.RegionDirectiveTrivia) || trivia.IsKind(SyntaxKind.EndRegionDirectiveTrivia);
		}

		return false;
	}

	/// <summary>
	/// True when a token's first leading trivia is a <c>//</c> comment. Used the same way as
	/// <see cref="NextStartsWithRegionBoundary"/>: a caller about to compute its own blank-line count
	/// ahead of a statement steps aside when csharp_blank_lines_before_single_line_comment is set and
	/// this is what it is about to hand off to, so TokenPrinter.PrintLeadingTrivia's own force for it
	/// does not stack with a separate floor already applied here.
	/// </summary>
	private static bool NextStartsWithSingleLineComment(SyntaxToken token)
	{
		foreach (var trivia in token.LeadingTrivia)
		{
			if (trivia.Kind() is SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia)
				continue;
			return trivia.IsKind(SyntaxKind.SingleLineCommentTrivia);
		}

		return false;
	}

	/// <summary>
	/// True when a token's own leading trivia starts, ignoring whitespace, with a <c>//</c> or
	/// <c>/* */</c> comment.
	/// </summary>
	/// <remarks>
	/// Guards <see cref="Block"/>'s statement loop against forcing a minimum blank line ahead of a
	/// comment that TokenPrinter.PrintLeadingTrivia's own trivia walk might align under a preceding
	/// trailing comment: that alignment decision reads its own <c>priorNewLines</c> count from the
	/// literal trivia in front of the comment, which a blank line this loop forced in *before* the
	/// walk ever starts is invisible to. Forcing one there anyway is how a statement-level blank-line
	/// minimum broke <c>AlignsUnderTrailingComment</c> — not on the first run, where the walk's own
	/// count still read zero, but on the second, once that forced blank line became literal source
	/// text the walk had to count too. Caught by the real corpus, not this suite's own unit tests: the
	/// exact author-aligned-comment shape it needs to exercise is not one a hand-written case reached.
	/// Broader than <see cref="NextStartsWithSingleLineComment"/> above (also catches <c>/* */</c>)
	/// because the alignment risk this guards is not specific to either comment style.
	/// </remarks>
	private static bool NextStartsWithComment(SyntaxToken token)
	{
		foreach (var trivia in token.LeadingTrivia)
		{
			if (trivia.Kind() is SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia)
				continue;
			return trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia);
		}

		return false;
	}

	/// <summary>
	/// Emits a using block, sorted if the file's <c>.editorconfig</c> asked for it.
	/// </summary>
	/// <remarks>
	/// A file banner — everything above the last blank line before the first directive — belongs to
	/// the file rather than to whichever directive happens to come first, so it is emitted where it
	/// was and that directive is printed without it. The span that moved is recorded so the content
	/// verifier can check the region as a multiset instead of in order.
	/// </remarks>
	/// <param name="container">The node that owns <paramref name="usings"/> in the source.</param>
	/// <param name="usings">The directives, in source order.</param>
	/// <param name="context">Per-file printing state.</param>
	/// <param name="previousEnd">Where the previous item ended, for blank-line separation.</param>
	/// <param name="moved">
	/// The compilation unit's directives, printed inside the namespace. The compilation unit has already
	/// declared the whole move as one permuted region, so it is not declared again here, and a banner
	/// it kept at the top of the file (<see cref="UsingRange.HoistedBanner"/>) is not printed again.
	/// </param>
	private static void PrintUsings(SyntaxNode container, UsingRange usings, PrintContext context, ref int previousEnd, bool moved = false)
	{
		var ordered = UsingOrganiser.Order(container, usings, context.Options);
		var firstInSource = usings.Count > 0 ? usings[0] : null;

		if (ordered is null)
		{
			for (var i = 0; i < usings.Count; i++)
			{
				var directive = usings[i];
				Separate(context, ref previousEnd, directive);
				if (i == 0 && usings.HoistedBanner > 0)
					UsingDirective(directive, context, usings.HoistedBanner);
				else
					Node.Print(directive, context);
			}

			return;
		}

		var arena = context.Arena;
		var bannerCount = UsingOrganiser.BannerTriviaCount(firstInSource!);

		if (bannerCount > 0 && usings.HoistedBanner == 0)
		{
			if (previousEnd >= 0)
				arena.HardLine(DocFlags.OnlyIfNotAtLineStart);

			// Through the ordinary trivia walk rather than verbatim, so it comes out exactly as it does
			// on the next run, when the block is already in order and nothing splits the trivia: a
			// verbatim copy kept trailing whitespace on a header line that the next run then removed.
			TokenPrinter.PrintLeadingTrivia(firstInSource!.GetFirstToken(includeZeroWidth: true), context, end: bannerCount);
			previousEnd = UsingOrganiser.BannerEnd(firstInSource);
		}

		for (var i = 0; i < ordered.Length; i++)
		{
			var directive = ordered[i];

			if (i == 0)
			{
				if (previousEnd >= 0)
					arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
			}
			else
			{
				arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
				if (context.Options.SeparateImportDirectiveGroups && UsingOrganiser.StartsNewGroup(ordered[i - 1], directive))
					arena.HardLine();
			}

			UsingDirective(directive, context, directive == firstInSource ? bannerCount : 0);
		}

		previousEnd = usings[^1].Span.End;

		if (moved)
			return;

		// To the end of the last directive's *full* span, so a trailing comment is inside the region
		// the verifier treats as permuted. Ending at Span.End leaves `using X; // note` half in and
		// half out, and the comment then fails a comparison it was never meant to be part of.
		context.Reordered(TextSpan.FromBounds(firstInSource!.FullSpan.Start, usings[^1].FullSpan.End));
		context.UsingsReordered = true;
	}

	public static void UsingDirective(UsingDirectiveSyntax node, PrintContext context) => UsingDirective(node, context, leadingFrom: 0);

	/// <param name="node">The directive.</param>
	/// <param name="context">Per-file printing state.</param>
	/// <param name="leadingFrom">
	/// The first entry of the directive's leading trivia to print. Non-zero only for the directive
	/// that owned a file banner, which has already been printed in its original place; whatever
	/// follows the banner is still this directive's own and travels with it.
	/// </param>
	private static void UsingDirective(UsingDirectiveSyntax node, PrintContext context, int leadingFrom)
	{
		var first = node.GlobalKeyword.RawKind != 0 ? node.GlobalKeyword : node.UsingKeyword;
		if (leadingFrom > 0)
		{
			TokenPrinter.PrintLeadingTrivia(first, context, start: leadingFrom);
			TokenPrinter.PrintWithoutLeadingTrivia(first, context);
		}
		else
			TokenPrinter.Print(first, context);

		if (node.GlobalKeyword.RawKind != 0)
		{
			context.Arena.Synthetic(SyntheticText.Space);
			TokenPrinter.Print(node.UsingKeyword, context);
		}

		context.Arena.Synthetic(SyntheticText.Space);

		if (node.StaticKeyword.RawKind != 0)
		{
			TokenPrinter.Print(node.StaticKeyword, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		if (node.Alias is not null)
		{
			Tokens(node.Alias.Name, context);
			context.Arena.Synthetic(SyntheticText.Space);
			TokenPrinter.Print(node.Alias.EqualsToken, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		// A name keeps the token path, which reproduces the author's layout through trivia — some
		// aliases target a generic spanning three lines, and the using-sort verifier compares the
		// directive's text, so reformatting one makes it unrecognisable.
		//
		// Anything else goes to a real printer. Since C# 12 an alias can target any type, and Tokens
		// is a raw token dump that only knows how to space a dotted name: it welded a tuple's element
		// type to its name, so `using X = (int Left, string Right)` came out as `intLeft`. That is the
		// fourth content bug traced to this helper and the first the release build could not catch,
		// GuardAgainstWelding being debug-only.
		//
		// A NameSyntax is not necessarily *only* a dotted name, though: a GenericName's type argument
		// list can nest anything, including a tuple with named elements, and that tuple hits the exact
		// same welding a few levels down — `using static C<(int Left, string Right)>;` came out as
		// `intLeft` too. So the token path is only safe once the whole subtree is checked for one.
		if (node.NamespaceOrType is NameSyntax && !ContainsTupleType(node.NamespaceOrType))
			Tokens(node.NamespaceOrType, context);
		else
			Node.Print(node.NamespaceOrType, context);
		TokenPrinter.Print(node.SemicolonToken, context);
	}

	public static void FileScopedNamespace(FileScopedNamespaceDeclarationSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.NamespaceKeyword, context);
		context.Arena.Synthetic(SyntheticText.Space);
		Tokens(node.Name, context);
		TokenPrinter.Print(node.SemicolonToken, context);

		var previousEnd = node.SemicolonToken.Span.End;

		// A blank line under the declaration, which dotnet format inserts and Curb used to leave to
		// the author. Every file in the corpus already had one, so nothing there disagreed; the first
		// real project to consume the MSBuild package had a file that did not, and IDE0055 survived
		// the build — which is precisely the thing that integration exists to make impossible.
		//
		// How many is csharp_blank_lines_after_file_scoped_namespace_directive's business now, and it
		// defaults to the one dotnet format writes.
		if (node.Usings.Count > 0 || node.Members.Count > 0)
		{
			var arena = context.Arena;
			arena.HardLine();
			context.BlankLines(context.Options.BlankLinesAfterFileScopedNamespace);

			// Negative means "nothing precedes this", so the separator below adds nothing on top.
			previousEnd = -1;
		}

		var moved = context.TakeUsingsToPlaceInside();
		if (moved.Count > 0)
		{
			PrintUsings(node, moved, context, ref previousEnd, moved: true);

			// The namespace's own directives keep the gap they had under the declaration; see
			// PrintNamespaceBody.
			previousEnd = node.SemicolonToken.Span.End;
		}

		// Usings may sit inside a file-scoped namespace, and this printer used to walk only the
		// members — so every such file was refused by the content verifier rather than formatted. None
		// of the 1,196 corpus files puts a using there, which is why it went unnoticed.
		PrintUsings(node, node.Usings, context, ref previousEnd);
		AfterUsingList(context, ref previousEnd, moved.Count > 0 || node.Usings.Count > 0, node.Members.Count > 0 && NextStartsWithDirective(node.Members[0]));

		foreach (var member in node.Members)
		{
			Separate(context, ref previousEnd, member);
			PrintMember(member, context);
		}
	}

	public static void TypeDeclaration(TypeDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);
		TokenPrinter.Print(node.Keyword, context);
		if (node.Identifier.RawKind != 0)
			arena.Synthetic(SyntheticText.Space);

		// `record struct` and `record class` carry a second keyword that Keyword does not include.
		if (node is RecordDeclarationSyntax { ClassOrStructKeyword.RawKind: not 0 } record)
		{
			TokenPrinter.Print(record.ClassOrStructKeyword, context);
			arena.Synthetic(SyntheticText.Space);
		}

		// An extension block is shaped like a type declaration but has no name.
		TokenPrinter.PrintIfPresent(node.Identifier, context);

		if (node.TypeParameterList is not null)
			Node.Print(node.TypeParameterList, context);
		if (node.ParameterList is not null)
		{
			// A primary constructor's parameter list.
			Spacing.BeforeDeclarationParens(context);
			Node.Print(node.ParameterList, context);
		}

		if (node.BaseList is not null)
		{
			PrintBaseList(node.BaseList, context);
		}
		foreach (var constraint in node.ConstraintClauses)
		{
			PrintConstraintClause(constraint, context);
		}

		if (node.OpenBraceToken.RawKind == 0)
		{
			TokenPrinter.PrintIfPresent(node.SemicolonToken, context);
			return;
		}

		// A `{ }` body the author kept on one line only stays on the header's while the header is still
		// one line. Once a clause has a line of its own the brace moves below it and stays one line there,
		// which is what dotnet format writes and what two corpus files caught. Safe to ask here because a
		// clause's break is forced by its option or reproduced from the author's, never decided by this run.
		var oneLine = KeepsOneLine(node.OpenBraceToken, node.CloseBraceToken, context);
		var commented = CommentsBelowConstraints(node.OpenBraceToken, context) || (oneLine && CommentsAboveFlatBrace(node.OpenBraceToken, context));
		if (!oneLine || commented || HeaderWasBroken(node.BaseList, node.ConstraintClauses, context))
			BeforeOpenBrace(BraceStyle.Types, context);
		else
			arena.Synthetic(SyntheticText.Space);

		using (arena.ForceFlatIf(oneLine))
			PrintTypeBody(node, context);
	}

	private static void PrintTypeBody(TypeDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;
		TokenPrinter.Print(node.OpenBraceToken, context);

		using (arena.Indent())
		{
			var previousEnd = node.OpenBraceToken.Span.End;
			var first = true;
			foreach (var member in node.Members)
			{
				arena.HardLine(DocFlags.OnlyIfNotAtLineStart);

				// The minimum parts members from each other, raising and capping whatever the author
				// wrote; the first one is parted from the brace above it by csharp_blank_lines_inside_type
				// instead, which is not layered under that same cap-and-preserve treatment — it names an
				// exact count for this one gap (both floor and ceiling), the way ReSharper's own
				// blank_lines_inside_type is documented to work, so the default of 0 actually means zero
				// rather than "leave up to one, whatever the author had." Only this one gap, deliberately:
				// the symmetric-looking gap before the closing brace below stays on the ordinary floor-
				// and-cap treatment, because what sits there is not only ever a blank line the author
				// left in front of a trailing comment — it is just as often a `#endregion` directive,
				// and stripping the blank line conventionally written above one regressed RegionTests.
				// Same directive guard as Separate: a member wrapped in its own #region right after
				// the previous one must not have a minimum forced in front of the #region marker. A
				// region boundary specifically is skipped outright rather than floored to zero — zero
				// is still a floor under whatever the author already wrote, which double-counts against
				// TokenPrinter.PrintLeadingTrivia's own exact-count force reached moments later inside
				// PrintMember (the region force owns this gap entirely), the same bug the statement
				// loop in Block hit.
				var memberStartsWithRegion = !first && NextStartsWithRegionBoundary(member.GetFirstToken(includeZeroWidth: true));
				if (!memberStartsWithRegion)
				{
					// csharp_remove_blank_lines_near_braces_in_declarations gates whether the first
					// member's gap is forced exactly (the default) or falls back to the same floor-and-
					// cap preservation every later member already uses, with BlankLinesInsideType as the
					// floor instead of an exact count — the same shape the closing brace below always
					// used, for the same reason (a region marker can legitimately sit there).
					context.BlankLines(
						first
							? context.Options.RemoveBlankLinesNearBracesInDeclarations
								? context.Options.BlankLinesInsideType
								: context.DeclarationSeparation(previousEnd, EffectiveStart(member), context.Options.BlankLinesInsideType)
							: context.DeclarationSeparation(
								previousEnd,
								EffectiveStart(member),
								NextStartsWithDirective(member) ? 0 : MinimumBlankLinesFor(member, context)
							)
					);
				}
				first = false;
				PrintMember(member, context);
				previousEnd = member.Span.End;
			}

			if (TokenPrinter.HasLeadingContent(node.CloseBraceToken))
			{
				// Skipped when a region boundary is what the close brace's leading trivia actually
				// starts with: TokenPrinter.PrintLeadingTrivia's own exact-count region handling takes
				// over from there, and running this floor-and-cap computation first would stack with
				// it — the same double-blank-line bug the end-of-file check hit, for the same reason.
				if (!NextStartsWithRegionBoundary(node.CloseBraceToken))
				{
					arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
					context.BlankLines(
						context.DeclarationSeparation(previousEnd, EffectiveTriviaStart(node.CloseBraceToken), context.Options.BlankLinesInsideType)
					);
				}
				TokenPrinter.PrintLeadingTrivia(node.CloseBraceToken, context, trailingBreak: false);
			}
			else if (!context.Options.RemoveBlankLinesNearBracesInDeclarations && previousEnd >= 0)
			{
				// A blank line the author left above the closing brace, when nothing is asked to remove it.
				var kept = context.DeclarationSeparation(previousEnd, node.CloseBraceToken.SpanStart);
				if (kept > 0)
				{
					arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
					context.BlankLines(kept);
				}
			}
		}

		using (arena.IndentIf(context.Options.IndentBraces))
		{
			arena.HardLine(DocFlags.Reindent);
			TokenPrinter.PrintWithoutLeadingTrivia(node.CloseBraceToken, context);
		}

		TokenPrinter.PrintIfPresent(node.SemicolonToken, context);
	}

	public static void MethodDeclaration(MethodDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);
		DeclarationType(node.ReturnType, context);

		if (node.ExplicitInterfaceSpecifier is not null)
			ExplicitInterfaceSpecifier(node.ExplicitInterfaceSpecifier, context);

		TokenPrinter.Print(node.Identifier, context);
		if (node.TypeParameterList is not null)
			Node.Print(node.TypeParameterList, context);

		Spacing.BeforeDeclarationParens(context);
		Node.Print(node.ParameterList, context);

		foreach (var constraint in node.ConstraintClauses)
		{
			PrintConstraintClause(constraint, context);
		}

		if (node.Body is not null)
		{
			if (!TryPrintExpressionBody(node.Body, context.Options.ExpressionBodiedMethods, context))
			{
				var commented = CommentsBelowConstraints(node.Body.OpenBraceToken, context);
				PrintBody(
					node.Body,
					BraceStyle.Methods,
					context,
					context.ParameterListGroup,
					commented || HeaderWasBroken(null, node.ConstraintClauses, context)
				);
			}
			return;
		}

		if (node.ExpressionBody is not null)
		{
			arena.Synthetic(SyntheticText.Space);
			Node.Print(node.ExpressionBody, context);
		}

		TokenPrinter.PrintIfPresent(node.SemicolonToken, context);
	}

	public static void ArrowExpressionClause(ArrowExpressionClauseSyntax node, PrintContext context)
	{
		// csharp_wrap_before_arrow_with_expressions moves the arrow to the far side of the break, so
		// a body that wraps reads `M()` / `=> expr` rather than `M() =>` / `expr`. Only the break
		// moves: flat, both spellings print `M() => expr`, so the option costs nothing on a body that
		// fits and cannot make one wrap that would not have.
		// A break the author put around the arrow is theirs, exactly as a member chain's is, and which
		// side they put it on is theirs too. Without this the group simply fitted — with reflow off it
		// always fits — and every wrapped expression body was pulled back onto one line: 217
		// characters in one roslyn case, on a repository that sets no width at all. It also
		// contradicted the rule the rest of the printer is built on, that nothing joins lines the
		// author broke.
		//
		// Stable for the same reason the chain's is: Curb reproduces the break, so the next run reads
		// the same answer back.
		// Both answer false under deterministic layout, where there is no author to ask — and this is the
		// one construct where that costs nothing at all, because csharp_wrap_before_arrow_with_expressions
		// and the group already decide the arrow's side of the break between them. It is the exemplar the
		// layout note uses for a rule aimed at a group rather than at the source.
		var hugs = HugsTheArrow(node.Expression);
		var breakBeforeArrow = !hugs && context.AuthorBroke(node.ArrowToken.GetPreviousToken().Span.End, node.ArrowToken.SpanStart);
		var breakAfterArrow = context.AuthorBroke(node.ArrowToken.Span.End, node.Expression.SpanStart);

		var arrowLeadsTheBody = !hugs && (context.Options.WrapBeforeArrowWithExpressions || breakBeforeArrow);

		// A body the author put below the arrow stays as far in from the member's line as they put it,
		// as a value below `=` does. dotnet format leaves it one level in, two, or anywhere else, and
		// moves it as far as that line moves; breaking to one level in pulled a deeper body back — issue
		// #139. That includes a switch or query, whose braces and clauses follow it down rather than
		// hugging the arrow — issue #147.
		if (breakAfterArrow && !arrowLeadsTheBody)
		{
			ValueBelowOperator(node.ArrowToken, node.Expression, context);
			return;
		}

		ArrowAndBody(
			node.Parent,
			node.ArrowToken,
			default,
			node.Expression,
			breakBeforeArrow,
			context.AuthorJoined(node.ArrowToken.Span.End, node.Expression.SpanStart),
			context
		);
	}

	/// <summary>True for the bodies that hug an expression body's arrow rather than hang below it.</summary>
	private static bool HugsTheArrow(ExpressionSyntax body) => body is SwitchExpressionSyntax or QueryExpressionSyntax;

	/// <summary>
	/// Prints an expression body's arrow and the body after it: the one layout both a written arrow and an
	/// arrow a <c>csharp_style_expression_bodied_*</c> conversion synthesises go through.
	/// </summary>
	/// <remarks>
	/// <para>
	/// One layout for both, because the run after a conversion reads the arrow it wrote through
	/// <see cref="ArrowExpressionClause"/>. The conversion used to lay its body out in a group of its own,
	/// which put a switch below `=&gt;` where the next run hugged it to the arrow — issue #186, 216 files of
	/// the generated corpus that changed on a second pass.
	/// </para>
	/// <para>
	/// <paramref name="arrow"/> is the written arrow, or default for a synthesised one.
	/// <paramref name="throwKeyword"/> is set when the body is a <c>throw</c> statement being converted, so
	/// it prints as the <c>throw</c> expression the next run reads. <paramref name="startsOnArrowLine"/> is
	/// whether the author started the body on the arrow's line, or for a conversion on its keyword's line,
	/// which is the line the arrow takes over. Both predicates behind it answer false under deterministic
	/// layout.
	/// </para>
	/// </remarks>
	private static void ArrowAndBody(
		SyntaxNode? owner,
		SyntaxToken arrow,
		SyntaxToken throwKeyword,
		ExpressionSyntax expression,
		bool breakBeforeArrow,
		bool startsOnArrowLine,
		PrintContext context
	)
	{
		var arena = context.Arena;
		var throws = throwKeyword.RawKind != 0;
		var hugs = !throws && HugsTheArrow(expression);
		var arrowLeadsTheBody = !hugs && (context.Options.WrapBeforeArrowWithExpressions || breakBeforeArrow);

		if (!arrowLeadsTheBody)
			PrintArrow(arrow, context);

		// Narrower than an initializer's rule. dotnet format leaves `=> x switch { … }` level with
		// the member but indents `=> new() { … }` one further, so only the constructs that own a
		// whole block of their own hug here; an object or collection initializer does not.
		if (hugs)
		{
			// dotnet format anchors this to the indent of the line the *arrow* ends up on, which is
			// not the same as whether the parameter list wrapped — an earlier note here said it was,
			// and aiming an IfBreak at that list's group made both corpus files worse.
			//
			// The line the arrow lands on is the line the closing paren ended. A list that wrapped
			// with `)` on a line of its own leaves the arrow at the member's indent; one that wrapped
			// with `)` still hugging the last parameter leaves it a level deeper, and the body follows
			// it down. Read from the source, where the two are already distinguishable, rather than
			// from a layout being decided on this same run.
			// Where the `)` is left to the source, the source answers. Where an option forces it to
			// hug, the arrow is a level deeper exactly when the list breaks — which is this run's
			// decision, so it is asked of the list's own group rather than of the text.
			using (IndentToArrowLine(owner, context))
			{
				arena.Synthetic(SyntheticText.Space);
				Node.Print(expression, context);
			}

			return;
		}

		// Deliberately no "the author opened the body out, so keep the arrow inline" case here. It was
		// tried: it reads whether the expression spans lines, and Curb's own joining of a ternary
		// changes that answer, so the arrow sat at one indent on the first run and another on the
		// second — 217 further roslyn files that never settled. The trap in docs/layout-decisions.md,
		// walked straight into. Only the two arrow-adjacent breaks above are safe, because Curb
		// reproduces those exactly.
		//
		// What is safe is the other half of the same arrow-adjacent question: where the body starts,
		// not whether it spans lines. A body the author started on the arrow's line stays there. The
		// group below broke as soon as the body kept a break of its own, so `=> b ?` / `1 :` / `2`
		// gained a break after the arrow — issue #102.
		if (!arrowLeadsTheBody && startsOnArrowLine)
		{
			arena.Synthetic(SyntheticText.Space);
			// An object initializer's braces sit at the indent of the line the arrow landed on, as a switch's
			// do above, and that line is a level deeper when the `)` hugs the last parameter. Printed at the
			// member's level, dotnet format indented the braces and Curb took them back — issue #197.
			using (BracesFollowTheArrowLine(expression, context) ? IndentToArrowLine(owner, context) : arena.IndentIf(throws || HangsOnArrowLine(expression)))
				PrintArrowBody(throwKeyword, expression, context);
			return;
		}

		// An arrow the author put on a line of its own stays as far in from the member's line as they put it.
		// dotnet format leaves it at the member's column, one level in or anywhere else, and moves it only as
		// far as that line moves, as it does a `where` clause; breaking to one level in moved it (issue #329).
		// An arrow a conversion synthesises has no column to keep and takes the level below.
		if (breakBeforeArrow && arrow.RawKind != 0 && context.AuthorBroke(arrow.GetPreviousToken().Span.End, arrow.SpanStart))
		{
			// A trailing comment's own break lands at the ambient indent, and the aligned line keeps it, so the
			// ambient indent answers there: a level in for an arrow the author put further in than the line above,
			// the member's level otherwise.
			var previous = arrow.GetPreviousToken();
			using (arena.Group())
			using (arena.IndentIf(context.SourceIndent(arrow.SpanStart) > context.SourceIndent(previous.SpanStart)))
			using (AuthorClauseLine(arrow, context))
			{
				PrintArrow(arrow, context);
				arena.Synthetic(SyntheticText.Space);
				PrintArrowBody(throwKeyword, expression, context);
			}

			context.ExitContinuation();
			return;
		}

		using (arena.Group())
		using (arena.Indent())
		{
			// A soft line rather than a line: the caller has already put the space before the clause,
			// so flat this must collapse to nothing or the arrow ends up with two.
			if (arrowLeadsTheBody)
			{
				if (breakBeforeArrow)
					arena.HardLine();
				else
					arena.SoftLine();

				PrintArrow(arrow, context);
				arena.Synthetic(SyntheticText.Space);
			}
			else
			{
				arena.Line();
			}

			PrintArrowBody(throwKeyword, expression, context);
		}
	}

	/// <summary>A level of indent when the line an expression body's arrow lands on is deeper than the member.</summary>
	/// <remarks>
	/// Where the <c>)</c> is left to the source, the source answers. Where an option forces it to hug, the arrow
	/// is a level deeper exactly when the list breaks, which is this run's decision, so it is asked of the list's
	/// own group. A member with no parameters has no such group: the one in the context is an earlier member's.
	/// </remarks>
	private static DocScope IndentToArrowLine(SyntaxNode? owner, PrintContext context)
	{
		var parameters = ParameterListOf(owner);
		if (parameters is not { Parameters.Count: > 0 })
			return default;

		var forced = context.Options.WrapBeforeDeclarationRpar;
		return forced == false
			? context.Arena.IndentIfBroken(context.ParameterListGroup)
			: context.Arena.IndentIf(forced is null && ClosingParenHugsTheLastParameter(parameters, context));
	}

	/// <summary>True for a body on the arrow's line whose braces dotnet format places from that line's indent.</summary>
	/// <remarks>
	/// Array and collection initializers are the exception: dotnet format leaves those where the author put them.
	/// </remarks>
	private static bool BracesFollowTheArrowLine(ExpressionSyntax body, PrintContext context) => body switch
	{
		BaseObjectCreationExpressionSyntax { Initializer: { } initializer } => initializer.IsKind(SyntaxKind.ObjectInitializerExpression),
		AnonymousObjectCreationExpressionSyntax or WithExpressionSyntax => true,
		IsPatternExpressionSyntax { Pattern: RecursivePatternSyntax { PropertyPatternClause: not null } } => true,
		AssignmentExpressionSyntax assignment => BracesFollowTheArrowLine(assignment.Right, context),
		AwaitExpressionSyntax awaited => BracesFollowTheArrowLine(awaited.Expression, context),
		CastExpressionSyntax cast => BracesFollowTheArrowLine(cast.Expression, context),
		ThrowExpressionSyntax thrown => BracesFollowTheArrowLine(thrown.Expression, context),
		BinaryExpressionSyntax binary => context.AuthorJoined(binary.SpanStart, binary.Right.SpanStart) && BracesFollowTheArrowLine(binary.Right, context),
		ConditionalExpressionSyntax conditional =>
			context.AuthorJoined(conditional.SpanStart, conditional.WhenTrue.SpanStart) &&
				(BracesFollowTheArrowLine(conditional.WhenTrue, context) || BracesFollowTheArrowLine(conditional.WhenFalse, context)),
		MemberAccessExpressionSyntax access => BracesFollowTheArrowLine(access.Expression, context),
		InvocationExpressionSyntax invocation =>
			BracesFollowTheArrowLine(invocation.Expression, context) ||
				(invocation.ArgumentList.Arguments is [.., var last] && context.AuthorJoined(invocation.SpanStart, last.SpanStart) && BracesFollowTheArrowLine(
					last.Expression,
					context
				)),
		_ => false,
	};

	/// <summary>The written arrow, or a synthesised one where <paramref name="arrow"/> is default.</summary>
	private static void PrintArrow(SyntaxToken arrow, PrintContext context)
	{
		if (arrow.RawKind != 0)
			TokenPrinter.Print(arrow, context);
		else
			context.Arena.Synthetic(CSharpSyntheticText.Arrow);
	}

	/// <summary>The body after an arrow; a converted <c>throw</c> statement prints as a throw expression would.</summary>
	private static void PrintArrowBody(SyntaxToken throwKeyword, ExpressionSyntax expression, PrintContext context)
	{
		if (throwKeyword.RawKind != 0)
		{
			TokenPrinter.Print(throwKeyword, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		Node.Print(expression, context);
	}

	/// <summary>
	/// True when the owner's parameter list wrapped but kept its <c>)</c> beside the last parameter.
	/// </summary>
	/// <remarks>
	/// Which is the one shape that leaves an expression body's arrow a level deeper than the member,
	/// and so the one shape where dotnet format puts a switch or query body a level deeper too.
	/// </remarks>
	private static bool ClosingParenHugsTheLastParameter(ParameterListSyntax parameters, PrintContext context)
	{
		if (!SpansLines(parameters, context))
			return false;

		return context.AuthorJoined(parameters.Parameters[^1].Span.End, parameters.CloseParenToken.SpanStart);
	}

	private static ParameterListSyntax? ParameterListOf(SyntaxNode? owner) => owner switch
	{
		MethodDeclarationSyntax method => method.ParameterList,
		LocalFunctionStatementSyntax local => local.ParameterList,
		ConstructorDeclarationSyntax constructor => constructor.ParameterList,
		OperatorDeclarationSyntax op => op.ParameterList,
		ConversionOperatorDeclarationSyntax conversion => conversion.ParameterList,
		_ => null,
	};

	/// <summary>A declaration's <c>&lt;T, U&gt;</c>.</summary>
	/// <remarks>
	/// A line the author broke stays broken, at the column they gave it, as in a type argument list.
	/// Moved a level in from the declaration instead, it shifted the <c>where</c> clause below it by as much,
	/// since that clause keeps its offset from the line above.
	/// </remarks>
	public static void TypeParameterList(TypeParameterListSyntax node, PrintContext context)
	{
		var register = ClaimLinesAsWritten(node, context);
		TokenPrinter.Print(node.LessThanToken, context);

		var previousEnd = node.LessThanToken.Span.End;
		for (var i = 0; i < node.Parameters.Count; i++)
		{
			LineAsWritten(previousEnd, node.Parameters[i].GetFirstToken(), register, context);
			Node.Print(node.Parameters[i], context);
			previousEnd = node.Parameters[i].Span.End;
			if (i >= node.Parameters.SeparatorCount)
				continue;
			var separator = node.Parameters.GetSeparator(i);
			LineAsWritten(previousEnd, separator, register, context);
			TokenPrinter.Print(separator, context);
			previousEnd = separator.Span.End;
			if (register < 0 || !context.AuthorBroke(previousEnd, node.Parameters[i + 1].SpanStart))
				context.Arena.Synthetic(SyntheticText.Space);
		}

		LineAsWritten(previousEnd, node.GreaterThanToken, register, context);
		TokenPrinter.Print(node.GreaterThanToken, context);
		ReleaseLinesAsWritten(register, context);
	}

	public static void TypeParameter(TypeParameterSyntax node, PrintContext context)
	{
		PrintInlineAttributeLists(node.AttributeLists, context);

		// `in` / `out` variance; without the space this becomes part of the parameter's name.
		if (node.VarianceKeyword.RawKind != 0)
		{
			TokenPrinter.Print(node.VarianceKeyword, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		TokenPrinter.Print(node.Identifier, context);
	}

	/// <summary>A method's, constructor's, delegate's, lambda's or type's <c>(int x, int y)</c>.</summary>
	/// <remarks>
	/// A line the author broke stays at the column they gave it, and moves only as far as the line the list
	/// starts on moved, as a type parameter list's does. Moved a level in from the declaration instead, it
	/// shifted a <c>where</c> clause or an expression body below it by as much, since those keep their
	/// offset from the line above.
	/// </remarks>
	public static void ParameterList(ParameterListSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		// Claimed ahead of the `(`: a trailing `// note` on it ends the line, and an anchor after that
		// would measure the next line, which nothing has been written to yet.
		var register = node.Parameters.Count > 0 ? ClaimLinesAsWritten(node, context) : -1;
		TokenPrinter.Print(node.OpenParenToken, context);

		// An empty list has no group, and must not leave the previous member's in place: a body would read
		// whether that list wrapped, and `void O() { }` after a wrapped `M(int x,` moved below its
		// signature (issue #287).
		context.ParameterListGroup = 0;

		if (node.Parameters.Count > 0)
		{
			var asWritten = register >= 0;

			// Named, so an expression body hanging off this list can indent against whether it wrapped.
			var group = arena.NextGroupId();
			context.ParameterListGroup = group;

			using (arena.Group(group))
			{
				// A count, not a column: csharp_max_formal_parameters_on_line asks whether there are
				// too many parameters rather than whether the line is too long, so it breaks the
				// group outright instead of leaving it to fit measurement. chop_always is the same
				// decision with no count to reach.
				if (
					context.Options.WrapParametersStyle == WrapStyle.ChopAlways ||
					(context.Options.MaxParametersOnLine is { } limit && node.Parameters.Count > limit)
				)
					arena.BreakParent();

				using (arena.Indent())
				{
					if (asWritten)
						ParametersAsWritten(node.OpenParenToken, node.Parameters, register, context);
					else
					{
						Spacing.InsideDeclarationParensBreakable(context);
						PrintSeparated(node.Parameters, context, fill: context.Options.WrapParametersStyle == WrapStyle.WrapIfLong);
					}
				}

				// csharp_wrap_before_declaration_rpar takes the decision away from both the author and
				// reflow when it is set: a breakable line puts the `)` on its own whenever the list
				// breaks, and the plain spacing keeps it beside the last parameter whatever happens.
				var rpar = context.Options.WrapBeforeDeclarationRpar;
				if (rpar == true || (rpar is null && !asWritten))
					Spacing.InsideDeclarationParensBreakable(context);
				else if (rpar == false)
					Spacing.InsideDeclarationParens(context);
				else if (!LineAsWritten(node.Parameters[^1].Span.End, node.CloseParenToken, register, context))
					Spacing.InsideDeclarationParens(context);
			}
		}
		else
			Spacing.InsideEmptyDeclarationParens(context);

		TokenPrinter.Print(node.CloseParenToken, context);
		ReleaseLinesAsWritten(register, context);
	}

	/// <summary>
	/// The parameters of a list the author broke, each line they broke at the column they gave it, moved
	/// as far as the line the list starts on moved, and a comma they put first on its line kept there.
	/// </summary>
	/// <remarks>
	/// Shared by a parenthesized and a bracketed list. A parameter's own lines, an attribute's arguments
	/// or a default value's, sit as far in from its line as they would from the list's level.
	/// </remarks>
	private static void ParametersAsWritten(SyntaxToken open, SeparatedSyntaxList<ParameterSyntax> parameters, int register, PrintContext context)
	{
		var offset = int.MinValue;
		if (context.AuthorBroke(open.Span.End, parameters[0].SpanStart))
			offset = ContinuationLine(parameters[0].GetFirstToken(), register, context);
		else if (open.IsKind(SyntaxKind.OpenBracketToken))
			Spacing.InsideBrackets(context);
		else
			Spacing.InsideDeclarationParens(context);

		for (var i = 0; i < parameters.Count; i++)
		{
			var parameter = parameters[i];
			using (offset == int.MinValue ? default : context.Arena.AlignedIndent(register, offset))
				Node.Print(parameter, context);

			if (i >= parameters.SeparatorCount)
				continue;

			var previousEnd = parameter.Span.End;
			var separator = parameters.GetSeparator(i);
			if (context.AuthorBroke(previousEnd, separator.SpanStart))
				offset = ContinuationLine(separator, register, context);
			else
				Spacing.BeforeComma(context);
			TokenPrinter.Print(separator, context);

			var next = parameters[i + 1];
			if (context.AuthorJoined(separator.Span.End, next.SpanStart))
				Spacing.AfterComma(context);
			else
				offset = MemberContinuationLine(separator.Span.End, next, register, context);
		}
	}

	public static void Parameter(ParameterSyntax node, PrintContext context)
	{
		var register = AttributesAsWritten(node.AttributeLists, context);

		// `this ref readonly` is the only order the grammar allows, so this is not a preference.
		PrintModifiers(node.Modifiers, context, reorder: false);

		if (node.Type is not null)
		{
			Node.Print(node.Type, context);

			// A union's case types are parameters with a type and no name: `union U(A, B)`.
			if (node.Identifier.RawKind != 0)
				context.Arena.Synthetic(SyntheticText.Space);
		}

		TokenPrinter.PrintIfPresent(node.Identifier, context);

		// EqualsValueClause supplies its own leading space.
		Node.Print(node.Default, context);

		if (register >= 0)
			context.ExitContinuation();
	}

	/// <summary>
	/// A parameter's attributes, each section and the rest of the parameter on a line of its own where the
	/// author put it there, at the column they gave it. Returns the register that cost, or -1.
	/// </summary>
	/// <remarks>
	/// Joining them lengthened a line the author had wrapped on purpose (issues #257, #363). Those lines do not
	/// move with the parameter's first line: dotnet format leaves them at their own column, however far that
	/// line moved. The caller owes <see cref="PrintContext.ExitContinuation"/> for a register it was given.
	/// </remarks>
	private static int AttributesAsWritten(SyntaxList<AttributeListSyntax> attributeLists, PrintContext context)
	{
		if (attributeLists.Count == 0)
			return -1;

		var first = attributeLists[0];
		var rest = attributeLists[^1].GetLastToken().GetNextToken();
		if (!context.AuthorBroke(first.Span.End, rest.SpanStart))
		{
			PrintInlineAttributeLists(attributeLists, context);
			return -1;
		}

		var register = context.EnterContinuation();
		context.Arena.SourceColumnAnchor(register);
		Node.Print(first, context);
		for (var i = 1; i < attributeLists.Count; i++)
		{
			// Sections that share a line stay glued, as PrintInlineAttributeLists glues them.
			LineAsWritten(attributeLists[i - 1].Span.End, attributeLists[i].GetFirstToken(), register, context);
			Node.Print(attributeLists[i], context);
		}

		if (!LineAsWritten(attributeLists[^1].Span.End, rest, register, context))
			context.Arena.Synthetic(SyntheticText.Space);
		return register;
	}

	/// <summary>
	/// A declaration's type and the space after it, or the line the author broke there, at the column they
	/// gave what follows, moved as far as the type's line moved.
	/// </summary>
	/// <remarks>
	/// dotnet format leaves a break between a member's type and its name alone, and Curb joined it
	/// (issue #365). The register is captured before the type, as a trailing comment after it leaves no
	/// line open to measure. Under deterministic layout nothing is broken as written, so this is the space.
	/// </remarks>
	private static void DeclarationType(TypeSyntax type, PrintContext context)
	{
		var next = type.GetLastToken().GetNextToken();
		if (!context.AuthorBroke(type.Span.End, next.SpanStart))
		{
			Node.Print(type, context);
			context.Arena.Synthetic(SyntheticText.Space);
			return;
		}

		var register = context.EnterContinuation();
		context.Arena.LineShiftAnchor(register);
		Node.Print(type, context);
		ContinuationLine(next, register, context);
		context.ExitContinuation();
	}

	public static void Block(BlockSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		// A block inside a case label, a lambda's in a `when` clause, holds statements, and dotnet format
		// measures their continuation lines from their own lines rather than from the switch.
		var outerLabelAnchor = context.CaseLabelContinuation;
		context.CaseLabelContinuation = -1;

		TokenPrinter.Print(node.OpenBraceToken, context);

		using (arena.Indent(context.Options.IndentBlockContents ? 1 : 0))
		{
			var previousEnd = node.OpenBraceToken.Span.End;
			StatementSyntax? previousStatement = null;
			foreach (var statement in node.Statements)
			{
				// One walk down to the statement's first token serves both the blank-line measurement and
				// the region and comment checks below; EffectiveStart would walk it again.
				var statementFirstToken = statement.GetFirstToken(includeZeroWidth: true);
				var start = EffectiveTriviaStart(statementFirstToken.Span.Length > 0 ? statementFirstToken : statement.GetFirstToken());

				// `int y = 1; int z = 2;` — two statements the author put on one line stay there
				// under csharp_preserve_single_line_statements.
				if (context.Options.PreserveSingleLineStatements && previousEnd != node.OpenBraceToken.Span.End && context.AuthorJoined(previousEnd, start))
				{
					arena.Synthetic(SyntheticText.Space);
					Node.Print(statement, context);
					previousEnd = statement.Span.End;
					previousStatement = statement;
					continue;
				}

				// Reindent rather than OnlyIfNotAtLineStart. A trailing `// note` on a braceless `if`
				// body ends its own line from inside that body's indent, so the next statement
				// started already indented and came out a level too deep. Reindent trims whatever
				// was left and re-emits this block's own indent, whoever wrote the line ending.
				arena.HardLine(DocFlags.Reindent);
				// Skipped when the statement's own leading trivia starts with a region boundary — the
				// same double-count risk as the closing-brace gaps above, just one statement over:
				// EffectiveStart(statement) measures to a #region/#endregion sitting in front of it,
				// so this would otherwise run its own at-most-one blank line ahead of
				// TokenPrinter.PrintLeadingTrivia's exact-count force, reached moments later inside
				// Node.Print(statement, context). Also skipped, for the identical reason, when it
				// starts with a `//` comment and csharp_blank_lines_before_single_line_comment is
				// set — this floor (up to keep_blank_lines_in_code) would otherwise run ahead of
				// TokenPrinter's own floor for the same gap and the two would stack.
				if (
					!NextStartsWithRegionBoundary(statementFirstToken) &&
					!(context.Options.BlankLinesBeforeSingleLineComment > 0 && NextStartsWithSingleLineComment(statementFirstToken))
				)
				{
					// csharp_remove_blank_lines_near_braces_in_code: the very first statement's gap is
					// forced to exactly zero by default, the same relationship BlankLinesInsideType has
					// to a type body's first member — overriding StatementSeparationMinimum entirely
					// rather than layering under it, since a blank line an author left directly under
					// `{` is exactly the "accidental, not deliberate" case the option exists to strip.
					// Forcing zero is safe regardless of what follows, comment included: only a forced
					// *positive* minimum can disrupt a comment's own alignment (see NextStartsWithComment
					// below), and zero never adds anything for that alignment check to disagree about.
					if (previousStatement is null && context.Options.RemoveBlankLinesNearBracesInCode)
						context.BlankLines(0);
					else
					{
						// The statement-level minimum is skipped, not merely floored to it, when a comment
						// sits in front — see NextStartsWithComment for why forcing one in there is unsafe
						// regardless of what the comment turns out to be.
						// Nothing is forced under the opening brace either: a minimum is about the gap to a neighbouring
						// statement, and there is none, so only the author's own blank line (capped) survives there.
						var minimum = previousStatement is null || NextStartsWithComment(statementFirstToken)
							? 0
							: StatementSeparationMinimum(previousStatement, statement, context);
						context.BlankLines(context.CodeSeparation(previousEnd, start, minimum));
					}
				}
				Node.Print(statement, context);
				previousEnd = statement.Span.End;
				previousStatement = statement;
			}

			// Trivia attached to the closing brace belongs with the statements it follows, not with
			// the brace, and the blank line above it is preserved like any other separator. A whole
			// `#if` block whose branch is disabled arrives here too, since none of it is parsed.
			// Skipped when a region boundary follows — see the type-body closing brace above for why.
			if (TokenPrinter.HasLeadingContent(node.CloseBraceToken))
			{
				if (!NextStartsWithRegionBoundary(node.CloseBraceToken))
				{
					arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
					if (context.BlankLinesBetween(previousEnd, EffectiveTriviaStart(node.CloseBraceToken)) > 0)
						arena.HardLine();
				}
				TokenPrinter.PrintLeadingTrivia(node.CloseBraceToken, context, trailingBreak: false);
			}
			else if (!context.Options.RemoveBlankLinesNearBracesInCode && previousStatement is not null)
			{
				// A blank line the author left above the closing brace, when nothing is asked to remove it.
				var kept = context.CodeSeparation(previousEnd, node.CloseBraceToken.SpanStart);
				if (kept > 0)
				{
					arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
					context.BlankLines(kept);
				}
			}
		}

		// A lambda's closing brace lines up with its opening one under csharp_indent_braces as well: dotnet
		// format does not apply the option to a lambda's block at all. An anonymous method's still takes it.
		using (arena.IndentIf(context.Options.IndentBraces && node.Parent is not LambdaExpressionSyntax))
		{
			arena.HardLine(DocFlags.Reindent);
			TokenPrinter.PrintWithoutLeadingTrivia(node.CloseBraceToken, context);
		}

		context.CaseLabelContinuation = outerLabelAnchor;
	}

	public static void ExpressionStatement(ExpressionStatementSyntax node, PrintContext context)
	{
		Node.Print(node.Expression, context);
		TokenPrinter.Print(node.SemicolonToken, context);
	}

	public static void ReturnStatement(ReturnStatementSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.ReturnKeyword, context);
		if (node.Expression is not null)
			ValueAfterKeyword(node.ReturnKeyword, node.Expression, context);
		TokenPrinter.Print(node.SemicolonToken, context);
	}

	public static void InvocationExpression(InvocationExpressionSyntax node, PrintContext context)
	{
		if (TryPrintChain(node, context))
			return;

		Node.Print(node.Expression, context);
		Spacing.BeforeCallParens(context);
		Node.Print(node.ArgumentList, context);
	}

	public static void MemberAccessExpression(MemberAccessExpressionSyntax node, PrintContext context)
	{
		if (TryPrintChain(node, context))
			return;

		Node.Print(node.Expression, context);
		Spacing.BeforeDot(context);
		TokenPrinter.Print(node.OperatorToken, context);
		Spacing.AfterDot(context);
		Node.Print(node.Name, context);
	}

	public static void ArgumentList(ArgumentListSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		// A sole argument that brings its own braces positions its own contents — `Returns(new C
		// { … })`, `Select(x => { … })` — so the list has nothing to lay out and adding its indent
		// would push those contents a level right of where dotnet format puts them.
		//
		// Only for a construct that brings its own block. Extending this to any argument the author
		// happened to spread over lines drops the group as well as the indent, leaving a long
		// argument no break opportunity at all — it came back out as one over-long line, which the
		// next run then broke again.
		//
		// Both hugging paths print the list's ends joined, so a list the author broke after `(` or
		// before `)` goes the ordinary way, which keeps those breaks: `Register(` / `() =>` was joined
		// onto one line (issue #135). A break between two arguments is left to the hugging path, which
		// keeps one a trailing comment forces at the column the author had; the ordinary path would
		// move that argument to the list's level.
		//
		// Both gaps lie between the parentheses, so a list kept on one line answers without reading the
		// arguments' spans.
		var hugs = node.Arguments.Count > 0 &&
			(!context.AuthorBroke(node.OpenParenToken.Span.End, node.CloseParenToken.SpanStart) ||
				(!context.AuthorBroke(node.OpenParenToken.Span.End, node.Arguments[0].SpanStart) &&
					!context.AuthorBroke(node.Arguments[^1].Span.End, node.CloseParenToken.SpanStart)));
		var hugsOwnBlock = hugs && node.Arguments.Count == 1 && EndsWithOwnBlock(node.Arguments[0].Expression);

		// Several arguments where the LAST is a genuinely block-bodied callback — `On("click", () =>
		// { … })` — hug it the same way a sole argument would: the leading arguments print flat and
		// comma-separated, then the callback's own block supplies the break, with no list group or
		// indent wrapping the whole thing. EndsWithBlockBodiedCallback rather than the broader
		// EndsWithOwnBlock above: with several arguments already inline, only a genuine block
		// guarantees a break exists to hug against — a `with` or object initializer tail could still
		// print flat and would leave the list with no break opportunity of its own.
		var hugsCallback = hugs && node.Arguments.Count > 1 && EndsWithBlockBodiedCallback(node.Arguments[^1].Expression);

		// Captured ahead of the `(`: a trailing `// note` on it ends the line, and an anchor after that
		// would measure the next line, which nothing has been written to yet.
		var lineShift = hugsOwnBlock || hugsCallback
			? -1
			: EnterArgumentLines(node.Arguments, node.OpenParenToken.Span.End, node.CloseParenToken.SpanStart, context);
		TokenPrinter.Print(node.OpenParenToken, context);

		if (hugsOwnBlock)
		{
			Spacing.InsideCallParens(context);
			context.OwnBlockGroup = 0;
			Node.Print(node.Arguments[0], context);
			Spacing.InsideCallParens(context);
			TokenPrinter.Print(node.CloseParenToken, context);

			// This path opens no group of its own, so a trailing initializer on the creation aims at the
			// argument's instead: `new HttpClient(new SocketsHttpHandler { … }) { Timeout = t }` puts its
			// outer brace on a line of its own exactly when the inner one opened out.
			context.ArgumentListGroup = context.OwnBlockGroup;
			return;
		}

		if (hugsCallback)
		{
			HugTrailingCallback(node, context);
			return;
		}

		// Named so that an initializer hanging off the creation this list belongs to can put its brace
		// on its own line exactly when this list wrapped. Published on the way out rather than on the
		// way in: these lists nest, and it is the outermost one the creation is asking about.
		var group = arena.NextGroupId();

		if (node.Arguments.Count > 0)
		{
			var asWritten = SpansLines(node, context);

			using (arena.Group(group))
			{
				// chop_always is the same decision as the count with no count to reach. Deterministic
				// mode only — the binder drops it otherwise, and records why.
				if (
					context.Options.WrapArgumentsStyle == WrapStyle.ChopAlways ||
					(context.Options.MaxArgumentsOnLine is { } limit && node.Arguments.Count > limit)
				)
					arena.BreakParent();

				using (arena.Indent())
				{
					var offset = int.MinValue;
					if (!asWritten)
						Spacing.InsideCallParensBreakable(context);
					else if (context.AuthorBroke(node.SpanStart, node.Arguments[0].SpanStart))
						offset = ContinuationLine(node.Arguments[0].GetFirstToken(), lineShift, context);
					else
						Spacing.InsideCallParens(context);

					PrintSeparated(
						node.Arguments,
						context,
						asWritten,
						node.OpenParenToken.Span.End,
						fill: context.Options.WrapArgumentsStyle == WrapStyle.WrapIfLong,
						lineShift,
						offset
					);
				}

				var rpar = context.Options.WrapBeforeInvocationRpar;
				if (rpar == true || (rpar is null && !asWritten))
					Spacing.InsideCallParensBreakable(context);
				else if (rpar == false)
					Spacing.InsideCallParens(context);
				else if (context.AuthorBroke(node.Arguments[^1].Span.End, node.Span.End))
					ContinuationLine(node.CloseParenToken, lineShift, context);
				else
					Spacing.InsideCallParens(context);
			}

			if (lineShift >= 0)
				context.ExitContinuation();
		}
		else
			Spacing.InsideEmptyCallParens(context);

		TokenPrinter.Print(node.CloseParenToken, context);
		context.ArgumentListGroup = node.Arguments.Count > 0 ? group : (ushort)0;
	}

	/// <summary>
	/// Prints an argument list whose last argument is a block-bodied callback, hugging the callback's
	/// block rather than wrapping the list in a group and an indent.
	/// </summary>
	/// <remarks>
	/// A break the author put between two arguments stays, and the argument after it keeps the column
	/// the author gave it, moved as far as the line the list starts on moved — where dotnet format
	/// leaves it. Joining those arguments onto the first line left the callback's block below a line
	/// it no longer started on (issue #144). The column comes from the line-shift anchor rather than
	/// the list's level: the ordinary path's level moved an argument the author placed after a
	/// trailing comment.
	/// </remarks>
	private static void HugTrailingCallback(ArgumentListSyntax node, PrintContext context)
	{
		var arena = context.Arena;
		var arguments = node.Arguments;

		var register = -1;
		for (var i = 0; i < arguments.Count - 1; i++)
		{
			if (!context.AuthorBroke(arguments[i].Span.End, arguments[i + 1].SpanStart))
				continue;

			register = context.EnterContinuation();
			arena.LineShiftAnchor(register);
			break;
		}

		Spacing.InsideCallParens(context);

		// The column the current argument's line was aligned to, once a break has moved it.
		var offset = int.MinValue;
		for (var i = 0; i < arguments.Count; i++)
		{
			if (i == arguments.Count - 1)
				context.OwnBlockGroup = 0;

			// An argument on a line the author broke to sits as far in from that line as it would from
			// the indent, as a chain operand does after its continuation line. Its own continuation
			// lines keep their offset from it, as they would in an ordinary list: `Make(1,` / `2)`
			// put the `2` a level in from the argument however far right the author had aligned it.
			// Every argument line moved as far as the list's line did, so the list's register holds
			// the shift for each of them.
			var value = arguments[i].Expression;
			using (offset == int.MinValue ? default : arena.AlignedIndent(register, offset))
				PrintKeepingContinuation(arguments[i], !EndsWithOwnBlock(value) && IndentsOwnContinuation(value), context, register);

			if (i == arguments.Count - 1)
				break;

			// A comma first on its line stays there, as in an ordinary list (issue #269).
			var separator = arguments.GetSeparator(i);
			if (register >= 0 && context.AuthorBroke(arguments[i].Span.End, separator.SpanStart))
				offset = ContinuationLine(separator, register, context);
			else
				Spacing.BeforeComma(context);
			TokenPrinter.Print(separator, context);

			if (register >= 0 && context.AuthorBroke(separator.Span.End, arguments[i + 1].SpanStart))
				offset = ContinuationLine(arguments[i + 1].GetFirstToken(), register, context);
			else
				Spacing.AfterComma(context);
		}

		if (register >= 0)
			context.ExitContinuation();

		Spacing.InsideCallParens(context);
		TokenPrinter.Print(node.CloseParenToken, context);
		context.ArgumentListGroup = context.OwnBlockGroup;
	}

	public static void Argument(ArgumentSyntax node, PrintContext context)
	{
		if (node.NameColon is not null)
		{
			Tokens(node.NameColon, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}
		if (node.RefKindKeyword.RawKind != 0)
		{
			TokenPrinter.Print(node.RefKindKeyword, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		Node.Print(node.Expression, context);
	}

	/// <summary>
	/// Emits every token of a node in order, with its trivia, and no layout decisions.
	/// </summary>
	/// <remarks>
	/// This concatenates tokens with NO separator, so it is correct only where no interior space is
	/// significant: dotted names, type parameter lists, literals, <c>name:</c> labels. Using it on
	/// anything containing a keyword produces garbage — <c>where T : class</c> would come out as
	/// <c>whereT:class</c>. Everything else goes through <see cref="Node.Print"/>, which falls back
	/// to emitting the node verbatim.
	/// </remarks>
	public static void Tokens(SyntaxNode? node, PrintContext context)
	{
		if (node is null)
			return;

		var previousEnd = -1;
		var previousLast = '\0';

		foreach (var token in node.DescendantTokens())
		{
			if (token.Span.Length == 0)
				continue;

			GuardAgainstWelding(node, token, previousEnd, previousLast, context);
			TokenPrinter.Print(token, context);

			previousEnd = token.Span.End;
			previousLast = context.Text[token.Span.End - 1];

			// Separators still need their space; csharp_space_after_comma will govern this once the
			// option is wired up, and its default is true.
			if (!token.IsKind(SyntaxKind.CommaToken))
				continue;

			context.Arena.Synthetic(SyntheticText.Space);
			previousLast = ' ';
		}
	}

	/// <summary>
	/// Emits the <c>I.</c> of an explicit interface implementation on a method, property, event or indexer.
	/// </summary>
	/// <remarks>
	/// The token path keeps the author's layout and covers the common dotted or generic name, but a named
	/// tuple in a type argument (<c>I&lt;(int V1, int V2)&gt;.Test()</c>) welds to <c>intV1</c> there, so that
	/// shape goes to the real name printer — the same split <see cref="UsingDirective(UsingDirectiveSyntax, PrintContext, int)"/>
	/// makes.
	/// </remarks>
	private static void ExplicitInterfaceSpecifier(ExplicitInterfaceSpecifierSyntax node, PrintContext context)
	{
		if (!ContainsTupleType(node.Name))
		{
			Tokens(node, context);
			return;
		}

		Node.Print(node.Name, context);
		TokenPrinter.Print(node.DotToken, context);
	}

	/// <summary>
	/// True if <paramref name="node"/> or anything beneath it is a tuple type.
	/// </summary>
	/// <remarks>
	/// Only called on a <see cref="NameSyntax"/> about to go through <see cref="Tokens"/>, to rule out
	/// the one shape that helper cannot space correctly — see the callers in
	/// <see cref="UsingDirective(UsingDirectiveSyntax, PrintContext, int)"/> and
	/// <see cref="ExplicitInterfaceSpecifier"/>. A plain dotted name never nests one, so this walk only
	/// ever runs its full length on a generic argument list, which is rare enough on either name that a
	/// real printer being correct matters more than this being free.
	/// </remarks>
	private static bool ContainsTupleType(SyntaxNode node)
	{
		foreach (var descendant in node.DescendantNodesAndSelf())
		{
			if (descendant.IsKind(SyntaxKind.TupleType))
				return true;
		}
		return false;
	}

	/// <summary>
	/// Fails loudly when <see cref="Tokens"/> is used somewhere it would merge two tokens.
	/// </summary>
	/// <remarks>
	/// Three content bugs have come from this helper: <c>out var</c> became <c>outvar</c>,
	/// <c>out TGrouping</c> became <c>outTGrouping</c>, and <c>case Colour.Red</c> became
	/// <c>caseColour.Red</c>. Each was caught downstream by the re-parse comparer, after the fact.
	/// This turns the next one into an immediate, located failure naming the node that needs a real
	/// printer. Debug-only: the release path pays nothing.
	/// </remarks>
	[Conditional("DEBUG")]
	private static void GuardAgainstWelding(SyntaxNode node, SyntaxToken token, int previousEnd, char previousLast, PrintContext context)
	{
		if (previousEnd < 0 || token.SpanStart <= previousEnd)
			return;

		if (!WeldDetector.CanWeld(previousLast, context.Text[token.SpanStart]))
			return;

		throw new InvalidOperationException(
			$"Printers.Tokens would merge '{previousLast}' and '{context.Text[token.SpanStart]}' in a " +
				$"{node.Kind()}; it emits tokens with no separator and is only safe where the source had " +
				"none either. This node needs a printer of its own."
		);
	}

	/// <summary>Emits attribute lists, each on its own line above the declaration.</summary>
	/// <summary>
	/// Emits attribute sections that share a line with what they decorate.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Consecutive sections are glued — <c>[A][property: B] int x</c>, not <c>[A] [B]</c> — and only
	/// the last is followed by a space, to part it from what it decorates.
	/// </para>
	/// <para>
	/// Not configurable, and it was tried. ReSharper offers
	/// <c>space_between_attribute_sections</c> and defaults it the other way, but <c>dotnet format</c>
	/// does not merely decline to add the space — it actively removes one that is there. An option for
	/// it would therefore not be a fixed point, and Format Document would undo it on every save, which
	/// is the one thing Curb's defaults exist to prevent. Glued is the only safe answer here.
	/// </para>
	/// </remarks>
	private static void PrintInlineAttributeLists(SyntaxList<AttributeListSyntax> attributeLists, PrintContext context)
	{
		if (attributeLists.Count == 0)
			return;

		foreach (var attributeList in attributeLists)
			Node.Print(attributeList, context);

		context.Arena.Synthetic(SyntheticText.Space);
	}

	/// <summary>
	/// Prints one member, inside a group when something needs to measure the whole of it.
	/// </summary>
	/// <remarks>
	/// The group exists for <c>csharp_place_*_attribute_on_same_line = if_owner_is_single_line</c> and
	/// nothing else, so it is opened only when that value is actually configured. A group changes which
	/// decision the plain lines inside it resolve against, and paying that for every member of every file
	/// to serve one option is the wrong trade — it also means the default configuration emits byte-for-byte
	/// the document it emitted before this family existed.
	/// </remarks>
	private static void PrintMember(MemberDeclarationSyntax member, PrintContext context)
	{
		if (!context.Options.MeasuresWholeMembers)
		{
			Node.Print(member, context);
			return;
		}

		var group = context.Arena.NextGroupId();
		context.MemberGroup = group;

		using (context.Arena.Group(group))
			Node.Print(member, context);
	}

	/// <summary>
	/// Emits a member's attribute sections and whatever separates them from the member.
	/// </summary>
	/// <remarks>
	/// The <c>csharp_place_*_attribute_on_same_line</c> family lives here rather than in each of the
	/// fourteen printers that has attributes: the owning node says which of the four keys applies, so
	/// wiring a new member kind into the family is a line in <see cref="PlacementFor"/> rather than a hunt.
	/// </remarks>
	private static void PrintAttributeLists(SyntaxList<AttributeListSyntax> attributeLists, PrintContext context)
	{
		if (attributeLists.Count == 0)
			return;

		// Consumed once, by the member it was set for — see PrintContext.MemberGroup.
		var memberGroup = context.MemberGroup;
		context.MemberGroup = 0;

		var placement = PlacementFor(attributeLists[0].Parent, context);
		var arena = context.Arena;

		for (var i = 0; i < attributeLists.Count; i++)
		{
			Node.Print(attributeLists[i], context);

			// Between two sections, never a space: dotnet format *removes* it and writes `[A][B]`, which is
			// one of the few layout questions it decides rather than declines — hence no option for it, and
			// hence ten corpus files lost to putting a space here.
			//
			// Whether the sections share a line at all is the same question as whether the attribute joins
			// the member, so it is aimed at the same group. Answering it separately collapsed a `[Theory]`
			// with nine `[InlineData]`s onto one line, which dotnet format then took apart again — it only
			// closes up a gap between sections already sharing a line, it never moves them onto one.
			var last = i == attributeLists.Count - 1;

			switch (placement)
			{
				// One decision for the whole unit. Between sections a bare aimed line, so they glue when the
				// unit is flat; before the member a space as well, which the break trims back off when it
				// fires — the same pairing the trailing-initializer brace uses. An aimed line is left out of
				// break propagation, so none of this can force the group it is asking about to break.
				case AttributePlacement.IfOwnerIsSingleLine when memberGroup != 0:
					if (last)
						arena.Synthetic(SyntheticText.Space);
					arena.LineIfBroken(memberGroup);
					break;

				// OwnLine, and the fallback for a member with no group of its own — a local function nested in
				// a method body, which has attributes but is not printed through PrintMember.
				default:
					arena.HardLine();
					break;
			}
		}
	}

	/// <summary>Which of the four <c>place_*_attribute_on_same_line</c> keys governs this owner.</summary>
	/// <remarks>
	/// The groupings are Roslyn's and ReSharper's, not Curb's: a local function answers to the method key
	/// for the same reason it answers to <c>csharp_style_expression_bodied_local_functions</c>' sibling,
	/// and an indexer to the property key because that is how dotnet format treats it everywhere else.
	/// Anything unlisted keeps its own line — types and accessors are there deliberately, because dotnet
	/// format moves those onto their own line and so no other answer could be a fixed point.
	/// </remarks>
	private static AttributePlacement PlacementFor(SyntaxNode? owner, PrintContext context) => owner switch
	{
		MethodDeclarationSyntax or LocalFunctionStatementSyntax or ConstructorDeclarationSyntax or DestructorDeclarationSyntax or OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax =>
			context.Options.PlaceMethodAttributeOnSameLine,
		FieldDeclarationSyntax => context.Options.PlaceFieldAttributeOnSameLine,
		PropertyDeclarationSyntax or IndexerDeclarationSyntax => context.Options.PlacePropertyAttributeOnSameLine,
		EventFieldDeclarationSyntax or EventDeclarationSyntax => context.Options.PlaceEventAttributeOnSameLine,
		_ => AttributePlacement.OwnLine,
	};

	/// <summary>
	/// Emits whatever separates a construct's header from its opening brace.
	/// </summary>
	/// <remarks>
	/// The one place <c>csharp_new_line_before_open_brace</c> is consulted. Its default is
	/// <c>all</c> — Allman — and <c>none</c> gives K&amp;R; a comma-separated list lets the two be
	/// mixed per construct. Printers call this rather than emitting a break of their own, so wiring
	/// a new construct into the option is a one-line change here rather than a hunt.
	/// </remarks>
	/// <param name="construct">Which csharp_new_line_before_open_brace flag governs the brace.</param>
	/// <param name="context">Per-file printing state.</param>
	/// <param name="body">
	/// The statement body the brace opens, when it hangs off a control-flow header. Only needed for
	/// the space a brace kept on the header's line takes; see <see cref="SpaceBeforeBody"/>. And for the
	/// one header whose line break the option does not own; see <see cref="KeepsBraceBelowEmptyForHeader"/>.
	/// </param>
	/// <param name="indentsBrace">False when the caller already put the block where its brace belongs.</param>
	internal static void BeforeOpenBrace(BraceStyle construct, PrintContext context, SyntaxNode? body = null, bool indentsBrace = true)
	{
		if (!context.Options.NewLineBeforeOpenBrace.HasFlag(construct) && !KeepsBraceBelowEmptyForHeader(body, context))
		{
			if (body is null)
				context.Arena.Synthetic(SyntheticText.Space);
			else
				SpaceBeforeBody(body, context);
			return;
		}

		// The brace lands wherever this break leaves the cursor, so csharp_indent_braces is applied
		// by emitting the break from a deeper scope rather than by moving the token afterwards.
		using (context.Arena.IndentIf(indentsBrace && context.Options.IndentBraces))
			context.Arena.HardLine();
	}

	/// <summary>
	/// Claims a register holding the indent of the line <paramref name="owner"/> starts on, for the brace of
	/// an expression that does not start its line and for what that brace holds. The caller owes
	/// <see cref="PrintContext.ExitContinuation"/>.
	/// </summary>
	/// <remarks>
	/// dotnet format places such a brace from the line holding <c>new</c> or the <c>with</c> receiver,
	/// wherever the author put it: `select new` / `{ … }` in a query lines the brace up with the
	/// <c>select</c> (issue #213). Where the owner is on the statement's own line that is the statement's
	/// indent, as before.
	/// </remarks>
	internal static int OwnerLineAnchor(SyntaxToken owner, PrintContext context)
	{
		// The line it was printed on, not the one it had in the source: an enclosing initializer Curb
		// opened out moved `Nested = new` to a line of its own.
		var register = context.EnterContinuation();
		context.Arena.ContainingLineAnchor(register, owner.SpanStart);
		return register;
	}

	/// <summary>True when <c>csharp_new_line_before_open_brace</c> puts this construct's brace on a line of its own.</summary>
	internal static bool BraceOnOwnLine(BraceStyle construct, PrintContext context) => context.Options.NewLineBeforeOpenBrace.HasFlag(construct);

	/// <summary>
	/// The source column of a block's opening brace when the author put it on a line of its own and
	/// <see cref="BeforeOpenBrace"/> will too, or -1.
	/// </summary>
	/// <remarks>
	/// Under <c>csharp_indent_braces</c> the caller must print the brace without the option's level, or the
	/// brace lands a level right of where the author had it, and further right on every run.
	/// </remarks>
	internal static int OwnLineBraceColumn(BlockSyntax block, BraceStyle construct, PrintContext context)
	{
		if (!context.Options.NewLineBeforeOpenBrace.HasFlag(construct))
			return -1;

		var open = block.OpenBraceToken;
		return context.AuthorBroke(open.GetPreviousToken().Span.End, open.SpanStart) ? context.SourceIndent(open.SpanStart) : -1;
	}

	/// <summary>
	/// True when <see cref="BeforeOpenBrace"/> put the brace on a line of its own and indented it there.
	/// </summary>
	/// <remarks>
	/// For a construct whose contents dotnet format indents from the brace's own line rather than from the
	/// header's, so that they follow a brace <c>csharp_indent_braces</c> moved in. Only the switch
	/// expression asks this today.
	/// </remarks>
	internal static bool IndentsOpenBrace(BraceStyle construct, PrintContext context) =>
		context.Options.IndentBraces && context.Options.NewLineBeforeOpenBrace.HasFlag(construct);

	/// <summary>
	/// Emits a construct's braced body, keeping it on one line when the author wrote it on one.
	/// </summary>
	/// <remarks>
	/// <para>
	/// <c>csharp_preserve_single_line_blocks</c> beats <c>csharp_new_line_before_open_brace</c>: a
	/// preserved body keeps its brace on the header line rather than taking one of its own. The
	/// source span is a sufficient test on its own — a line comment inside the braces would end the
	/// line, so a body that occupies one line cannot contain one.
	/// </para>
	/// <para>
	/// <b>This one has no deterministic counterpart, and that is a conclusion rather than an omission.</b>
	/// Both candidate answers are wrong. Always-expand — what deterministic mode does today — throws the
	/// option's intent away. Flatten-if-it-fits, the accessor list's trick at
	/// <c>Printers.Declarations.cs</c>, would collapse every short <c>if</c> body into a one-liner, an
	/// opinion nobody asked for and one <c>dotnet format</c> never produces. Even restricting it to an
	/// empty <c>{ }</c> fails: <c>dotnet format</c> keeps a collapsed empty pair but never *joins* an
	/// expanded one, so that rule is preservation-flavoured too — tried, and it broke 20+ expectations
	/// that assert exactly that.
	/// </para>
	/// <para>
	/// The capability belongs to ReSharper's <c>place_simple_*_on_single_line</c> family, which asks about
	/// width rather than about the author. Curb implements two of them:
	/// <c>place_simple_accessorholder_on_single_line</c> works in both modes, and
	/// <c>place_simple_enum_on_single_line</c> is still guarded on this predicate and so is preservation-only.
	/// Making the enum one deterministic would collapse every enum that fits, in both modes and by default —
	/// a real ReSharper behaviour with its own churn, and so its own measurement, not a rider on this.
	/// </para>
	/// </remarks>
	/// <summary>True when the author wrote this brace pair on a single line and asked to keep it.</summary>
	internal static bool KeepsOneLine(SyntaxToken openBrace, SyntaxToken closeBrace, PrintContext context) =>
		context.Options.PreserveSingleLineBlocks && openBrace.RawKind != 0 && context.AuthorJoined(openBrace.SpanStart, closeBrace.Span.End);

	/// <summary>The same question of a body, so every caller goes through one predicate.</summary>
	/// <remarks>
	/// <para>
	/// <see cref="PrintBody"/> and <see cref="PrintStatementBody"/> used to spell this test out themselves,
	/// which is the same condition written three times.
	/// </para>
	/// <para>
	/// An empty pair answers false here whenever <c>csharp_empty_block_style</c> is set, whatever its
	/// value: <see cref="CollapsesEmptyBraces"/> and <see cref="JoinsEmptyBracesToHeader"/> take over the
	/// whole question for that case, including <c>multiline</c>'s opposite one — forcing the pair apart
	/// even though preservation would otherwise have kept it joined.
	/// </para>
	/// </remarks>
	internal static bool KeepsOneLine(SyntaxNode body, PrintContext context)
	{
		if (context.Options.EmptyBlockStyle is not null && IsEmptyBraces(body))
			return false;

		return body is BlockSyntax block
			? KeepsOneLine(block.OpenBraceToken, block.CloseBraceToken, context)
			: context.Options.PreserveSingleLineBlocks && context.AuthorJoined(body.SpanStart, body.Span.End);
	}

	/// <summary>An empty block whose braces carry no trivia a collapse would have to drop or break.</summary>
	/// <remarks>
	/// That includes a <c>//</c> comment trailing the <c>{</c>: collapsing the pair put the <c>}</c> inside it,
	/// which the verifier refused (issue #183). Such a block stays open, as dotnet format leaves it.
	/// </remarks>
	private static bool IsEmptyBraces(SyntaxNode body) =>
		body is BlockSyntax { Statements.Count: 0 } block && !TokenPrinter.HasLeadingContent(block.CloseBraceToken) &&
			!EndsWithLineComment(block.OpenBraceToken);

	/// <summary>
	/// True when an empty brace pair should print as <c>{ }</c> rather than opened out.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The one single-line body deterministic layout can decide for itself. An expanded empty pair carries
	/// no information a collapsed one does not, so there is no question to answer differently on the next
	/// run, and it is the difference between <c>add { }</c> and a two-line <c>add</c> in every repository
	/// that names a width. Without it the mode's default output is visibly poor.
	/// </para>
	/// <para>
	/// By default it collapses the pair and <b>never moves it</b> — where the brace goes stays
	/// <c>csharp_new_line_before_open_brace</c>'s decision. That distinction is measured, not tidiness:
	/// collapsing onto the header as well put <c>), IAppDataFileSystem { }</c> on one line and
	/// <c>dotnet format</c> wrote <c>), IAppDataFileSystem</c> then <c>{ }</c>, costing three corpus files.
	/// It keeps a collapsed pair; it does not accept a joined header.
	/// </para>
	/// <para>
	/// Deterministic mode only, and still gated on <c>csharp_preserve_single_line_blocks</c>. Collapsing
	/// unconditionally would *join* a pair the author expanded, which <c>dotnet format</c> never does —
	/// 20-plus expectations assert exactly that.
	/// </para>
	/// <para>
	/// <c>csharp_empty_block_style</c> overrides all of that once it is set: <c>together</c> and
	/// <c>together_same_line</c> both collapse unconditionally — in either layout mode and whatever
	/// <c>csharp_preserve_single_line_blocks</c> says, because this is an opt-in ReSharper opinion rather
	/// than dotnet format's — and <c>multiline</c> refuses to collapse at all, even a pair the author or
	/// preservation kept joined. <see cref="JoinsEmptyBracesToHeader"/> is what additionally moves the
	/// pair for <c>together_same_line</c>.
	/// </para>
	/// </remarks>
	internal static bool CollapsesEmptyBraces(SyntaxNode body, PrintContext context)
	{
		if (!IsEmptyBraces(body))
			return false;

		return context.Options.EmptyBlockStyle switch
		{
			EmptyBlockStyle.Multiline => false,
			EmptyBlockStyle.Together or EmptyBlockStyle.TogetherSameLine => true,
			_ => !context.Options.KeepExistingLinebreaks && context.Options.PreserveSingleLineBlocks,
		};
	}

	/// <summary>
	/// True when an empty brace pair should sit on its owner's line, overriding
	/// <c>csharp_new_line_before_open_brace</c> for that one pair.
	/// </summary>
	/// <remarks>
	/// <c>csharp_empty_block_style = together_same_line</c> only — <c>together</c> collapses the pair
	/// through <see cref="CollapsesEmptyBraces"/> but leaves it wherever the brace option puts it, which
	/// is the distinction ReSharper itself draws between the two values.
	/// <para>
	/// A statement body is the exception: with <c>csharp_preserve_single_line_statements = false</c>,
	/// <see cref="PrintStatementBody"/> declines the join, because dotnet format moves that pair back
	/// down and the two tools would otherwise undo each other on every run (issue #131).
	/// </para>
	/// </remarks>
	internal static bool JoinsEmptyBracesToHeader(SyntaxNode body, PrintContext context) =>
		context.Options.EmptyBlockStyle == EmptyBlockStyle.TogetherSameLine && IsEmptyBraces(body);

	/// <summary>
	/// Emits a block body as an expression body, when the configuration asked and the block allows.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Eligible means exactly one statement — a <c>return</c> with a value, a <c>throw</c>, or a bare
	/// expression — and nothing anywhere in the block that a comment or a directive is attached to. A
	/// comment inside the braces has nowhere to go once the braces are gone, and dropping it is not a
	/// trade worth making for a shorter member.
	/// </para>
	/// <para>
	/// The declared delta: the two braces and any <c>return</c> keyword are recorded as dropped, and
	/// one <c>=&gt;</c> is declared as added. The statement's own semicolon carries over, so nothing
	/// is invented but the arrow.
	/// </para>
	/// </remarks>
	internal static bool TryPrintExpressionBody(BlockSyntax body, ExpressionBodyStyle style, PrintContext context)
	{
		if (style == ExpressionBodyStyle.AsWritten || body.Statements.Count != 1)
			return false;

		// Asked of the source, which reflow cannot move. Asking whether the result fits would let one
		// run's width decide the next run's tokens.
		//
		// With csharp_keep_existing_linebreaks off there is no source layout to ask, and the answer
		// becomes "decline" — when_on_single_line rewrites nothing in deterministic mode. It has to be
		// that way round rather than "rewrite everything": run 1 would join a block that fits, run 2
		// would then see a single-line block and turn it into an arrow. Reported; see CURB1004.
		if (style == ExpressionBodyStyle.WhenOnSingleLine && !context.AuthorJoined(body.SpanStart, body.Span.End))
			return false;

		var statement = body.Statements[0];
		var throws = statement is ThrowStatementSyntax { Expression: not null };

		if (!context.Options.LanguageAllows(ExpressionBodyNeeds(body.Parent, throws)))
			return false;

		ExpressionSyntax? value = statement switch
		{
			ReturnStatementSyntax { Expression: { } returned } => returned,
			ExpressionStatementSyntax expression => expression.Expression,
			_ => null,
		};

		if (value is null && !throws)
			return false;

		if (HasAnyTrivia(body.OpenBraceToken) || HasAnyTrivia(body.CloseBraceToken) || HasAnyTrivia(statement, context))
			return false;

		// The layout ArrowExpressionClause gives the arrow the next run reads back, so the run that converts
		// a body writes the one that settles. Laid out by a group of its own here, a converted member
		// printed its arrow trailing on the run that converted it and leading on the next (thirteen corpus
		// files), and a switch below the arrow that the next run hugged to it (issue #186). The keyword's
		// line stands in for the arrow's: the arrow takes over the line the `{` and `return` leave.
		var throwKeyword = statement is ThrowStatementSyntax thrown ? thrown.ThrowKeyword : default;
		var carried = throws ? ((ThrowStatementSyntax)statement).Expression! : value!;
		var keywordEnd = statement switch
		{
			ReturnStatementSyntax r => r.ReturnKeyword.Span.End,
			ThrowStatementSyntax t => t.ThrowKeyword.Span.End,
			_ => carried.SpanStart,
		};

		context.Arena.Synthetic(SyntheticText.Space);
		var outerConverted = context.ConvertedStatement;
		context.ConvertedStatement = statement;
		ArrowAndBody(
			body.Parent,
			default,
			throwKeyword,
			carried,
			SynthesisedArrowBreaksBefore(body.OpenBraceToken.GetPreviousToken(), context),
			context.AuthorJoined(keywordEnd, carried.SpanStart),
			context
		);
		context.ConvertedStatement = outerConverted;
		TokenPrinter.Print(SemicolonOf(statement), context);

		// In source order: the verifier walks these with a single cursor.
		context.Dropped(body.OpenBraceToken.Span);
		if (statement is ReturnStatementSyntax returnStatement)
			context.Dropped(returnStatement.ReturnKeyword.Span);
		context.Dropped(body.CloseBraceToken.Span);

		context.ArrowsAdded++;
		context.ExpressionBodyAdded = true;
		return true;
	}

	/// <summary>
	/// The C# version that compiles an expression body on <paramref name="member"/>.
	/// </summary>
	/// <remarks>
	/// C# 6 brought them to methods, operators and get-only properties and indexers; C# 7 extended them
	/// to constructors, finalizers and accessors, and added the throw expression a body that only throws
	/// becomes. Local functions are C# 7 themselves, so the cap can never decline one.
	/// </remarks>
	private static LanguageVersion ExpressionBodyNeeds(SyntaxNode? member, bool throws) =>
		throws || member is ConstructorDeclarationSyntax or DestructorDeclarationSyntax or AccessorDeclarationSyntax or LocalFunctionStatementSyntax
			? LanguageVersion.CSharp7
			: LanguageVersion.CSharp6;

	/// <summary>
	/// Emits a whole accessor list as an expression body, for a property or indexer that is only a
	/// getter.
	/// </summary>
	/// <remarks>
	/// Wider than <see cref="TryPrintExpressionBody"/>: the accessor list's own braces and the
	/// <c>get</c> keyword go as well, so it applies only where there is nothing else in the list to
	/// keep — one accessor, a getter, no attributes and no modifiers on it.
	/// </remarks>
	internal static bool TryPrintExpressionProperty(AccessorListSyntax? accessors, ExpressionBodyStyle style, PrintContext context)
	{
		if (style == ExpressionBodyStyle.AsWritten || accessors is null || accessors.Accessors.Count != 1)
			return false;

		var accessor = accessors.Accessors[0];
		if (!accessor.Keyword.IsKind(SyntaxKind.GetKeyword) || accessor.AttributeLists.Count > 0 || accessor.Modifiers.Count > 0)
			return false;

		if (style == ExpressionBodyStyle.WhenOnSingleLine && !context.AuthorJoined(accessors.SpanStart, accessors.Span.End))
			return false;

		// Every shape of getter: one already using an arrow, a block that returns, and a block that
		// throws. The throw case was missing, and its absence was not a missing feature but a
		// non-idempotency — the accessor-level rewrite turned the block into `get => throw …` on the
		// first run, and this printer only recognised the arrow form, so the property collapsed to
		// `=> throw …` on the second. Two rewrites that have to compose in one pass.
		ExpressionSyntax? value = null;
		SyntaxToken semicolon = default;
		ReturnStatementSyntax? returned = null;
		ThrowStatementSyntax? thrown = null;

		if (accessor.ExpressionBody is { } arrow)
		{
			value = arrow.Expression;
			semicolon = accessor.SemicolonToken;
		}
		else if (accessor.Body is { Statements: [ReturnStatementSyntax { Expression: { } inner } single] })
		{
			value = inner;
			semicolon = single.SemicolonToken;
			returned = single;
		}
		else if (accessor.Body is { Statements: [ThrowStatementSyntax { Expression: not null } onlyThrow] })
		{
			thrown = onlyThrow;
		}

		if (thrown is null && (value is null || semicolon.RawKind == 0))
			return false;

		if (HasAnyTrivia(accessors.OpenBraceToken) || HasAnyTrivia(accessors.CloseBraceToken) || HasAnyTrivia(accessor, context))
			return false;

		if (!context.Options.LanguageAllows(ExpressionBodyNeeds(accessors.Parent, thrown is not null)))
			return false;

		// The third place an arrow is emitted, and it takes the same layout as the other two.
		var expression = thrown is not null ? thrown.Expression! : value!;
		var keywordEnd = accessor.ExpressionBody is { } written
			? written.ArrowToken.Span.End
			: returned is not null ? returned.ReturnKeyword.Span.End : thrown!.ThrowKeyword.Span.End;

		context.Arena.Synthetic(SyntheticText.Space);
		ArrowAndBody(
			accessors.Parent,
			default,
			thrown is not null ? thrown.ThrowKeyword : default,
			expression,
			SynthesisedArrowBreaksBefore(accessors.OpenBraceToken.GetPreviousToken(), context),
			context.AuthorJoined(keywordEnd, expression.SpanStart),
			context
		);
		TokenPrinter.Print(thrown is not null ? thrown.SemicolonToken : semicolon, context);

		// A getter that already used an arrow carries its own across, so only the block forms add one.
		if (returned is not null || thrown is not null)
			context.ArrowsAdded++;

		// In source order, which is what the verifier walks.
		context.Dropped(accessors.OpenBraceToken.Span);
		context.Dropped(accessor.Keyword.Span);

		if (returned is not null)
		{
			context.Dropped(accessor.Body!.OpenBraceToken.Span);
			context.Dropped(returned.ReturnKeyword.Span);
			context.Dropped(accessor.Body!.CloseBraceToken.Span);
		}
		else if (thrown is not null)
		{
			// The `throw` keyword stays — it is part of the statement carried across — so only the
			// accessor's own braces go.
			context.Dropped(accessor.Body!.OpenBraceToken.Span);
			context.Dropped(accessor.Body!.CloseBraceToken.Span);
		}

		context.Dropped(accessors.CloseBraceToken.Span);

		context.ExpressionBodyAdded = true;
		return true;
	}

	private static SyntaxToken SemicolonOf(StatementSyntax statement) => statement switch
	{
		ReturnStatementSyntax r => r.SemicolonToken,
		ExpressionStatementSyntax e => e.SemicolonToken,
		ThrowStatementSyntax t => t.SemicolonToken,
		_ => default,
	};

	/// <summary>True when a token carries a comment or directive on either side.</summary>
	private static bool HasAnyTrivia(SyntaxToken token) => TokenPrinter.HasLeadingContent(token) || TokenPrinter.HasAnyContent(token);

	/// <summary>
	/// True when anything under a node carries a comment or directive.
	/// </summary>
	/// <remarks>
	/// Guarded by a character scan of the node's own text, because walking the descendants allocates
	/// an enumerator and this is asked of every body a <c>csharp_style_expression_bodied_*</c> key
	/// could reach. A comment needs a <c>/</c> and a directive a <c>#</c>; a body containing neither
	/// cannot have either.
	/// </remarks>
	private static bool HasAnyTrivia(SyntaxNode node, PrintContext context)
	{
		if (!MightCarryTrivia(context.Text, node.FullSpan))
			return false;

		foreach (var token in node.DescendantTokens())
		{
			if (HasAnyTrivia(token))
				return true;
		}

		return false;
	}

	private static bool MightCarryTrivia(SourceText text, TextSpan span)
	{
		for (var i = span.Start; i < span.End; i++)
		{
			if (text[i] is '/' or '#')
				return true;
		}

		return false;
	}

	/// <param name="body">The braced body to emit.</param>
	/// <param name="construct">Which csharp_new_line_before_open_brace flag governs its brace.</param>
	/// <param name="context">Per-file printing state.</param>
	/// <param name="ownerGroup">
	/// The group of the parameter list this body hangs off, or 0. A body kept on one line by
	/// csharp_preserve_single_line_blocks still takes a line of its own when the *header* wrapped —
	/// `)` and `{ }` do not share a line — and whether the header wrapped is this run's decision when
	/// a count or a width forced it, so it is asked of the list's group rather than of the source.
	/// Only where csharp_new_line_before_open_brace gives the brace a line at all: without one, dotnet
	/// format writes `int a) { }` after a wrapped list too.
	/// </param>
	/// <param name="belowClause">A <c>where</c> clause has a line of its own above this body.</param>
	/// <param name="keepsOneLine">
	/// The caller found the body held on one line by something other than csharp_preserve_single_line_blocks:
	/// a constructor's initializer written on the body's line.
	/// </param>
	/// <param name="indentsBrace">
	/// False when the caller has already placed the block where its brace goes, so the brace's own line
	/// must not add <c>csharp_indent_braces</c>' level on top; see <see cref="PrintAnonymousFunctionBody"/>.
	/// </param>
	internal static void PrintBody(
		SyntaxNode body,
		BraceStyle construct,
		PrintContext context,
		ushort ownerGroup = 0,
		bool belowClause = false,
		bool keepsOneLine = false,
		bool indentsBrace = true
	)
	{
		// A one-line body the author put on the line below its header stays there, as dotnet format leaves
		// `void P()` then `{ }`; it was joined onto the signature (issue #146). The brace option still has
		// the last word: without a line of its own for this brace, dotnet format joins it, after a wrapped
		// parameter list too, and BeforeOpenBrace does the same.
		//
		// A `where` clause on its own line sends a one-line body below it however it was written, the same
		// as a type's, whether it stayed one line or csharp_empty_block_style collapsed it.
		keepsOneLine = KeepsOneLine(body, context) || (keepsOneLine && !(context.Options.EmptyBlockStyle is not null && IsEmptyBraces(body)));

		// A comment on a line of its own ahead of a body that prints flat keeps the body below it.
		if (
			(keepsOneLine || JoinsEmptyBracesToHeader(body, context) || CollapsesEmptyBraces(body, context)) &&
			body is BlockSyntax braced && CommentsAboveFlatBrace(braced.OpenBraceToken, context)
		)
			belowClause = true;
		if (
			(belowClause && (keepsOneLine || JoinsEmptyBracesToHeader(body, context))) ||
			(keepsOneLine && !JoinsEmptyBracesToHeader(body, context) && body is BlockSyntax block && context.AuthorBroke(
				block.OpenBraceToken.GetPreviousToken().Span.End,
				block.OpenBraceToken.SpanStart
			))
		)
		{
			BeforeOpenBrace(construct, context, indentsBrace: indentsBrace);
			PrintPlacedBody(body, context, flat: true);
			return;
		}

		if (keepsOneLine || JoinsEmptyBracesToHeader(body, context))
		{
			var arena = context.Arena;

			// A trailing `//` comment has already ended the header's line. Its break was printed in the scope
			// the header's last token was, which for a constructor initializer is a level in, and the body
			// followed it there; dotnet format puts it at the member's column (issue #330). This break merges
			// into the comment's and places the body from here.
			if (EndsWithLineComment(body.GetFirstToken().GetPreviousToken()))
				arena.HardLine();
			else if (ownerGroup != 0 && BraceOnOwnLine(construct, context))
			{
				arena.LineIfBroken(ownerGroup);

				// The space only where that line printed nothing, so a body that moved down does not
				// arrive with one in front of it.
				using var ifBreak = arena.IfBreak(ownerGroup);
				using (ifBreak.Branch())
					arena.Synthetic(SyntheticText.Space);
				using (ifBreak.Branch())
				{ }
			}
			else
				arena.Synthetic(SyntheticText.Space);

			PrintPlacedBody(body, context, flat: true);
			return;
		}

		// csharp_place_simple_declaration_blocks_on_single_line / csharp_place_simple_blocks_on_single_line:
		// unlike KeepsOneLine above, this collapses a body the author wrote across several lines, not
		// only one already on one. jb answers the "declaration" (method/constructor/operator/destructor/
		// local function/accessor) and "lambda/anonymous method" families to two independent keys —
		// measured directly, each responds only to its own — so the two stay separate options here too.
		//
		// CollapsesSimpleBlocks is the single, cheap guard: neither key's eligibility check (three
		// trivia scans in IsCollapsibleSimpleBody, then a fit-measured Group in
		// PrintCollapsibleSimpleBody) runs at all for a file that has not asked for either — every
		// call to PrintBody in the file takes this branch's one boolean read and moves straight to the
		// ordinary path below, the same "skip the whole family, not just this call's slice of it" shape
		// MeasuresWholeMembers and RewritesTrailingCommas already use.
		if (context.Options.CollapsesSimpleBlocks)
		{
			var placesSimpleOnSingleLine = construct is BraceStyle.Lambdas or BraceStyle.AnonymousMethods
				? context.Options.PlaceSimpleBlocksOnSingleLine
				: context.Options.PlaceSimpleDeclarationBlocksOnSingleLine;
			if (placesSimpleOnSingleLine && body is BlockSyntax simpleBlock && IsCollapsibleSimpleBody(simpleBlock))
			{
				PrintCollapsibleSimpleBody(simpleBlock, context);
				return;
			}
		}

		// The brace still goes wherever csharp_new_line_before_open_brace puts it; only the pair collapses.
		BeforeOpenBrace(construct, context, indentsBrace: indentsBrace);
		PrintPlacedBody(body, context, CollapsesEmptyBraces(body, context));
	}

	// A directive between the header and the body belongs to the opening brace's leading trivia.
	// Print that whole run, including any comments and blank lines, before flattening the block.
	// Otherwise the brace can end up on the #endif line and disappear from the parsed file (issue #408).
	private static void PrintPlacedBody(SyntaxNode body, PrintContext context, bool flat)
	{
		if (flat && body is BlockSyntax { OpenBraceToken: { ContainsDirectives: true } brace })
		{
			using (context.Arena.IndentIf(context.Options.IndentBraces))
				TokenPrinter.PrintLeadingTrivia(brace, context);
			context.HeaderSkipTokenPosition = brace.SpanStart;
			context.HeaderSkipCount = brace.LeadingTrivia.Count;
		}

		using (context.Arena.ForceFlatIf(flat))
			Node.Print(body, context);
	}

	/// <summary>
	/// True for a block whose one statement <see cref="PrintBody"/>'s single-line collapse could join
	/// onto the brace line without dropping or misplacing anything — exactly one statement, and no
	/// comment or directive anywhere between the braces that collapsing would otherwise have to eat.
	/// </summary>
	private static bool IsCollapsibleSimpleBody(BlockSyntax block) =>
		block.Statements.Count == 1 && !TokenPrinter.HasAnyContent(block.OpenBraceToken) &&
			!TokenPrinter.HasLeadingContent(block.Statements[0].GetFirstToken()) && !TokenPrinter.HasLeadingContent(block.CloseBraceToken);

	/// <summary>
	/// Emits <paramref name="block"/>'s single statement flat on the brace line when it fits, falling
	/// back to the ordinary multi-line shape — <see cref="Block"/>'s own, not reproduced here — when it
	/// does not. The width decision is the printer's own fit check, the same one <c>AccessorList</c>
	/// already relies on for its own collapse, not a source-authored line count: a statement too long
	/// to join stays expanded rather than overflowing the line, matching jb's own measured behaviour.
	/// </summary>
	private static void PrintCollapsibleSimpleBody(BlockSyntax block, PrintContext context)
	{
		var arena = context.Arena;

		// One group covers the header-to-brace gap too, not only the body: collapsing overrides
		// csharp_new_line_before_open_brace the same way csharp_preserve_single_line_blocks already
		// does for an author-joined body — jb glues the whole declaration onto one line, brace
		// included, rather than respecting a configured Allman placement only to then collapse what
		// follows it. BeforeOpenBrace is deliberately not called here: its own HardLine, even sitting
		// unchosen inside an IfBreak branch, would poison this group's own fits algorithm and force it
		// to always "break" — arena.Line() is the primitive built to be measured, not forced. The
		// broken fallback this produces is Allman-shaped regardless of the configured brace style, a
		// known simplification for the rare "too long to collapse" case under a K&R configuration.
		using (arena.Group())
		{
			arena.Line();
			TokenPrinter.Print(block.OpenBraceToken, context);
			using (arena.Indent())
			{
				arena.Line();
				Node.Print(block.Statements[0], context);
			}
			using (arena.IndentIf(context.Options.IndentBraces))
				arena.Line();
			TokenPrinter.Print(block.CloseBraceToken, context);
		}
	}

	/// <summary>
	/// Emits a control-flow body that is not sharing its header's line.
	/// </summary>
	/// <remarks>
	/// Whether a statement body joins its header is <c>csharp_preserve_single_line_statements</c>'s
	/// decision and has already been taken by the caller; all that is left for
	/// <c>csharp_preserve_single_line_blocks</c> is whether the braces stay collapsed once the body
	/// is on its own line. dotnet format keeps them: with statements off and blocks on,
	/// <c>if (a) { return; }</c> becomes <c>if (a)</c> then <c>{ return; }</c>, not a full expansion.
	/// </remarks>
	/// <param name="body">The braced body to emit.</param>
	/// <param name="construct">Which csharp_new_line_before_open_brace flag governs its brace.</param>
	/// <param name="context">Per-file printing state.</param>
	/// <param name="alwaysJoinsEmpty">
	/// True for a <c>try</c>, <c>catch</c> or <c>finally</c> block that may join its header: an empty one
	/// prints as <c>{ }</c> glued to whatever precedes it (the keyword, or a catch's declaration/filter),
	/// whatever <c>csharp_preserve_single_line_blocks</c> says. dotnet format keeps a <c>catch { }</c> there
	/// with both preserve options off (issue #25). Ignored when the body is not empty, and when
	/// <c>csharp_empty_block_style</c> is set — an explicit opinion beats an implicit one.
	/// </param>
	internal static void PrintStatementBody(SyntaxNode body, BraceStyle construct, PrintContext context, bool alwaysJoinsEmpty = false)
	{
		var forcesEmptyJoin = alwaysJoinsEmpty && context.Options.EmptyBlockStyle is null && IsEmptyBraces(body);
		var joinsHeader = (forcesEmptyJoin || JoinsEmptyBracesToHeader(body, context)) && HeaderJoinSurvives(body, context);
		var flat = joinsHeader || KeepsOneLine(body, context) || CollapsesEmptyBraces(body, context);

		if (joinsHeader)
			SpaceBeforeBody(body, context);
		else
			BeforeOpenBrace(construct, context, body);

		PrintPlacedBody(body, context, flat);
	}

	/// <summary>
	/// Whether dotnet format leaves a body joined to its control-flow header where Curb put it.
	/// </summary>
	/// <remarks>
	/// With <c>csharp_preserve_single_line_statements = false</c> dotnet format moves the body of every
	/// embedded statement, <c>try</c>, <c>unsafe</c> and <c>do</c> back onto its own line, empty or not —
	/// <c>while (a) { }</c> becomes <c>while (a)</c> then <c>{ }</c>. It leaves a <c>catch</c> or
	/// <c>finally</c> block where it is. Joining one it would split is not a fixed point, so neither
	/// <c>together_same_line</c> nor the empty-try default may: elastic/docs-builder's
	/// <c>while (…) { }</c> spin loops cost three corpus files.
	/// </remarks>
	private static bool HeaderJoinSurvives(SyntaxNode body, PrintContext context) =>
		context.Options.PreserveSingleLineStatements || body.Parent is CatchClauseSyntax or FinallyClauseSyntax;

	/// <summary>
	/// The <see cref="BeforeOpenBrace"/> variant for braces that only move to their own line when
	/// their group breaks — accessor lists, initializers, anonymous types.
	/// </summary>
	/// <remarks>
	/// A flat <c>{ get; set; }</c> keeps its brace on the line either way; the flag only decides what
	/// happens once the contents no longer fit. With the flag off the brace can never break away, so
	/// the separator degrades to a plain space.
	/// </remarks>
	internal static void BeforeOpenBraceWhenBroken(BraceStyle construct, PrintContext context, DocFlags flags = DocFlags.None)
	{
		if (!context.Options.NewLineBeforeOpenBrace.HasFlag(construct))
		{
			context.Arena.Synthetic(SyntheticText.Space);
			return;
		}

		using (context.Arena.IndentIf(context.Options.IndentBraces))
			context.Arena.Line(flags);
	}

	/// <summary>
	/// The <see cref="BeforeOpenBraceWhenBroken"/> variant aimed at the group of the construct the
	/// brace hangs off, rather than at the brace's own.
	/// </summary>
	/// <remarks>
	/// <para>
	/// For <c>new C(a, b) { X = 1 }</c>. dotnet format moves that <c>{</c> onto its own line whenever the
	/// creation opened out, whatever the initializer itself does — so the question is about the argument
	/// list's break, and a <see cref="DocArena.Line"/> cannot ask it: a line resolves against the group
	/// enclosing it, and the initializer's own group may well be flat inside a broken list.
	/// </para>
	/// <para>
	/// Emitted *outside* the initializer's group for that reason, and paired with
	/// <see cref="DocFlags.OnlyIfNotAtLineStart"/> on the in-group line so that the two cannot both fire
	/// and produce a blank line. Nothing at all when the owner stayed flat, which is what
	/// <see cref="DocArena.LineIfBroken"/> is for; an aimed line is excluded from break propagation, so
	/// this cannot force the list it is asking about to break.
	/// </para>
	/// </remarks>
	internal static void BeforeOpenBraceWhenOwnerBroke(BraceStyle construct, ushort ownerGroup, PrintContext context, DocFlags flags = DocFlags.None)
	{
		if (ownerGroup == 0 || !context.Options.NewLineBeforeOpenBrace.HasFlag(construct))
			return;

		using (context.Arena.IndentIf(context.Options.IndentBraces))
			context.Arena.LineIfBroken(ownerGroup, flags);
	}

	/// <summary>
	/// Emits whatever separates a continuation keyword — <c>else</c>, <c>catch</c>, <c>finally</c> —
	/// from what came before it.
	/// </summary>
	/// <remarks>
	/// The three options behind this only ever pull the keyword up onto a closing brace: dotnet
	/// format leaves <c>else</c> on its own line after a braceless <c>if</c> whatever the option
	/// says, since there is no brace there to join.
	/// </remarks>
	internal static void BeforeContinuation(bool onItsOwnLine, bool followsABrace, PrintContext context)
	{
		if (onItsOwnLine || !followsABrace)
			context.Arena.HardLine();
		else
			context.Arena.Synthetic(SyntheticText.Space);
	}

	/// <summary>
	/// Emits a construct exactly as the author wrote it, for the two <c>= ignore</c> settings.
	/// </summary>
	/// <remarks>
	/// The same verbatim path an unknown syntax kind takes, which is the honest reading of
	/// <c>ignore</c>: reproduce the whitespace, do not reflow, and leave alignment the author put in
	/// alone. Leading and trailing trivia still print normally, so a comment above the construct is
	/// laid out like any other.
	/// </remarks>
	internal static void PrintVerbatim(SyntaxNode node, PrintContext context)
	{
		var first = node.GetFirstToken();
		var last = node.GetLastToken();

		if (first.RawKind != 0)
			TokenPrinter.PrintLeadingTrivia(first, context);

		var span = node.Span;
		TokenPrinter.EmitVerbatimRange(context, span.Start, span.Length);

		if (last.RawKind != 0)
		{
			TokenPrinter.PrintTrailingTrivia(last, context);
			// What follows reads the trailing comment through it: a comment on the next line aligns under it.
			context.PreviousToken = last;
		}
	}

	private static void PrintModifiers(SyntaxTokenList modifiers, PrintContext context, bool reorder = true)
	{
		if (reorder && CanOrderModifiers(modifiers, context))
		{
			PrintOrderedModifiers(modifiers, context);
			return;
		}

		foreach (var modifier in modifiers)
		{
			TokenPrinter.Print(modifier, context);

			// A modifier followed by a comment has already been parted from the next one by the
			// trivia; adding the usual space as well doubled it.
			if (!EndsInWhitespace(modifier))
				AfterModifier(modifier, context);
		}
	}

	/// <summary>The space after a modifier, or the line break the author put there.</summary>
	/// <remarks>
	/// <c>public static</c> then the type on the next line stays that way, one level in, as dotnet format
	/// leaves it; joining it lengthened a line the author had wrapped on purpose (issue #201). Read from
	/// the modifier's own trailing trivia, which holds the line ending when there is one.
	/// </remarks>
	private static void AfterModifier(SyntaxToken modifier, PrintContext context)
	{
		if (context.AuthorBroke(modifier.Span.End, modifier.FullSpan.End))
		{
			using (context.Arena.Indent())
				context.Arena.HardLine();
		}
		else
			context.Arena.Synthetic(SyntheticText.Space);
	}

	/// <summary>True when a token's trailing trivia already supplies the space after it.</summary>
	/// <remarks>
	/// Plain whitespace after a token is not emitted — the caller's synthetic space is what parts it
	/// from the next one. A comment is emitted, with its own space on each side, so there the caller's
	/// space is one too many.
	/// </remarks>
	private static bool EndsInWhitespace(SyntaxToken token)
	{
		foreach (var trivia in token.TrailingTrivia)
		{
			if (trivia.Kind() is not (SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia))
				return true;
		}

		return false;
	}

	/// <summary>
	/// Whether this run of modifiers may be put in the configured order.
	/// </summary>
	/// <remarks>
	/// Declines whenever a modifier past the first carries a comment or directive. Reordering the
	/// tokens takes their trivia along, so a comment written between two modifiers would follow the
	/// wrong one — and the leading trivia of the first modifier is the declaration's doc comment,
	/// which must stay at the front whatever happens to the keywords after it.
	///
	/// Callers pass <c>reorder: false</c> for parameters and locals, whose modifier order is grammar
	/// rather than preference. Both were being sorted: `this ref readonly` came out as `readonly this
	/// ref`, which does not compile, because a stable sort moves the modifiers IDE0036 does not name
	/// to the back and only `readonly` is named.
	///
	/// It cannot be inferred from the modifiers alone — measured against `dotnet format style` at
	/// warning severity, a *member* with an unnamed modifier is still reordered (`async static public`
	/// becomes `public static async`), while a parameter or local is left exactly as written. So the
	/// distinction is the declaration, not the keywords.
	/// </remarks>
	private static bool CanOrderModifiers(SyntaxTokenList modifiers, PrintContext context)
	{
		if (context.Options.PreferredModifierOrder is null || modifiers.Count < 2)
			return false;

		for (var i = 0; i < modifiers.Count; i++)
		{
			if (i > 0 && TokenPrinter.HasLeadingContent(modifiers[i]))
				return false;

			foreach (var trivia in modifiers[i].TrailingTrivia)
			{
				if (trivia.Kind() is not (SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia))
					return false;
			}
		}

		return true;
	}

	/// <summary>
	/// Emits modifiers in the configured order, keeping the first one's leading trivia in front.
	/// </summary>
	/// <remarks>
	/// A stable sort by rank, so modifiers the configuration does not name keep their order relative
	/// to each other and land after the ones it does. The declaration's own leading trivia belongs to
	/// whichever modifier came first in the source, so it is emitted before the sort rather than
	/// travelling with that keyword.
	/// </remarks>
	private static void PrintOrderedModifiers(SyntaxTokenList modifiers, PrintContext context)
	{
		var order = context.Options.PreferredModifierOrder!;

		Span<int> indices = stackalloc int[modifiers.Count];
		Span<int> ranks = stackalloc int[modifiers.Count];
		for (var i = 0; i < modifiers.Count; i++)
		{
			indices[i] = i;
			ranks[i] = RankOf(modifiers[i], order);
		}

		// Insertion sort: a declaration has a handful of modifiers, and this keeps it stable and
		// allocation-free. Ranks are computed once above rather than inside the comparison — doing it
		// per comparison is quadratic in a keyword lookup, and it cost the corpus a measurable share
		// of its allocation.
		for (var i = 1; i < indices.Length; i++)
		{
			var current = indices[i];
			var rank = ranks[current];
			var j = i - 1;

			while (j >= 0 && ranks[indices[j]] > rank)
			{
				indices[j + 1] = indices[j];
				j--;
			}

			indices[j + 1] = current;
		}

		// With the break, not without it. A line comment runs to the end of its line, so emitting the
		// declaration's doc comment and then the keyword on the same line makes the whole declaration
		// part of the comment — which the re-parse check caught, being exactly what it is for.
		TokenPrinter.PrintLeadingTrivia(modifiers[0], context);

		var moved = false;
		for (var i = 0; i < indices.Length; i++)
		{
			if (indices[i] != i)
				moved = true;
		}

		// Where the order stands, each break the author made stays with the modifier it followed. Where it
		// moved, only the break before the rest of the declaration is kept, after whichever comes last.
		for (var i = 0; i < indices.Length; i++)
		{
			var modifier = modifiers[indices[i]];
			TokenPrinter.PrintWithoutLeadingTrivia(modifier, context);
			if (!moved)
				AfterModifier(modifier, context);
			else if (i == indices.Length - 1)
				AfterModifier(modifiers[^1], context);
			else
				context.Arena.Synthetic(SyntheticText.Space);
		}

		// Only when the sort actually moved something. Declaring a delta that did not happen is not
		// wrong, but it costs the whole file a second parse, and most declarations are already in the
		// configured order — on the corpus, declaring it unconditionally took the re-parse rate from
		// 1.3% of files to 77%.
		if (!moved)
			return;

		// The keywords only. Their leading trivia is printed above and is not permuted, so leaving it
		// outside the region keeps it under the strict linear compare.
		context.Reordered(TextSpan.FromBounds(modifiers[0].Span.Start, modifiers[^1].Span.End));
		context.ModifiersReordered = true;
	}

	private static int RankOf(SyntaxToken modifier, string[] order)
	{
		// SyntaxFacts.GetText hands back the interned keyword, where SyntaxToken.Text builds a string
		// from the green node every time it is asked.
		var text = SyntaxFacts.GetText((SyntaxKind)modifier.RawKind);
		if (text.Length == 0)
			return int.MaxValue;

		for (var i = 0; i < order.Length; i++)
		{
			if (order[i].Equals(text, StringComparison.Ordinal))
				return i;
		}

		// Not named in the configuration, so it sorts after everything that is.
		return int.MaxValue;
	}

	/// <summary>Emits a comma-separated list, breaking one-per-line when the group does not fit.</summary>
	/// <param name="list">The separated list.</param>
	/// <param name="context">Per-file printing state.</param>
	/// <param name="asWritten">
	/// Reproduce the author's line breaks instead of reflowing. Set when the list already spans more
	/// than one line: a break they put in is emitted as a hard one and a separator they left inline
	/// as a plain space, so the list comes out exactly as it went in.
	/// </param>
	/// <param name="anchorEnd">
	/// End of the token the list opens after. Used to tell an argument that sits inline from one the
	/// author put on a line of its own, which is what decides where a nested block anchors.
	/// </param>
	/// <param name="fill">
	/// <c>wrap_if_long</c>: pack elements onto a line until the next one does not fit, rather than the
	/// enclosing group's all-flat-or-all-broken choice. Mutually exclusive with <paramref name="asWritten"/>
	/// in practice — the binder restricts <c>wrap_if_long</c> to deterministic layout, which never asks
	/// for the author's own arrangement — so the ordinary per-element indent-and-break-position logic
	/// below is not needed here and is skipped rather than reused.
	/// </param>
	/// <param name="lineShift">
	/// A register holding how far the line the list starts on moved, from <see cref="EnterArgumentLines"/>,
	/// or -1. Given one, an element the author broke to keeps the column they gave it, moved as far as
	/// that line moved, rather than going to the list's level.
	/// </param>
	/// <param name="offset">
	/// The offset the break before the first element was aligned to, or <see cref="int.MinValue"/> when
	/// the first element follows the opening bracket on its line.
	/// </param>
	private static void PrintSeparated<T>(
		SeparatedSyntaxList<T> list,
		PrintContext context,
		bool asWritten = false,
		int anchorEnd = -1,
		bool fill = false,
		int lineShift = -1,
		int offset = int.MinValue
	) where T : SyntaxNode
	{
		var arena = context.Arena;

		if (fill)
		{
			using var f = arena.Fill();

			for (var i = 0; i < list.Count; i++)
			{
				using (f.Item())
					Node.Print(list[i], context);

				if (i >= list.SeparatorCount)
					continue;

				using (f.Separator())
				{
					Spacing.BeforeComma(context);
					TokenPrinter.Print(list.GetSeparator(i), context);
					Spacing.AfterCommaBreakable(context);
				}
			}

			return;
		}

		// Each element's span is read once and carried to the next element as its previous end: a node's
		// span walks its green tree down to its first and last tokens every time it is asked for.
		var previousEnd = anchorEnd;
		for (var i = 0; i < list.Count; i++)
		{
			var element = list[i];
			var span = element.Span;

			// A construct bringing its own braces anchors to the indent of the line it starts on.
			// Inline after `M(` that is the statement's line, so the list's own level has to come
			// back off; on a line of its own it is already the right depth and must be left alone.
			// An argument inline and the same argument on its own line differ for that reason alone,
			// and dotnet format distinguishes them the same way.
			//
			// This is the one site where the deterministic answer is not the same shape as the
			// preserving one. Whether the argument ends up inline is the enclosing list's group
			// decision, so the rule wants aiming at that group rather than at the author — and under
			// csharp_keep_existing_linebreaks = false it currently stands down instead, never
			// compensating. That is stable and it is the conservative direction; whether it is also
			// right is a corpus question, not one to guess at here.
			//
			// Any argument that indents its own continuation lines anchors the same way: a nested call,
			// a member chain, a lambda or a broken ternary continues one level in from the line it
			// starts on, not one level in from the list — issues #102 and #108. Only on the `(` line,
			// though: one starting on a later line is already at the list's depth. An attribute's
			// arguments anchor exactly as an invocation's do.
			var value = element switch
			{
				ArgumentSyntax argument => argument.Expression,
				AttributeArgumentSyntax argument => argument.Expression,
				_ => null,
			};
			var endsWithOwnBlock = value is not null && EndsWithOwnBlock(value);
			var indentsItself = value is not null && !endsWithOwnBlock && IndentsOwnContinuation(value);
			var ownBlock = endsWithOwnBlock
				? previousEnd >= 0 && context.AuthorJoined(previousEnd, span.Start)
				: indentsItself && anchorEnd >= 0 && context.AuthorJoined(anchorEnd, span.Start);

			// An element on a line the author broke to sits as far in from that line as it would from the
			// list's level, as HugTrailingCallback's do, and so do the elements that follow it on that line.
			// That line is not the statement's, so a block following an element on it anchors to the line
			// without coming back off: `a, new C` / `{` put the brace a level left of the line it opens
			// on, where dotnet format then moved it back.
			//
			// A `//` comment between `name:` and the value puts the value on a line of its own as well, so
			// it keeps that line's indent too: coming back off it walked `fallbackLoggerFactory:` /
			// `// note` / `Create(x =>` / `{` a level left on every run (issue #16).
			//
			// So does every element of a list the author kept on one line, once anything breaks it: its
			// breaks are the group's, and a break inside any element breaks the group, so an element whose
			// block opens out always starts a line of its own. `M(a, n switch { … })` put the opened-out
			// switch's braces a level left of `n switch`, and the next run moved them back (issue #16).
			if (offset != int.MinValue || !asWritten || (ownBlock && ValueBelowComment(element, value!, context)))
				ownBlock = false;

			using (offset == int.MinValue ? default : arena.AlignedIndent(lineShift, offset))
			using (arena.IndentIf(ownBlock, -1))
				PrintKeepingContinuation(element, indentsItself, context);

			previousEnd = span.End;
			if (i >= list.SeparatorCount)
				continue;

			// A comma the author put first on its line stays there, at the column they gave it: dotnet
			// format leaves it, and moving it to the end of the line above rewrote a comma-first list
			// (issue #269). Every element after it measures from the comma's line.
			// A list with no register, an attribute's, still moves the comma: there is no column to keep it at.
			var separator = list.GetSeparator(i);
			var commaFirst = asWritten && lineShift >= 0 && context.AuthorBroke(span.End, separator.SpanStart);
			if (commaFirst)
			{
				BreakBeforeFirstToken(span.End, separator, context);
				offset = ContinuationLine(separator, lineShift, context);
			}
			else
				Spacing.BeforeComma(context);
			TokenPrinter.Print(separator, context);

			if (!asWritten)
			{
				Spacing.AfterCommaBreakable(context);
				continue;
			}

			var next = list[i + 1];
			var commaEnd = commaFirst ? separator.Span.End : span.End;
			if (context.AuthorJoined(commaEnd, next.SpanStart))
				Spacing.AfterComma(context);
			else if (lineShift >= 0)
				offset = MemberContinuationLine(commaEnd, next, lineShift, context, element: false);
			else
				BreakBetweenMembers(span.End, next, context);
		}
	}

	/// <summary>
	/// Claims a register for <see cref="PrintSeparated{T}"/>'s <c>lineShift</c> and captures how far the
	/// line an argument list starts on moved, when the author broke before one of its arguments or before
	/// its closing bracket; otherwise -1.
	/// </summary>
	/// <remarks>
	/// dotnet format leaves each argument line at the offset the author gave it from the line the list
	/// starts on, one level in, two or a hand-aligned column, and moves it as far as that line moves.
	/// Breaking to the list's level pulled the deeper ones back — issue #143. A closing bracket on a line
	/// of its own stays at its column the same way (issue #324). A caller given a register releases it
	/// with <see cref="PrintContext.ExitContinuation"/>.
	/// </remarks>
	private static int EnterArgumentLines(SeparatedSyntaxList<ArgumentSyntax> arguments, int openEnd, int closeStart, PrintContext context)
	{
		// Every gap asked about below lies between the brackets, so a list the author kept on one line
		// answers without reading a single argument's span — which is most lists.
		if (!context.AuthorBroke(openEnd, closeStart))
			return -1;

		var previousEnd = openEnd;
		for (var i = 0; i < arguments.Count; i++)
		{
			var span = arguments[i].Span;
			if (context.AuthorBroke(previousEnd, span.Start))
			{
				var register = context.EnterContinuation();
				context.Arena.LineShiftAnchor(register);
				return register;
			}

			previousEnd = span.End;
		}

		if (arguments.Count > 0 && context.AuthorBroke(previousEnd, closeStart))
		{
			var register = context.EnterContinuation();
			context.Arena.LineShiftAnchor(register);
			return register;
		}

		return -1;
	}

	/// <summary>
	/// The hard break between two members of a list, with the blank line the author left there.
	/// </summary>
	/// <remarks>
	/// The same rule as between statements: at most one blank line survives, capped by
	/// <c>csharp_keep_blank_lines_in_code</c>, and none just inside the brackets, which the list's own
	/// edges never ask for. Only a break that is certain carries one. A width-driven break may print
	/// as a space, and a blank line there would force the list open, so it is dropped with the rest of
	/// the author's layout.
	/// </remarks>
	internal static void BreakBetweenMembers(int previousEnd, SyntaxNode next, PrintContext context) =>
		BreakBeforeFirstToken(previousEnd, next.GetFirstToken(), context);

	/// <summary>
	/// <see cref="BreakBetweenMembers"/> for a caller that already has the next member's first token,
	/// which saves walking down to it twice.
	/// </summary>
	/// <param name="previousEnd">Where the previous member ends.</param>
	/// <param name="nextFirst">The next member's first token, for a caller that already has it.</param>
	/// <param name="context">Per-file printing state.</param>
	private static void BreakBeforeFirstToken(int previousEnd, SyntaxToken nextFirst, PrintContext context)
	{
		context.Arena.HardLine();
		context.BlankLines(context.CodeSeparation(previousEnd, EffectiveTriviaStart(nextFirst)));
	}

	/// <summary>
	/// Prints a list element, keeping the continuation lines of one that <paramref name="indentsItself"/>
	/// at the offset the author gave them from the line it starts on.
	/// </summary>
	/// <remarks>
	/// The level only says where a continuation goes when there is nothing better. dotnet format leaves
	/// each one at the offset the author gave it from the line its argument starts on, moved as far as
	/// that line moved, whether that is one level, two or a hand-aligned column. Reading the level alone
	/// moved a continuation written two levels in to one.
	/// </remarks>
	/// <param name="element">The element to print.</param>
	/// <param name="indentsItself">The element's own layout indents its continuation lines.</param>
	/// <param name="context">Per-file printing state.</param>
	/// <param name="lineShift">
	/// A line-shift register that already holds how far the element's line moved, or -1 to capture one
	/// here. A register captured here on a line nothing has been written to yet is not filled until
	/// the element's first token, too late for the indent that reads it.
	/// </param>
	private static void PrintKeepingContinuation(SyntaxNode element, bool indentsItself, PrintContext context, int lineShift = -1)
	{
		var continuation = indentsItself ? ContinuationIndent(element, context) : -1;
		if (continuation < 0)
		{
			Node.Print(element, context);
			return;
		}

		var register = lineShift;
		if (register < 0)
		{
			register = context.EnterContinuation();
			context.Arena.LineShiftAnchor(register);
		}

		// The element's first continuation line sits one level into the subtree, so the subtree is
		// based a level to the left of where that line belongs. Two for a lambda whose body hangs off
		// its arrow, which indents the body a level before the body indents its own lines: based one
		// level to the left, `Where(x => x.A()` / `.B() == 1)` put `.B()` a level right of where the
		// author had it, and a level further on every run (issue #16).
		using (context.Arena.AlignedIndent(register, continuation - (ContinuationLevels(element, context) * context.LevelColumns)))
			Node.Print(element, context);

		if (lineShift < 0)
			context.ExitContinuation();
	}

	/// <summary>
	/// Emits <c>file_header_template</c> at the top of the file, inserting it if missing and
	/// correcting it if a leading <c>//</c> block does not match.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Only a leading run of <c>//</c> comments is ever rewritten — the shape both Roslyn's fixer and
	/// this printer write, so it is the one shape Curb can tell "the wrong header" from "a comment
	/// that happens to lead the file" with nothing more than the template to compare against. A file
	/// that opens with a <c>/* */</c> block or a <c>///</c> doc comment is left alone entirely:
	/// rewriting those reliably needs more structure than a syntax-only check is willing to guess at.
	/// </para>
	/// <para>
	/// A directive at the top (<c>#if</c>) is not a header either way, so a file opening with one
	/// still gets a header inserted ahead of it.
	/// </para>
	/// </remarks>
	private static void PrintFileHeader(CompilationUnitSyntax node, PrintContext context)
	{
		if (context.Options.FileHeaderTemplate is not { } template)
			return;

		var first = node.GetFirstToken(includeZeroWidth: true);
		var leading = first.LeadingTrivia;
		var scan = ScanExistingHeader(leading, context);

		if (scan.CommentLines is { } existingLines)
		{
			if (HeaderMatches(existingLines, template, context.FileName))
				return;

			if (UsingOrganiserOwnsLeadingTrivia(node, first, context))
			{
				// The using organiser is about to split this very trivia into a "banner" it prints
				// verbatim ahead of the sorted block (see UsingOrganiser.BannerEnd). Two rewrites of
				// the same region cannot coexist, so this run leaves the mismatched header alone
				// rather than risk printing it twice.
				return;
			}

			SkipExistingTrivia(context, first, leading, scan.ConsumedCount);
		}
		else if (scan.StoppedAtUnreplaceableComment)
		{
			// A block or doc comment already opens the file. Leave it exactly as it is.
			return;
		}
		else if (scan.ConsumedCount > 0 && !UsingOrganiserOwnsLeadingTrivia(node, first, context))
		{
			// Nothing recognisable as a header, but the file started with blank lines (or those
			// blank lines led into something else, like a directive). Skip them so inserting the
			// header does not leave a blank line in front of it, matching Roslyn's fixer.
			SkipExistingTrivia(context, first, leading, scan.ConsumedCount);
		}

		var arena = context.Arena;

		foreach (var line in FileHeaderText.Lines(template, context.FileName))
		{
			arena.HeaderLine(line);
			arena.HardLine();
		}

		// The blank line under the block, which is what Roslyn's fixer writes.
		arena.HardLine();
		context.FileHeaderAdded = true;
	}

	private static void SkipExistingTrivia(PrintContext context, SyntaxToken first, SyntaxTriviaList leading, int count)
	{
		context.Dropped(TextSpan.FromBounds(leading[0].FullSpan.Start, leading[count - 1].FullSpan.End));
		context.HeaderSkipTokenPosition = first.SpanStart;
		context.HeaderSkipCount = count;
	}

	/// <summary>
	/// True when the file's first token is the first using directive's own first token, and sorting
	/// will actually reorder that block — the one case where <see cref="TokenPrinter"/>'s ordinary
	/// leading-trivia walk is not what prints that token's trivia. <see cref="PrintUsings"/> splits a
	/// leading comment-then-blank-line "banner" off the first directive and emits it verbatim itself
	/// (<see cref="UsingOrganiser.BannerEnd"/>), so a header rewrite here would either be printed
	/// twice or fight that logic for the same characters.
	/// </summary>
	/// <remarks>
	/// Not when the directives move inside the namespace. Their banner is then printed where it is by
	/// <see cref="CompilationUnit"/>, through the same trivia walk that honours a header rewrite, and
	/// the next run finds no directives at the top to defer to: leaving the header alone on this run
	/// meant the next one rewrote it.
	/// </remarks>
	/// <summary>
	/// The blank lines a file opens with, kept as dotnet format keeps them (#368) unless
	/// <c>csharp_remove_blank_lines_near_braces_in_declarations</c> asks for them gone. Only when nothing else
	/// owns that trivia: a header template, the using organiser, a comment or a directive.
	/// </summary>
	private static void KeepBlankLinesAtStartOfFile(CompilationUnitSyntax node, PrintContext context)
	{
		if (context.Options.RemoveBlankLinesNearBracesInDeclarations || context.Options.FileHeaderTemplate is not null)
			return;

		var first = node.GetFirstToken(includeZeroWidth: true);
		if (first.IsKind(SyntaxKind.EndOfFileToken) || UsingOrganiserOwnsLeadingTrivia(node, first, context))
			return;

		var blank = 0;
		foreach (var trivia in first.LeadingTrivia)
		{
			if (trivia.IsKind(SyntaxKind.EndOfLineTrivia))
				blank++;
			else if (!trivia.IsKind(SyntaxKind.WhitespaceTrivia))
				return;
		}

		blank = Math.Min(blank, context.Options.KeepBlankLinesInDeclarations);
		if (blank > 0)
			context.BlankLines(blank);
	}

	private static bool UsingOrganiserOwnsLeadingTrivia(CompilationUnitSyntax node, SyntaxToken first, PrintContext context)
	{
		if (node.Usings.Count == 0 || first != node.Usings[0].GetFirstToken(includeZeroWidth: true))
			return false;

		// Global usings stay at the top when the rest move, and the sort's banner stays with them.
		var staying = MovesUsingsInside(node, context) ? UsingOrganiser.GlobalCount(node.Usings) : node.Usings.Count;
		return UsingOrganiser.IsEligible(node, new UsingRange(node.Usings, 0, staying), context.Options);
	}

	/// <summary>What scanning the compilation unit's leading trivia from its very start found.</summary>
	/// <param name="ConsumedCount">
	/// How many leading trivia entries make up whatever was found — a run of blank lines, a run of
	/// blank lines followed by a <c>//</c> block, or (with <see cref="CommentLines"/> null and
	/// <see cref="StoppedAtUnreplaceableComment"/> false) just the blank lines in front of something
	/// else entirely. Zero when the very first trivia is already something other than whitespace.
	/// </param>
	/// <param name="CommentLines">
	/// The trimmed text of each <c>//</c> line in a header block found at the top, or null when there
	/// is none.
	/// </param>
	/// <param name="StoppedAtUnreplaceableComment">
	/// True when the scan stopped at a <c>/* */</c> or <c>///</c> comment — a header Curb will not
	/// rewrite.
	/// </param>
	private readonly record struct HeaderScan(int ConsumedCount, List<string>? CommentLines, bool StoppedAtUnreplaceableComment);

	/// <summary>
	/// Walks leading trivia from the start of the file, collecting a leading <c>//</c> block the same
	/// way Roslyn's fixer does: comments and single line breaks extend it, a second consecutive line
	/// break ends it (and is consumed with it), and anything else ends it without being consumed.
	/// </summary>
	private static HeaderScan ScanExistingHeader(SyntaxTriviaList leading, PrintContext context)
	{
		var onBlankLine = false;
		List<string>? lines = null;
		var i = 0;

	stop:
		for (; i < leading.Count; i++)
		{
			var trivia = leading[i];
			switch (trivia.Kind())
			{
				case SyntaxKind.SingleLineCommentTrivia:
					(lines ??= []).Add(CommentContent(trivia, context));
					onBlankLine = false;
					break;

				case SyntaxKind.WhitespaceTrivia:
					break;

				case SyntaxKind.EndOfLineTrivia:
					if (onBlankLine)
					{
						i++;
						break stop;
					}
					onBlankLine = true;
					break;

				case SyntaxKind.MultiLineCommentTrivia:
				case SyntaxKind.SingleLineDocumentationCommentTrivia:
				case SyntaxKind.MultiLineDocumentationCommentTrivia:
					if (lines is null)
						return new HeaderScan(i, null, StoppedAtUnreplaceableComment: true);
					break stop;

				default:
					break stop;
			}
		}

		return new HeaderScan(i, lines, StoppedAtUnreplaceableComment: false);
	}

	/// <summary>The text of a <c>//</c> comment after its marker, trimmed on both ends.</summary>
	private static string CommentContent(SyntaxTrivia trivia, PrintContext context)
	{
		var span = trivia.Span;
		return span.Length <= 2 ? string.Empty : context.Text.ToString(new TextSpan(span.Start + 2, span.Length - 2)).Trim();
	}

	/// <summary>
	/// Compares an existing header's lines against the template, the way Roslyn's analyzer does:
	/// same number of lines, each equal to the corresponding template line once both are trimmed.
	/// </summary>
	private static bool HeaderMatches(List<string> existingLines, string template, string? fileName)
	{
		var expected = FileHeaderText.Lines(template, fileName);
		if (expected.Length != existingLines.Count)
			return false;

		for (var i = 0; i < expected.Length; i++)
		{
			if (!string.Equals(expected[i].Trim(), existingLines[i], StringComparison.Ordinal))
				return false;
		}

		return true;
	}

	/// <summary>
	/// Whether the file's using directives should be printed inside its namespace.
	/// </summary>
	/// <remarks>
	/// Only where there is exactly one namespace and nothing beside it. A file with two would need to
	/// know which one a directive belonged to, and putting it in the wrong one changes what the names
	/// inside that namespace resolve to — a refusal rather than a guess, as with the file-scoped
	/// conversion.
	/// <para>
	/// Nor where the namespace has directives of its own and they are to be sorted. The two lists are
	/// sorted apart on this run and as one on the next, so the output would not be a fixed point.
	/// </para>
	/// <para>
	/// Global usings never move: one inside a namespace, or after one, does not compile. Only the
	/// directives after them do, as dotnet format style moves them, so there has to be at least one,
	/// and no global using after it (which does not compile either, and is left as written).
	/// </para>
	/// </remarks>
	private static bool MovesUsingsInside(CompilationUnitSyntax node, PrintContext context)
	{
		if (
			context.Options.UsingPlacement != UsingPlacement.InsideNamespace || node.AttributeLists.Count != 0 ||
			node.Members is not [BaseNamespaceDeclarationSyntax only] || (only.Usings.Count > 0 && context.Options.SortUsings != UsingOrder.AsWritten)
		)
			return false;

		var globals = UsingOrganiser.GlobalCount(node.Usings);
		if (globals == node.Usings.Count)
			return false;

		for (var i = globals; i < node.Usings.Count; i++)
		{
			if (node.Usings[i].GlobalKeyword.RawKind != 0)
				return false;
		}

		return true;
	}

	/// <summary>
	/// Where the directives land: just past the brace or semicolon that opens the namespace, and past a
	/// comment on the same line, which stays beside the brace or ahead of the directives.
	/// </summary>
	/// <remarks>
	/// The end of the permuted region the content check is told about, so it has to reach past that
	/// comment. Stopping at the token left the comment outside the region on the source side and
	/// inside it on the output side, and the file was refused.
	/// </remarks>
	private static int InsertionPoint(SyntaxNode member) => member switch
	{
		NamespaceDeclarationSyntax block => block.OpenBraceToken.FullSpan.End,
		FileScopedNamespaceDeclarationSyntax scoped => scoped.SemicolonToken.FullSpan.End,
		_ => member.SpanStart,
	};

	/// <summary>
	/// How many blank lines the configuration wants around a member of this kind.
	/// </summary>
	/// <remarks>
	/// Zero unless asked, which leaves the author's own spacing exactly as it was. An indexer and an
	/// event answer to the property setting, the same grouping dotnet format uses for their braces.
	/// </remarks>
	/// <summary>
	/// True when a clause has a line of its own in a declaration's header, so nothing after it can
	/// still be on the declaration's own line.
	/// </summary>
	/// <remarks>
	/// Reads the same answers the clauses print from, none of which this run's output changes: an option,
	/// or a break Curb reproduces.
	/// </remarks>
	private static bool HeaderWasBroken(BaseListSyntax? baseList, SyntaxList<TypeParameterConstraintClauseSyntax> constraints, PrintContext context)
	{
		if (baseList is not null && ClauseOnOwnLine(baseList.ColonToken, context.Options.WrapBeforeExtendsColon, context))
			return true;

		foreach (var constraint in constraints)
		{
			if (ClauseOnOwnLine(constraint.WhereKeyword, context.Options.WrapBeforeFirstTypeParameterConstraint, context))
				return true;
		}

		return false;
	}

	/// <summary>
	/// Whether a header clause starting at <paramref name="first"/> gets a line of its own: what its
	/// <paramref name="option"/> says when it is set, otherwise where the author put it. A comment that
	/// already ends the line ahead of the clause answers yes whatever either says.
	/// </summary>
	/// <remarks>
	/// The comment's own line break is printed either way, so answering no left the clause on a line of
	/// its own at the declaration's column, and a one-line body on the clause's line, which dotnet format
	/// then moves below it (issue #310).
	/// </remarks>
	private static bool ClauseOnOwnLine(SyntaxToken first, bool? option, PrintContext context) =>
		CommentBreaksBefore(first) || (option ?? context.AuthorBroke(first.GetPreviousToken().Span.End, first.SpanStart));

	/// <summary>
	/// True when a comment ahead of <paramref name="first"/> ends its line: a <c>//</c> comment, or a
	/// <c>/* */</c> comment with a line break after it.
	/// </summary>
	private static bool CommentBreaksBefore(SyntaxToken first)
	{
		if (EndsWithLineComment(first.GetPreviousToken()))
			return true;

		var afterComment = false;
		foreach (var trivia in first.LeadingTrivia)
		{
			if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia))
				return true;
			if (trivia.IsKind(SyntaxKind.MultiLineCommentTrivia))
				afterComment = true;
			else if (afterComment && trivia.IsKind(SyntaxKind.EndOfLineTrivia))
				return true;
		}

		return false;
	}

	/// <summary>
	/// Breaks ahead of a header clause the author put on its own line, as far in from the line above as
	/// they put it, and returns the scope its own lines print in. The caller owes
	/// <see cref="PrintContext.ExitContinuation"/> once that scope closes.
	/// </summary>
	/// <remarks>
	/// <c>dotnet format</c> leaves that line at whatever indent it has and moves it only as far as the
	/// line above moves, the same as a value below <c>=</c>; see <see cref="ValueBelowOperator"/>.
	/// </remarks>
	private static DocScope AuthorClauseLine(SyntaxToken first, PrintContext context)
	{
		var anchor = context.EnterContinuation();
		context.Arena.LineShiftAnchor(anchor);
		var offset = ContinuationLine(first, anchor, context);
		return context.Arena.AlignedIndent(anchor, offset);
	}

	/// <summary>Prints a <c>where</c> clause, on the signature line or a line of its own.</summary>
	/// <remarks>
	/// <para>
	/// The break is unconditional when the option is on, so it never has to ask whether the
	/// declaration wrapped — a question whose answer this run's own output would change. Unset, the
	/// author's own break stands: <c>dotnet format</c> leaves it, and joining it lengthened a line they
	/// had wrapped on purpose (issue #196).
	/// </para>
	/// <para>
	/// The indent scope covers the clause and not just the line before it. Anything the clause brings
	/// its own braces for anchors to the line it starts on, and that line is now a level in; closing
	/// the scope after the break left a nested initializer a level short of where dotnet format puts
	/// it, which one corpus file caught.
	/// </para>
	/// </remarks>
	private static void PrintConstraintClause(TypeParameterConstraintClauseSyntax constraint, PrintContext context)
	{
		var option = context.Options.WrapBeforeFirstTypeParameterConstraint;
		if (!ClauseOnOwnLine(constraint.WhereKeyword, option, context))
		{
			context.Arena.Synthetic(SyntheticText.Space);
			Node.Print(constraint, context);
			return;
		}

		PrintClauseOnOwnLine(constraint, constraint.WhereKeyword, context);
	}

	/// <summary>Prints a base list, on the declaration line or a line of its own, colon first.</summary>
	private static void PrintBaseList(BaseListSyntax baseList, PrintContext context)
	{
		if (!ClauseOnOwnLine(baseList.ColonToken, context.Options.WrapBeforeExtendsColon, context))
		{
			Spacing.BeforeInheritanceColon(context);
			Node.Print(baseList, context);
			return;
		}

		PrintClauseOnOwnLine(baseList, baseList.ColonToken, context);
	}

	/// <summary>Prints a clause on a line below the header: where the author put it, or one level in.</summary>
	private static void PrintClauseOnOwnLine(SyntaxNode clause, SyntaxToken first, PrintContext context)
	{
		using (context.Arena.Indent())
		{
			if (context.AuthorBroke(first.GetPreviousToken().Span.End, first.SpanStart))
			{
				using (AuthorClauseLine(first, context))
					Node.Print(clause, context);
				context.ExitContinuation();
				return;
			}

			context.Arena.HardLine();
			Node.Print(clause, context);
		}
	}

	/// <summary>
	/// Prints the comments between a declaration's last <c>where</c> clause and its brace one level in from
	/// the declaration, before the brace is placed. True when it printed any.
	/// </summary>
	/// <remarks>
	/// dotnet format indents those lines as it indents the clauses, whether the clause has a line of its own
	/// or not, and leaves the brace at the declaration's column. Printed with the brace, they went to the
	/// brace's column (issue #315). Without a clause, dotnet format leaves them at the declaration's column,
	/// as the brace prints them. Only for a brace on a line of its own: that is what was measured. The brace's
	/// own call then skips what was printed here, as <see cref="CommentsAboveBlock"/> does.
	/// </remarks>
	private static bool CommentsBelowConstraints(SyntaxToken brace, PrintContext context)
	{
		if (!BraceCommentsSitALevelIn(brace, context) || !OnlyComments(brace.LeadingTrivia))
			return false;

		using (context.Arena.Indent())
			TokenPrinter.PrintLeadingTrivia(brace, context, trailingBreak: false);

		context.Arena.LineCommentBreak();
		context.HeaderSkipTokenPosition = brace.SpanStart;
		context.HeaderSkipCount = brace.LeadingTrivia.Count;
		return true;
	}

	/// <summary>
	/// True when <paramref name="brace"/> opens the body of a declaration with a <c>where</c> clause and has a
	/// line of its own, so the comments ahead of it sit a level in from it.
	/// </summary>
	internal static bool BraceCommentsSitALevelIn(SyntaxToken brace, PrintContext context)
	{
		if (!brace.IsKind(SyntaxKind.OpenBraceToken) || context.Options.IndentBraces)
			return false;

		return brace.Parent switch
		{
			TypeDeclarationSyntax type => type.ConstraintClauses.Count > 0 && BraceOnOwnLine(BraceStyle.Types, context),
			BlockSyntax { Parent: MethodDeclarationSyntax method } => method.ConstraintClauses.Count > 0 && BraceOnOwnLine(BraceStyle.Methods, context),
			BlockSyntax { Parent: LocalFunctionStatementSyntax local } => local.ConstraintClauses.Count > 0 && BraceOnOwnLine(BraceStyle.Methods, context),
			_ => false,
		};
	}

	/// <summary>True when <paramref name="trivia"/> holds a comment and nothing but comments, spaces and line breaks.</summary>
	private static bool OnlyComments(SyntaxTriviaList trivia)
	{
		var comment = false;
		foreach (var item in trivia)
		{
			switch (item.Kind())
			{
				case SyntaxKind.SingleLineCommentTrivia:
				case SyntaxKind.MultiLineCommentTrivia:
					comment = true;
					break;
				case SyntaxKind.WhitespaceTrivia:
				case SyntaxKind.EndOfLineTrivia:
					break;
				default:
					return false;
			}
		}

		return comment;
	}

	/// <summary>
	/// Prints the comments ahead of a brace that is about to print flat, on lines of their own at the indent
	/// the brace would give them, before the brace is placed. True when it printed any.
	/// </summary>
	/// <remarks>
	/// Printed with the brace inside the flat scope, the break after the last comment was lost: a one-line
	/// <c>{ }</c> below <c>// c</c> was joined onto the comment's line, and the comment swallowed the brace,
	/// which the verifier refused. Under a width an empty body collapsed the same way, and a <c>/* */</c>
	/// comment kept the pair on its line, which dotnet format moves back (issue #327). The brace's own call
	/// then skips what was printed here, as <see cref="CommentsAboveBlock"/> does; comments a caller has
	/// already printed that way are left to it.
	/// </remarks>
	private static bool CommentsAboveFlatBrace(SyntaxToken brace, PrintContext context)
	{
		if (context.HeaderSkipCount > 0 && context.HeaderSkipTokenPosition == brace.SpanStart)
			return false;
		if (!OnlyComments(brace.LeadingTrivia))
			return false;

		using (context.Arena.IndentIf(context.Options.IndentBraces))
			TokenPrinter.PrintLeadingTrivia(brace, context, trailingBreak: false);

		context.Arena.LineCommentBreak();
		context.HeaderSkipTokenPosition = brace.SpanStart;
		context.HeaderSkipCount = brace.LeadingTrivia.Count;
		return true;
	}

	private static int MinimumBlankLinesFor(MemberDeclarationSyntax member, PrintContext context)
	{
		var options = context.Options;

		return member switch
		{
			BaseNamespaceDeclarationSyntax => options.BlankLinesAroundNamespace,
			BaseTypeDeclarationSyntax or DelegateDeclarationSyntax => options.BlankLinesAroundType,
			MethodDeclarationSyntax or ConstructorDeclarationSyntax or DestructorDeclarationSyntax or OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax =>
				options.BlankLinesAroundInvocable,
			PropertyDeclarationSyntax or IndexerDeclarationSyntax or EventDeclarationSyntax or EventFieldDeclarationSyntax => options.BlankLinesAroundProperty,
			FieldDeclarationSyntax => options.BlankLinesAroundField,
			_ => 0,
		};
	}

	/// <summary>
	/// The minimum blank lines <see cref="Block"/>'s statement loop must raise the gap between two
	/// statements to — the larger of what the previous statement's own "after" rule asks for and what
	/// the next one's "before" rule asks for, since both opinions can apply to the same gap at once
	/// (a block statement immediately followed by a control-transfer one, say) and only one blank line
	/// is ever wanted regardless of how many rules would have asked for it.
	/// </summary>
	private static int StatementSeparationMinimum(StatementSyntax? previous, StatementSyntax next, PrintContext context)
	{
		var options = context.Options;

		// RendersOnOneLine only means something for a block statement or a local function — whether the
		// construct's header and body collapsed onto one line together. A control-transfer statement
		// like `return;` is inherently one line on its own, always; asking the same question of it
		// would trivially answer true for every one and silence the option entirely, which is what an
		// earlier version of this method did before BlankLineOptionTests' own explicit-value case
		// caught it.
		//
		// A local function answers to its own key rather than the block-statement one — it is a
		// declaration embedded in a statement position, not a control-flow construct, and jb gives it
		// the same both-sides treatment a member gets rather than Block's asymmetric before/after
		// pair. HasBlockBody's default case (true) covers it the same way it already covers switch/try:
		// a local function's own body is always a `{ }` block, so PreserveSingleLineBlocks — not just
		// PreserveSingleLineStatements — has to be on too for one collapsed onto its header to count as
		// rendering on one line. One rule covering both directions, so two adjacent local functions
		// still take the larger of "after the first" and "before the second" rather than stacking two
		// forced gaps.
		var after = previous switch
		{
			null => 0,
			LocalFunctionStatementSyntax => LocalFunctionRendersOnOneLine(previous, context) ? 0 : options.BlankLinesAroundLocalMethod,
			_ when IsBlockStatement(previous) => RendersOnOneLine(previous, context) ? 0 : options.BlankLinesAfterBlockStatements,
			_ when IsControlTransferStatement(previous) => options.BlankLinesAfterControlTransferStatements,
			_ => 0,
		};
		var before = next switch
		{
			LocalFunctionStatementSyntax => LocalFunctionRendersOnOneLine(next, context) ? 0 : options.BlankLinesAroundLocalMethod,
			_ when IsBlockStatement(next) => RendersOnOneLine(next, context) ? 0 : options.BlankLinesBeforeBlockStatements,
			_ when IsControlTransferStatement(next) => options.BlankLinesBeforeControlTransferStatements,
			_ => 0,
		};
		return Math.Max(after, before);
	}

	/// <summary>
	/// True when preservation keeps a statement on the single line the author wrote it on — jb's own
	/// blank_lines_before/after_block_statements measurably does not reach a preserved single-line
	/// compound statement the way it reaches one that spans multiple lines: <c>if (a) { return; }</c>
	/// stays flush against whatever follows, and only expanding it (dropping preservation, or the
	/// author writing it that way originally) brings the blank-line rule into play.
	/// </summary>
	/// <remarks>
	/// The two preserve options are independent axes, not alternatives to OR together — an earlier
	/// version did exactly that and it was a real idempotency bug: PreserveSingleLineStatements decides
	/// whether the body joins the header line at all (<c>A_braced_body_moves_off_the_header_but_keeps_
	/// its_braces_collapsed</c> in PreserveSingleLineTests documents this precisely — with it off, the
	/// whole statement spans multiple lines even though PreserveSingleLineBlocks, on by default, would
	/// otherwise have kept the braces themselves collapsed), so it is required unconditionally; when the
	/// body is itself a block, PreserveSingleLineBlocks is required on top of that, since the braces
	/// only stay collapsed when it is. Getting this wrong meant a case with only
	/// csharp_preserve_single_line_statements = false set (blocks left at its true default) wrongly
	/// read as "still renders on one line" via the OR, skipped forcing the blank line on the first
	/// pass, and then forced it on the second once the now-multi-line source no longer looked joined —
	/// caught by the suite's own idempotency check, not by manual diffing.
	/// </remarks>
	private static bool RendersOnOneLine(StatementSyntax statement, PrintContext context)
	{
		if (!context.Options.PreserveSingleLineStatements)
			return false;
		if (HasBlockBody(statement) && !context.Options.PreserveSingleLineBlocks)
			return false;

		return context.AuthorJoined(statement.SpanStart, statement.Span.End);
	}

	/// <summary>
	/// The same question as <see cref="RendersOnOneLine"/>, extended for a local function specifically:
	/// besides the ordinary "author already wrote it joined" answer, a local function also renders on
	/// one line when csharp_place_simple_declaration_blocks_on_single_line is about to collapse it
	/// regardless of how the author wrote it — <see cref="PrintBody"/>'s own eligibility check
	/// (<see cref="IsCollapsibleSimpleBody"/>) decides that independently of source layout, so asking
	/// it here rather than only <see cref="RendersOnOneLine"/> is what keeps this blank-line decision
	/// and the body's own printing agreeing about whether the local function is one line or several.
	/// Without it, a local function collapsed by that option still got the blank line its un-collapsed,
	/// multi-line source would have asked for — a real disagreement with jb, caught by comparing
	/// against it directly rather than by an idempotency failure (both passes agreed, just on the
	/// wrong shape, since the printed output already carried the blank line the source itself asked
	/// the next pass's floor-and-cap treatment to keep).
	/// </summary>
	private static bool LocalFunctionRendersOnOneLine(StatementSyntax statement, PrintContext context) =>
		RendersOnOneLine(statement, context) ||
			(context.Options.PlaceSimpleDeclarationBlocksOnSingleLine &&
				statement is LocalFunctionStatementSyntax { Body: BlockSyntax block } && IsCollapsibleSimpleBody(block));

	/// <summary>True when a block/control-transfer statement's own governed body is a <c>{ }</c> block.</summary>
	private static bool HasBlockBody(StatementSyntax statement) => statement switch
	{
		IfStatementSyntax s => s.Statement is BlockSyntax,
		WhileStatementSyntax s => s.Statement is BlockSyntax,
		ForStatementSyntax s => s.Statement is BlockSyntax,
		CommonForEachStatementSyntax s => s.Statement is BlockSyntax,
		DoStatementSyntax s => s.Statement is BlockSyntax,
		LockStatementSyntax s => s.Statement is BlockSyntax,
		UsingStatementSyntax s => s.Statement is BlockSyntax,
		FixedStatementSyntax s => s.Statement is BlockSyntax,
		// switch/try/checked/unsafe have no braceless form at all — always block-shaped — and every
		// other statement kind (including the control-transfer ones) has no nested body to ask
		// about, so PreserveSingleLineBlocks is simply irrelevant to it either way.
		_ => true,
	};

	/// <summary>
	/// The compound control-flow statements <c>csharp_blank_lines_before/after_block_statements</c>
	/// govern — every statement kind whose own body is a nested block or embedded statement, as
	/// opposed to a single simple statement.
	/// </summary>
	private static bool IsBlockStatement(StatementSyntax statement) =>
		statement is IfStatementSyntax or WhileStatementSyntax or ForStatementSyntax or CommonForEachStatementSyntax or DoStatementSyntax or SwitchStatementSyntax or UsingStatementSyntax or LockStatementSyntax or TryStatementSyntax or FixedStatementSyntax or CheckedStatementSyntax or UnsafeStatementSyntax;

	/// <summary>
	/// The statements <c>csharp_blank_lines_before/after_control_transfer_statements</c> govern —
	/// every statement kind that unconditionally leaves the block it sits in.
	/// </summary>
	private static bool IsControlTransferStatement(StatementSyntax statement) =>
		statement is ReturnStatementSyntax or ThrowStatementSyntax or BreakStatementSyntax or ContinueStatementSyntax or GotoStatementSyntax or YieldStatementSyntax;

	/// <summary>
	/// True when a trailing <c>// comment</c> already ends <paramref name="previous"/>'s line, so an arrow a
	/// conversion synthesises after it starts the next line, one level in.
	/// </summary>
	/// <remarks>
	/// The comment's own break left the arrow at the member's column, and the next run, reading an
	/// arrow the author put below the declaration, moved it a level in (issue #16). It goes there on
	/// the run that converts it. Only where the next run reads that break: under deterministic layout
	/// <see cref="ArrowExpressionClause"/> leaves an arrow after a comment at the member's column, and
	/// so does this.
	/// </remarks>
	private static bool SynthesisedArrowBreaksBefore(SyntaxToken previous, PrintContext context) =>
		context.Options.KeepExistingLinebreaks && EndsWithLineComment(previous);

	/// <summary>
	/// True when a token is followed by a line comment, which has already ended the line.
	/// </summary>
	/// <remarks>
	/// A caller about to emit a break of its own has to ask this first. A line comment closes its line
	/// as part of being one, so a second break opens a blank line — and the next run preserves that
	/// blank line and is asked the same question again, which is how this class of bug stops a file
	/// settling rather than merely looking wrong once.
	/// </remarks>
	internal static bool EndsWithLineComment(SyntaxToken token)
	{
		foreach (var trivia in token.TrailingTrivia)
		{
			if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia))
				return true;
		}

		return false;
	}

	/// <summary>
	/// True when a token's trailing trivia ends in a <c>/* */</c> comment, which already wrote the
	/// space after itself.
	/// </summary>
	internal static bool EndsWithBlockComment(SyntaxToken token)
	{
		var trailing = token.TrailingTrivia;
		for (var i = trailing.Count - 1; i >= 0; i--)
		{
			if (trailing[i].IsKind(SyntaxKind.WhitespaceTrivia))
				continue;
			return trailing[i].IsKind(SyntaxKind.MultiLineCommentTrivia);
		}

		return false;
	}

	/// <summary>
	/// True when the printer, rather than the source, decides this list's trailing comma.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Callers must only ask this of a list the C# grammar permits a trailing comma on — initializers,
	/// enum bodies, anonymous types, switch expressions, collection expressions and list patterns.
	/// Argument lists, parameter lists, type argument and type parameter lists and tuples forbid one,
	/// and adding it there produces source that does not compile, so those printers never call this
	/// and <see cref="PrintSeparated{T}"/>, which serves exactly those two forbidden shapes, has no
	/// trailing-comma path at all.
	/// </para>
	/// <para>
	/// A trailing separator carrying a comment is left to print itself as written. Suppressing the
	/// token would take its trivia with it, and a comma is not worth losing a comment over.
	/// </para>
	/// <para>
	/// A comment or directive sitting between the last element and the closer stands the list down
	/// too. The comma there would be legal and is what Rider writes, but it puts a token Curb invented
	/// somewhere the content verifier cannot cheaply confirm — that check is a character scan which
	/// knows nothing of comments, and teaching the always-on safety net to parse them to widen an
	/// opinion is the wrong trade. Nine files in the corpus take this path.
	/// </para>
	/// </remarks>
	internal static bool RewritesTrailingComma<T>(SeparatedSyntaxList<T> list, SyntaxToken closer, PrintContext context) where T : SyntaxNode =>
		context.Options.RewritesTrailingCommas && list.Count > 0 && !TokenPrinter.HasLeadingContent(closer) &&
			(list.SeparatorCount < list.Count || !TokenPrinter.HasAnyContent(list.GetSeparator(list.Count - 1)));

	/// <summary>
	/// Emits the trailing comma for a list <see cref="RewritesTrailingComma{T}"/> accepted.
	/// </summary>
	/// <remarks>
	/// Whether the list ends up broken is reflow's decision, taken on this same run, so the comma
	/// cannot be chosen from the source the way the preservation rules are. It goes in as an
	/// <c>IfBreak</c> against the enclosing group and is resolved when that group's fit is measured —
	/// which is also what makes the rule idempotent, since a second run measures the same group and
	/// reaches the same branch.
	/// </remarks>
	internal static void PrintTrailingComma(PrintContext context)
	{
		var options = context.Options;
		var arena = context.Arena;

		if (options.TrailingCommaInMultilineLists && options.TrailingCommaInSinglelineLists)
		{
			// Wanted either way, so there is nothing for the printer to decide.
			arena.Synthetic(CSharpSyntheticText.Comma);
			return;
		}

		using var ifBreak = arena.IfBreak();

		using (ifBreak.Branch())
		{
			if (options.TrailingCommaInSinglelineLists)
				arena.Synthetic(CSharpSyntheticText.Comma);
		}

		using (ifBreak.Branch())
		{
			if (options.TrailingCommaInMultilineLists)
				arena.Synthetic(CSharpSyntheticText.Comma);
		}
	}

	/// <summary>
	/// True when the author already spread this construct over more than one line.
	/// </summary>
	/// <remarks>
	/// dotnet format never joins lines; neither should Curb. Reflow exists to break a line that is
	/// too long, not to gather up one somebody deliberately opened out — collapsing a laid-out
	/// argument list and then re-breaking it somewhere else is the single largest source of churn a
	/// formatter can inflict on a repository it is being introduced to.
	///
	/// False throughout under <c>csharp_keep_existing_linebreaks = false</c>, which is most of what
	/// deterministic mode means at the list printers: each of them already has a width-driven branch
	/// for a construct the author left on one line, and this makes that the only branch.
	/// </remarks>
	internal static bool SpansLines(SyntaxNode node, PrintContext context)
	{
		var span = node.Span;
		return context.AuthorBroke(span.Start, span.End);
	}

	/// <summary>
	/// True when the block an expression finishes with is one that positions its own contents.
	/// </summary>
	/// <remarks>
	/// Looks through calls to reach it: in <c>Outer(Inner(new Options { … }))</c> the initializer is
	/// the tail of the whole argument, not of the outer call, and it anchors where dotnet format
	/// anchors it — to the line the statement began on — rather than gaining a level for every call
	/// it happens to be nested inside.
	/// </remarks>
	internal static bool EndsWithOwnBlock(ExpressionSyntax expression) => expression switch
	{
		InvocationExpressionSyntax invocation => LastArgumentEndsWithOwnBlock(invocation.ArgumentList),

		// `Add((1, () => { … }))`: the tuple's last element supplies the block, and the tuple adds no indent of its
		// own, so the list around it has nothing to lay out (issue #395).
		TupleExpressionSyntax { Arguments.Count: > 0 } tuple => TupleHoldsOwnBlock(tuple),

		// A creation with an initializer of its own already answers true through BringsOwnBlock;
		// these are the ones carrying only arguments, such as `new(new Limiter(new Options { … }))`.
		ObjectCreationExpressionSyntax { Initializer: null, ArgumentList: { } arguments } => LastArgumentEndsWithOwnBlock(arguments),
		ImplicitObjectCreationExpressionSyntax { Initializer: null } implicitCreation => LastArgumentEndsWithOwnBlock(implicitCreation.ArgumentList),

		// An expression-bodied lambda whose tail is itself a callback ending in a block — `builder
		// => builder.Add(x => { … })` — hugs exactly like a block-bodied one once that block opens.
		// Delegates to the stricter EndsWithBlockBodiedCallback rather than recursing back through
		// this switch's BringsOwnBlock fallback: a `with` or object initializer at the tail can
		// still print flat, and unlike an actual block its own group cannot supply the break a long
		// preceding member chain needs once the outer one is skipped.
		AnonymousFunctionExpressionSyntax { Block: null } lambda => EndsWithBlockBodiedCallback(lambda),

		_ => BringsOwnBlock(expression),
	};

	/// <summary>
	/// True when an element of a tuple is a block lambda or a creation with an initializer, wherever in the tuple.
	/// </summary>
	/// <remarks>
	/// `Add((() => { … }, "name"))` and `Add((target, new P { … }), "name")`: the element's block hangs off the line
	/// the tuple opens on, as the last element's does, and the tuple adds no indent of its own (issue #414).
	/// </remarks>
	private static bool TupleHoldsOwnBlock(TupleExpressionSyntax tuple)
	{
		foreach (var argument in tuple.Arguments)
		{
			if (
				argument.Expression is AnonymousFunctionExpressionSyntax { Block: not null } or ObjectCreationExpressionSyntax
				{
					Initializer: not null
				} or ImplicitObjectCreationExpressionSyntax { Initializer: not null }
			)
				return true;
		}

		return false;
	}

	/// <summary>
	/// True for an argument whose own layout indents its continuation lines a level in from where it
	/// starts: a call or creation through its argument list, a member chain at its dots, a ternary at
	/// its <c>?</c> and <c>:</c>, and a lambda through its body.
	/// </summary>
	/// <remarks>
	/// A binary expression is the exception that keeps this a list rather than "anything": its
	/// operands continue at the level it is printed at, so inside an argument list they already sit
	/// one level in, and taking the list's level back off would put <c>Foo(a &amp;&amp;</c> /
	/// <c>b)</c> at the statement's own indent.
	/// </remarks>
	private static bool IndentsOwnContinuation(ExpressionSyntax expression) => expression switch
	{
		InvocationExpressionSyntax or ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax or MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or ConditionalAccessExpressionSyntax or ConditionalExpressionSyntax =>
			true,
		AnonymousFunctionExpressionSyntax { ExpressionBody: not null } => true,
		AwaitExpressionSyntax awaitExpression => IndentsOwnContinuation(awaitExpression.Expression),
		PrefixUnaryExpressionSyntax prefix => IndentsOwnContinuation(prefix.Operand),
		CastExpressionSyntax cast => IndentsOwnContinuation(cast.Expression),
		_ => false,
	};

	/// <summary>
	/// How many levels into <paramref name="element"/> its first continuation line sits: two for a lambda
	/// whose expression body hangs a level off the arrow's line, none for an argument whose value a
	/// <c>//</c> comment holds below its <c>name:</c>, one for everything else.
	/// </summary>
	private static int ContinuationLevels(SyntaxNode element, PrintContext context)
	{
		var value = element switch
		{
			ArgumentSyntax argument => argument.Expression,
			AttributeArgumentSyntax argument => argument.Expression,
			ExpressionSyntax expression => expression,
			_ => null,
		};

		// `expectedErrors:` / `// note` / `Diagnostic(…)`: the comment keeps the value on a line of its
		// own, so that line is the first continuation, and it is written at the element's base rather
		// than a level into it. Based a level to the left, the comment and the value walked a level left
		// on every run (issue #16).
		if (value is not null && value != element && ValueBelowComment(element, value, context))
			return 0;

		return value is LambdaExpressionSyntax { ExpressionBody: { } body } lambda && context.AuthorJoined(
			lambda.ArrowToken.Span.End,
			body.SpanStart
		) && HangsOnArrowLine(body) ? 2 : 1;
	}

	/// <summary>
	/// True when an argument's value starts on a later line than the argument does and a <c>//</c>
	/// comment between the two keeps it there. Without one, the value joins the line its <c>name:</c> is on.
	/// </summary>
	private static bool ValueBelowComment(SyntaxNode element, ExpressionSyntax value, PrintContext context)
	{
		var first = value.GetFirstToken();
		if (!context.AuthorBroke(element.SpanStart, first.SpanStart))
			return false;

		if (EndsWithLineComment(first.GetPreviousToken()))
			return true;

		foreach (var trivia in first.LeadingTrivia)
		{
			if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia))
				return true;
		}

		return false;
	}

	/// <summary>
	/// The source indent, in columns, of the first line inside <paramref name="node"/> after the one it
	/// starts on, or -1 when the author kept it on one line or that line says nothing about its offset.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Blank lines, comment lines and the inside of a multi-line string are passed over: only a line
	/// that starts with a token of its own says where the author put a continuation.
	/// </para>
	/// <para>
	/// A line that starts with a brace or a closing token answers -1. Those sit at the level of the
	/// line their construct starts on, not a level in from it, so they cannot stand for the
	/// continuation one level into the subtree, and reading one as if it did moved the argument a
	/// level left on every run.
	/// </para>
	/// </remarks>
	private static int ContinuationIndent(SyntaxNode node, PrintContext context)
	{
		if (!SpansLines(node, context))
			return -1;

		var text = context.Text;
		var lines = text.Lines;
		var end = node.Span.End;

		for (var number = lines.GetLineFromPosition(node.SpanStart).LineNumber + 1; number < lines.Count; number++)
		{
			var line = lines[number];
			if (line.Start >= end)
				break;

			var first = line.Start;
			while (first < line.End && text[first] is ' ' or '\t')
				first++;

			if (first == line.End || first >= end)
				continue;

			var token = node.FindToken(first);
			if (token.SpanStart != first)
				continue;

			// An argument list's `(` joins the line above, so the line it starts is no continuation of
			// Curb's. Read as one, `new Options` / `(` / `a,` / `)` based the list on the `(`, and the
			// `)` landed a level left of where the next run put it back (issue #16).
			if (token.IsKind(SyntaxKind.OpenParenToken) && token.Parent is ArgumentListSyntax)
				continue;

			if (OpensBraceLineAbove(node, token, line.Start, context))
				return -1;

			return token.Kind() is SyntaxKind.OpenBraceToken or SyntaxKind.CloseBraceToken or SyntaxKind.CloseParenToken or SyntaxKind.CloseBracketToken
				? -1
				: context.SourceIndent(first);
		}

		return -1;
	}

	/// <summary>
	/// True when Curb opens out an initializer or anonymous type that starts above
	/// <paramref name="lineStart"/>, inside <paramref name="node"/>, and so puts its brace on a line of
	/// its own ahead of <paramref name="token"/>'s.
	/// </summary>
	/// <remarks>
	/// That brace, not the token, starts the first continuation line Curb writes, and a brace line reads
	/// as -1 on the next run. Reading the token's column instead based `Create(new[] { a,` / `b })` on
	/// the elements' column on the first run and on the indent on the second, so the opened-out braces
	/// moved by tens of columns between the two (issue #16).
	/// </remarks>
	private static bool OpensBraceLineAbove(SyntaxNode node, SyntaxToken token, int lineStart, PrintContext context)
	{
		var options = context.Options;
		for (var current = token.Parent; current is not null && current != node; current = current.Parent)
		{
			switch (current)
			{
				case InitializerExpressionSyntax initializer when initializer.OpenBraceToken.SpanStart < lineStart &&
					initializer.Parent is BaseObjectCreationExpressionSyntax or ArrayCreationExpressionSyntax or ImplicitArrayCreationExpressionSyntax && options.NewLineBeforeMembersInObjectInitializers && initializer.IsKind(
					SyntaxKind.ObjectInitializerExpression
				) && BraceOnOwnLine(BraceStyle.ObjectCollectionArrayInitializers, context) && SpansLines(initializer, context):
					return true;

				case AnonymousObjectCreationExpressionSyntax anonymous when anonymous.OpenBraceToken.SpanStart < lineStart &&
					(options.NewLineBeforeMembersInAnonymousTypes || options.NewLineBeforeMembersInObjectInitializers) && BraceOnOwnLine(
					BraceStyle.AnonymousTypes,
					context
				) && SpansLines(anonymous, context):
					return true;
			}
		}

		return false;
	}

	private static bool LastArgumentEndsWithOwnBlock(BaseArgumentListSyntax? arguments) =>
		arguments is { Arguments.Count: > 0 } && EndsWithOwnBlock(arguments.Arguments[^1].Expression);

	/// <summary>
	/// True when an expression, followed strictly through calls and creations, resolves to a
	/// genuinely block-bodied lambda or anonymous method — the one tail shape guaranteed to hardline
	/// regardless of how long everything ahead of it is. Deliberately narrower than
	/// <see cref="EndsWithOwnBlock"/>: a `with` expression or object initializer can still print flat,
	/// so treating it the same way here would let a caller skip a breakable group that a long chain
	/// in front of it still needs.
	/// </summary>
	internal static bool EndsWithBlockBodiedCallback(ExpressionSyntax expression) => expression switch
	{
		InvocationExpressionSyntax invocation => LastArgumentEndsWithBlockBodiedCallback(invocation.ArgumentList),
		ObjectCreationExpressionSyntax { Initializer: null, ArgumentList: { } arguments } => LastArgumentEndsWithBlockBodiedCallback(arguments),
		ImplicitObjectCreationExpressionSyntax { Initializer: null } implicitCreation => LastArgumentEndsWithBlockBodiedCallback(implicitCreation.ArgumentList),
		AnonymousFunctionExpressionSyntax { Block: null, ExpressionBody: { } body } => EndsWithBlockBodiedCallback(body),
		AnonymousFunctionExpressionSyntax function => function.Block is not null,
		_ => false,
	};

	private static bool LastArgumentEndsWithBlockBodiedCallback(BaseArgumentListSyntax? arguments) =>
		arguments is { Arguments.Count: > 0 } && EndsWithBlockBodiedCallback(arguments.Arguments[^1].Expression);

	/// <summary>Emits the separator between two top-level items, preserving at most one blank line.</summary>
	private static void Separate(PrintContext context, ref int previousEnd, SyntaxNode next)
	{
		if (previousEnd < 0)
		{
			previousEnd = next.Span.End;
			return;
		}

		context.Arena.HardLine(DocFlags.OnlyIfNotAtLineStart);

		// Through the same configuration as every other separator, so a compilation unit's members —
		// externs, usings, assembly attributes and the namespace itself — obey the caps and minimums
		// rather than being the one place that still hard-codes a single blank line.
		//
		// Suppressed when next starts with a directive: EffectiveStart measures to a member's first
		// comment or directive, not the member's own keyword, so a positive minimum (e.g.
		// csharp_blank_lines_around_type's default of 1) would otherwise force a blank line between
		// the previous item and a #region/#endregion wrapped immediately around this one — landing
		// inside the region rather than around it. Same reasoning as AfterUsingList above.
		// A region boundary is skipped outright rather than floored to zero — zero is still a floor
		// under whatever the author already wrote, which double-counts against the region force inside
		// the trivia walk this leads into moments later (see PrintTypeBody's member loop for the same
		// fix, and why).
		if (!NextStartsWithRegionBoundary(next.GetFirstToken(includeZeroWidth: true)))
		{
			var minimum = next is MemberDeclarationSyntax member && !NextStartsWithDirective(next) ? MinimumBlankLinesFor(member, context) : 0;
			context.BlankLines(context.DeclarationSeparation(previousEnd, EffectiveStart(next), minimum));
		}

		previousEnd = next.Span.End;
	}

	/// <summary>
	/// Where a node effectively starts for blank-line purposes: its first comment or directive if it
	/// has one, otherwise the node itself. Measuring to the node would count a comment's own line as
	/// a blank one.
	/// </summary>
	/// <summary>Where a token's first comment or directive begins, for blank-line measurement.</summary>
	private static int EffectiveTriviaStart(SyntaxToken token)
	{
		foreach (var trivia in token.LeadingTrivia)
		{
			if (trivia.Kind() is not (SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia))
				return trivia.SpanStart;
		}
		return token.SpanStart;
	}

	private static int EffectiveStart(SyntaxNode node) => EffectiveTriviaStart(node.GetFirstToken());
}
