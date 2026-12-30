using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Nullean.Curb.Documents;
using Nullean.Curb.Options;

namespace Nullean.Curb.Printing.CSharp;

/// <summary>Printers for expressions and types.</summary>
internal static partial class Printers
{
	/// <summary>
	/// Emits a node exactly as written, but counts it as printed rather than as a coverage gap.
	/// </summary>
	/// <remarks>
	/// For constructs whose internal layout is <i>content</i>, not formatting — interpolated and raw
	/// string literals above all. Reproducing them verbatim is the correct output, not a fallback.
	/// </remarks>
	private static void VerbatimContent(SyntaxNode node, PrintContext context)
	{
		// node.Span excludes the trivia attached to the first and last tokens, so the comment above
		// an interpolated string would be dropped without printing it around the verbatim body.
		var first = node.GetFirstToken();
		var last = node.GetLastToken();

		if (first.RawKind != 0)
			TokenPrinter.PrintLeadingTrivia(first, context);

		// preserveLineEndings: the run is a string literal, so its newlines are part of the value.
		var span = node.Span;
		TokenPrinter.EmitVerbatimRange(context, span.Start, span.Length, preserveLineEndings: true);

		if (last.RawKind != 0)
			TokenPrinter.PrintTrailingTrivia(last, context);

		foreach (var _ in node.DescendantTokens())
			context.PrintedTokens++;
	}

	/// <summary>Right-hand side of an operator: breaks and indents when it will not fit.</summary>
	/// <remarks>
	/// A value that brings its own braces positions its own contents, so it takes a plain space
	/// rather than a hanging indent — otherwise the whole construct sits one level too deep.
	/// </remarks>
	private static void OperandOnRight(SyntaxNode? right, PrintContext context, int operatorEnd = -1, bool suppressIndent = false)
	{
		var arena = context.Arena;

		// Where the operand starts, not whether it spans lines — see EqualsValueClause for why the
		// difference decides whether formatting twice settles.
		//
		// BreaksWithoutHelp is EqualsValueClause's own fix for the same shape (issue #34), reused
		// rather than re-derived: `x = a.B().C()` needs exactly the same "has its own break
		// opportunity, so the operator needs no hanging indent" reasoning `var x = a.B().C()`
		// already gets. Without it, an assignment whose flat RHS did not fit broke after the
		// operator and hung the RHS on its own indented line — which then measured as fitting flat
		// at that new, shallower indent, so the RHS's own chain or argument list never broke either:
		// the assignment ate the only break the line needed.
		if (
			right is ExpressionSyntax expression &&
			(BringsOwnBlock(expression) || (operatorEnd >= 0 && context.AuthorJoined(operatorEnd, expression.SpanStart)) ||
				(!context.Options.KeepExistingLinebreaks && BreaksWithoutHelp(expression)))
		)
		{
			Spacing.BeforeOperator(context);
			Node.Print(right, context);
			return;
		}

		using (arena.Group())
		using (arena.IndentIf(!suppressIndent))
		{
			// A Line is a space when flat; under `none` the break must not bring one back.
			if (context.Options.SpaceAroundBinaryOperators == BinaryOperatorSpacing.BeforeAndAfter)
				arena.Line();
			else
				arena.SoftLine();
			Node.Print(right, context);
		}
	}

	public static void BinaryExpression(BinaryExpressionSyntax node, PrintContext context)
	{
		if (context.Options.SpaceAroundBinaryOperators == BinaryOperatorSpacing.Ignore)
		{
			PrintVerbatim(node, context);
			return;
		}

		// Consumed here, unconditionally: this is the first printer every BinaryExpressionSyntax
		// reaches, so a match can only mean ConditionHeader indented this exact node — or an
		// enclosing link of the same chain relayed that below — and is waiting for this node to use
		// that indent instead of adding its own. Cleared either way, so a chain nested behind a cast
		// or a prefix operator's own parentheses — a different node — still gets its own.
		var alreadyIndented = ReferenceEquals(context.IndentedCondition, node);
		if (alreadyIndented)
			context.IndentedCondition = null;

		if (TryPrintBinaryChain(node, context, alreadyIndented))
			return;

		// Relayed one more link down: the rest of a uniform chain prints through node.Left at the
		// same ambient indent, so its own continuation — reached once Left's BinaryExpression call
		// gets here in turn — is still the condition's, not a nested construct's.
		if (alreadyIndented && node.Left is BinaryExpressionSyntax left && left.OperatorToken.RawKind == node.OperatorToken.RawKind)
			context.IndentedCondition = left;

		// A chain the author broke stays broken, and each continuation line keeps the offset the
		// author gave it from the line the expression starts on — that is where dotnet format leaves
		// it, whether the operands are aligned under the first or one level in. Breaking to the
		// ambient indent put every operand after the first at the statement's own column (issue
		// #100). The offset is relative rather than the source column, so a statement Curb
		// re-indents takes its continuation lines along with it.
		//
		// The break can be on either side of the operator, and both shapes are common: `a &&` at the
		// end of a line, or `|| b` at the start of the next. Checking only after the operator missed
		// the operator-first style entirely and joined those chains, which is what left two corpus
		// files still reformatting themselves on a second run.
		var breakBefore = context.AuthorBroke(node.Left.Span.End, node.OperatorToken.SpanStart);
		var breakAfter = context.AuthorBroke(node.OperatorToken.Span.End, node.Right.SpanStart);

		// How far the line the expression starts on moved is only known once it is printed, so it is
		// captured there — in a register of this chain's own, since an operand may hold a chain of
		// its own that captures another before this one's continuation lines read theirs. Where Curb
		// moves the first operand onto a line of its own there is nothing to measure from, and the
		// continuation lines break to the ambient indent instead. A chain in a case label measures
		// from the switch, which captured its register already — see CaseLabelContinuation.
		var anchor = -1;
		if (breakBefore || breakAfter)
		{
			anchor = context.CaseLabelContinuation;
			if (anchor < 0)
			{
				anchor = context.EnterContinuation();
				context.Arena.LineShiftAnchor(anchor);
			}
		}

		Node.Print(node.Left, context);

		// A trailing `// note` on the left operand has already ended its own line; the aligned line
		// reuses it rather than making a blank one, which then moved the comment run below it out of
		// reach of the align-under-a-trailing-comment rule on the next run.
		var offset = 0;
		if (breakBefore)
			offset = ContinuationLine(node.OperatorToken, anchor, context);
		else
			Spacing.BeforeOperator(context);

		TokenPrinter.Print(node.OperatorToken, context);

		// The right operand's own lines — an initializer's braces, a call's arguments, a lambda's
		// block — sit as far in from its continuation line as they would from the indent. Printed
		// at the indent itself, they fell back to the left of the line they belong to.
		if (breakAfter)
		{
			offset = ContinuationLine(node.Right.GetFirstToken(), anchor, context);
			using (context.Arena.AlignedIndent(anchor, offset))
				Node.Print(node.Right, context);
		}
		else if (breakBefore)
		{
			using (context.Arena.AlignedIndent(anchor, offset))
				OperandOnRight(node.Right, context, node.OperatorToken.Span.End, alreadyIndented);
		}
		else
			OperandOnRight(node.Right, context, node.OperatorToken.Span.End, alreadyIndented);

		if (anchor >= 0 && anchor != context.CaseLabelContinuation)
			context.ExitContinuation();
	}

	/// <summary>
	/// Breaks before <paramref name="next"/>, moving it as far as the line the expression starts on
	/// moved, and returns the offset the break reads <paramref name="anchor"/> with.
	/// </summary>
	/// <remarks>
	/// A comment ahead of <paramref name="next"/> goes on the same column, as dotnet format puts it,
	/// rather than at the ambient indent with the operand stranded to its right (issue #115). A
	/// conditional-compilation directive still goes to column 0. Between the elements of a collection that
	/// keeps its comments <paramref name="asWritten"/>, each comment keeps its own column instead.
	/// </remarks>
	private static int ContinuationLine(SyntaxToken next, int anchor, PrintContext context, bool element = false, bool asWritten = false)
	{
		var offset = context.SourceIndent(next.SpanStart);
		context.Arena.AlignedLine(anchor, offset);
		if (TokenPrinter.HasLeadingContent(next))
			context.AlignLeadingTrivia(next, anchor, offset, element, asWritten);
		return offset;
	}

	/// <summary>
	/// Claims a register for the lines the author broke inside <paramref name="node"/>, and captures how
	/// far the line it starts on moved, or returns -1 when the author kept it on one line.
	/// </summary>
	/// <remarks>
	/// For a list with no width-driven layout of its own: a base list, a type argument list, a <c>where</c>
	/// clause's constraints, a parenthesized expression. Under deterministic layout nothing is broken as
	/// written, so this claims nothing. A case label's lines measure from the switch, as a chain's do. The
	/// caller owes <see cref="ReleaseLinesAsWritten"/>.
	/// </remarks>
	private static int ClaimLinesAsWritten(SyntaxNode node, PrintContext context)
	{
		if (!SpansLines(node, context))
			return -1;

		if (context.CaseLabelContinuation >= 0)
			return context.CaseLabelContinuation;

		var register = context.EnterContinuation();
		context.Arena.LineShiftAnchor(register);
		return register;
	}

	/// <summary>Releases what <see cref="ClaimLinesAsWritten"/> claimed.</summary>
	private static void ReleaseLinesAsWritten(int register, PrintContext context)
	{
		if (register >= 0 && register != context.CaseLabelContinuation)
			context.ExitContinuation();
	}

	/// <summary>
	/// Breaks before <paramref name="next"/> where the author broke the line ahead of it, at the column
	/// they gave it moved as far as the construct's first line moved, and says whether it did.
	/// </summary>
	/// <remarks>
	/// <c>dotnet format</c> leaves such a line where it is and shifts it only with the line above.
	/// Joining it lengthened a line the author had wrapped on purpose (issues #231, #232, #234).
	/// </remarks>
	private static bool LineAsWritten(int previousEnd, SyntaxToken next, int register, PrintContext context)
	{
		if (register < 0 || !context.AuthorBroke(previousEnd, next.SpanStart))
			return false;

		ContinuationLine(next, register, context);
		return true;
	}

	/// <summary>
	/// <see cref="ContinuationLine"/> between two collection or initializer members the author put on
	/// separate lines, with the blank line they left there, as <see cref="BreakBetweenMembers"/> keeps one.
	/// </summary>
	/// <remarks>
	/// The break and the blank lines go first, and the aligned line then reuses the line they end on,
	/// since an aligned break reuses a line nothing has been written to.
	/// </remarks>
	/// <param name="previousEnd">Where the member before <paramref name="next"/> ends.</param>
	/// <param name="next">The member to break before.</param>
	/// <param name="anchor">The register the broken lines read.</param>
	/// <param name="context">Per-file printing state.</param>
	/// <param name="element">
	/// The members are a collection's or an initializer's, between which dotnet format leaves a comment on
	/// the member's line. Between arguments it aligns one under a trailing comment as it does anywhere.
	/// </param>
	/// <param name="asWritten">The comments ahead of <paramref name="next"/> keep their own columns; see <see cref="ContinuationLine"/>.</param>
	private static int MemberContinuationLine(int previousEnd, SyntaxNode next, int anchor, PrintContext context, bool element = true, bool asWritten = false)
	{
		var first = next.GetFirstToken();
		BreakBeforeFirstToken(previousEnd, first, context);
		return ContinuationLine(first, anchor, context, element, asWritten);
	}

	/// <summary>
	/// Prints the separator after a list element, first on a line of its own where the author put it there,
	/// at the column they gave it, and returns the offset of that line, or <see cref="int.MinValue"/>.
	/// </summary>
	/// <remarks>
	/// dotnet format leaves a comma-first list as it is, and moving each comma to the end of the line above
	/// rewrote it; past a trailing comment it left the comma alone on a line (issues #269, #306).
	/// </remarks>
	/// <param name="previousEnd">Where the element before the separator ends.</param>
	/// <param name="separator">The separator.</param>
	/// <param name="anchor">The register the list's broken lines read, or -1 when it keeps none.</param>
	/// <param name="context">Per-file printing state.</param>
	/// <param name="asWritten">The comments ahead of the separator keep their own columns; see <see cref="ContinuationLine"/>.</param>
	private static int SeparatorAsWritten(int previousEnd, SyntaxToken separator, int anchor, PrintContext context, bool asWritten = false)
	{
		var offset = int.MinValue;
		if (anchor >= 0 && context.AuthorBroke(previousEnd, separator.SpanStart))
		{
			BreakBeforeFirstToken(previousEnd, separator, context);
			offset = ContinuationLine(separator, anchor, context, asWritten: asWritten);
		}
		else
			Spacing.BeforeComma(context);

		TokenPrinter.Print(separator, context);
		return offset;
	}

