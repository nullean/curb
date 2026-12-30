using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Nullean.Curb.Documents;
using Nullean.Curb.Options;

namespace Nullean.Curb.Printing.CSharp;

/// <summary>Patterns, designations, tuples and the smaller expression forms.</summary>
internal static partial class Printers
{
	public static void IsPatternExpression(IsPatternExpressionSyntax node, PrintContext context)
	{
		// A break the author put after `is` is theirs, the same as one between two alternatives of the
		// pattern that follows. Without this, `x is` / `A or` / `B` kept its `or` breaks and lost the
		// first one, which reads worse than either preserving all of them or none. One before `is` is
		// theirs too; it used to join, as `value is null`.
		var breakBefore = context.AuthorBroke(node.Expression.Span.End, node.IsKeyword.SpanStart);
		var breakAfter = context.AuthorBroke(node.IsKeyword.Span.End, node.Pattern.SpanStart);
		var anchor = EnterPatternContinuation(breakBefore || breakAfter, context);

		Node.Print(node.Expression, context);
		if (breakBefore)
			ContinuationLine(node.IsKeyword, anchor, context);
		else
			context.Arena.Synthetic(SyntheticText.Space);
		TokenPrinter.Print(node.IsKeyword, context);

		GapBeforePattern(node.IsKeyword, node.Pattern, anchor, joinsBraceUnderNone: true, context);
		Node.Print(node.Pattern, context);
		ExitPatternContinuation(anchor, context);
	}

	/// <summary>
	/// Claims a register for the continuation lines of a pattern the author broke, and captures in it how
	/// far the line the pattern starts on moved, as a broken binary chain does. Returns -1 when
	/// <paramref name="broken"/> is false.
	/// </summary>
	/// <remarks>
	/// Breaking to the ambient indent put a value after `is`, `or` or `not` at the statement's own column,
	/// and a subpattern after a broken `(` or `[` one level in, wherever the author had aligned it (issue
	/// #111). dotnet format moves each continuation line as far as that start line moved.
	/// </remarks>
	private static int EnterPatternContinuation(bool broken, PrintContext context)
	{
		if (!broken)
			return -1;

		// A case label's pattern measures from the switch, which captured its register already.
		if (context.CaseLabelContinuation >= 0)
			return context.CaseLabelContinuation;

		var anchor = context.EnterContinuation();
		context.Arena.LineShiftAnchor(anchor);
		return anchor;
	}

	/// <summary>Releases what <see cref="EnterPatternContinuation"/> claimed, if it claimed anything.</summary>
	private static void ExitPatternContinuation(int anchor, PrintContext context)
	{
		if (anchor >= 0 && anchor != context.CaseLabelContinuation)
			context.ExitContinuation();
	}

	/// <summary>
	/// The gap between <paramref name="before"/> (`is`, `not`, `and`, `or` or a subpattern's colon) and
	/// the pattern that follows it. A break the author put there keeps the offset they gave the next line.
	/// </summary>
	/// <remarks>
	/// A pattern whose leading brace places itself (see <see cref="BareRecursivePatternOwnsLeadingBrace"/>)
	/// gets nothing here. A break the author put there is theirs; one ahead of a property pattern's brace
	/// places that brace, so it follows <c>csharp_new_line_before_open_brace</c>. With the initializer
	/// flag off, dotnet format joins the brace back onto `is` or a colon, as it does onto a type, but
	/// leaves a break after `not`, `and` or `or` where the author put it, at their offset.
	/// </remarks>
	private static void GapBeforePattern(SyntaxToken before, PatternSyntax pattern, int anchor, bool joinsBraceUnderNone, PrintContext context)
	{
		if (PatternOwnsLeadingBrace(pattern, context))
			return;

		if (!context.AuthorBroke(before.Span.End, pattern.SpanStart))
		{
			context.Arena.Synthetic(SyntheticText.Space);
			return;
		}

		if (!OpensWithPropertyBrace(pattern))
		{
			ContinuationLine(pattern.GetFirstToken(), anchor, context);
			return;
		}

		if (!context.Options.NewLineBeforeOpenBrace.HasFlag(BraceStyle.ObjectCollectionArrayInitializers))
		{
			// A comment on the line before the brace ends that line, so there is nothing to join onto.
			if (joinsBraceUnderNone && !TokenPrinter.HasLeadingContent(pattern.GetFirstToken()) && !EndsWithLineComment(before))
				context.Arena.Synthetic(SyntheticText.Space);
			else
				ContinuationLine(pattern.GetFirstToken(), anchor, context);
			return;
		}

		// The brace lands where this break leaves it, so csharp_indent_braces moves it in a level, as
		// BeforeOpenBrace does.
		using (context.Arena.IndentIf(context.Options.IndentBraces))
			context.Arena.HardLine();
	}

