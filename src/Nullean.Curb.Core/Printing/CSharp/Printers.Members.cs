using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Nullean.Curb.Documents;
using Nullean.Curb.Options;

namespace Nullean.Curb.Printing.CSharp;

/// <summary>Enums, operators, indexers, delegates and block-scoped namespaces.</summary>
internal static partial class Printers
{
	public static void EnumDeclaration(EnumDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);
		TokenPrinter.Print(node.EnumKeyword, context);
		arena.Synthetic(SyntheticText.Space);
		TokenPrinter.Print(node.Identifier, context);

		if (node.BaseList is not null)
		{
			PrintBaseList(node.BaseList, context);
		}

		var oneLine = KeepsOneLine(node.OpenBraceToken, node.CloseBraceToken, context) && context.Options.PlaceSimpleEnumOnSingleLine;
		if (!oneLine || HeaderWasBroken(node.BaseList, default, context))
			BeforeOpenBrace(BraceStyle.Types, context);
		else
			arena.Synthetic(SyntheticText.Space);

		using (arena.ForceFlatIf(oneLine))
			PrintEnumBody(node, context);
	}

	private static void PrintEnumBody(EnumDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;
		TokenPrinter.Print(node.OpenBraceToken, context);

		var rewritesComma = RewritesTrailingComma(node.Members, node.CloseBraceToken, context);

		using (arena.Indent())
		{
			var previousEnd = node.OpenBraceToken.Span.End;
			for (var i = 0; i < node.Members.Count; i++)
			{
				arena.HardLine(DocFlags.OnlyIfNotAtLineStart);

				// A member that starts with a region boundary leaves the gap to the region's own exact
				// count, as PrintTypeBody's members do. Measuring it here as well stacked the blank line the
				// first run forced above an `#endregion` on top of the force itself, so every run added one
				// (issue #165).
				if (i == 0 || !NextStartsWithRegionBoundary(node.Members[i].GetFirstToken(includeZeroWidth: true)))
					context.BlankLines(context.DeclarationSeparation(previousEnd, EffectiveStart(node.Members[i])));

				Node.Print(node.Members[i], context);
				previousEnd = node.Members[i].Span.End;

				if (rewritesComma && i == node.Members.Count - 1)
					continue;

				if (i < node.Members.SeparatorCount)
					TokenPrinter.Print(node.Members.GetSeparator(i), context);
			}

			if (rewritesComma)
				PrintTrailingComma(context);

			// What sits above the closing brace — an `#endregion`, a comment — belongs to the members, so
			// it is printed at their level, the way PrintTypeBody prints it. Printed with the brace, it
			// landed at the brace's column, and an `#endregion` there at column 0 (issue #165).
			if (TokenPrinter.HasLeadingContent(node.CloseBraceToken))
			{
				if (!NextStartsWithRegionBoundary(node.CloseBraceToken))
				{
					arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
					context.BlankLines(context.DeclarationSeparation(previousEnd, EffectiveTriviaStart(node.CloseBraceToken)));
				}
				TokenPrinter.PrintLeadingTrivia(node.CloseBraceToken, context, trailingBreak: false);
			}
		}

		using (arena.IndentIf(context.Options.IndentBraces))
		{
			arena.HardLine(DocFlags.Reindent);
			TokenPrinter.PrintWithoutLeadingTrivia(node.CloseBraceToken, context);
		}

		TokenPrinter.PrintIfPresent(node.SemicolonToken, context);
	}

	public static void EnumMemberDeclaration(EnumMemberDeclarationSyntax node, PrintContext context)
	{
		PrintAttributeLists(node.AttributeLists, context);
		TokenPrinter.Print(node.Identifier, context);
		Node.Print(node.EqualsValue, context);
	}

	public static void OperatorDeclaration(OperatorDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);
		DeclarationType(node.ReturnType, context);

		// `static int I.operator +(...)`, a static abstract interface member's implementation.
		if (node.ExplicitInterfaceSpecifier is not null)
			ExplicitInterfaceSpecifier(node.ExplicitInterfaceSpecifier, context);

		TokenPrinter.Print(node.OperatorKeyword, context);
		arena.Synthetic(SyntheticText.Space);

		// C# 11's `operator checked +`. Dropping it does not fail to compile, it silently changes
		// which operator is declared — so this is one of the few printer omissions that would have
		// altered behaviour rather than layout. The content verifier is what caught it.
		PrintCheckedKeyword(node.CheckedKeyword, context);

		TokenPrinter.Print(node.OperatorToken, context);
		Spacing.BeforeDeclarationParens(context);
		Node.Print(node.ParameterList, context);

		if (node.Body is not null)
		{
			if (!TryPrintExpressionBody(node.Body, context.Options.ExpressionBodiedOperators, context))
				PrintBody(node.Body, BraceStyle.Methods, context);
			return;
		}

		if (node.ExpressionBody is not null)
		{
			arena.Synthetic(SyntheticText.Space);
			Node.Print(node.ExpressionBody, context);
		}

		TokenPrinter.PrintIfPresent(node.SemicolonToken, context);
	}

	/// <summary>Emits an operator's <c>checked</c> keyword, which is absent on the ordinary form.</summary>
	private static void PrintCheckedKeyword(SyntaxToken keyword, PrintContext context)
	{
		if (keyword.RawKind == 0)
			return;

		TokenPrinter.Print(keyword, context);
		context.Arena.Synthetic(SyntheticText.Space);
	}

	public static void ConversionOperatorDeclaration(ConversionOperatorDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);
		TokenPrinter.Print(node.ImplicitOrExplicitKeyword, context);
		arena.Synthetic(SyntheticText.Space);

		if (node.ExplicitInterfaceSpecifier is not null)
			ExplicitInterfaceSpecifier(node.ExplicitInterfaceSpecifier, context);

		TokenPrinter.Print(node.OperatorKeyword, context);
		arena.Synthetic(SyntheticText.Space);

		// `explicit operator checked int(...)`, the conversion form of the same C# 11 feature.
		PrintCheckedKeyword(node.CheckedKeyword, context);

		Node.Print(node.Type, context);
		Spacing.BeforeDeclarationParens(context);
		Node.Print(node.ParameterList, context);

		if (node.Body is not null)
		{
			if (!TryPrintExpressionBody(node.Body, context.Options.ExpressionBodiedOperators, context))
				PrintBody(node.Body, BraceStyle.Methods, context);
			return;
		}

		if (node.ExpressionBody is not null)
		{
			arena.Synthetic(SyntheticText.Space);
			Node.Print(node.ExpressionBody, context);
		}

		TokenPrinter.PrintIfPresent(node.SemicolonToken, context);
	}

	public static void IndexerDeclaration(IndexerDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);
		DeclarationType(node.Type, context);

		if (node.ExplicitInterfaceSpecifier is not null)
			ExplicitInterfaceSpecifier(node.ExplicitInterfaceSpecifier, context);

		TokenPrinter.Print(node.ThisKeyword, context);
		Node.Print(node.ParameterList, context);

		// IDE0026: a get-only indexer, the same rewrite a get-only property takes. The key was bound
		// and never read here, so it converted nothing (#260).
		if (TryPrintExpressionProperty(node.AccessorList, context.Options.ExpressionBodiedIndexers, context))
			return;

		Node.Print(node.AccessorList, context);

		if (node.ExpressionBody is not null)
		{
			arena.Synthetic(SyntheticText.Space);
			Node.Print(node.ExpressionBody, context);
		}

		TokenPrinter.PrintIfPresent(node.SemicolonToken, context);
	}

	/// <summary>An indexer's <c>[int i, int j]</c>.</summary>
	/// <remarks>
	/// A line the author broke stays broken, at the column they gave it, as a method's parameters do:
	/// dotnet format leaves it, and joining it lengthened a line they had wrapped on purpose (issue #201).
	/// </remarks>
	public static void BracketedParameterList(BracketedParameterListSyntax node, PrintContext context)
	{
		var arena = context.Arena;
		Spacing.BeforeOpenBracket(context);
		var register = node.Parameters.Count > 0 ? ClaimLinesAsWritten(node, context) : -1;
		TokenPrinter.Print(node.OpenBracketToken, context);

		if (register < 0)
		{
			Spacing.InsideBrackets(context);
			for (var i = 0; i < node.Parameters.Count; i++)
			{
				Node.Print(node.Parameters[i], context);
				if (i >= node.Parameters.SeparatorCount)
					continue;
				Spacing.BeforeComma(context);
				TokenPrinter.Print(node.Parameters.GetSeparator(i), context);
				Spacing.AfterComma(context);
			}

			Spacing.InsideBrackets(context);
			TokenPrinter.Print(node.CloseBracketToken, context);
			return;
		}

		using (arena.Indent())
			ParametersAsWritten(node.OpenBracketToken, node.Parameters, register, context);

		if (!LineAsWritten(node.Parameters[^1].Span.End, node.CloseBracketToken, register, context))
			Spacing.InsideBrackets(context);
		TokenPrinter.Print(node.CloseBracketToken, context);
		ReleaseLinesAsWritten(register, context);
	}

	public static void NamespaceDeclaration(NamespaceDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		TokenPrinter.Print(node.NamespaceKeyword, context);
		arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Name, context);

		if (CanBeFileScoped(node, context))
		{
			PrintAsFileScoped(node, context);
			return;
		}

		var oneLine = KeepsOneLine(node.OpenBraceToken, node.CloseBraceToken, context);

		using (arena.ForceFlatIf(oneLine))
		{
			if (oneLine)
				arena.Synthetic(SyntheticText.Space);
			else
				BeforeOpenBrace(BraceStyle.Types, context);

			PrintNamespaceBody(node, context);
		}
	}

	/// <summary>
	/// Whether this block namespace may be rewritten as a file-scoped one.
	/// </summary>
	/// <remarks>
	/// A file-scoped namespace takes everything after it to the end of the file, so the conversion is
	/// only meaning-preserving when there is nothing else at the top level and nothing nested that
	/// declares a namespace of its own. Both are decidable from the tree, which is why Curb can answer
	/// this without a compilation — and both are refusals rather than best guesses, because getting
	/// either wrong moves types into a namespace they were never in.
	/// </remarks>
	private static bool CanBeFileScoped(NamespaceDeclarationSyntax node, PrintContext context)
	{
		if (context.Options.NamespaceStyle != NamespaceStyle.FileScoped)
			return false;

		// A project that compiles as C# 9 or older rejects a file-scoped namespace (issue #298).
		if (!context.Options.LanguageAllows(LanguageVersion.CSharp10))
			return false;

		// Not the only thing in the file, so whatever sits beside it would be swallowed.
		if (node.Parent is not CompilationUnitSyntax unit || unit.Members.Count != 1)
			return false;

		// A comment or directive on its own line above the opening brace would have to cross the
		// semicolon that replaces the brace. The conversion used to drop it, and the content check
		// refused the file; rare enough to leave the block as it is instead.
		if (TokenPrinter.HasLeadingContent(node.OpenBraceToken))
			return false;

		foreach (var member in node.Members)
		{
			if (member is BaseNamespaceDeclarationSyntax)
				return false;
		}

		return true;
	}

	/// <summary>
	/// Emits a block namespace in the file-scoped form.
	/// </summary>
	/// <remarks>
	/// The declared token delta: the opening brace becomes a semicolon and the closing brace goes.
	/// Members print at the compilation unit's level rather than one deeper, which is where the whole
	/// file coming back an indent comes from — there is no re-indent pass, just an indent scope that
	/// is never opened.
	/// </remarks>
	private static void PrintAsFileScoped(NamespaceDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		arena.Synthetic(CSharpSyntheticText.Semicolon);
		context.NamespaceUnwrapped = true;

		// A blank line under the declaration whatever the author had under the brace, which is what
		// Roslyn's own fixer writes. Emitted once, up front, so the usings and the members that
		// follow are separated by the ordinary rules rather than by a special case for whichever
		// happens to come first.
		arena.HardLine();
		arena.HardLine();

		// Negative means "nothing precedes this", which is how Separate is told to emit no separator
		// of its own. Without it the blank line above is added to whatever the author already had
		// under the brace, and a file that had one came out with two.
		var previousEnd = -1;

		// The compilation unit's directives, when csharp_using_directive_placement asked for them to be
		// inside the namespace. Leaving them untaken dropped them from the output, and the content
		// check refused every such file (issues #184 and #185).
		var moved = context.TakeUsingsToPlaceInside();
		if (moved.Count > 0)
		{
			PrintUsings(node, moved, context, ref previousEnd, moved: true);

			// The namespace's own directives keep the gap they had under the brace; see PrintNamespaceBody.
			previousEnd = node.OpenBraceToken.Span.End;
		}

		// A comment after the opening brace, which the output no longer has (issue #182). It follows
		// the moved directives, because the brace closes the region the content check compares as a
		// permutation and the comment comes after it; with nothing moved it is simply the first thing
		// under the declaration. It then reads as the leading comment of whatever comes next, as it
		// does on the next run: no blank line is forced under it, and one the author left is kept.
		var braceComments = TokenPrinter.HasAnyContent(node.OpenBraceToken);
		if (moved.Count > 0 && braceComments)
			AfterUsingList(context, ref previousEnd, hadUsings: true);

		if (braceComments && TokenPrinter.PrintTrailingCommentsOnOwnLine(node.OpenBraceToken, context))
		{
			SyntaxNode? next = node.Usings.Count > 0 ? node.Usings[0] : node.Members.Count > 0 ? node.Members[0] : null;
			if (next is not null && !NextStartsWithDirective(next))
				context.BlankLines(context.DeclarationSeparation(node.OpenBraceToken.Span.End, EffectiveStart(next)));
			previousEnd = -1;
		}

		PrintUsings(node, node.Usings, context, ref previousEnd);
		AfterUsingList(context, ref previousEnd, moved.Count > 0 && !braceComments, node.Members.Count > 0 && NextStartsWithDirective(node.Members[0]));

		foreach (var member in node.Members)
		{
			Separate(context, ref previousEnd, member);
			PrintMember(member, context);
		}

		// The closing brace is gone; a comment written above it is not, and neither is the blank line
		// the author left in front of it. Skipped when a region boundary follows — see the type
		// body's closing brace in Printers.cs for why.
		if (TokenPrinter.HasLeadingContent(node.CloseBraceToken))
		{
			if (!NextStartsWithRegionBoundary(node.CloseBraceToken))
			{
				arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
				if (context.BlankLinesBetween(previousEnd, LeadingContentStart(node.CloseBraceToken)) > 0)
					arena.HardLine();
			}

			TokenPrinter.PrintLeadingTrivia(node.CloseBraceToken, context, trailingBreak: false);

			// The line the comment ends, which the brace would otherwise have ended. Left open, the
			// comment kept its trailing whitespace, and the next run, reading it as the file's last
			// trivia, removed it.
			if (node.SemicolonToken.RawKind == 0)
				arena.HardLine();
		}

		TokenPrinter.PrintIfPresent(node.SemicolonToken, context);
	}

	/// <summary>Where a token's first comment or directive starts, or the token itself.</summary>
	private static int LeadingContentStart(SyntaxToken token)
	{
		foreach (var trivia in token.LeadingTrivia)
		{
			if (trivia.Kind() is not (SyntaxKind.WhitespaceTrivia or SyntaxKind.EndOfLineTrivia))
				return trivia.SpanStart;
		}

		return token.SpanStart;
	}

	private static void PrintNamespaceBody(NamespaceDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;
		TokenPrinter.Print(node.OpenBraceToken, context);
		var closeBraceTriviaPrinted = false;

		using (arena.Indent())
		{
			var previousEnd = node.OpenBraceToken.Span.End;

			// The compilation unit's own directives, when csharp_using_directive_placement asked for
			// them to be in here. They print ahead of any this namespace already had.
			var moved = context.TakeUsingsToPlaceInside();
			if (moved.Count > 0)
			{
				PrintUsings(node, moved, context, ref previousEnd, moved: true);

				// The namespace's own directives keep the gap they had under the brace, which is what
				// dotnet format leaves. Measured from where the moved ones ended, it was the distance
				// from the top of the file instead.
				previousEnd = node.OpenBraceToken.Span.End;
			}

			PrintUsings(node, node.Usings, context, ref previousEnd);
			var hadUsings = moved.Count > 0 || node.Usings.Count > 0;
			var nextAfterUsings = node.Members.Count > 0 ? NextStartsWithDirective(node.Members[0]) : NextStartsWithDirective(node.CloseBraceToken);
			AfterUsingList(context, ref previousEnd, hadUsings, nextAfterUsings);

			// The first member is separated from the brace above it by csharp_blank_lines_inside_
			// namespace, forced exactly rather than floored — the same relationship
			// BlankLinesInsideType has to a type body (see PrintTypeBody) — but only when nothing else
			// already claimed that gap: a using list, when present, already had its own exact count
			// forced above by AfterUsingList, so the member loop contributes nothing more on top of it
			// for the first member in that case.
			var first = true;
			foreach (var member in node.Members)
			{
				arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
				if (first && !hadUsings)
				{
					// Same RemoveBlankLinesNearBracesInDeclarations gate as PrintTypeBody's first
					// member: forced exactly by default, or floored (with BlankLinesInsideNamespace
					// as the floor) when the caller asked to preserve whatever the author wrote.
					context.BlankLines(
						context.Options.RemoveBlankLinesNearBracesInDeclarations
							? context.Options.BlankLinesInsideNamespace
							: context.DeclarationSeparation(previousEnd, EffectiveStart(member), context.Options.BlankLinesInsideNamespace)
					);
				}
				else if (!first && !NextStartsWithRegionBoundary(member.GetFirstToken(includeZeroWidth: true)))
				{
					// Region boundary skipped outright, not floored to zero — see PrintTypeBody's
					// member loop for why a floor still double-counts against the region force inside
					// PrintMember's own leading-trivia walk.
					var minimum = NextStartsWithDirective(member) ? 0 : MinimumBlankLinesFor(member, context);
					context.BlankLines(context.DeclarationSeparation(previousEnd, EffectiveStart(member), minimum));
				}
				first = false;
				PrintMember(member, context);
				previousEnd = member.Span.End;
			}

			// A comment, #region or #endregion written above the closing brace belongs to the members, so it is
			// printed here at their indent rather than with the brace at the namespace's: it was moved
			// to column 0 otherwise (nullean/curb#395, and for a comment issue #414). A type body does the same.
			closeBraceTriviaPrinted = TokenPrinter.HasLeadingContent(node.CloseBraceToken);
			if (closeBraceTriviaPrinted)
			{
				// A region boundary is left to the trivia walk's own exact-count handling; see PrintTypeBody.
				if (!NextStartsWithRegionBoundary(node.CloseBraceToken))
				{
					arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
					context.BlankLines(
						context.DeclarationSeparation(previousEnd, EffectiveTriviaStart(node.CloseBraceToken), context.Options.BlankLinesInsideNamespace)
					);
				}

				TokenPrinter.PrintLeadingTrivia(node.CloseBraceToken, context, trailingBreak: false);
			}
		}

		using (arena.IndentIf(context.Options.IndentBraces))
			arena.HardLine();

		if (closeBraceTriviaPrinted)
			TokenPrinter.PrintWithoutLeadingTrivia(node.CloseBraceToken, context);
		else
			TokenPrinter.Print(node.CloseBraceToken, context);

		TokenPrinter.PrintIfPresent(node.SemicolonToken, context);
	}

	public static void DelegateDeclaration(DelegateDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);
		TokenPrinter.Print(node.DelegateKeyword, context);
		arena.Synthetic(SyntheticText.Space);
		DeclarationType(node.ReturnType, context);
		TokenPrinter.Print(node.Identifier, context);

		if (node.TypeParameterList is not null)
			Node.Print(node.TypeParameterList, context);

		Spacing.BeforeDeclarationParens(context);
		Node.Print(node.ParameterList, context);

		foreach (var constraint in node.ConstraintClauses)
		{
			PrintConstraintClause(constraint, context);
		}

		TokenPrinter.Print(node.SemicolonToken, context);
	}
}