	public static void AssignmentExpression(AssignmentExpressionSyntax node, PrintContext context)
	{
		// dotnet format applies csharp_space_around_binary_operators to assignment too — `y=y+1`,
		// though the `=` of a declarator keeps its spaces, since that is not an operator.
		if (context.Options.SpaceAroundBinaryOperators == BinaryOperatorSpacing.Ignore)
		{
			PrintVerbatim(node, context);
			return;
		}

		Node.Print(node.Left, context);

		// An operator the author put on a line of its own stays there, issue #410.
		if (OperatorBelowOperand(node.OperatorToken, node.Right, declarator: false, context))
			return;

		Spacing.BeforeOperator(context);

		// A right side the author put below the operator stays there, as EqualsValueClause keeps one
		// below an initializer's `=` — issue #102. A value with brackets of its own included (#107).
		if (context.AuthorBroke(node.OperatorToken.Span.End, node.Right.SpanStart))
		{
			ValueBelowOperator(node.OperatorToken, node.Right, context);
			return;
		}

		TokenPrinter.Print(node.OperatorToken, context);
		OperandOnRight(node.Right, context, node.OperatorToken.Span.End);
	}

	public static void ConditionalExpression(ConditionalExpressionSyntax node, PrintContext context)
	{
		var arena = context.Arena;
		var spaced = context.Options.SpaceAroundTernaryOperator;

		// Consumed as BinaryExpression consumes it: an if/while/do/lock condition already sits inside
		// the indent that opens out its parentheses, so a broken ternary there takes no second level
		// — issue #109. One deeper in the condition, behind parentheses of its own, needs none either
		// while it still starts on the `(` line: that indent is already one level in from its line.
		var alreadyIndented = ReferenceEquals(context.IndentedCondition, node);
		if (alreadyIndented)
			context.IndentedCondition = null;
		else
			alreadyIndented = StartsOnConditionLine(node, context);

		// A ternary the author broke keeps exactly their breaks, before or after either operator. The
		// group below cannot: with no width it never breaks, so it joined them all — issue #102. And
		// once one break is hard, every Line in the group breaks with it, so the joined positions
		// need a plain space rather than a Line.
		//
		// Each continuation line keeps the offset the author gave it from the line the ternary starts
		// on, as a broken binary chain's do: dotnet format leaves a flat `: x == 1 ? "one"` chain flat
		// and a `?` indented past a broken condition where it was, and one level in from the ambient
		// indent made a staircase of the first and pulled back the second — issue #237. Where Curb
		// moved the start line itself there is nothing to measure from, and the break falls back to
		// that indent.
		//
		// One that spans lines only inside a branch, such as a block-bodied lambda, keeps its operators
		// inline and takes no indent: the block anchors to its line, as dotnet format leaves it.
		//
		// A block-bodied lambda that opens out as the true branch ends its own line: dotnet format puts
		// the `:` after its closing brace on a new line at the indent the ternary started from, wherever
		// the author had it — issue #106. That break is not the author's, so it neither indents the
		// ternary nor moves the block a level right of the line the lambda starts on.
		if (SpansLines(node, context))
		{
			var colonAfterBlock = EndsBelowItsStart(node.WhenTrue, context);
			var broken = context.AuthorBroke(node.Condition.Span.End, node.QuestionToken.SpanStart) || context.AuthorBroke(
				node.QuestionToken.Span.End,
				node.WhenTrue.SpanStart
			) || (!colonAfterBlock && context.AuthorBroke(node.WhenTrue.Span.End, node.ColonToken.SpanStart)) || context.AuthorBroke(
				node.ColonToken.Span.End,
				node.WhenFalse.SpanStart
			);
			var indented = broken && !alreadyIndented;

			// Captured before the condition prints, on the line the ternary starts on; the pattern
			// continuation's helper, so a ternary in a case label measures from the switch as well.
			var anchor = EnterPatternContinuation(broken, context);

			Node.Print(node.Condition, context);

			using (arena.IndentIf(indented))
			{
				// The offset of the continuation line the output is on, or -1 while it is still the
				// start line. A branch's own lines sit as far in from it as they would from the indent.
				var offset = AuthorTernaryBreak(node.Condition.Span.End, node.QuestionToken, spaced, anchor, -1, context);
				TokenPrinter.Print(node.QuestionToken, context);
				offset = AuthorTernaryBreak(node.QuestionToken.Span.End, node.WhenTrue.GetFirstToken(), spaced, anchor, offset, context);
				PrintTernaryBranch(node.WhenTrue, anchor, offset, context);

				if (!colonAfterBlock)
				{
					offset = AuthorTernaryBreak(node.WhenTrue.Span.End, node.ColonToken, spaced, anchor, offset, context);
					TokenPrinter.Print(node.ColonToken, context);
					offset = AuthorTernaryBreak(node.ColonToken.Span.End, node.WhenFalse.GetFirstToken(), spaced, anchor, offset, context);
					PrintTernaryBranch(node.WhenFalse, anchor, offset, context);
				}
			}

			if (colonAfterBlock)
			{
				LineAfterBlock(node, context);
				TokenPrinter.Print(node.ColonToken, context);
				using (arena.IndentIf(indented && context.AuthorBroke(node.ColonToken.Span.End, node.WhenFalse.SpanStart)))
				{
					AuthorTernaryBreak(node.ColonToken.Span.End, node.WhenFalse.GetFirstToken(), spaced, -1, -1, context);
					Node.Print(node.WhenFalse, context);
				}
			}

			ExitPatternContinuation(anchor, context);
			return;
		}

		Node.Print(node.Condition, context);

		// The same `:` after an opened-out block lambda as above: dotnet format moves it to the indent of
		// the enclosing statement's line whatever the layout, so it does not take the group's break under
		// the `?` (issue #205). The block breaks the group anyway, so the `?` still starts a line.
		var colonFollowsBlock = EndsBelowItsStart(node.WhenTrue, context);

		using (arena.Group())
		using (arena.Indent())
		{
			// A SoftLine renders as nothing when flat and a newline when broken — the same wrap point
			// a Line gives, minus the space a Line renders flat. Wrapping is unaffected either way;
			// only which the flat form reads as changes.
			if (spaced)
				arena.Line();
			else
				arena.SoftLine();
			TokenPrinter.Print(node.QuestionToken, context);
			if (spaced)
				arena.Synthetic(SyntheticText.Space);
			Node.Print(node.WhenTrue, context);
			if (!colonFollowsBlock)
			{
				if (spaced)
					arena.Line();
				else
					arena.SoftLine();
				TokenPrinter.Print(node.ColonToken, context);
				if (spaced)
					arena.Synthetic(SyntheticText.Space);
				Node.Print(node.WhenFalse, context);
			}
		}

		if (colonFollowsBlock)
		{
			LineAfterBlock(node, context);
			TokenPrinter.Print(node.ColonToken, context);
			if (spaced)
				arena.Synthetic(SyntheticText.Space);
			Node.Print(node.WhenFalse, context);
		}
	}

	/// <summary>
	/// True for an operand of an if/while/do/lock condition, reached only through parentheses, operators
	/// and <c>!</c>, that starts on the line of the condition's <c>(</c>.
	/// </summary>
	private static bool StartsOnConditionLine(ExpressionSyntax node, PrintContext context)
	{
		SyntaxNode current = node;
		while (current.Parent is ParenthesizedExpressionSyntax or BinaryExpressionSyntax or PrefixUnaryExpressionSyntax)
			current = current.Parent;

		var openParen = current.Parent switch
		{
			IfStatementSyntax statement when statement.Condition == current => statement.OpenParenToken,
			WhileStatementSyntax statement when statement.Condition == current => statement.OpenParenToken,
			DoStatementSyntax statement when statement.Condition == current => statement.OpenParenToken,
			LockStatementSyntax statement when statement.Expression == current => statement.OpenParenToken,
			_ => default,
		};

		return openParen.RawKind != 0 && context.AuthorJoined(openParen.Span.End, node.SpanStart);
	}

	/// <summary>
	/// Breaks before the token that follows a block lambda inside <paramref name="node"/>, a ternary's
	/// <c>:</c>, a tuple's <c>)</c> or an element access's <c>]</c>, to the indent of the line the enclosing statement, lambda, member,
	/// switch arm or initializer element starts on.
	/// </summary>
	/// <remarks>
	/// That is where dotnet format puts it, however deep the expression sits: an argument list adds no
	/// level of its own, so a ternary on a later argument line still has its <c>:</c> at the
	/// statement's indent rather than the argument's — issue #134. Where that construct starts
	/// mid-line there is no such line, and the break goes to the expression's own indent instead.
	/// </remarks>
	private static void LineAfterBlock(SyntaxNode node, PrintContext context)
	{
		var start = IndentationContextStart(node, context);
		if (start < 0)
		{
			context.Arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
			return;
		}

		var register = context.EnterContinuation();
		context.Arena.SourceLineAnchor(register, start);
		context.Arena.AlignedLine(register);
		context.ExitContinuation();
	}

	/// <summary>
	/// Where the nearest construct that dotnet format indents its own lines from starts: a statement,
	/// a lambda, a switch expression arm, an initializer or collection element, or a member.
	/// </summary>
	/// <remarks>
	/// Not a statement this run prints as an expression body: that goes on to the member, where the next
	/// run finds it (see <see cref="PrintContext.ConvertedStatement"/>).
	/// </remarks>
	private static int IndentationContextStart(SyntaxNode node, PrintContext context)
	{
		for (var current = node.Parent; current is not null; current = current.Parent)
		{
			// Nor the block around it, whose braces the conversion drops.
			if (context.ConvertedStatement is { } converted && (ReferenceEquals(current, converted) || ReferenceEquals(current, converted.Parent)))
				continue;

			switch (current)
			{
				case StatementSyntax or AnonymousFunctionExpressionSyntax or SwitchExpressionArmSyntax or ExpressionElementSyntax or AnonymousObjectMemberDeclaratorSyntax:
					return current.SpanStart;
				case ExpressionSyntax when current.Parent is InitializerExpressionSyntax:
					return current.SpanStart;
				case MemberDeclarationSyntax member:
					return StartAfterAttributes(member);
			}
		}

		return -1;
	}

	private static int StartAfterAttributes(MemberDeclarationSyntax member) =>
		member.AttributeLists.Count == 0 ? member.SpanStart : member.AttributeLists[^1].GetLastToken().GetNextToken().SpanStart;

	/// <summary>
	/// True for a lambda or anonymous method whose block prints opened out, the same question
	/// <see cref="PrintBody"/> answers when it prints it.
	/// </summary>
	/// <remarks>
	/// A block <c>csharp_place_simple_blocks_on_single_line</c> may collapse answers false: whether it
	/// does is measured against the width, and a hard break after a block that collapsed would strand
	/// the <c>:</c> on a line of its own.
	/// </remarks>
	private static bool OpensOutBlock(ExpressionSyntax expression, PrintContext context) =>
		expression is AnonymousFunctionExpressionSyntax { Block: { } block } && !KeepsOneLine(block, context) && !CollapsesEmptyBraces(block, context) &&
			!JoinsEmptyBracesToHeader(block, context) && !context.Options.CollapsesSimpleBlocks;

	/// <summary>
	/// True for a lambda or anonymous method whose block's <c>}</c> prints on a later line than the one the
	/// function starts on: a block that <see cref="OpensOutBlock"/>, or one held on one line below its
	/// <c>=&gt;</c>.
	/// </summary>
	/// <remarks>
	/// dotnet format ends the line after such a <c>}</c>, ahead of a ternary's <c>:</c>, a tuple's <c>)</c>
	/// or an element access's <c>]</c>, and leaves the token beside it when the whole function is on one
	/// line. A block kept to <c>{ }</c> or <c>{ x(); }</c> below the arrow ends its line too: it stayed
	/// beside the token, and the next run moved it (issue #352). Where that one-line block goes is
	/// <see cref="PrintBody"/>'s lambda branches, asked the same questions in the same order; a comment
	/// ahead of the brace has already ended the arrow's line (<see cref="CommentsAboveBlock"/>).
	/// </remarks>
	private static bool EndsBelowItsStart(ExpressionSyntax expression, PrintContext context)
	{
		if (expression is not AnonymousFunctionExpressionSyntax { Block: { } block } || context.Options.CollapsesSimpleBlocks)
			return false;
		if (OpensOutBlock(expression, context) || TokenPrinter.HasLeadingContent(block.OpenBraceToken))
			return true;

		var keepsOneLine = KeepsOneLine(block, context);
		var joinsEmpty = JoinsEmptyBracesToHeader(block, context);
		var belowArrow = keepsOneLine && !joinsEmpty && context.AuthorBroke(block.OpenBraceToken.GetPreviousToken().Span.End, block.OpenBraceToken.SpanStart);
		if ((keepsOneLine || joinsEmpty) && !belowArrow && !BlockBelowParameters(block, context))
			return false;

		return BraceOnOwnLine(expression is AnonymousMethodExpressionSyntax ? BraceStyle.AnonymousMethods : BraceStyle.Lambdas, context);
	}