	/// <summary>
	/// Whether the first token of <paramref name="pattern"/> is a property pattern's <c>{</c>: a bare
	/// property pattern, or an <c>and</c>/<c>or</c> chain that starts with one.
	/// </summary>
	private static bool OpensWithPropertyBrace(PatternSyntax pattern) =>
		pattern.GetFirstToken().Parent is PropertyPatternClauseSyntax { Parent: RecursivePatternSyntax { Type: null, PositionalPatternClause: null } };

	/// <summary>
	/// Whether <paramref name="pattern"/> starts with a property pattern's brace that places itself, so the
	/// caller prints nothing ahead of it. See <see cref="BareRecursivePatternOwnsLeadingBrace"/>.
	/// </summary>
	private static bool PatternOwnsLeadingBrace(PatternSyntax pattern, PrintContext context) =>
		pattern.GetFirstToken().Parent is PropertyPatternClauseSyntax { Parent: RecursivePatternSyntax first } && BareRecursivePatternOwnsLeadingBrace(
			first,
			context
		);

	/// <summary>
	/// True for the exact shape RecursivePattern defers its leading brace-line to: a property-only
	/// pattern right after `is`, `not`, `and`, `or` or a subpattern's colon, possibly as the first
	/// alternative of an <c>and</c>/<c>or</c> chain, with nothing between that token and the brace in the
	/// source. Author-broken input keeps the caller's forced line instead, matching every other pattern shape,
	/// except a brace the author put below that token with no chain after it: that one is placed with what it
	/// holds, at the line <see cref="PropertyBraceOwnerLine"/> names.
	/// </summary>
	/// <remarks>
	/// The gap answers the same fits question as whether the property list wraps: dotnet format moves the
	/// brace to its own line whenever the pattern spans lines, after any of those tokens. A plain space
	/// from the caller could never move.
	/// </remarks>
	private static bool BareRecursivePatternOwnsLeadingBrace(RecursivePatternSyntax pattern, PrintContext context)
	{
		if (pattern is not { Type: null, PositionalPatternClause: null, PropertyPatternClause.Subpatterns.Count: > 0 })
			return false;

		// Up through the chains it starts, to the node that prints the gap ahead of it.
		SyntaxNode child = pattern;
		var parent = pattern.Parent;
		while (parent is BinaryPatternSyntax chain && chain.Left == child)
		{
			child = chain;
			parent = chain.Parent;
		}

		var before = parent switch
		{
			IsPatternExpressionSyntax isExpression => isExpression.IsKeyword,
			SubpatternSyntax { ExpressionColon: { } colon } => colon.ColonToken,
			UnaryPatternSyntax unary => unary.OperatorToken,
			BinaryPatternSyntax chain => chain.OperatorToken,
			_ => default,
		};

		if (before.RawKind == 0)
			return false;

		return !context.AuthorBroke(before.Span.End, pattern.SpanStart) ||
			(child == pattern && BraceOnOwnLine(BraceStyle.ObjectCollectionArrayInitializers, context));
	}

	/// <summary>
	/// Claims a register holding the indent of the line dotnet format places a property pattern's braces
	/// from, and returns it with the offset to read it at, or -1 where its braces follow the ambient indent.
	/// The caller owes <see cref="PrintContext.ExitContinuation"/>.
	/// </summary>
	/// <remarks>
	/// dotnet format puts a brace on a line of its own at the indent of the line holding the first token of
	/// whatever holds the pattern: the <c>is</c> expression, the <c>or</c> chain, the arm or the case label.
	/// That holds however deep the scope printing it, so in a lambda argument or a broken chain the braces
	/// sat a level right of where dotnet format put them back (issue #367). A condition on its <c>if</c> or
	/// <c>while</c> keyword's line adds a level. Deterministic layout never keeps a condition there once a
	/// brace inside it breaks, so <see cref="PrintContext.AuthorJoined"/> answers it in both modes.
	/// </remarks>
	private static int PropertyBraceOwnerLine(RecursivePatternSyntax node, PrintContext context, out int offset)
	{
		offset = 0;
		if (node.Parent is null || !BraceOnOwnLine(BraceStyle.ObjectCollectionArrayInitializers, context))
			return -1;

		// A pattern that starts what holds it has nothing above its brace to measure from.
		var owner = node.Parent.GetFirstToken();
		if (owner == node.PropertyPatternClause!.OpenBraceToken)
			return -1;

		if (OnConditionKeywordLine(owner, context))
			offset = context.LevelColumns;
		return OwnerLineAnchor(owner, context);
	}

	/// <summary>
	/// Whether <paramref name="token"/> is in an <c>if</c> or <c>while</c> condition, on the line that
	/// statement starts.
	/// </summary>
	private static bool OnConditionKeywordLine(SyntaxToken token, PrintContext context)
	{
		for (var node = token.Parent; node is not null; node = node.Parent)
		{
			switch (node)
			{
				case IfStatementSyntax ifStatement when ifStatement.Condition.Span.Contains(token.Span):
					// `else if` starts its line with the `else`.
					return context.AuthorJoined(ifStatement.IfKeyword.Span.End, token.SpanStart) &&
						!(ifStatement.Parent is ElseClauseSyntax elseClause && context.AuthorJoined(
							elseClause.ElseKeyword.Span.End,
							ifStatement.IfKeyword.SpanStart
						));
				case WhileStatementSyntax whileStatement when whileStatement.Condition.Span.Contains(token.Span):
					return context.AuthorJoined(whileStatement.WhileKeyword.Span.End, token.SpanStart);
				case StatementSyntax:
					return false;
			}
		}

		return false;
	}