	/// <summary>
	/// The break or space between two parts of a ternary the author broke, returning the offset of the
	/// continuation line it starts, or <paramref name="offset"/> unchanged where the author joined them.
	/// </summary>
	/// <remarks>A negative <paramref name="anchor"/> breaks to the ambient indent instead.</remarks>
	private static int AuthorTernaryBreak(int from, SyntaxToken next, bool spaced, int anchor, int offset, PrintContext context)
	{
		if (context.AuthorBroke(from, next.SpanStart))
		{
			if (anchor < 0)
			{
				context.Arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
				return offset;
			}

			return ContinuationLine(next, anchor, context);
		}

		if (spaced)
			context.Arena.Synthetic(SyntheticText.Space);
		return offset;
	}

	/// <summary>A ternary branch, shifted with the continuation line it is on, if it is on one.</summary>
	private static void PrintTernaryBranch(ExpressionSyntax branch, int anchor, int offset, PrintContext context)
	{
		if (offset < 0)
		{
			Node.Print(branch, context);
			return;
		}

		using (context.Arena.AlignedIndent(anchor, offset))
			Node.Print(branch, context);
	}

	/// <summary>Operators csharp_space_after_unary_operator does not reach even when on — measured
	/// directly against jb: bitwise complement and prefix increment/decrement stay glued to their
	/// operand regardless.</summary>
	private static readonly SyntaxKind[] UnspacedPrefixOperators = [SyntaxKind.TildeToken, SyntaxKind.PlusPlusToken, SyntaxKind.MinusMinusToken];

	public static void PrefixUnaryExpression(PrefixUnaryExpressionSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.OperatorToken, context);
		if (context.Options.SpaceAfterUnaryOperator && Array.IndexOf(UnspacedPrefixOperators, node.OperatorToken.Kind()) < 0)
			context.Arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Operand, context);
	}

	public static void PostfixUnaryExpression(PostfixUnaryExpressionSyntax node, PrintContext context)
	{
		// A `!` the author put at the head of a line, `s` / `!.Length`, stays there, at their offset.
		var anchor = EnterPatternContinuation(context.AuthorBroke(node.Operand.Span.End, node.OperatorToken.SpanStart), context);
		Node.Print(node.Operand, context);
		if (anchor >= 0)
			_ = ContinuationLine(node.OperatorToken, anchor, context);
		TokenPrinter.Print(node.OperatorToken, context);
		ExitPatternContinuation(anchor, context);
	}

	public static void AwaitExpression(AwaitExpressionSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.AwaitKeyword, context);
		context.Arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Expression, context);
	}

	/// <summary>A parenthesized expression.</summary>
	/// <remarks>
	/// A break the author put after the <c>(</c> or before the <c>)</c> stays, at the column they gave the
	/// line (issue #234). The expression's own lines sit as far in from its line as they would from the
	/// indent, as a chain operand's do after its continuation line.
	/// </remarks>
	public static void ParenthesizedExpression(ParenthesizedExpressionSyntax node, PrintContext context)
	{
		var register = ClaimLinesAsWritten(node, context);
		TokenPrinter.Print(node.OpenParenToken, context);
		if (LineAsWritten(node.OpenParenToken.Span.End, node.Expression.GetFirstToken(), register, context))
		{
			using (context.Arena.AlignedIndent(register, context.SourceIndent(node.Expression.SpanStart)))
				Node.Print(node.Expression, context);
		}
		else
		{
			Spacing.InsideExpressionParens(context);
			Node.Print(node.Expression, context);
		}

		if (!LineAsWritten(node.Expression.Span.End, node.CloseParenToken, register, context))
			Spacing.InsideExpressionParens(context);
		TokenPrinter.Print(node.CloseParenToken, context);
		ReleaseLinesAsWritten(register, context);
	}

	public static void CastExpression(CastExpressionSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.OpenParenToken, context);
		Spacing.InsideCastParens(context);
		Node.Print(node.Type, context);
		Spacing.InsideCastParens(context);
		TokenPrinter.Print(node.CloseParenToken, context);

		// An operand the author put on the line below the cast stays there, at the column they gave it
		// moved as far as the cast's line moved, as dotnet format leaves it (issue #410).
		var register = context.AuthorBroke(node.CloseParenToken.Span.End, node.Expression.SpanStart) ? ClaimLinesAsWritten(node, context) : -1;
		if (LineAsWritten(node.CloseParenToken.Span.End, node.Expression.GetFirstToken(), register, context))
		{
			using (context.Arena.AlignedIndent(register, context.SourceIndent(node.Expression.SpanStart)))
				Node.Print(node.Expression, context);
		}
		else
		{
			Spacing.AfterCast(context);
			Node.Print(node.Expression, context);
		}

		ReleaseLinesAsWritten(register, context);
	}

	public static void ObjectCreationExpression(ObjectCreationExpressionSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.NewKeyword, context);
		context.Arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Type, context);

		ushort argumentGroup = 0;
		if (node.ArgumentList is not null)
		{
			Spacing.BeforeCallParens(context);
			context.ArgumentListGroup = 0;
			Node.Print(node.ArgumentList, context);
			argumentGroup = context.ArgumentListGroup;
		}

		if (node.Initializer is null)
			return;

		InitializerExpression(node.Initializer, context, leadingLine: true, ownerGroup: argumentGroup);
	}

	public static void ImplicitObjectCreationExpression(ImplicitObjectCreationExpressionSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.NewKeyword, context);
		Spacing.BeforeCallParens(context);
		context.ArgumentListGroup = 0;
		Node.Print(node.ArgumentList, context);
		var argumentGroup = context.ArgumentListGroup;

		if (node.Initializer is null)
			return;

		InitializerExpression(node.Initializer, context, leadingLine: true, ownerGroup: argumentGroup);
	}

	/// <summary>Object, collection, array and <c>with</c> initialisers.</summary>
	/// <param name="node">The initializer to print.</param>
	/// <param name="context">Per-file printing state.</param>
	/// <param name="leadingLine">
	/// Emit a break opportunity before the opening brace. True when the initializer follows a
	/// construct on the same line — <c>new C { … }</c> — so that the brace moves to its own line
	/// exactly when the contents break, which is what csharp_new_line_before_open_brace's
	/// object_collection_array_initializers flag describes. False for a nested initializer, whose
	/// parent has already emitted a separator.
	/// </param>
	/// <param name="ownerGroup">
	/// The group of the argument list this initializer's creation carries, or 0 when it has none. The
	/// brace takes a line of its own whenever that list wrapped, which is the one thing dotnet format
	/// decides here and the only version of the question that survives deterministic layout.
	/// </param>
	/// <param name="ownerBroke">
	/// The creation is known to span lines whatever the layout mode: a comment puts a line break in it.
	/// </param>
	public static void InitializerExpression(
		InitializerExpressionSyntax node,
		PrintContext context,
		bool leadingLine = false,
		ushort ownerGroup = 0,
		bool ownerBroke = false
	)
	{
		var arena = context.Arena;

		var spansLines = SpansLines(node, context);
		var isWith = node.IsKind(SyntaxKind.WithInitializerExpression);
		// The key reaches object initializers only, `new Dictionary { [1] = 2 }` included: dotnet format
		// leaves a collection or array initializer's elements where the author put them however it is set
		// (issue #215).
		var oneMemberPerLine = context.Options.NewLineBeforeMembersInObjectInitializers && node.IsKind(SyntaxKind.ObjectInitializerExpression);

		// Reproduce the author's own breaks rather than imposing one member per line: an initializer
		// written across lines with two members sharing one keeps them sharing it.
		//
		// A `with` expression's members go one per line whatever the key says: it reaches object
		// initializers only, and dotnet format opens a `with` that spans lines out regardless (issue #214).
		// Only its members: where its brace goes is the key's, as before.
		var membersOnePerLine = oneMemberPerLine || isWith;
		var asWritten = !membersOnePerLine && spansLines;

		// The option says one member per line *when the initializer is opened out*, not that it must
		// be opened out. Measured: with csharp_new_line_before_members_in_object_initializers = true
		// and Allman braces, dotnet format leaves `new[] { a, b }`, `new List<int> { 1, 2, 3 }`,
		// `new Thing { X = 1 }` and `new { P = 1 }` every one of them on its line. Curb exploded all
		// four, which on roslyn — where both keys are set — was the single largest source of churn,
		// and produced things like a `new[]` at one indent with its brace at another.
		var openItOut = membersOnePerLine && (spansLines || (isWith && ExpandsWithInitializer(node, context)));

		// An array or collection initializer the author broke keeps exactly their breaks, as a
		// collection expression does. dotnet format leaves both as written, where it opens out an
		// object initializer that spans lines. The breakable lines below broke as soon as any member
		// did, so `new[] { a ||` / `b }` came back with its braces on lines of their own — issue #113.
		var exactly = asWritten && node.Kind() is SyntaxKind.ArrayInitializerExpression or SyntaxKind.CollectionInitializerExpression;

		// A dictionary initializer — one whose elements are themselves brace-wrapped — is the one
		// shape Roslyn declines to re-indent: hand `dotnet format` a `{ { "k", "v" } }` block
		// indented four tabs too far and it leaves every line of it exactly where it is, in a way it
		// does for no other initializer. Reproducing the source verbatim is what parity means here.
		if (asWritten && HasBracedElements(node))
		{
			// That includes the brace's own line: `new Dictionary<string, int>` / `{` keeps the brace where
			// the author put it, column and all, as dotnet format does. The space alone joined it onto the
			// `new` line whatever the source had (issue #137). Not past a comment, which places the line
			// itself.
			//
			// dotnet format keeps each line's column but writes its indent in the configured style, so
			// under tabs a dictionary written with spaces had its brace joined and its entries left in
			// spaces (issue #199). Every line now keeps its column in that style instead.
			var open = node.OpenBraceToken;
			var lineStart = context.Text.Lines.GetLineFromPosition(open.SpanStart).Start;
			if (
				leadingLine && !TokenPrinter.HasLeadingContent(open) && !EndsWithLineComment(open.GetPreviousToken()) && context.AuthorBroke(
					open.GetPreviousToken().Span.End,
					open.SpanStart
				)
			)
			{
				arena.LiteralLine();
				IndentAsWritten(lineStart, open.SpanStart, context);
			}
			else if (leadingLine)
				arena.Synthetic(SyntheticText.Space);

			PrintVerbatimInStyle(node, context);
			return;
		}

		var trailingTrivia = false;

		// A brace the author put on a line of its own keeps the offset they gave it from the line the
		// initializer starts on, moved as far as that line moved.
		//
		// The lines inside do not move with it: dotnet format leaves every element, comma and comment line at
		// the column the author gave it, however far the line above moved (issue #357). So does the closing
		// brace, except an array creation's below a brace of its own, which moves with the brace. The open
		// brace of a collection initializer stays put too, where an array's moves.
		var anchor = -1;
		var columns = -1;
		var closeRegister = -1;
		var braceOpensLine = exactly && context.AuthorBroke(node.OpenBraceToken.GetPreviousToken().Span.End, node.OpenBraceToken.SpanStart);
		if (exactly)
		{
			anchor = context.EnterContinuation();
			arena.LineShiftAnchor(anchor);
			columns = context.EnterContinuation();
			arena.SourceColumnAnchor(columns);
			closeRegister = node.Parent is ArrayCreationExpressionSyntax && braceOpensLine ? anchor : columns;
		}

		// The creation is an element of a collection kept as the author broke it, and they put this brace
		// on a line of its own: the brace keeps that line's offset and the lines inside follow it. The
		// indent here put them a level in from the collection's line — see BrokenCollectionElement. One
		// that keeps exactly its breaks already places every line it has against an anchor of its own.
		var elementBrace = -1;
		if (leadingLine && context.TryTakeElementBraceAlignment(node.OpenBraceToken, out var elementRegister) && !exactly)
			elementBrace = elementRegister;

		// `new HttpClient(new Handler { … }) { Timeout = t }` — once the creation it belongs to has been
		// opened out, the initializer takes a line of its own rather than trailing the closing parenthesis.
		//
		// Asked of the source, not of what the printer is about to produce. dotnet format can key this on
		// the creation spanning lines because it never reflows, so its answer cannot change; Curb's reflow
		// can open a creation out on one run, which would flip the answer on the next and stop the file
		// settling. Where the author put the brace is fixed, so it is that which decides.
		var ownerSpansLines = leadingLine && node.Parent is not null && (ownerBroke || context.AuthorBroke(node.Parent.SpanStart, node.SpanStart));

		// The creation spans lines and the initializer stays compact: `new List<int>` / `{ 1, 2 }`.
		// The brace's break goes outside the group so it leaves the members on the brace's line
		// (issue #136).
		var ownerBrokeAlone = ownerSpansLines && !spansLines && !openItOut && elementBrace < 0;

		// Outside the group below, because it has to resolve against the owner's break rather than this
		// initializer's — see BeforeOpenBraceWhenOwnerBroke. This is the deterministic half of the
		// `ownerSpansLines` question above: that one reads where the author put the brace, which is right
		// in preservation mode and unavailable in deterministic mode, and this one reads the decision the
		// argument list took on this run, which is available in both. Only one of them may answer: where
		// the source already says the owner broke, the group below places the brace, and a second break
		// here left a blank line above it (issue #195).
		// A brace on a line of its own sits at the indent of the line the creation starts on, and so does
		// what it holds: below `select new Customer` in a query that is the `select` line (issue #213).
		//
		// That includes a brace the printer moves there itself, because the initializer or the owner's
		// argument list broke on this run. Deterministic layout never reads the source's answers, so it
		// only ever takes that path, and it put `select new Row` / `{` at the statement's indent, where
		// dotnet format moved it back under the `select` (issue #241).
		var braceBelowOwner = leadingLine && elementBrace < 0 && BraceOnOwnLine(BraceStyle.ObjectCollectionArrayInitializers, context) &&
			(ownerBrokeAlone || !exactly ||
				(!(exactly && ownerSpansLines) && (openItOut || ownerSpansLines || (asWritten && context.AuthorBroke(node.SpanStart, node.Parent!.SpanStart)))));
		// A with initializer's members follow the receiver's line even when the brace stays inline.
		var anchorToOwner = braceBelowOwner || (isWith && openItOut && leadingLine && elementBrace < 0);
		var ownerLine = anchorToOwner ? OwnerLineAnchor(node.Parent!.GetFirstToken(), context) : -1;

		using (ownerLine >= 0 ? arena.AlignedIndent(ownerLine, 0) : default)
		{
			if (ownerBrokeAlone)
				BeforeOpenBrace(BraceStyle.ObjectCollectionArrayInitializers, context);
			else if (leadingLine && !openItOut && elementBrace < 0 && !ownerSpansLines)
				BeforeOpenBraceWhenOwnerBroke(BraceStyle.ObjectCollectionArrayInitializers, ownerGroup, context);
		}

		// Named and published so an enclosing construct can aim at it — see PrintContext.OwnBlockGroup.
		var group = arena.NextGroupId();
		context.OwnBlockGroup = group;

		// Its line breaks outside the group, so that an initializer the author kept on that one line,
		// `{ Name = "a" }`, is not opened out by it.
		var aligned = default(DocScope);
		if (elementBrace >= 0)
			aligned = arena.AlignedIndent(elementBrace, ContinuationLine(node.OpenBraceToken, elementBrace, context));

		// The aligned scope sits inside the group rather than around it: a group measures what trails it
		// only as far as the scope enclosing it ends, so wrapped around the group it hid the `; // note`
		// after the brace, and an initializer that fitted only without it was joined.
		var closeBelowOwner = false;
		using (aligned)
		using (arena.Group(group))
		using (ownerLine >= 0 ? arena.AlignedIndent(ownerLine, 0) : default)
		{
			// An element's brace is already on its line, above, and so is one whose owner alone broke.
			if (leadingLine && elementBrace < 0 && !ownerBrokeAlone)
			{
				if (exactly && ownerSpansLines)
				{
					var braceRegister = node.IsKind(SyntaxKind.CollectionInitializerExpression) && braceOpensLine ? columns : anchor;
					ContinuationLine(node.OpenBraceToken, braceRegister, context);
				}
				else if (openItOut || ownerSpansLines || (asWritten && context.AuthorBroke(node.SpanStart, node.Parent!.SpanStart)))
					BeforeOpenBrace(BraceStyle.ObjectCollectionArrayInitializers, context);
				else if (exactly)
					arena.Synthetic(SyntheticText.Space);
				else
					BeforeOpenBraceWhenBroken(BraceStyle.ObjectCollectionArrayInitializers, context, DocFlags.OnlyIfNotAtLineStart);
			}

			TokenPrinter.Print(node.OpenBraceToken, context);

			if (node.Expressions.Count > 0)
			{
				// A count rather than a column, the same question the parameter and argument limits
				// ask. Breaking only — an initializer that fits is never closed up by this.
				var isArray = node.IsKind(SyntaxKind.ArrayInitializerExpression);
				var limit = isArray ? context.Options.MaxArrayInitializerElementsOnLine : context.Options.MaxInitializerElementsOnLine;

				// Not for an initializer sitting in an argument list. Where a construct with its own
				// braces anchors is read from the source — the line it starts on — and forcing a break
				// the source does not have puts it a level out, which the second run then corrects.
				// The shapes this rule is for, an assignment or a field, are not in that position.
				// The IsInsideArguments guard is preservation's, not the rule's: a break the source does
				// not have puts a brace-bringing construct a level out, and only a rule that reads the
				// source can be wrong about that. Deterministic mode has no such rule, so chop_always
				// applies everywhere and the count keeps its guard.
				var chopAlways = context.Options.WrapObjectAndCollectionInitializerStyle == WrapStyle.ChopAlways;
				if (chopAlways || (limit is { } elements && node.Expressions.Count > elements && !IsInsideArguments(node)))
					arena.BreakParent();

				var rewritesComma = RewritesTrailingComma(node.Expressions, node.CloseBraceToken, context);

				using (arena.Indent())
				{
					var offset = InsideBrace(node.OpenBraceToken.Span.End, node.Expressions[0].GetFirstToken(), columns);
					for (var i = 0; i < node.Expressions.Count; i++)
					{
						if (anchor < 0)
							Node.Print(node.Expressions[i], context);
						else
							BrokenCollectionElement(node.Expressions[i], columns, offset, context);

						offset = int.MinValue;
						if (i >= node.Expressions.SeparatorCount)
							continue;

						// The source's own trailing comma is suppressed when the printer is deciding
						// this list's, so that the two cannot both emit one.
						if (rewritesComma && i == node.Expressions.Count - 1)
							continue;

						var separator = node.Expressions.GetSeparator(i);
						var commaLine = SeparatorAsWritten(node.Expressions[i].Span.End, separator, columns, context, asWritten: true);
						var from = commaLine == int.MinValue ? node.Expressions[i].Span.End : separator.Span.End;

						// A trailing separator is followed by the closing line, not by another one.
						if (i < node.Expressions.Count - 1)
						{
							offset = Separator(from, node.Expressions[i + 1]);
							if (offset == int.MinValue)
								offset = commaLine;
						}
					}

					if (rewritesComma)
						PrintTrailingComma(context);

					// The last member may itself have ended in a line comment, which closed the line
					// already; the closing brace must then reuse that line rather than break again.
					if (EndsWithLineComment(node.CloseBraceToken.GetPreviousToken()))
						trailingTrivia = true;

					// A comment sitting above the closing brace belongs with the members, not with
					// the brace — the same rule Block already follows. Printed here, inside the
					// indent, it keeps their level instead of dropping back to the construct's.
					if (TokenPrinter.HasLeadingContent(node.CloseBraceToken))
					{
						arena.HardLine(DocFlags.OnlyIfNotAtLineStart);

						// One that keeps its breaks keeps the comments' columns too, as between its elements.
						if (closeRegister >= 0)
							context.AlignLeadingTrivia(node.CloseBraceToken, closeRegister, 0, asWritten: true);
						TokenPrinter.PrintLeadingTrivia(node.CloseBraceToken, context, trailingBreak: false);
						trailingTrivia = true;
					}
				}

				using (arena.IndentIf(context.Options.IndentBraces))
				{
					// Trivia has already ended its own line, and a directive ends two. Reindent
					// reuses whatever line is open instead of adding another, which is what stopped
					// a `#pragma restore` above the brace growing a blank line on every run.
					if (trailingTrivia && closeRegister >= 0)
						arena.AlignedLine(closeRegister, context.SourceIndent(node.CloseBraceToken.SpanStart));
					else if (trailingTrivia)
						arena.HardLine(DocFlags.Reindent);
					else
						InsideBrace(node.Expressions[^1].Span.End, node.CloseBraceToken, closeRegister);
				}
			}
			else if (TokenPrinter.HasLeadingContent(node.CloseBraceToken))
			{
				// `{ // X = x }` — no members, but comments above the closing brace. They are its leading
				// trivia, which PrintWithoutLeadingTrivia below skips, so the `{ }` shape dropped them and
				// the verifier refused the file. Printed at the members' level, as the non-empty case does.
				using (arena.Indent())
				{
					arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
					TokenPrinter.PrintLeadingTrivia(node.CloseBraceToken, context, trailingBreak: false);
				}

				using (arena.IndentIf(context.Options.IndentBraces))
					arena.HardLine(DocFlags.Reindent);
			}
			else if (openItOut || context.AuthorBroke(node.OpenBraceToken.Span.End, node.CloseBraceToken.SpanStart))
			{
				// Keep a break the author put inside an empty initializer (issue #356), or emit one when
				// the wrapping options open out an empty `with` initializer (issue #379).
				using (arena.IndentIf(context.Options.IndentBraces))
					InsideBrace(node.OpenBraceToken.Span.End, node.CloseBraceToken, closeRegister);
			}
			else
			{
				// `{ }`, or `{` / `}` when the brace went to a line of its own, as an anonymous type's does:
				// dotnet format opens out a `{ }` there under csharp_preserve_single_line_blocks = false. The
				// brace moves when this group breaks, or when the owner's argument list did, from outside it.
				// The second is a line aimed at that list, and it has to sit outside this group too: inside a
				// group that stayed flat, an aimed line prints a space (issue #356).
				using (arena.IndentIf(context.Options.IndentBraces))
					arena.Line();
				closeBelowOwner = leadingLine && !openItOut && elementBrace < 0 && !ownerSpansLines && ownerGroup != 0;
			}

			if (!closeBelowOwner)
				TokenPrinter.PrintWithoutLeadingTrivia(node.CloseBraceToken, context);
		}

		if (closeBelowOwner)
		{
			using (ownerLine >= 0 ? arena.AlignedIndent(ownerLine, 0) : default)
			{
				BeforeOpenBraceWhenOwnerBroke(BraceStyle.ObjectCollectionArrayInitializers, ownerGroup, context, DocFlags.OnlyIfNotAtLineStart);
				TokenPrinter.PrintWithoutLeadingTrivia(node.CloseBraceToken, context);
			}
		}

		if (ownerLine >= 0)
			context.ExitContinuation();
		if (anchor >= 0)
		{
			context.ExitContinuation();
			context.ExitContinuation();
		}

		// Between two members: a hard line, or the ordinary comma separator. Returns the offset of a
		// line it kept where the author broke it, for the member after it to follow.
		int Separator(int from, ExpressionSyntax next)
		{
			if (exactly && context.AuthorBroke(from, next.SpanStart))
				return MemberContinuationLine(from, next, columns, context, asWritten: true);

			if (openItOut || (asWritten && context.AuthorBroke(from, next.SpanStart)))
				BreakBetweenMembers(from, next, context);
			else if (asWritten)
				Spacing.AfterComma(context);
			else
				Spacing.AfterCommaBreakable(context);

			return int.MinValue;
		}

		// Just inside the braces, where no comma sits and the comma options do not reach.
		int InsideBrace(int from, SyntaxToken next, int register)
		{
			if (exactly && context.AuthorBroke(from, next.SpanStart))
				return ContinuationLine(next, register, context, asWritten: true);

			if (openItOut || (asWritten && context.AuthorBroke(from, next.SpanStart)))
				arena.HardLine();
			else if (exactly)
				arena.Synthetic(SyntheticText.Space);
			else
				arena.Line();

			return int.MinValue;
		}
	}

	private static bool ExpandsWithInitializer(InitializerExpressionSyntax node, PrintContext context)
	{
		if (!context.Options.KeepExistingLinebreaks || context.Options.PreserveSingleLineBlocks)
			return false;

		// Roslyn removes the brace pair's single-line protection when blocks are off. A containing
		// single-line statement can still protect it, as can a compact declaration, lambda or switch arm.
		for (var owner = node.Parent?.Parent; owner is not null; owner = owner.Parent)
		{
			// Roslyn preserves the layout of collection elements, even when the collection spans lines.
			if (owner.Kind() is SyntaxKind.CollectionExpression or SyntaxKind.ArrayInitializerExpression or SyntaxKind.CollectionInitializerExpression)
				return false;

			// A converted return will belong to an expression body. Check the declaration's header
			// and the carried statement, whose lines will meet at the new arrow.
			if (ReferenceEquals(owner, context.ConvertedStatement) && owner.Parent is BlockSyntax { Parent: { } declaration } body)
			{
				var headerStart = declaration is MemberDeclarationSyntax member ? StartAfterAttributes(member) : declaration.SpanStart;
				var headerEnd = body.OpenBraceToken.GetPreviousToken();
				return SpansLines(owner, context) || context.AuthorBroke(headerStart, headerEnd.Span.End) || EndsWithLineComment(headerEnd);
			}

			// Curb opens these on this pass, so none of their ancestors will stay on one line.
			if (owner is BlockSyntax or SwitchExpressionSyntax)
				return true;

			var start = owner switch
			{
				BasePropertyDeclarationSyntax { AccessorList: not null } => -1,
				MemberDeclarationSyntax member => StartAfterAttributes(member),
				AccessorDeclarationSyntax or AnonymousFunctionExpressionSyntax => owner.SpanStart,
				SwitchExpressionArmSyntax or CasePatternSwitchLabelSyntax or IsPatternExpressionSyntax => owner.SpanStart,
				// Roslyn protects both the explicit creation and each of its initializer's members.
				ObjectCreationExpressionSyntax { Initializer: not null } => owner.SpanStart,
				ExpressionSyntax { Parent: InitializerExpressionSyntax { Parent: ObjectCreationExpressionSyntax } } => owner.SpanStart,
				StatementSyntax when context.Options.PreserveSingleLineStatements => owner.SpanStart,
				_ => -1,
			};
			if (start >= 0 && context.AuthorJoined(start, owner.Span.End))
				return false;
		}

		return true;
	}

	/// <summary>
	/// Prints one element of a collection expression or initializer that keeps the author's breaks, whose
	/// lines read <paramref name="anchor"/>.
	/// </summary>
	/// <param name="element">The element to print.</param>
	/// <param name="anchor">The register the collection's broken lines read.</param>
	/// <param name="offset">
	/// The offset of the line of its own the author put the element on, or <see cref="int.MinValue"/> when it
	/// shares a line with the bracket or with the element before it.
	/// </param>
	/// <param name="context">Per-file printing state.</param>
	/// <remarks>
	/// A creation whose initializer brace the author put on a line of its own keeps that line where they put
	/// it too, as dotnet format does: `{ new Person` / `{ Name = "a" } }` left the brace a level in from
	/// the line the collection opens on, where the source has it at the line's own level.
	/// </remarks>
	private static void BrokenCollectionElement(SyntaxNode element, int anchor, int offset, PrintContext context)
	{
		var expression = element switch
		{
			ExpressionElementSyntax item => item.Expression,
			ExpressionSyntax value => value,
			_ => null,
		};

		if (
			expression is BaseObjectCreationExpressionSyntax { Initializer: { } initializer } && context.AuthorBroke(
				initializer.OpenBraceToken.GetPreviousToken().Span.End,
				initializer.OpenBraceToken.SpanStart
			)
		)
			context.AlignElementBrace(initializer.OpenBraceToken, anchor);

		var indent = ElementIndent(expression, offset, context);
		if (indent == int.MinValue)
		{
			Node.Print(element, context);
			return;
		}

		using (context.Arena.AlignedIndent(anchor, indent))
			Node.Print(element, context);
	}

	/// <summary>
	/// The offset an element's own lines are based on, for an element the author put on a line of its own
	/// at <paramref name="offset"/>, or that shares a line when <paramref name="offset"/> is
	/// <see cref="int.MinValue"/>.
	/// </summary>
	/// <remarks>
	/// <para>
	/// dotnet format leaves an element's own lines where the author put them. It does not move them with
	/// the element: `Create(` one, two or three columns off the grid keeps its arguments where they were
	/// (issue #138). Basing them on the element's column moved them off the grid with it.
	/// </para>
	/// <para>
	/// So a call or creation whose own arguments the author opened out after its `(` is based on where
	/// they put the first argument, a level to its left, the way an argument's continuation is read on the
	/// argument-list side. That holds for an element sharing the bracket's line as well: `[Make(` / `1),`
	/// moved `1` to a level in from the statement wherever the author aligned it. Only its own list: a
	/// nested call's arguments are a level further in than the outer list says, and reading them as the
	/// outer list's moved them a level right on every run. Any other element's lines follow the element,
	/// which is <see cref="int.MinValue"/> for one that shares a line: it follows that line.
	/// </para>
	/// </remarks>
	private static int ElementIndent(ExpressionSyntax? expression, int offset, PrintContext context)
	{
		var arguments = expression switch
		{
			InvocationExpressionSyntax invocation => invocation.ArgumentList,
			BaseObjectCreationExpressionSyntax creation => creation.ArgumentList,
			_ => null,
		};

		if (
			arguments is not { Arguments.Count: > 0 } || !context.AuthorJoined(expression!.SpanStart, arguments.OpenParenToken.SpanStart) ||
			!context.AuthorBroke(arguments.OpenParenToken.Span.End, arguments.Arguments[0].SpanStart)
		)
			return offset;

		return context.SourceIndent(arguments.Arguments[0].SpanStart) - context.LevelColumns;
	}

	/// <summary>
	/// True when the source between <paramref name="start"/> and <paramref name="end"/>, a line's indent, is
	/// already written the way <c>indent_style</c> asks: spaces only, or tabs followed by less than a tab's
	/// width of spaces.
	/// </summary>
	/// <remarks>
	/// dotnet format keeps the column of a line it otherwise leaves alone, but rewrites its whitespace into
	/// the configured style, so only an indent already in that style can be reproduced as written.
	/// </remarks>
	private static bool IndentInStyle(int start, int end, PrintContext context)
	{
		var spaces = 0;
		for (var i = start; i < end; i++)
		{
			if (context.Text[i] == ' ')
				spaces++;
			else if (!context.Options.UseTabs || spaces > 0)
				return false;
		}

		return !context.Options.UseTabs || spaces < Math.Max(1, context.Options.TabWidth);
	}

	/// <summary>
	/// Writes a line's indent, the source between <paramref name="start"/> and <paramref name="end"/>, at
	/// the column it reaches but in the configured style.
	/// </summary>
	/// <remarks>Only a line dotnet format leaves where it is comes here, so the rewrite is rare and allocates.</remarks>
	private static void IndentAsWritten(int start, int end, PrintContext context)
	{
		if (IndentInStyle(start, end, context))
		{
			if (end > start)
				context.Arena.SourceText(start, end - start);
			return;
		}

		var tabWidth = Math.Max(1, context.Options.TabWidth);
		var column = 0;
		for (var i = start; i < end; i++)
			column += context.Text[i] == '\t' ? tabWidth - (column % tabWidth) : 1;

		var tabs = context.Options.UseTabs ? column / tabWidth : 0;
		context.Arena.ExternalText(new string('\t', tabs) + new string(' ', column - (tabs * tabWidth)));
	}

	/// <summary>
	/// <see cref="PrintVerbatim"/> for a construct dotnet format leaves line for line, whose indents it
	/// still writes in the configured style.
	/// </summary>
	/// <remarks>
	/// Two kinds of line it leaves exactly as written: one that starts inside a token, which is a string's
	/// content, and one whose trivia holds a comment, which dotnet format does not re-lay here.
	/// </remarks>
	private static void PrintVerbatimInStyle(SyntaxNode node, PrintContext context)
	{
		var first = node.GetFirstToken();
		var last = node.GetLastToken();
		TokenPrinter.PrintLeadingTrivia(first, context);

		var text = context.Text;
		var span = node.Span;
		var lineStart = span.Start;
		for (var i = span.Start; i < span.End; i++)
		{
			if (text[i] != '\n')
				continue;

			var lineEnd = i > lineStart && text[i - 1] == '\r' ? i - 1 : i;
			if (lineEnd > lineStart)
				context.Arena.SourceText(lineStart, lineEnd - lineStart);
			context.Arena.LiteralLine();

			lineStart = i + 1;
			var content = lineStart;
			while (content < span.End && text[content] is ' ' or '\t')
				content++;

			if (content < span.End && text[content] is not ('\r' or '\n') && KeepsItsIndent(node, content))
				continue;

			IndentAsWritten(lineStart, content, context);
			lineStart = content;
		}

		if (span.End > lineStart)
			context.Arena.SourceText(lineStart, span.End - lineStart);

		if (last.RawKind != 0)
		{
			TokenPrinter.PrintTrailingTrivia(last, context);
			context.PreviousToken = last;
		}
	}

	/// <summary>True for a line, starting at <paramref name="position"/>, whose indent dotnet format leaves alone.</summary>
	private static bool KeepsItsIndent(SyntaxNode node, int position)
	{
		var token = node.FindToken(position);
		if (position > token.SpanStart && position < token.Span.End)
			return true;

		return HasComment(token.LeadingTrivia) || HasComment(token.GetPreviousToken().TrailingTrivia);
	}

	private static bool HasComment(SyntaxTriviaList trivia)
	{
		foreach (var item in trivia)
		{
			if (item.IsKind(SyntaxKind.SingleLineCommentTrivia) || item.IsKind(SyntaxKind.MultiLineCommentTrivia))
				return true;
		}

		return false;
	}

	/// <summary>True for an initializer whose elements are brace-wrapped, as a dictionary's are.</summary>
	private static bool HasBracedElements(InitializerExpressionSyntax node)
	{
		foreach (var expression in node.Expressions)
		{
			if (expression is InitializerExpressionSyntax)
				return true;
		}

		return false;
	}

	public static void CollectionExpression(CollectionExpressionSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		if (node.Elements.Count == 0)
		{
			// `[` / `]` the author opened out stays so, the closing bracket at the offset they gave it, as
			// dotnet format leaves it (issue #356).
			var opened = context.AuthorBroke(node.OpenBracketToken.Span.End, node.CloseBracketToken.SpanStart) && !EndsWithLineComment(node.OpenBracketToken);
			var register = opened ? context.EnterContinuation() : -1;
			if (opened)
				arena.LineShiftAnchor(register);

			TokenPrinter.Print(node.OpenBracketToken, context);
			if (opened)
			{
				ContinuationLine(node.CloseBracketToken, register, context, asWritten: true);
				context.ExitContinuation();
			}

			TokenPrinter.Print(node.CloseBracketToken, context);
			return;
		}

		var asWritten = SpansLines(node, context);
		var rewritesComma = RewritesTrailingComma(node.Elements, node.CloseBracketToken, context);

		// Published for the same reason an initializer's is: `new C([…]) { X = 1 }` hands the list no
		// group to break, so the trailing initializer aims at this one instead.
		var group = arena.NextGroupId();
		context.OwnBlockGroup = group;
		var anchor = -1;
		var columns = -1;

		using (arena.Group(group))
		{
			// A collection expression is the third spelling of a collection initializer, so it answers
			// to the same key. Deterministic mode only; see FormatOptions.
			if (context.Options.WrapObjectAndCollectionInitializerStyle == WrapStyle.ChopAlways)
				arena.BreakParent();

			// Only for the value of an assignment or declarator — `int[] values = [...]` — where the
			// bracket has somewhere else to go. A nested element (`[[1, 2], [3, 4]]`) or an argument
			// (`Call([1, 2])`) is already positioned by its own container, and giving it a leading
			// line of its own would put it a level out from what dotnet format produces, exactly as
			// InitializerExpression's leadingLine is only ever true for the same kind of position.
			//
			// Soft, not the brace helpers' Normal line: EqualsValueClause and OperandOnRight already
			// print the space that belongs here when this stays flat, so only the broken case needs
			// anything from this line at all — a Normal line would double that space.
			var equals = node.Parent switch
			{
				EqualsValueClauseSyntax clause => clause.EqualsToken,
				AssignmentExpressionSyntax assignment => assignment.OperatorToken,
				_ => default,
			};

			// Deterministic mode only. In preservation mode the author decided: a bracket they put below
			// the `=` is EqualsValueClause's to place, and one they started on the `=` line stays on it
			// however its contents break — the line would break with them and open out `= [1,` / `2]`
			// (issue #113).
			if (
				equals.RawKind != 0 && BraceOnOwnLine(BraceStyle.ObjectCollectionArrayInitializers, context) &&
				!context.AuthorBroke(equals.Span.End, node.SpanStart) && !context.AuthorJoined(equals.Span.End, node.SpanStart)
			)
			{
				using (arena.IndentIf(context.Options.IndentBraces))
					arena.SoftLine(DocFlags.OnlyIfNotAtLineStart);
			}

			// Each line the author broke keeps the offset they gave it from the line the bracket opens
			// on, as dotnet format leaves it: `2` aligned under `1`, or one level in, or wherever they
			// put it. Breaking to the indent instead moved an aligned element to one level.
			//
			// Only the line just inside the `[` moves as far as that line moved, and the `]` unless a
			// trailing comma comes before it. dotnet format leaves every line after a comma, and the
			// comments on them, at the column the author gave it (issue #357).
			if (asWritten)
			{
				anchor = context.EnterContinuation();
				arena.LineShiftAnchor(anchor);
				columns = context.EnterContinuation();
				arena.SourceColumnAnchor(columns);
			}

			TokenPrinter.Print(node.OpenBracketToken, context);

			using (arena.Indent())
			{
				var offset = Edge(node.SpanStart, node.Elements[0].GetFirstToken(), anchor);
				for (var i = 0; i < node.Elements.Count; i++)
				{
					PrintElement(node.Elements[i], offset, i == 0 ? anchor : columns);
					offset = int.MinValue;
					if (i >= node.Elements.SeparatorCount)
						continue;

					if (rewritesComma && i == node.Elements.Count - 1)
						continue;

					var separator = node.Elements.GetSeparator(i);
					var commaLine = SeparatorAsWritten(node.Elements[i].Span.End, separator, columns, context, asWritten: true);
					var from = commaLine == int.MinValue ? node.Elements[i].Span.End : separator.Span.End;

					// A trailing comma runs straight into the closing bracket, not `, ]`.
					if (i >= node.Elements.Count - 1)
						continue;

					if (!asWritten)
						Spacing.AfterCommaBreakable(context);
					else if (context.AuthorJoined(from, node.Elements[i + 1].SpanStart))
					{
						Spacing.AfterComma(context);
						offset = commaLine;
					}
					else
						offset = MemberContinuationLine(from, node.Elements[i + 1], columns, context, asWritten: true);
				}

				if (rewritesComma)
					PrintTrailingComma(context);
			}

			Edge(node.Elements[^1].Span.End, node.CloseBracketToken, node.Elements.SeparatorCount == node.Elements.Count ? columns : anchor);
		}

		TokenPrinter.Print(node.CloseBracketToken, context);

		if (anchor >= 0)
		{
			context.ExitContinuation();
			context.ExitContinuation();
		}

		void PrintElement(CollectionElementSyntax element, int offset, int register)
		{
			if (anchor < 0)
				Node.Print(element, context);
			else
				BrokenCollectionElement(element, register, offset, context);
		}

		// An edge the author left joined stays joined. A breakable line there broke as soon as any element
		// did, which opened out `[1,` / `2]` in full — issue #113. Returns the offset of a line it broke.
		int Edge(int from, SyntaxToken next, int register)
		{
			if (!asWritten)
				Spacing.InsideBracketsBreakable(context);
			else if (context.AuthorBroke(from, next.SpanStart))
				return ContinuationLine(next, register, context, asWritten: true);
			else
				Spacing.InsideBrackets(context);

			return int.MinValue;
		}
	}

	public static void SimpleLambdaExpression(SimpleLambdaExpressionSyntax node, PrintContext context)
	{
		PrintModifiers(node.Modifiers, context);
		Node.Print(node.Parameter, context);
		LambdaBody(node.ArrowToken, node.Block, node.ExpressionBody, context);
	}

	public static void ParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node, PrintContext context)
	{
		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);

		if (node.ReturnType is not null)
		{
			Node.Print(node.ReturnType, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		Node.Print(node.ParameterList, context);
		LambdaBody(node.ArrowToken, node.Block, node.ExpressionBody, context);
	}

	private static void LambdaBody(SyntaxToken arrow, BlockSyntax? block, ExpressionSyntax? expression, PrintContext context)
	{
		var arena = context.Arena;

		arena.Synthetic(SyntheticText.Space);

		// A body the author put on the next line stays there. Joining it here defeated reflow further
		// out: the enclosing argument list saw nothing left to preserve, emitted no break
		// opportunity, and the statement came back as one over-long line that only the next run
		// broke — which is to say, formatting twice did not settle. It also keeps the offset the author
		// gave it from the lambda's line, as an expression-bodied member's does — issue #139.
		if (expression is not null && context.AuthorBroke(arrow.Span.End, expression.SpanStart))
		{
			ValueBelowOperator(arrow, expression, context);
			return;
		}

		TokenPrinter.Print(arrow, context);

		if (block is not null)
		{
			PrintAnonymousFunctionBody(block, BraceStyle.Lambdas, context);
			return;
		}

		// A body the author started on the arrow's line stays there, as an expression-bodied member's
		// does — the group below broke as soon as the body kept a break of its own, so `x => x.Flag` /
		// `? a` / `: b` gained a break after the arrow (issue #102).
		if (expression is not null && context.AuthorJoined(arrow.Span.End, expression.SpanStart))
		{
			BodyOnArrowLine(expression, context);
			return;
		}

		// An expression body that itself ends with a block-bodied callback — `builder =>
		// builder.Add(x => { … })` — already positions its own contents once that block opens.
		// Wrapping it in a breakable group as well would let the block's hardline propagate outward
		// and break the group unconditionally, pushing the whole expression to its own indented line
		// for no reason: the block was always going to supply the next line. EndsWithBlockBodiedCallback
		// rather than EndsWithOwnBlock: a `with` or object initializer at the tail can still print
		// flat, and without this group it would lose the only break a long chain ahead of it has.
		if (expression is not null && EndsWithBlockBodiedCallback(expression))
		{
			arena.Synthetic(SyntheticText.Space);
			Node.Print(expression, context);
			return;
		}

		// Same reasoning as OperandOnRight's own BreaksWithoutHelp check, one step further out: a
		// lambda arrow is an operator like any other, and a body that is itself a chain or a call
		// has somewhere to break already — `s => s.Indices(…).Query(…).Size(1)` should break at
		// those dots, not hang the whole flattened body on a line of its own where it then measures
		// as fitting and never breaks at all.
		if (expression is not null && !context.Options.KeepExistingLinebreaks && BreaksWithoutHelp(expression))
		{
			arena.Synthetic(SyntheticText.Space);
			Node.Print(expression, context);
			return;
		}

		using (arena.Group())
		using (arena.Indent())
		{
			arena.Line();
			Node.Print(expression, context);
		}
	}

	/// <summary>Prints an arrow's body on the arrow's own line, where the author started it.</summary>
	/// <remarks>
	/// Only a body whose continuation lines would otherwise sit at the arrow's own level takes an indent
	/// here. A call, a member chain, a ternary or a construct with braces of its own already positions
	/// its continuation one level in from the line it starts on, and indenting it again put
	/// `=> Call(` / `1)` two levels in, where dotnet format leaves it at one.
	/// </remarks>
	private static void BodyOnArrowLine(ExpressionSyntax body, PrintContext context)
	{
		context.Arena.Synthetic(SyntheticText.Space);
		using (context.Arena.IndentIf(HangsOnArrowLine(body)))
			Node.Print(body, context);
	}

	/// <summary>True when <see cref="BodyOnArrowLine"/> indents <paramref name="body"/> a level of its own.</summary>
	/// <remarks>
	/// A property pattern's braces do not: dotnet format leaves `=&gt; value is Version` / `{` with the brace
	/// at the member's column, as it leaves `return value is Version` / `{` at the statement's. Indented, the
	/// seven property-pattern cases of the generated corpus moved a level in once a
	/// <c>csharp_style_expression_bodied_methods</c> conversion started putting their bodies on the arrow's line.
	/// </remarks>
	private static bool HangsOnArrowLine(ExpressionSyntax body) =>
		body is BinaryExpressionSyntax ||
			!(BringsOwnBlock(body) || BreaksWithoutHelp(body) ||
				body is IsPatternExpressionSyntax { Pattern: RecursivePatternSyntax { PropertyPatternClause: not null } });

	/// <summary>The <c>delegate (T x) { }</c> form that predates lambdas.</summary>
	public static void AnonymousMethodExpression(AnonymousMethodExpressionSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		foreach (var modifier in node.Modifiers)
		{
			TokenPrinter.Print(modifier, context);
			arena.Synthetic(SyntheticText.Space);
		}

		TokenPrinter.Print(node.DelegateKeyword, context);

		if (node.ParameterList is not null)
		{
			// `delegate (int x)`, with the space — dotnet format normalises to that shape, and the
			// delegate keyword is not a method name, so the method-paren spacing keys do not apply.
			arena.Synthetic(SyntheticText.Space);
			Node.Print(node.ParameterList, context);
		}

		PrintAnonymousFunctionBody(node.Block, BraceStyle.AnonymousMethods, context);
	}

	/// <summary>
	/// Prints a lambda's or anonymous method's block, keeping a brace the author put on a line of its
	/// own at the offset they gave it from the line the function starts on.
	/// </summary>
	/// <remarks>
	/// dotnet format leaves such a block where the author put it, one level in, two or flush with the
	/// line, and moves it as far as that line moves. Curb anchored it to the line's indent and pulled
	/// it back — issue #135. The block's statements and closing brace follow the opening brace, as they
	/// would from the indent.
	/// </remarks>
	/// <summary>
	/// True when a one-line block goes below the parameter list of the lambda or anonymous method it belongs to.
	/// </summary>
	/// <remarks>
	/// dotnet format moves a one-line block below the arrow of a lambda whose parameter list the author broke,
	/// as it moves a one-line body below a <c>where</c> clause (issue #274). An anonymous method's goes below
	/// its <c>)</c> the same way, and stays beside a <c>)</c> on the <c>delegate</c> line (#271).
	/// </remarks>
	private static bool BlockBelowParameters(BlockSyntax block, PrintContext context) => block.Parent switch
	{
		ParenthesizedLambdaExpressionSyntax lambda => context.AuthorBroke(lambda.ParameterList.SpanStart, lambda.ArrowToken.SpanStart),
		AnonymousMethodExpressionSyntax { ParameterList: { } parameters } => SpansLines(parameters, context),
		_ => false,
	};

	private static void PrintAnonymousFunctionBody(BlockSyntax block, BraceStyle construct, PrintContext context)
	{
		// Named and published on the way out, for the creation a hugged argument list belongs to:
		// `new HttpClient(new Handler(async r => { … })) { BaseAddress = u }` gives that list no group of
		// its own, and dotnet format puts the initializer's `{` on a line of its own once the creation spans
		// lines. This group breaks exactly when the block printed across lines, so the brace follows what
		// this run printed rather than the source, which deterministic layout cannot read (issue #240).
		var group = context.Arena.NextGroupId();
		using (context.Arena.Group(group))
		{
			var belowParameters = BlockBelowParameters(block, context);

			// csharp_indent_braces does not move a lambda's brace in dotnet format, wherever it is, and indents
			// what it holds a level in from it, as without the option. An anonymous method's brace stays where
			// the author put it on a line of its own too; one moved down from `delegate` takes the option's
			// level, and its contents and closing brace go a level in from it. So the brace is never indented
			// from its own line: a moved anonymous method's block is shifted whole instead.
			var column = OwnLineBraceColumn(block, construct, context);
			if (column < 0)
			{
				CommentsAboveBlock(block.OpenBraceToken, context);
				using (context.Arena.IndentIf(construct == BraceStyle.AnonymousMethods && IndentsOpenBrace(construct, context)))
					PrintBody(block, construct, context, belowClause: belowParameters, indentsBrace: false);
			}
			else
			{
				// A `//` comment after `=>` has already ended the line, and a line-shift anchor taken on the next
				// one, before anything is written to it, has nothing to measure: the brace fell back to the
				// statement's indent. The line holding the token before the brace is the one to measure from.
				var register = context.EnterContinuation();
				var previous = block.OpenBraceToken.GetPreviousToken();
				if (EndsWithLineComment(previous))
				{
					context.Arena.ContainingLineAnchor(register, previous.SpanStart);
					column -= context.SourceIndent(previous.SpanStart);
				}
				else
					context.Arena.LineShiftAnchor(register);
				CommentsAboveBlock(block.OpenBraceToken, context);
				using (context.Arena.AlignedIndent(register, column))
					PrintBody(block, construct, context, belowClause: belowParameters, indentsBrace: false);
				context.ExitContinuation();
			}
		}

		context.OwnBlockGroup = group;
	}

	/// <summary>
	/// Prints the comments ahead of a block's brace on lines of their own, at the indent of the statement,
	/// before the brace is placed.
	/// </summary>
	/// <remarks>
	/// dotnet format puts a comment between <c>=&gt;</c> and the block at the statement's indent and leaves the
	/// brace where the author put it. Printed with the brace, the comment went to the brace's column, and a
	/// block kept on one line held the comment on the brace's line: <c>/* c */ { }</c> joined two lines, and a
	/// <c>//</c> comment swallowed the brace, which the verifier refused (issue #273). The brace's own call then
	/// skips what was printed here.
	/// </remarks>
	private static void CommentsAboveBlock(SyntaxToken brace, PrintContext context)
	{
		if (!TokenPrinter.HasLeadingContent(brace))
			return;

		TokenPrinter.PrintLeadingTrivia(brace, context, trailingBreak: false);

		// Ends the comment's line whatever the brace does next: a brace that takes a line of its own merges
		// its break into this one, and a brace that would have followed `=>` on its line, under
		// csharp_new_line_before_open_brace = none or an empty pair csharp_empty_block_style joins, loses
		// the space it would have had there.
		context.Arena.LineCommentBreak();
		context.HeaderSkipTokenPosition = brace.SpanStart;
		context.HeaderSkipCount = brace.LeadingTrivia.Count;
	}

	public static void AnonymousObjectCreationExpression(AnonymousObjectCreationExpressionSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		// Its own key alone, as in dotnet format: csharp_new_line_before_members_in_anonymous_types = false
		// keeps the members where they were written whatever the object-initializer key says (#259).
		// abad73c read the two as one, from a measurement with only the object-initializer key set,
		// but this key defaults to true in Roslyn too, so that measurement was of this key's default.
		var oneMemberPerLine = context.Options.NewLineBeforeMembersInAnonymousTypes;

		// Same rule as the object initializer above: one member per line *when the type is
		// opened out*, not a reason to open it. dotnet format leaves `new { P = 1, Q = 2 }` alone
		// with either key set.
		//
		// Measured from the brace, not from `new`: `new` / `{ P = 1, Q = 2 }` broke only before the brace,
		// and dotnet format leaves it so. Opening it out from there kept the members together inside
		// braces of their own lines, which dotnet format then split one per line (issue #136).
		var braceLineOnly = context.AuthorBroke(node.NewKeyword.Span.End, node.OpenBraceToken.SpanStart) &&
			!context.AuthorBroke(node.OpenBraceToken.SpanStart, node.CloseBraceToken.Span.End);
		var openItOut = oneMemberPerLine && !braceLineOnly && SpansLines(node, context);
		var asWritten = !oneMemberPerLine && !braceLineOnly && SpansLines(node, context);
		var rewritesComma = RewritesTrailingComma(node.Initializers, node.CloseBraceToken, context);

		TokenPrinter.Print(node.NewKeyword, context);

		// A brace on a line of its own sits at the indent of the line `new` is on, and so does what it
		// holds: below `select new` in a query that is the `select` line (issue #213). That includes a brace
		// the group below moves there when the members do not fit, the only way deterministic layout ever
		// moves it (issue #241).
		var braceBelowNew = BraceOnOwnLine(BraceStyle.AnonymousTypes, context);
		var newLine = braceBelowNew ? OwnerLineAnchor(node.NewKeyword, context) : -1;

		// Outside the group, for the same reason as an initializer's: the break the author made is not
		// one of the members'.
		if (braceLineOnly)
		{
			using (newLine >= 0 ? arena.AlignedIndent(newLine, 0) : default)
				BeforeOpenBrace(BraceStyle.AnonymousTypes, context);
		}

		// Aligned inside the group, not around it, so that the group measures what trails it: see the
		// initializer's.
		using (arena.Group())
		using (newLine >= 0 ? arena.AlignedIndent(newLine, 0) : default)
		{
			if (openItOut || (asWritten && context.AuthorBroke(node.NewKeyword.Span.End, node.OpenBraceToken.SpanStart)))
				BeforeOpenBrace(BraceStyle.AnonymousTypes, context);
			else if (!braceLineOnly)
				BeforeOpenBraceWhenBroken(BraceStyle.AnonymousTypes, context);

			TokenPrinter.Print(node.OpenBraceToken, context);

			// `new { }` is valid C# and has nothing to lay out. Both ends of the block below index the
			// initializer list, so an empty one crashed the printer — and because the CLI formats in
			// parallel without isolating a file's exceptions, that one expression aborted the whole
			// run. Found on MassTransit, efcore and roslyn, which is to say the three largest
			// repositories measured.
			using (arena.Indent())
			{
				if (node.Initializers.Count > 0)
				{
					InsideBrace(node.OpenBraceToken.Span.End, node.Initializers[0].SpanStart);
					for (var i = 0; i < node.Initializers.Count; i++)
					{
						Node.Print(node.Initializers[i], context);
						if (i >= node.Initializers.SeparatorCount)
							continue;

						if (rewritesComma && i == node.Initializers.Count - 1)
							continue;

						Spacing.BeforeComma(context);
						TokenPrinter.Print(node.Initializers.GetSeparator(i), context);
						if (i < node.Initializers.Count - 1)
							Separator(node.Initializers[i].Span.End, node.Initializers[i + 1].SpanStart);
					}

					if (rewritesComma)
						PrintTrailingComma(context);
				}
			}

			using (arena.IndentIf(context.Options.IndentBraces))
				InsideBrace(node.Initializers.Count > 0 ? node.Initializers[^1].Span.End : node.OpenBraceToken.Span.End, node.CloseBraceToken.SpanStart);

			TokenPrinter.Print(node.CloseBraceToken, context);
		}

		if (newLine >= 0)
			context.ExitContinuation();

		void Separator(int from, int to)
		{
			if (openItOut || (asWritten && context.AuthorBroke(from, to)))
				arena.HardLine();
			else if (asWritten)
				Spacing.AfterComma(context);
			else
				Spacing.AfterCommaBreakable(context);
		}

		void InsideBrace(int from, int to)
		{
			if (openItOut || (asWritten && context.AuthorBroke(from, to)))
				arena.HardLine();
			else
				arena.Line();
		}
	}

	public static void AnonymousObjectMemberDeclarator(AnonymousObjectMemberDeclaratorSyntax node, PrintContext context)
	{
		if (node.NameEquals is not null)
		{
			TokenPrinter.Print(node.NameEquals.Name.Identifier, context);
			context.Arena.Synthetic(SyntheticText.Space);
			TokenPrinter.Print(node.NameEquals.EqualsToken, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		Node.Print(node.Expression, context);
	}

	public static void ElementAccessExpression(ElementAccessExpressionSyntax node, PrintContext context)
	{
		// An indexer can end a chain, `Convert(s)` / `.ToLowerInvariant()[..8]`, and only the outermost
		// link prints one: the call below it defers to this node, which printed it flat, joining the
		// author's breaks (issue #233). Only one the author spread over lines, so a single-line chain
		// ending in an indexer is still never offered breaks it was not offered before.
		if (SpansLines(node, context) && TryPrintChain(node, context))
			return;

		// A `[` the author put on a line of its own stays there, at the offset they gave it.
		var argumentList = node.ArgumentList;
		var anchor = EnterPatternContinuation(context.AuthorBroke(node.Expression.Span.End, argumentList.SpanStart), context);
		Node.Print(node.Expression, context);
		if (anchor < 0)
		{
			Node.Print(argumentList, context);
			return;
		}

		var offset = ContinuationLine(argumentList.OpenBracketToken, anchor, context);
		using (context.Arena.AlignedIndent(anchor, offset))
			Node.Print(argumentList, context);
		ExitPatternContinuation(anchor, context);
	}

	public static void BracketedArgumentList(BracketedArgumentListSyntax node, PrintContext context)
	{
		Spacing.BeforeOpenBracket(context);

		// Each argument line keeps the offset the author gave it, as an invocation's does — issue #143.
		// Captured ahead of the `[`, as ArgumentList captures it ahead of the `(`.
		var arguments = node.Arguments;
		var lineShift = EnterArgumentLines(arguments, node.OpenBracketToken.Span.End, node.CloseBracketToken.SpanStart, context);
		TokenPrinter.Print(node.OpenBracketToken, context);

		// A bracketed list the author broke keeps their breaks, as an invocation's or an attribute's
		// does. Printed flat it was joined onto one line however it was written — issue #124.
		if (arguments.Count > 0 && SpansLines(node, context))
		{
			using (context.Arena.Indent())
			{
				var offset = int.MinValue;
				if (context.AuthorBroke(node.OpenBracketToken.Span.End, arguments[0].SpanStart))
					offset = ContinuationLine(arguments[0].GetFirstToken(), lineShift, context);
				else
					Spacing.InsideBrackets(context);

				PrintSeparated(arguments, context, asWritten: true, node.OpenBracketToken.Span.End, lineShift: lineShift, offset: offset);
			}

			if (BracketAfterBlock(node, context))
				LineAfterBlock(node, context);
			else if (context.AuthorBroke(arguments[^1].Span.End, node.CloseBracketToken.SpanStart))
				ContinuationLine(node.CloseBracketToken, lineShift, context);
			else
				Spacing.InsideBrackets(context);

			if (lineShift >= 0)
				context.ExitContinuation();

			TokenPrinter.Print(node.CloseBracketToken, context);
			return;
		}

		Spacing.InsideBrackets(context);

		for (var i = 0; i < node.Arguments.Count; i++)
		{
			Node.Print(node.Arguments[i], context);
			if (i >= node.Arguments.SeparatorCount)
				continue;
			Spacing.BeforeComma(context);
			TokenPrinter.Print(node.Arguments.GetSeparator(i), context);
			Spacing.AfterComma(context);
		}

		if (BracketAfterBlock(node, context))
			LineAfterBlock(node, context);
		else
			Spacing.InsideBrackets(context);
		TokenPrinter.Print(node.CloseBracketToken, context);
	}

	/// <summary>
	/// True when the last argument of an element access is a block lambda that ends its line, which puts the
	/// <c>]</c> on a line of its own at the enclosing statement's indent, as a tuple's <c>)</c> (issue #351).
	/// </summary>
	private static bool BracketAfterBlock(BracketedArgumentListSyntax node, PrintContext context) =>
		node.Arguments.Count > 0 && EndsBelowItsStart(node.Arguments[^1].Expression, context) && !TokenPrinter.HasLeadingContent(node.CloseBracketToken);

	public static void ConditionalAccessExpression(ConditionalAccessExpressionSyntax node, PrintContext context)
	{
		// A break the author put either side of the `?` stays, and the line after it keeps the offset
		// they gave it from the line the expression starts on, as dotnet format leaves it. Printed
		// joined, `items?` / `.Where(…)` / `.Count()` came out half joined (issue #233).
		var breakBefore = context.AuthorBroke(node.Expression.Span.End, node.OperatorToken.SpanStart);
		var breakAfter = context.AuthorBroke(node.OperatorToken.Span.End, node.WhenNotNull.SpanStart);
		var anchor = EnterPatternContinuation(breakBefore || breakAfter, context);

		Node.Print(node.Expression, context);
		if (anchor < 0)
		{
			TokenPrinter.Print(node.OperatorToken, context);
			Node.Print(node.WhenNotNull, context);
			return;
		}

		if (breakBefore)
			_ = ContinuationLine(node.OperatorToken, anchor, context);
		TokenPrinter.Print(node.OperatorToken, context);

		// The access is printed from the offset of the line it starts on, whichever break put it there.
		var offset = breakAfter ? ContinuationLine(node.WhenNotNull.GetFirstToken(), anchor, context) : context.SourceIndent(node.OperatorToken.SpanStart);

		using (context.Arena.AlignedIndent(anchor, offset))
			Node.Print(node.WhenNotNull, context);

		ExitPatternContinuation(anchor, context);
	}

	public static void SwitchExpression(SwitchExpressionSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		// A switch that is a lambda's body is the exception to the brace rule below: dotnet format leaves
		// a brace the author put on a line of its own at the offset they gave it, and lines the arms and
		// the closing brace up from it. Moved to the line's own indent, `.Any(x => x switch` / `{` was
		// pulled back a level (issue #238). The register reads how far the line the switch starts on moved.
		// A `switch` keyword the author put below its governing expression stays there, moved as far as the
		// line the switch starts on moved, as dotnet format leaves it. Joined, `s` / `switch` changed the
		// line's length (issue #254). Both read the same register.
		var keepsBraceOffset = KeepsAuthorBraceOffset(node, context);
		var switchBroken = context.AuthorBroke(node.GoverningExpression.Span.End, node.SwitchKeyword.SpanStart);
		var anchor = EnterPatternContinuation(keepsBraceOffset || switchBroken, context);

		Node.Print(node.GoverningExpression, context);
		if (switchBroken)
			_ = ContinuationLine(node.SwitchKeyword, anchor, context);
		else
			arena.Synthetic(SyntheticText.Space);
		TokenPrinter.Print(node.SwitchKeyword, context);

		// dotnet format files this brace under the initializers flag, and otherwise moves it either way
		// regardless of where the author put it.
		// Moved, the braces and the arms sit at the indent of the line holding the governing expression's
		// first token, as an initializer's sit at the line holding its `new`, however deep the scope
		// printing them. Inside a lambda body or an argument, `(s switch` was a level in from that line,
		// and dotnet format put it back (issue #229).
		var offset = 0;
		var ownerLine = -1;
		var ownerScope = default(DocScope);
		if (keepsBraceOffset)
			offset = ContinuationLine(node.OpenBraceToken, anchor, context);
		else
		{
			// A brace kept on a `switch` line of its own sits on that line, and dotnet format indents the
			// arms from it.
			var owner = switchBroken && !BraceOnOwnLine(BraceStyle.ObjectCollectionArrayInitializers, context)
				? node.SwitchKeyword
				: node.GoverningExpression.GetFirstToken();
			ownerLine = OwnerLineAnchor(owner, context);
			ownerScope = arena.AlignedIndent(ownerLine, 0);
			BeforeOpenBrace(BraceStyle.ObjectCollectionArrayInitializers, context);
		}

		TokenPrinter.Print(node.OpenBraceToken, context);

		var rewritesComma = RewritesTrailingComma(node.Arms, node.CloseBraceToken, context);

		// An arm measures its continuation lines from the arm, even in a case label's `when` clause,
		// where they would otherwise read the switch statement's register.
		var outerLabelAnchor = context.CaseLabelContinuation;
		context.CaseLabelContinuation = -1;

		// The arms and the closing brace indent from the line the opening brace sits on, so when
		// csharp_indent_braces moved that brace in, everything after it moves in with it.
		using (keepsBraceOffset ? arena.AlignedIndent(anchor, offset) : default)
		using (arena.IndentIf(IndentsOpenBrace(BraceStyle.ObjectCollectionArrayInitializers, context)))
		{
			using (arena.Indent())
			{
				for (var i = 0; i < node.Arms.Count; i++)
				{
					// Arms always break, so the first is the only one with no blank line to keep.
					if (i == 0)
						arena.HardLine();
					else
						BreakBetweenMembers(node.Arms[i - 1].Span.End, node.Arms[i], context);
					Node.Print(node.Arms[i], context);

					if (rewritesComma && i == node.Arms.Count - 1)
						continue;

					if (i < node.Arms.SeparatorCount)
						TokenPrinter.Print(node.Arms.GetSeparator(i), context);
				}

				// A switch expression is always laid out broken, so the flat branch never applies.
				if (rewritesComma)
					PrintTrailingComma(context);
			}

			using (arena.IndentIf(context.Options.IndentBraces))
				arena.HardLine();

			TokenPrinter.Print(node.CloseBraceToken, context);
		}

		ownerScope.Dispose();
		if (ownerLine >= 0)
			context.ExitContinuation();
		context.CaseLabelContinuation = outerLabelAnchor;
		ExitPatternContinuation(anchor, context);
	}

	/// <summary>
	/// True when the author put a switch expression's <c>{</c> on a line of its own and the switch is a
	/// lambda's expression body, or the receiver of the member access, call or <c>!</c> that is.
	/// </summary>
	/// <remarks>
	/// That is where dotnet format leaves the brace. A switch anywhere else in the body, an operand or an
	/// argument, has its brace moved to its line's indent, as everywhere else. Only with the brace on a
	/// line of its own under the default brace settings: a brace the author left on the `switch` line is
	/// still placed by <see cref="BeforeOpenBrace"/>.
	/// </remarks>
	private static bool KeepsAuthorBraceOffset(SwitchExpressionSyntax node, PrintContext context)
	{
		if (
			!context.Options.NewLineBeforeOpenBrace.HasFlag(BraceStyle.ObjectCollectionArrayInitializers) || context.Options.IndentBraces ||
			!context.AuthorBroke(node.SwitchKeyword.Span.End, node.OpenBraceToken.SpanStart)
		)
			return false;

		ExpressionSyntax current = node;
		while (true)
		{
			switch (current.Parent)
			{
				case MemberAccessExpressionSyntax access when access.Expression == current:
					current = access;
					continue;
				case InvocationExpressionSyntax invocation when invocation.Expression == current:
					current = invocation;
					continue;
				case PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression):
					current = postfix;
					continue;
				case LambdaExpressionSyntax lambda:
					return lambda.ExpressionBody == current;
				default:
					return false;
			}
		}
	}

	public static void SwitchExpressionArm(SwitchExpressionArmSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		Node.Print(node.Pattern, context);

		if (node.WhenClause is not null)
		{
			arena.Synthetic(SyntheticText.Space);
			TokenPrinter.Print(node.WhenClause.WhenKeyword, context);
			arena.Synthetic(SyntheticText.Space);
			Node.Print(node.WhenClause.Condition, context);
		}

		// An arrow the author put below the pattern stays below it, one level in, as dotnet format leaves
		// it. Joined, `_ when a > 3` / `=> 2` lost a break the author chose. The body then lays out from
		// the arrow's line.
		var arrowBroken = context.AuthorBroke(node.WhenClause?.Condition.Span.End ?? node.Pattern.Span.End, node.EqualsGreaterThanToken.SpanStart);

		using (arena.IndentIf(arrowBroken))
		{
			if (arrowBroken)
				arena.HardLine(DocFlags.Reindent);
			else
				arena.Synthetic(SyntheticText.Space);

			// A body the author put below the arrow stays below it, as a lambda's does, and as far in from
			// the arrow's line as they put it. The group in SwitchExpressionArmBody never breaks with no
			// width, so it joined `0 =>` / `[1]`; breaking to one level in pulled a deeper body back, as it
			// did an expression body's (issue #139). A trailing `// note` after the arrow ends its line at
			// the body's level rather than leaving the body stranded one column in from the arm.
			if (context.AuthorBroke(node.EqualsGreaterThanToken.Span.End, node.Expression.SpanStart))
				ValueBelowOperator(node.EqualsGreaterThanToken, node.Expression, context);
			else
			{
				TokenPrinter.Print(node.EqualsGreaterThanToken, context);
				SwitchExpressionArmBody(node, context);
			}
		}
	}

	/// <summary>The part of a switch expression arm after its <c>=&gt;</c>, where the author did not break there.</summary>
	private static void SwitchExpressionArmBody(SwitchExpressionArmSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		// A nested switch expression hugs the arrow, as it does an expression body's. It always breaks,
		// so the group below would always push it onto a line of its own, which dotnet format never does.
		// A break the author put there is still theirs; SwitchExpressionArm keeps that one.
		if (node.Expression is SwitchExpressionSyntax)
		{
			arena.Synthetic(SyntheticText.Space);
			Node.Print(node.Expression, context);
			return;
		}

		// Same as a lambda's body: one the author started on the arrow's line stays there.
		if (context.AuthorJoined(node.EqualsGreaterThanToken.Span.End, node.Expression.SpanStart))
		{
			BodyOnArrowLine(node.Expression, context);
			return;
		}

		using (arena.Group())
		using (arena.Indent())
		{
			arena.Line();
			Node.Print(node.Expression, context);
		}
	}

	public static void GenericName(GenericNameSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.Identifier, context);
		Node.Print(node.TypeArgumentList, context);
	}

	/// <summary>A generic name's <c>&lt;T, U&gt;</c>.</summary>
	/// <remarks>A line the author broke stays broken, at the column they gave it (issue #232).</remarks>
	public static void TypeArgumentList(TypeArgumentListSyntax node, PrintContext context)
	{
		// `Dictionary<,>` names an open generic: its arguments are omitted, so there is nothing for the commas'
		// spacing options to separate, and dotnet format leaves them together whatever those options say
		// (issue #218).
		var omitted = node.Arguments.Count > 0 && node.Arguments[0] is OmittedTypeArgumentSyntax;
		var register = omitted ? -1 : ClaimLinesAsWritten(node, context);
		TokenPrinter.Print(node.LessThanToken, context);

		var previousEnd = node.LessThanToken.Span.End;
		for (var i = 0; i < node.Arguments.Count; i++)
		{
			var argument = node.Arguments[i];
			LineAsWritten(previousEnd, argument.GetFirstToken(), register, context);
			Node.Print(argument, context);
			previousEnd = argument.Span.End;
			if (i >= node.Arguments.SeparatorCount)
				continue;
			var separator = node.Arguments.GetSeparator(i);
			if (!omitted && !LineAsWritten(previousEnd, separator, register, context))
				Spacing.BeforeComma(context);
			TokenPrinter.Print(separator, context);
			previousEnd = separator.Span.End;
			if (!omitted && (register < 0 || !context.AuthorBroke(previousEnd, node.Arguments[i + 1].SpanStart)))
				Spacing.AfterComma(context);
		}

		LineAsWritten(previousEnd, node.GreaterThanToken, register, context);
		TokenPrinter.Print(node.GreaterThanToken, context);
		ReleaseLinesAsWritten(register, context);
	}

	public static void NullableType(NullableTypeSyntax node, PrintContext context)
	{
		Node.Print(node.ElementType, context);
		TokenPrinter.Print(node.QuestionToken, context);
	}

	public static void ArrayType(ArrayTypeSyntax node, PrintContext context)
	{
		Node.Print(node.ElementType, context);
		foreach (var rank in node.RankSpecifiers)
			ArrayRankSpecifier(rank, context);
	}

	public static void ArrayRankSpecifier(ArrayRankSpecifierSyntax node, PrintContext context)
	{
		Spacing.BeforeOpenBracket(context);
		TokenPrinter.Print(node.OpenBracketToken, context);

		// `int[]` and `int[,]` alike declare a rank without sizing it, so both count as empty
		// brackets: `int[ ]` and `int[ , ]`. Only `new int[2, 3]` holds expressions.
		var declaresRankOnly = node.Sizes.All(size => size.IsKind(SyntaxKind.OmittedArraySizeExpression));

		if (declaresRankOnly)
		{
			Spacing.InsideEmptyBrackets(context);
			for (var i = 0; i < node.Sizes.SeparatorCount; i++)
			{
				TokenPrinter.Print(node.Sizes.GetSeparator(i), context);
				Spacing.InsideEmptyBrackets(context);
			}

			TokenPrinter.Print(node.CloseBracketToken, context);
			return;
		}

		Spacing.InsideBrackets(context);
		for (var i = 0; i < node.Sizes.Count; i++)
		{
			Node.Print(node.Sizes[i], context);
			if (i >= node.Sizes.SeparatorCount)
				continue;
			Spacing.BeforeComma(context);
			TokenPrinter.Print(node.Sizes.GetSeparator(i), context);
			Spacing.AfterComma(context);
		}

		Spacing.InsideBrackets(context);
		TokenPrinter.Print(node.CloseBracketToken, context);
	}

	/// <summary>A type declaration's <c>: Base, IFace</c>.</summary>
	/// <remarks>
	/// A break the author put after the colon, or before or after a comma, stays, at the column they gave
	/// the line (issue #231).
	/// </remarks>
	public static void BaseList(BaseListSyntax node, PrintContext context)
	{
		var arena = context.Arena;
		var register = ClaimLinesAsWritten(node, context);

		// The space before the colon is emitted by the caller, which knows what preceded it.
		TokenPrinter.Print(node.ColonToken, context);
		if (node.Types.Count == 0 || !LineAsWritten(node.ColonToken.Span.End, node.Types[0].GetFirstToken(), register, context))
			Spacing.AfterInheritanceColon(context);

		for (var i = 0; i < node.Types.Count; i++)
		{
			Node.Print(node.Types[i], context);
			if (i >= node.Types.SeparatorCount)
				continue;
			var separator = node.Types.GetSeparator(i);
			LineAsWritten(node.Types[i].Span.End, separator, register, context);
			TokenPrinter.Print(separator, context);

			if (LineAsWritten(separator.Span.End, node.Types[i + 1].GetFirstToken(), register, context))
				continue;

			// A trailing `// comment` ends the line, and the next type continues the declaration one
			// level in, where dotnet format leaves it. The comment's own break would have put it at
			// the declaration's column. The break merges into the comment's. Reached under deterministic
			// layout only: with no width the author's break above already placed the line.
			if (EndsWithLineComment(separator))
			{
				using (arena.Indent())
					arena.HardLine();
			}
			else
				arena.Synthetic(SyntheticText.Space);
		}

		ReleaseLinesAsWritten(register, context);
	}

	public static void TypeParameterConstraintClause(TypeParameterConstraintClauseSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		// Constraints the author put on lines of their own stay there, at the column they gave them, as a
		// base list's types do.
		var register = ClaimLinesAsWritten(node, context);
		TokenPrinter.Print(node.WhereKeyword, context);
		arena.Synthetic(SyntheticText.Space);
		Tokens(node.Name, context);
		arena.Synthetic(SyntheticText.Space);
		TokenPrinter.Print(node.ColonToken, context);
		if (node.Constraints.Count == 0 || !LineAsWritten(node.ColonToken.Span.End, node.Constraints[0].GetFirstToken(), register, context))
			arena.Synthetic(SyntheticText.Space);

		for (var i = 0; i < node.Constraints.Count; i++)
		{
			Node.Print(node.Constraints[i], context);
			if (i >= node.Constraints.SeparatorCount)
				continue;
			var separator = node.Constraints.GetSeparator(i);
			LineAsWritten(node.Constraints[i].Span.End, separator, register, context);
			TokenPrinter.Print(separator, context);
			if (!LineAsWritten(separator.Span.End, node.Constraints[i + 1].GetFirstToken(), register, context))
				arena.Synthetic(SyntheticText.Space);
		}

		ReleaseLinesAsWritten(register, context);
	}

	/// <summary>An interpolated or raw string literal: its interior is content, not layout.</summary>
	public static void VerbatimExpression(SyntaxNode node, PrintContext context) => VerbatimContent(node, context);
}