	/// <summary>Breaks ahead of a positional subpattern the author put on a line of its own.</summary>
	/// <remarks>
	/// The line keeps the offset the author gave it, as any pattern continuation does, unless it starts
	/// with a property pattern's <c>{</c>. dotnet format places that brace one level in from the line the
	/// positional pattern starts on, wherever it was, as it places a brace anywhere (issue #206).
	/// </remarks>
	private static void SubpatternLine(SubpatternSyntax subpattern, SyntaxToken openParen, int anchor, PrintContext context)
	{
		var first = subpattern.GetFirstToken();
		if (first.Parent is not PropertyPatternClauseSyntax)
		{
			ContinuationLine(first, anchor, context);
			return;
		}

		// The anchor names a line by the source position its first text came from.
		var text = context.Text;
		var line = text.Lines.GetLineFromPosition(openParen.SpanStart);
		var lineStart = line.Start;
		while (lineStart < openParen.SpanStart && char.IsWhiteSpace(text[lineStart]))
			lineStart++;

		var register = context.EnterContinuation();
		context.Arena.SourceLineAnchor(register, lineStart);
		context.Arena.AlignedLine(register, context.Options.IndentSize);
		context.ExitContinuation();
	}

	public static void DeclarationPattern(DeclarationPatternSyntax node, PrintContext context)
	{
		Node.Print(node.Type, context);
		context.Arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Designation, context);
	}

	public static void RecursivePattern(RecursivePatternSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		// A break the author put inside the parentheses is theirs, at the offset they gave it; dotnet
		// format leaves them all.
		var positional = node.PositionalPatternClause;
		var positionalBroken = positional is not null && SpansLines(positional, context);
		var anchor = EnterPatternContinuation(positionalBroken, context);

		if (node.Type is not null)
			Node.Print(node.Type, context);

		if (positional is not null)
		{
			var subpatterns = positional.Subpatterns;
			TokenPrinter.Print(positional.OpenParenToken, context);
			using (arena.Indent())
			{
				if (subpatterns.Count > 0 && positionalBroken && context.AuthorBroke(positional.OpenParenToken.Span.End, subpatterns[0].SpanStart))
					SubpatternLine(subpatterns[0], positional.OpenParenToken, anchor, context);
				else if (
					node.Type is null && subpatterns.Count > 0 &&
					subpatterns[0]
						.GetFirstToken()
						.Kind() is SyntaxKind.LessThanToken or SyntaxKind.LessThanEqualsToken or SyntaxKind.GreaterThanToken or SyntaxKind.GreaterThanEqualsToken
				)
					// dotnet format leaves one space after the "(" of a bare positional pattern that opens with a relational
					// operator ("( >= 5, _)"), but not after "not", not for a parenthesized pattern and not after a type.
					arena.Synthetic(SyntheticText.Space);

				for (var i = 0; i < subpatterns.Count; i++)
				{
					Node.Print(subpatterns[i], context);
					if (i >= subpatterns.SeparatorCount)
						continue;
					TokenPrinter.Print(subpatterns.GetSeparator(i), context);
					if (positionalBroken && context.AuthorBroke(subpatterns[i].Span.End, subpatterns[i + 1].SpanStart))
						SubpatternLine(subpatterns[i + 1], positional.OpenParenToken, anchor, context);
					else
						arena.Synthetic(SyntheticText.Space);
				}
			}

			if (subpatterns.Count > 0 && positionalBroken && context.AuthorBroke(subpatterns[^1].Span.End, positional.CloseParenToken.SpanStart))
				ContinuationLine(positional.CloseParenToken, anchor, context);
			TokenPrinter.Print(positional.CloseParenToken, context);
			ExitPatternContinuation(anchor, context);
		}

		if (node.PropertyPatternClause is not null)
		{
			var property = node.PropertyPatternClause;
			var hasPrecedingContent = node.Type is not null || node.PositionalPatternClause is not null;

			if (property.Subpatterns.Count > 0)
			{
				// The brace has to answer the same fits question as the property list behind it — dotnet
				// format moves it to its own line whenever that list doesn't fit, the same way an
				// initializer's brace does. A plain space before an unconditionally-printed brace, as
				// before, could never move: the group guarding the list only ever affected what came
				// after the brace, not the brace itself. A bare pattern after `is`, `not`, `and`, `or` or a
				// subpattern's colon gets the same treatment for the gap to its brace — see
				// BareRecursivePatternOwnsLeadingBrace, whose callers skip their own separator in exactly this case.
				var ownsLeadingGap = hasPrecedingContent || BareRecursivePatternOwnsLeadingBrace(node, context);

				// A pattern the author opened out keeps their breaks, as an initializer does. Without
				// this the group only ever asked whether the list fits, and with no width everything
				// fits, so preservation mode joined a pattern dotnet format leaves alone.
				var asWritten = SpansLines(property, context);
				var subpatterns = property.Subpatterns;
				var rewritesComma = RewritesTrailingComma(subpatterns, property.CloseBraceToken, context);
				var ownerOffset = 0;
				var ownerLine = ownsLeadingGap ? PropertyBraceOwnerLine(node, context, out ownerOffset) : -1;
				var braceBroken = context.AuthorBroke(property.OpenBraceToken.GetPreviousToken().Span.End, property.OpenBraceToken.SpanStart);

				// A bare pattern's brace the author put on a line of its own keeps that line outside the group,
				// so `is` / `{ A: 1 }` is not opened out by it.
				var bareBraceBroken = ownsLeadingGap && !hasPrecedingContent && braceBroken;
				if (bareBraceBroken)
				{
					using (ownerLine >= 0 ? arena.AlignedIndent(ownerLine, ownerOffset) : default)
						BeforeOpenBrace(BraceStyle.ObjectCollectionArrayInitializers, context);
				}

				using (arena.Group())
				using (ownerLine >= 0 ? arena.AlignedIndent(ownerLine, ownerOffset) : default)
				{
					// dotnet format places this brace by the initializer flag of csharp_new_line_before_open_brace,
					// and only once the braces span lines: `Version { Major: 1,` / `Minor: 2 }` opens out fully.
					if (ownsLeadingGap && !bareBraceBroken)
					{
						if (asWritten && braceBroken)
							BeforeOpenBrace(BraceStyle.ObjectCollectionArrayInitializers, context);
						else
							BeforeOpenBraceWhenBroken(BraceStyle.ObjectCollectionArrayInitializers, context);
					}

					TokenPrinter.Print(property.OpenBraceToken, context);

					// A brace that stays on the line it follows hangs its members off that line, whatever
					// scope prints them: `if (a && o is P {` puts them a level in from the `if`, not from
					// the condition's own indent (issue #414). Brace-on-own-line patterns are placed from
					// their owner's line above instead.
					var braceLine = -1;
					if (HangsOffBraceLine(ownsLeadingGap, braceBroken, asWritten, context))
					{
						braceLine = context.EnterContinuation();
						arena.ContainingLineAnchor(braceLine, property.OpenBraceToken.SpanStart);
					}

					using (braceLine >= 0 ? arena.AlignedIndent(braceLine, 0) : default)
					{
						// Under csharp_indent_braces dotnet format puts the members a level in from the indented
						// brace and the closing brace at their column, not back under the opening one.
						using (arena.IndentIf(context.Options.IndentBraces))
						using (arena.Indent())
						{
							InsideBrace(property.OpenBraceToken.Span.End, subpatterns[0].SpanStart);
							for (var i = 0; i < subpatterns.Count; i++)
							{
								Node.Print(subpatterns[i], context);
								if (i >= subpatterns.SeparatorCount)
									continue;

								// The source's own trailing comma gives way when the options decide this one.
								if (rewritesComma && i == subpatterns.Count - 1)
									continue;

								TokenPrinter.Print(subpatterns.GetSeparator(i), context);

								// A trailing separator is followed by the closing line, not by another one —
								// both used to print, which joined as `Minor: 2,  }`.
								if (i >= subpatterns.Count - 1)
									continue;

								if (!asWritten)
									arena.Line();
								else if (context.AuthorBroke(subpatterns[i].Span.End, subpatterns[i + 1].SpanStart))
									arena.HardLine();
								else
									arena.Synthetic(SyntheticText.Space);
							}

							if (rewritesComma)
								PrintTrailingComma(context);
						}

						using (arena.IndentIf(context.Options.IndentBraces, levels: 2))
							InsideBrace(property.CloseBraceToken.GetPreviousToken().Span.End, property.CloseBraceToken.SpanStart);
						TokenPrinter.Print(property.CloseBraceToken, context);
					}

					if (braceLine >= 0)
						context.ExitContinuation();
				}

				if (ownerLine >= 0)
					context.ExitContinuation();

				// Just inside the braces, which open out with the group: dotnet format moves both edges of
				// `{ Major: 1,` / `Minor: 2 }` onto lines of their own, as it does an initializer's.
				void InsideBrace(int from, int to)
				{
					if (asWritten && context.AuthorBroke(from, to))
						arena.HardLine();
					else
						arena.Line();
				}
			}
			else
			{
				// `Version` / `{` / `}` — an empty pattern the author opened out stays opened out, with its
				// brace placed by the same flag as a populated one's.
				var ownerOffset = 0;
				var ownerLine = hasPrecedingContent ? PropertyBraceOwnerLine(node, context, out ownerOffset) : -1;
				var ownerScope = ownerLine >= 0 ? arena.AlignedIndent(ownerLine, ownerOffset) : default;
				if (hasPrecedingContent)
				{
					if (context.AuthorBroke(property.OpenBraceToken.GetPreviousToken().Span.End, property.OpenBraceToken.SpanStart))
						BeforeOpenBrace(BraceStyle.ObjectCollectionArrayInitializers, context);
					else
						arena.Synthetic(SyntheticText.Space);
				}

				TokenPrinter.Print(property.OpenBraceToken, context);

				if (TokenPrinter.HasLeadingContent(property.CloseBraceToken))
				{
					// A comment above the closing brace is its leading trivia; printed inside the indent it
					// sits where a member would, as an empty initializer's does.
					using (arena.IndentIf(context.Options.IndentBraces))
					using (arena.Indent())
					{
						arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
						TokenPrinter.PrintLeadingTrivia(property.CloseBraceToken, context, trailingBreak: false);
					}

					using (arena.IndentIf(context.Options.IndentBraces, levels: 2))
						arena.HardLine(DocFlags.Reindent);
				}
				else if (context.AuthorBroke(property.OpenBraceToken.Span.End, property.CloseBraceToken.SpanStart))
				{
					using (arena.IndentIf(context.Options.IndentBraces, levels: 2))
						arena.HardLine();
				}
				else
					arena.Synthetic(SyntheticText.Space);

				TokenPrinter.PrintWithoutLeadingTrivia(property.CloseBraceToken, context);
				ownerScope.Dispose();
				if (ownerLine >= 0)
					context.ExitContinuation();
			}
		}

		if (node.Designation is null)
			return;

		arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Designation, context);
	}

	/// <summary>
	/// True when a property pattern's members hang off the line its <c>{</c> is on: the brace stays on the line
	/// it follows, and the members are a level in from that line.
	/// </summary>
	/// <remarks>
	/// Only for members that can open out, so a pattern that stays on one line pays nothing for the anchor.
	/// </remarks>
	private static bool HangsOffBraceLine(bool followsToken, bool braceBroken, bool asWritten, PrintContext context) =>
		followsToken && !braceBroken && !context.Options.IndentBraces && !BraceOnOwnLine(BraceStyle.ObjectCollectionArrayInitializers, context) &&
			(asWritten || !context.Options.KeepExistingLinebreaks);

	public static void Subpattern(SubpatternSyntax node, PrintContext context)
	{
		if (node.ExpressionColon is null)
		{
			Node.Print(node.Pattern, context);
			return;
		}

		// `Address:` / `{ … }` — a nested pattern the author put on a line of its own stays there.
		var broken = context.AuthorBroke(node.ExpressionColon.ColonToken.Span.End, node.Pattern.SpanStart);
		var anchor = EnterPatternContinuation(broken, context);
		Node.Print(node.ExpressionColon.Expression, context);
		TokenPrinter.Print(node.ExpressionColon.ColonToken, context);

		GapBeforePattern(node.ExpressionColon.ColonToken, node.Pattern, anchor, joinsBraceUnderNone: true, context);
		Node.Print(node.Pattern, context);
		ExitPatternContinuation(anchor, context);
	}

	/// <summary>Covers <c>and</c>, <c>or</c> and relational patterns, all of which need spacing.</summary>
	public static void BinaryPattern(BinaryPatternSyntax node, PrintContext context)
	{
		// The same rule BinaryExpression follows: a chain the author broke stays broken, on whichever
		// side of the operator they broke it, and each continuation line keeps its offset. A long
		// `is A or B or C` written one alternative per line was closed up onto a single line, because
		// nothing here asked. That shape is everywhere in analyzer code and was among the largest
		// sources of churn measured on roslyn.
		var breakBefore = context.AuthorBroke(node.Left.Span.End, node.OperatorToken.SpanStart);
		var breakAfter = context.AuthorBroke(node.OperatorToken.Span.End, node.Right.SpanStart);
		var anchor = EnterPatternContinuation(breakBefore || breakAfter, context);

		Node.Print(node.Left, context);

		if (breakBefore)
			ContinuationLine(node.OperatorToken, anchor, context);
		else
			context.Arena.Synthetic(SyntheticText.Space);

		TokenPrinter.Print(node.OperatorToken, context);
		GapBeforePattern(node.OperatorToken, node.Right, anchor, joinsBraceUnderNone: false, context);
		Node.Print(node.Right, context);
		ExitPatternContinuation(anchor, context);
	}

	public static void UnaryPattern(UnaryPatternSyntax node, PrintContext context)
	{
		// `is not` / `{ … }` — a break the author put after `not` is theirs, as one after `is` or `or` is.
		var broken = context.AuthorBroke(node.OperatorToken.Span.End, node.Pattern.SpanStart);
		var anchor = EnterPatternContinuation(broken, context);
		TokenPrinter.Print(node.OperatorToken, context);

		GapBeforePattern(node.OperatorToken, node.Pattern, anchor, joinsBraceUnderNone: false, context);
		Node.Print(node.Pattern, context);
		ExitPatternContinuation(anchor, context);
	}

	public static void RelationalPattern(RelationalPatternSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.OperatorToken, context);
		context.Arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Expression, context);
	}

	public static void ListPattern(ListPatternSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		// Printed flat unless the author opened it out, in which case their breaks stay at the offsets
		// they gave them — the same rule a collection expression follows. The group is what a trailing
		// comma's IfBreak resolves against.
		var asWritten = SpansLines(node, context);
		var anchor = EnterPatternContinuation(asWritten, context);
		TokenPrinter.Print(node.OpenBracketToken, context);

		var rewritesComma = RewritesTrailingComma(node.Patterns, node.CloseBracketToken, context);

		using (arena.Group())
		{
			using (arena.Indent())
			{
				if (node.Patterns.Count > 0)
					Edge(node.OpenBracketToken.Span.End, node.Patterns[0].GetFirstToken());
				else
					Spacing.InsideBrackets(context);

				for (var i = 0; i < node.Patterns.Count; i++)
				{
					Node.Print(node.Patterns[i], context);
					if (i >= node.Patterns.SeparatorCount)
						continue;

					if (rewritesComma && i == node.Patterns.Count - 1)
						continue;

					Spacing.BeforeComma(context);
					TokenPrinter.Print(node.Patterns.GetSeparator(i), context);

					// A trailing comma runs straight into the closing bracket, not `, ]`.
					if (i >= node.Patterns.Count - 1)
						continue;

					if (asWritten && context.AuthorBroke(node.Patterns[i].Span.End, node.Patterns[i + 1].SpanStart))
						ContinuationLine(node.Patterns[i + 1].GetFirstToken(), anchor, context);
					else
						Spacing.AfterComma(context);
				}

				if (rewritesComma)
					PrintTrailingComma(context);
			}

			if (node.Patterns.Count > 0)
				Edge(node.CloseBracketToken.GetPreviousToken().Span.End, node.CloseBracketToken);
			else
				Spacing.InsideBrackets(context);
		}

		TokenPrinter.Print(node.CloseBracketToken, context);
		ExitPatternContinuation(anchor, context);

		if (node.Designation is not null)
		{
			arena.Synthetic(SyntheticText.Space);
			Node.Print(node.Designation, context);
		}

		void Edge(int from, SyntaxToken next)
		{
			if (asWritten && context.AuthorBroke(from, next.SpanStart))
				ContinuationLine(next, anchor, context);
			else
				Spacing.InsideBrackets(context);
		}
	}

	public static void ParenthesizedPattern(ParenthesizedPatternSyntax node, PrintContext context)
	{
		// A break the author put just inside the parentheses stays at the offset they gave the line, as a
		// parenthesized expression's does. Curb joined it (issue #366).
		var afterOpen = context.AuthorBroke(node.OpenParenToken.Span.End, node.Pattern.SpanStart);
		var beforeClose = context.AuthorBroke(node.Pattern.Span.End, node.CloseParenToken.SpanStart);
		var anchor = EnterPatternContinuation(afterOpen || beforeClose, context);

		TokenPrinter.Print(node.OpenParenToken, context);
		if (afterOpen)
		{
			GapBeforePattern(node.OpenParenToken, node.Pattern, anchor, joinsBraceUnderNone: false, context);
			using (context.Arena.AlignedIndent(anchor, context.SourceIndent(node.Pattern.SpanStart)))
				Node.Print(node.Pattern, context);
		}
		else
			Node.Print(node.Pattern, context);

		if (beforeClose)
			ContinuationLine(node.CloseParenToken, anchor, context);
		TokenPrinter.Print(node.CloseParenToken, context);
		ExitPatternContinuation(anchor, context);
	}

	public static void DeclarationExpression(DeclarationExpressionSyntax node, PrintContext context)
	{
		Node.Print(node.Type, context);
		context.Arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Designation, context);
	}

	public static void ParenthesizedVariableDesignation(ParenthesizedVariableDesignationSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.OpenParenToken, context);

		for (var i = 0; i < node.Variables.Count; i++)
		{
			Node.Print(node.Variables[i], context);
			if (i >= node.Variables.SeparatorCount)
				continue;
			Spacing.BeforeComma(context);
			TokenPrinter.Print(node.Variables.GetSeparator(i), context);
			Spacing.AfterComma(context);
		}

		TokenPrinter.Print(node.CloseParenToken, context);
	}

	/// <summary>A tuple expression, and the same shape for a tuple type.</summary>
	public static void TupleExpression(TupleExpressionSyntax node, PrintContext context)
	{
		// Every list that can hold a line break has to keep the author's, or it joins and the
		// enclosing construct — which preserved its own layout and so emitted no break opportunity —
		// has no way to break the result. A tuple was the last one still joining unconditionally.
		//
		// And each line keeps the offset the author gave it from the line the tuple starts on, as an
		// argument list's do, the line after the `(` and the `)`'s included. Breaking to the ambient
		// indent joined `(` / `Name: a,` onto the paren's line and left the rest at the statement's
		// column, which the next run read back and moved again (issue #16).
		var arguments = node.Arguments;
		var anchor = -1;
		if (SpansLines(node, context))
		{
			anchor = context.EnterContinuation();
			context.Arena.LineShiftAnchor(anchor);
		}

		TokenPrinter.Print(node.OpenParenToken, context);

		// The offset of the line the current element sits on, once the author broke onto one.
		var offset = int.MinValue;
		if (anchor >= 0 && arguments.Count > 0 && context.AuthorBroke(node.OpenParenToken.Span.End, arguments[0].SpanStart))
			offset = ContinuationLine(arguments[0].GetFirstToken(), anchor, context, element: true);

		for (var i = 0; i < arguments.Count; i++)
		{
			using (offset == int.MinValue ? default : context.Arena.AlignedIndent(anchor, offset))
				Node.Print(arguments[i], context);

			if (i >= arguments.SeparatorCount)
				continue;

			var separator = arguments.GetSeparator(i);
			var commaLine = SeparatorAsWritten(arguments[i].Span.End, separator, anchor, context);
			var from = commaLine == int.MinValue ? arguments[i].Span.End : separator.Span.End;

			if (anchor >= 0 && context.AuthorBroke(from, arguments[i + 1].SpanStart))
				offset = MemberContinuationLine(from, arguments[i + 1], anchor, context);
			else
			{
				Spacing.AfterComma(context);
				if (commaLine != int.MinValue)
					offset = commaLine;
			}
		}

		// A last element that is a block lambda ends its line: dotnet format moves the `)` after its `}` to a
		// line of its own at the enclosing statement's indent, whatever the layout or the author's column for
		// it, as it moves a ternary's `:` (issue #299). An argument list's `)` it leaves after the `}`.
		//
		// Not for a tuple that is itself an element of a collection or array initializer: it starts its own line,
		// and dotnet format leaves its `)` after the `}` wherever the author had it (issue #377).
		if (
			arguments.Count > 0 && node.Parent is not InitializerExpressionSyntax && EndsBelowItsStart(arguments[^1].Expression, context) &&
			!TokenPrinter.HasLeadingContent(node.CloseParenToken)
		)
			LineAfterBlock(node, context);
		else if (anchor >= 0 && arguments.Count > 0 && context.AuthorBroke(arguments[^1].Span.End, node.CloseParenToken.SpanStart))
			ContinuationLine(node.CloseParenToken, anchor, context);

		TokenPrinter.Print(node.CloseParenToken, context);

		if (anchor >= 0)
			context.ExitContinuation();
	}

	/// <summary>A tuple type, <c>(A a, B b)</c>.</summary>
	/// <remarks>
	/// A break the author put after the <c>(</c>, before or after a comma, or before the <c>)</c> stays, at the
	/// column they gave the line (issue #410).
	/// </remarks>
	public static void TupleType(TupleTypeSyntax node, PrintContext context)
	{
		var register = ClaimLinesAsWritten(node, context);
		TokenPrinter.Print(node.OpenParenToken, context);

		for (var i = 0; i < node.Elements.Count; i++)
		{
			var first = node.Elements[i].GetFirstToken();
			if (i == 0)
				LineAsWritten(node.OpenParenToken.Span.End, first, register, context);

			Node.Print(node.Elements[i], context);
			if (i >= node.Elements.SeparatorCount)
				continue;

			var separator = node.Elements.GetSeparator(i);
			if (!LineAsWritten(node.Elements[i].Span.End, separator, register, context))
				Spacing.BeforeComma(context);
			TokenPrinter.Print(separator, context);
			if (!LineAsWritten(separator.Span.End, node.Elements[i + 1].GetFirstToken(), register, context))
				Spacing.AfterComma(context);
		}

		LineAsWritten(node.Elements.Count > 0 ? node.Elements[^1].Span.End : node.OpenParenToken.Span.End, node.CloseParenToken, register, context);
		TokenPrinter.Print(node.CloseParenToken, context);
		ReleaseLinesAsWritten(register, context);
	}

	public static void TupleElement(TupleElementSyntax node, PrintContext context)
	{
		Node.Print(node.Type, context);
		if (node.Identifier.RawKind == 0)
			return;

		context.Arena.Synthetic(SyntheticText.Space);
		TokenPrinter.Print(node.Identifier, context);
	}

	public static void WithExpression(WithExpressionSyntax node, PrintContext context)
	{
		// `X.CreateContext(a, b) with { … }` is the same shape as a creation with a trailing initializer,
		// and dotnet format treats it the same way: once the call has opened out, the `{` takes its own
		// line. So the initializer aims at the call's argument list, not at the source.
		//
		// A `with` the author put on a line of its own stays there, at the column they gave it moved as far as the
		// expression's first line moved: dotnet format leaves that line alone, comments ahead of it included. Joined
		// onto the line above, or pulled back to the statement's indent, it was not a fixed point of it.
		var register = -1;
		if (context.AuthorBroke(node.Expression.Span.End, node.WithKeyword.SpanStart))
		{
			register = context.EnterContinuation();
			context.Arena.LineShiftAnchor(register);
		}

		context.ArgumentListGroup = 0;
		Node.Print(node.Expression, context);
		var ownerGroup = context.ArgumentListGroup;

		// A comment ahead of `with` starts it on a line of its own, and dotnet format then puts the `{` on a line
		// of its own too, in either layout mode (issue #275).
		var withStartsLine = TokenPrinter.HasLeadingContent(node.WithKeyword) || EndsWithLineComment(node.WithKeyword.GetPreviousToken());

		if (register >= 0)
		{
			ContinuationLine(node.WithKeyword, register, context);
			withStartsLine = true;
		}
		else
			context.Arena.Synthetic(SyntheticText.Space);

		TokenPrinter.Print(node.WithKeyword, context);
		InitializerExpression(node.Initializer, context, leadingLine: true, ownerGroup: ownerGroup, ownerBroke: withStartsLine);

		if (register >= 0)
			context.ExitContinuation();
	}

	public static void ThrowExpression(ThrowExpressionSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.ThrowKeyword, context);
		context.Arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Expression, context);
	}

	public static void TypeOfExpression(TypeOfExpressionSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.Keyword, context);
		TokenPrinter.Print(node.OpenParenToken, context);
		Node.Print(node.Type, context);
		TokenPrinter.Print(node.CloseParenToken, context);
	}

	public static void SimpleBaseType(SimpleBaseTypeSyntax node, PrintContext context) => Node.Print(node.Type, context);

	public static void PrimaryConstructorBaseType(PrimaryConstructorBaseTypeSyntax node, PrintContext context)
	{
		Node.Print(node.Type, context);
		Node.Print(node.ArgumentList, context);
	}

	public static void ImplicitElementAccess(ImplicitElementAccessSyntax node, PrintContext context) => Node.Print(node.ArgumentList, context);

	public static void RangeExpression(RangeExpressionSyntax node, PrintContext context)
	{
		Node.Print(node.LeftOperand, context);
		TokenPrinter.Print(node.OperatorToken, context);
		Node.Print(node.RightOperand, context);
	}

	public static void SpreadElement(SpreadElementSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.OperatorToken, context);
		// Roslyn spaces a spread: `.. items`. A range expression does not, and prints elsewhere.
		context.Arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Expression, context);
	}

	public static void ExpressionElement(ExpressionElementSyntax node, PrintContext context) => Node.Print(node.Expression, context);

	public static void ArrayCreationExpression(ArrayCreationExpressionSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.NewKeyword, context);
		context.Arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Type, context);

		if (node.Initializer is null)
			return;

		InitializerExpression(node.Initializer, context, leadingLine: true);
	}

	public static void ImplicitArrayCreationExpression(ImplicitArrayCreationExpressionSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.NewKeyword, context);
		Spacing.BeforeOpenBracket(context);
		TokenPrinter.Print(node.OpenBracketToken, context);
		Spacing.InsideEmptyBrackets(context);
		foreach (var comma in node.Commas)
		{
			TokenPrinter.Print(comma, context);
			Spacing.InsideEmptyBrackets(context);
		}

		TokenPrinter.Print(node.CloseBracketToken, context);
		InitializerExpression(node.Initializer, context, leadingLine: true);
	}

	public static void ElementBindingExpression(ElementBindingExpressionSyntax node, PrintContext context) => Node.Print(node.ArgumentList, context);

	public static void VarPattern(VarPatternSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.VarKeyword, context);
		context.Arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Designation, context);
	}

	public static void DefaultExpression(DefaultExpressionSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.Keyword, context);
		TokenPrinter.Print(node.OpenParenToken, context);
		Node.Print(node.Type, context);
		TokenPrinter.Print(node.CloseParenToken, context);
	}

	public static void StackAllocArrayCreationExpression(StackAllocArrayCreationExpressionSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.StackAllocKeyword, context);
		context.Arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Type, context);

		if (node.Initializer is null)
			return;

		InitializerExpression(node.Initializer, context, leadingLine: true);
	}

	public static void SlicePattern(SlicePatternSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.DotDotToken, context);

		if (node.Pattern is null)
			return;

		// Spaced like a spread element in a collection expression: `[1, 2, .. var rest]`.
		context.Arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Pattern, context);
	}

	/// <summary>A `with` element in a collection expression.</summary>
	public static void WithElement(SyntaxNode node, PrintContext context) => Tokens(node, context);

	/// <summary>The C# 14 <c>field</c> contextual keyword. A single token.</summary>
	public static void FieldExpression(FieldExpressionSyntax node, PrintContext context) => TokenPrinter.Print(node.Token, context);
}
