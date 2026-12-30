using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Nullean.Curb.Documents;
using Nullean.Curb.Options;

namespace Nullean.Curb.Printing.CSharp;

/// <summary>Printers for statements.</summary>
internal static partial class Printers
{
	/// <summary>
	/// Emits the body of a control-flow construct.
	/// </summary>
	/// <remarks>
	/// A braced body opens on its own line (Allman, the Roslyn default, until
	/// <c>csharp_new_line_before_open_brace</c> governs it). A single unbraced statement is indented
	/// onto the next line instead.
	/// </remarks>
	/// <param name="statement">The body, or null for a header with none.</param>
	/// <param name="headerEnd">
	/// End of the token the body follows — usually the closing parenthesis. Needed to tell a body
	/// the author left on the header's line from one they put on its own, which is the whole of
	/// <c>csharp_preserve_single_line_statements</c>.
	/// </param>
	/// <param name="context">Per-file printing state.</param>
	private static void EmbeddedStatement(StatementSyntax? statement, int headerEnd, PrintContext context)
	{
		if (statement is null)
			return;

		var arena = context.Arena;

		// Braces first, because adding them expands the body onto its own lines whatever the
		// preservation options say — see FormatOptions.PreferBraces for why matching Roslyn here is
		// the whole point rather than a preference.
		if (WantsBraces(statement, context))
		{
			PrintSynthesisedBlock(statement, context);
			return;
		}

		if (context.BracesFollowLayout && statement is not BlockSyntax)
			WatchBody(statement, context);

		// A statement that shared its header's line keeps sharing it, braces and all. This beats
		// csharp_preserve_single_line_blocks: `if (a) { return; }` stays whole even with that off.
		if (context.Options.PreserveSingleLineStatements && context.AuthorJoined(headerEnd, statement.Span.End))
		{
			SpaceBeforeBody(statement, context);
			using (arena.ForceFlat())
				Node.Print(statement, context);
			return;
		}

		if (statement is BlockSyntax)
		{
			PrintStatementBody(statement, BraceStyle.ControlBlocks, context);
			return;
		}

		// One that starts on the header's line and continues below it stays there too, as dotnet format
		// leaves `if (a) Register(` then `value);`; it was moved onto a line of its own with its
		// continuation lines after it (issue #145). Not forced flat: its own breaks are laid out as they
		// would be from a line of its own, which is the line it shares.
		if (context.Options.PreserveSingleLineStatements && context.AuthorJoined(headerEnd, statement.SpanStart))
		{
			SpaceBeforeBody(statement, context);
			Node.Print(statement, context);
			return;
		}

		using (arena.Indent())
		{
			arena.HardLine();
			Node.Print(statement, context);
		}
	}

	/// <summary>The space between a header and a body that stays on the header's line.</summary>
	/// <remarks>
	/// One space, except after <c>for (;;)</c>, which Roslyn spaces by its empty-header rule; see
	/// <see cref="Spacing.AfterEmptyForHeader"/>.
	/// </remarks>
	private static void SpaceBeforeBody(SyntaxNode body, PrintContext context)
	{
		if (body.Parent is ForStatementSyntax header && header.Statement == body && IsEmptyForHeader(header))
			Spacing.AfterEmptyForHeader(body is EmptyStatementSyntax, context);
		else
			context.Arena.Synthetic(SyntheticText.Space);
	}

	/// <summary>
	/// True when a block below <c>for (;;)</c> stays below it although the brace option would join it.
	/// </summary>
	/// <remarks>
	/// Roslyn's empty-header rule for <c>for (;;)</c> also owns the gap after its <c>)</c>, and it only
	/// adjusts spaces, so the brace option never gets to remove a line break there: with
	/// <c>csharp_new_line_before_open_brace = none</c>, dotnet format leaves <c>{</c> on the line below
	/// <c>for (; ; )</c> as well as on its line, while it joins the one below <c>while (a)</c> or
	/// <c>for (; a;)</c>. Joining it was not a fixed point (issue #153). A brace the option already puts on
	/// its own line never asks; braces Curb adds are left to the option.
	/// </remarks>
	private static bool KeepsBraceBelowEmptyForHeader(SyntaxNode? body, PrintContext context) =>
		body is BlockSyntax { Parent: ForStatementSyntax header } block && header.Statement == block && IsEmptyForHeader(header) && context.AuthorBroke(
			header.CloseParenToken.Span.End,
			block.OpenBraceToken.SpanStart
		);

	/// <summary>
	/// Whether this body should be given braces it was not written with.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Never for a body that already has them, and never for the <c>if</c> of an <c>else if</c> —
	/// Roslyn braces the chain's bodies, not the chain.
	///
	/// <c>when_multiline</c> asks whether the <em>body</em> spans lines, not whether it sits on the
	/// header's line, and braces it too when the header spans lines or a sibling clause of the same
	/// <c>if</c> chain asks for braces or has them (issue #402). Those differ for the commonest shape in the language:
	///
	/// <code>
	/// if (x)
	///     return false;      // one-line body: no braces
	///
	/// if (x)
	///     return
	///         false;         // body spans lines: braces
	/// </code>
	///
	/// Curb asked the second question and so braced every body the author had put on its own line.
	/// Measured against `dotnet format style` with the option at warning severity, which is how the
	/// roslyn repository sets it — and where this was costing thousands of files of churn.
	///
	/// Without a width either is a fact about the source that cannot change under reflow.
	/// </para>
	/// <para>
	/// With a width, the printer decides where a body breaks, and a body it wraps is multi-line in the
	/// output whatever the source looked like. Reading only the source would let run 1 wrap a body and
	/// run 2 brace it. So those bodies are also braced when the previous layout of this file printed them
	/// across lines: see <see cref="PrintContext.BraceCandidates"/>. Without a width there is nothing to
	/// wrap, and under deterministic layout the source has no line breaks of its own to ask about, so the
	/// source facts are not consulted at all and the layout alone decides.
	/// </para>
	/// </remarks>
	private static bool WantsBraces(StatementSyntax statement, PrintContext context)
	{
		if (statement is BlockSyntax)
			return false;

		var requested = context.Options.PreferBraces switch
		{
			BraceRequirement.Always => true,
			BraceRequirement.WhenMultiline =>
				WhenMultilineWantsBraces(statement, context) || (context.ForcedBraces is { } forced && forced.Contains(BraceKey(statement))),
			BraceRequirement.AsWritten => false,
			_ => false,
		};
		return requested && (!context.HasDirectives || CanInsertBraces(statement));
	}

	/// <summary>
	/// The <c>when_multiline</c> answer: the body spans lines, or the header does, or another clause
	/// of the same <c>if</c> chain asks for braces or has them.
	/// </summary>
	/// <remarks>
	/// Those are the three cases IDE0011 reports. The sibling rule has to look at what the author
	/// wrote, braces included, or the file would not settle: the first run braces the clause that
	/// spans lines, and the second would then brace its siblings, which it had left alone before.
	/// Asking the whole chain from every clause gives both runs the same answer.
	/// </remarks>
	private static bool WhenMultilineWantsBraces(StatementSyntax statement, PrintContext context)
	{
		if (BodySpansLines(statement, context) || HeaderSpansLines(statement, context))
			return true;

		var root = ChainRoot(statement);
		if (root is null)
			return false;

		for (var current = root; ;)
		{
			if (
				current.Statement is BlockSyntax || BodySpansLines(current.Statement, context) || BrokenInSource(
					current.IfKeyword.SpanStart,
					current.CloseParenToken.Span.End,
					context
				)
			)
				return true;

			var next = current.Else?.Statement;
			if (next is null)
				return false;
			if (next is not IfStatementSyntax nested)
				return next is BlockSyntax || BodySpansLines(next, context);

			current = nested;
		}
	}

	private static bool BodySpansLines(StatementSyntax body, PrintContext context) => BrokenInSource(body.SpanStart, body.Span.End, context);

	/// <summary>
	/// Whether the source put a line break between two positions, where that is a fact the printer may read.
	/// </summary>
	/// <remarks>
	/// Without a width, deterministic layout has no author breaks to ask about and every span counts as multi-line,
	/// which braces everything. With one, the layout decides instead, so there is only what the author wrote under
	/// <c>csharp_keep_existing_linebreaks = true</c>, and none at all otherwise.
	/// </remarks>
	private static bool BrokenInSource(int start, int end, PrintContext context) =>
		context.BracesFollowLayout ? context.AuthorBroke(start, end) : !context.AuthorJoined(start, end);

	/// <summary>Names a body, or the whole <c>if</c> chain it belongs to, for <see cref="PrintContext.ForcedBraces"/>.</summary>
	/// <remarks>The low bit tells a chain from a lone body that starts at the same position, such as the <c>if</c> under a <c>while</c>.</remarks>
	private static int BraceKey(StatementSyntax body) => ChainRoot(body) is { } root ? (root.SpanStart << 1) | 1 : body.SpanStart << 1;

	/// <summary>Asks the printer where the header and body of an unbraced statement land, to see whether they wrapped.</summary>
	private static void WatchBody(StatementSyntax body, PrintContext context)
	{
		var headerLast = body.GetFirstToken().GetPreviousToken();
		var headerFirst = body.Parent is ElseClauseSyntax || body.Parent is not { } owner ? -1 : owner.GetFirstToken().SpanStart;
		context.AddBraceCandidate(BraceKey(body), headerFirst, headerLast.SpanStart, body.GetFirstToken().SpanStart, body.GetLastToken().SpanStart);
	}

	/// <summary>True when the header a body hangs off, such as an <c>if</c> condition, spans lines.</summary>
	private static bool HeaderSpansLines(StatementSyntax body, PrintContext context)
	{
		var headerEnd = EmbeddedHeaderEnd(body);
		return headerEnd >= 0 && body.Parent is { } owner && BrokenInSource(owner.SpanStart, headerEnd, context);
	}

	/// <summary>The first <c>if</c> of the chain a body belongs to, or null when it is not in one.</summary>
	private static IfStatementSyntax? ChainRoot(StatementSyntax body)
	{
		var owner = body.Parent switch
		{
			IfStatementSyntax parent when parent.Statement == body => parent,
			ElseClauseSyntax { Parent: IfStatementSyntax parent } => parent,
			_ => null,
		};

		while (owner is { Parent: ElseClauseSyntax { Parent: IfStatementSyntax outer } })
			owner = outer;

		return owner;
	}

	private static bool CanInsertBraces(StatementSyntax statement)
	{
		if (statement.Parent is { ContainsDirectives: true } owner)
		{
			// The opener comes before the body's leading trivia. A conditional in the header
			// or body can change which construct owns the body or leave one brace inactive.
			var span = TextSpan.FromBounds(owner.SpanStart, statement.FullSpan.End);
			foreach (var trivia in owner.DescendantTrivia(span, static node => node.ContainsDirectives))
			{
				if (
					trivia.Kind() is SyntaxKind.IfDirectiveTrivia or SyntaxKind.ElifDirectiveTrivia or SyntaxKind.ElseDirectiveTrivia or SyntaxKind.EndIfDirectiveTrivia
				)
					return false;
			}
		}

		// A trailing inactive branch can supply an else for an unmatched if inside the body.
		// Putting a closing brace before the branch would cut off that if from its else.
		var last = statement.GetLastToken();
		for (var node = last.Parent; node is not null && node.Span.End == last.Span.End; node = node.Parent)
		{
			if (node is IfStatementSyntax { Else: null })
				return !last.GetNextToken(includeZeroWidth: true).LeadingTrivia.Any(SyntaxKind.DisabledTextTrivia);
			if (node == statement)
				break;
		}

		return true;
	}

	/// <summary>
	/// Emits a body inside braces the source did not have.
	/// </summary>
	/// <remarks>
	/// The declared token delta: one <c>{</c> and one <c>}</c> that appear in the output and not in
	/// the source. Both verifiers are told, and both hold the pair to being balanced, so a brace that
	/// appears without its partner is still damage.
	/// </remarks>
	private static void PrintSynthesisedBlock(StatementSyntax statement, PrintContext context)
	{
		var arena = context.Arena;

		BeforeOpenBrace(BraceStyle.ControlBlocks, context, statement);
		arena.Synthetic(CSharpSyntheticText.OpenBrace);

		using (arena.Indent(context.Options.IndentBlockContents ? 1 : 0))
		{
			arena.HardLine(DocFlags.Reindent);
			Node.Print(statement, context);
		}

		using (arena.IndentIf(context.Options.IndentBraces))
			arena.HardLine(DocFlags.Reindent);

		arena.Synthetic(CSharpSyntheticText.CloseBrace);
		context.BracesAdded = true;
	}

	/// <summary>
	/// True when a token is the last one inside a body that is about to be given braces.
	/// </summary>
	/// <remarks>
	/// Asked by the comment-alignment rule, which lines a standalone comment up with a trailing
	/// comment on the line above. A synthesised <c>}</c> lands between the two, so they are no longer
	/// on consecutive lines and the premise is gone. Asked of the source, never of the printed
	/// output: this is precisely the shape where the first run's braces changed the second run's
	/// answer and the file never settled.
	/// </remarks>
	internal static bool ClosesSynthesisedBlock(SyntaxToken token, PrintContext context)
	{
		if (context.Options.PreferBraces == BraceRequirement.AsWritten)
			return false;

		for (var node = token.Parent; node is not null; node = node.Parent)
		{
			if (node is not StatementSyntax statement)
				continue;

			var headerEnd = EmbeddedHeaderEnd(statement);
			if (headerEnd >= 0)
				return WantsBraces(statement, context);

			// A block of its own stops the walk: whatever braces it has are the source's.
			if (statement is BlockSyntax)
				return false;
		}

		return false;
	}

	/// <summary>
	/// True when <paramref name="token"/> starts a body that is about to be given braces and
	/// <paramref name="previous"/> ends the header it hangs off.
	/// </summary>
	/// <remarks>
	/// The mirror of <see cref="ClosesSynthesisedBlock"/>: a synthesised <c>{</c> lands between the header's
	/// trailing comment and a comment ahead of the body, so the two are no longer on consecutive lines.
	/// Aligning the second under the first put it at the column the first run left it, and the second run,
	/// which finds the braces written, moved it into the block.
	/// </remarks>
	internal static bool OpensSynthesisedBlock(SyntaxToken previous, SyntaxToken token, PrintContext context)
	{
		if (context.Options.PreferBraces == BraceRequirement.AsWritten)
			return false;

		for (var node = token.Parent; node is not null && node.SpanStart == token.SpanStart; node = node.Parent)
		{
			if (node is StatementSyntax statement && EmbeddedHeaderEnd(statement) == previous.Span.End)
				return WantsBraces(statement, context);
		}

		return false;
	}

	/// <summary>
	/// End of the header a statement hangs off, or -1 when it is not an embedded body.
	/// </summary>
	private static int EmbeddedHeaderEnd(StatementSyntax statement) => statement.Parent switch
	{
		IfStatementSyntax parent when parent.Statement == statement => parent.CloseParenToken.Span.End,
		ElseClauseSyntax parent when parent.Statement == statement => parent.ElseKeyword.Span.End,
		WhileStatementSyntax parent when parent.Statement == statement => parent.CloseParenToken.Span.End,
		DoStatementSyntax parent when parent.Statement == statement => parent.DoKeyword.Span.End,
		ForStatementSyntax parent when parent.Statement == statement => parent.CloseParenToken.Span.End,
		CommonForEachStatementSyntax parent when parent.Statement == statement => parent.CloseParenToken.Span.End,
		UsingStatementSyntax parent when parent.Statement == statement => parent.CloseParenToken.Span.End,
		LockStatementSyntax parent when parent.Statement == statement => parent.CloseParenToken.Span.End,
		FixedStatementSyntax parent when parent.Statement == statement => parent.CloseParenToken.Span.End,
		_ => -1,
	};

	/// <summary>Emits <c>keyword (expression)</c>, the shape every control-flow header shares.</summary>
	/// <remarks>
	/// A <c>foreach</c> header holds more than one node. It passes the first (the variable's type, or the
	/// deconstruction) as <paramref name="condition"/> and itself as <paramref name="forEach"/>, which prints
	/// the contents; they end at its collection.
	/// </remarks>
	private static void ConditionHeader(
		SyntaxToken keyword,
		SyntaxToken openParen,
		SyntaxNode? condition,
		SyntaxToken closeParen,
		PrintContext context,
		CommonForEachStatementSyntax? forEach = null
	)
	{
		var arena = context.Arena;

		// Where the author put a break just inside the parentheses, and nowhere else. A break
		// opportunity there is wrong: a condition holding the author's own breaks makes this group
		// broken, and every soft line in it goes with it, so a perfectly ordinary
		//
		//     if (a &&
		//         b)
		//
		// came out as `if (` / `a &&` / `b` / `)`. dotnet format keeps the condition on the keyword's
		// line and the `)` against its last operand.
		//
		// Safe to read from the source because it asks about exactly the two positions this printer
		// reproduces: if Curb does break after the `(`, the next run sees that break and keeps it.
		var breakAfterOpen = condition is not null && context.AuthorBroke(openParen.Span.End, condition.SpanStart);
		var last = forEach?.Expression ?? condition;
		var breakBeforeClose = last is not null && context.AuthorBroke(last.Span.End, closeParen.SpanStart);

		// A condition below its `(` and a `)` on a line of its own stay at the columns the author gave them,
		// moved as far as the keyword's line moved, as dotnet format leaves them (issues #340 and #324).
		var lines = -1;
		if (breakAfterOpen || breakBeforeClose)
		{
			lines = context.EnterContinuation();
			arena.LineShiftAnchor(lines);
		}

		TokenPrinter.Print(keyword, context);
		Spacing.AfterControlFlowKeyword(context);
		TokenPrinter.Print(openParen, context);

		// Under deterministic layout there is no author to hug, and the parentheses are the only
		// break the header has: without them a condition too wide for the line has nowhere to go.
		// So the break opportunity comes back exactly where the reason for removing it does not
		// apply.
		var hugsTheParens = context.Options.KeepExistingLinebreaks;

		// A condition that ends in braces left on its own line hangs them off the keyword's line: dotnet format
		// puts `o is Node {` members one level in from the `if`, and the `}` back under it, where the header's
		// indent would put them a level further (issue #395).
		var bracesHangOffKeyword = hugsTheParens && !breakAfterOpen && forEach is null && ConditionOpensItsOwnBraces(condition, context);

		using (arena.Group())
		{
			using (arena.IndentIf(!bracesHangOffKeyword))
			{
				// Below the `(`, the condition keeps the column the author gave it, and its own continuation
				// lines their offset from it. A level in, as before, where the keyword's line has no source
				// line to measure because Curb moved it.
				var offset = breakAfterOpen ? ContinuationLine(condition!.GetFirstToken(), lines, context) : 0;
				if (!breakAfterOpen && hugsTheParens)
					Spacing.InsideControlFlowParens(context);
				else if (!breakAfterOpen)
					Spacing.InsideControlFlowParensBreakable(context);

				// Told to a binary chain the condition might be, so it does not indent a second time
				// on top of this one — see PrintContext.IndentedCondition.
				context.IndentedCondition = forEach is null ? condition : null;
				using (breakAfterOpen ? arena.AlignedIndent(lines, offset) : default)
				{
					if (forEach is null)
						Node.Print(condition, context);
					else
						ForEachContents(forEach, context);
				}
			}

			if (breakBeforeClose)
				ContinuationLine(closeParen, lines, context);
			else if (hugsTheParens)
				Spacing.InsideControlFlowParens(context);
			else
				Spacing.InsideControlFlowParensBreakable(context);
		}

		if (lines >= 0)
			context.ExitContinuation();

		TokenPrinter.Print(closeParen, context);
	}

	public static void IfStatement(IfStatementSyntax node, PrintContext context)
	{
		ConditionHeader(node.IfKeyword, node.OpenParenToken, node.Condition, node.CloseParenToken, context);
		EmbeddedStatement(node.Statement, node.CloseParenToken.Span.End, context);

		if (node.Else is null)
			return;

		// A body that just gained braces ends in one, so `else` continues from a block whatever the
		// source looked like.
		var afterBlock = node.Statement is BlockSyntax || WantsBraces(node.Statement, context);

		if (ElseStaysOnLine(node, context))
			context.Arena.Synthetic(SyntheticText.Space);
		else
			BeforeContinuation(context.Options.NewLineBeforeElse, afterBlock, context);
		TokenPrinter.Print(node.Else.ElseKeyword, context);

		// `else if` stays on one line rather than nesting a whole new indent level.
		if (node.Else.Statement is IfStatementSyntax)
		{
			context.Arena.Synthetic(SyntheticText.Space);
			Node.Print(node.Else.Statement, context);
			return;
		}

		EmbeddedStatement(node.Else.Statement, node.Else.ElseKeyword.Span.End, context);
	}

	/// <summary>
	/// True for a condition that ends in a property pattern, an initializer or a block lambda whose opening brace
	/// stays on the line it follows under the current <c>csharp_new_line_before_open_brace</c>.
	/// </summary>
	private static bool ConditionOpensItsOwnBraces(SyntaxNode? condition, PrintContext context) =>
		condition is ExpressionSyntax expression && !BraceOnOwnLine(BraceStyle.ObjectCollectionArrayInitializers, context) &&
			!BraceOnOwnLine(BraceStyle.Lambdas, context) && !BraceOnOwnLine(BraceStyle.AnonymousMethods, context) &&
			(expression is IsPatternExpressionSyntax { Pattern: RecursivePatternSyntax { PropertyPatternClause: not null } } || EndsWithOwnBlock(expression));

	/// <summary>True when <c>else</c> stays on the line of the body before it (issue #152).</summary>
	/// <remarks>
	/// <para>
	/// <c>if (a) { } else { }</c> written on one line stays there under
	/// <c>csharp_preserve_single_line_statements</c>, the same as a whole <c>try</c>; both bodies already
	/// do, as embedded statements that share their header's line. It is a question about each <c>if</c>
	/// statement, not the chain: Roslyn keeps whole any statement that sits on one line, so in
	/// <c>if (a) { } else if (b)</c> then <c>{ }</c>, dotnet format moves the <c>else</c> down, and an
	/// <c>else if (b) { } else { }</c> on one line keeps its own <c>else</c> where it is.
	/// </para>
	/// <para>
	/// Not when Curb is adding braces to any body in the rest of the chain: those open it out over several
	/// lines, so there is no single line left to keep. The <c>if</c> of an <c>else if</c> is never braced.
	/// </para>
	/// </remarks>
	private static bool ElseStaysOnLine(IfStatementSyntax node, PrintContext context)
	{
		if (node.Else is null || !context.Options.PreserveSingleLineStatements || !context.AuthorJoined(node.SpanStart, node.Span.End))
			return false;

		for (var current = node; ;)
		{
			if (WantsBraces(current.Statement, context))
				return false;

			var next = current.Else?.Statement;
			if (next is not IfStatementSyntax nested)
				return next is null || !WantsBraces(next, context);

			current = nested;
		}
	}

	public static void WhileStatement(WhileStatementSyntax node, PrintContext context)
	{
		ConditionHeader(node.WhileKeyword, node.OpenParenToken, node.Condition, node.CloseParenToken, context);
		EmbeddedStatement(node.Statement, node.CloseParenToken.Span.End, context);
	}

	public static void DoStatement(DoStatementSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.DoKeyword, context);
		EmbeddedStatement(node.Statement, node.DoKeyword.Span.End, context);

		if (!WhileJoinsBody(node, context))
			context.Arena.HardLine();
		else if (!EndsWithBlockComment(node.Statement is BlockSyntax block ? block.CloseBraceToken : node.Statement.GetLastToken()))
			context.Arena.Synthetic(SyntheticText.Space);

		ConditionHeader(node.WhileKeyword, node.OpenParenToken, node.Condition, node.CloseParenToken, context);
		TokenPrinter.Print(node.SemicolonToken, context);
	}

	/// <summary>
	/// True when the <c>while</c> of a <c>do</c> stays on the line its body ends on (issue #132).
	/// </summary>
	/// <remarks>
	/// <para>
	/// After a <c>}</c>, Roslyn asks for no line break and keeps whatever the author wrote, so
	/// <c>} while (x);</c> and a <c>while</c> on its own line are both fixed points. There is no option
	/// for it. A line comment after the brace has already ended the line, which the source shows too.
	/// </para>
	/// <para>
	/// After an unbraced body's <c>;</c> it asks for a line break, which only the whole statement
	/// staying on one line under <c>csharp_preserve_single_line_statements</c> suppresses. Braces Curb
	/// is about to add get a line of their own, so the <c>while</c> follows them down.
	/// </para>
	/// <para>
	/// Deterministic layout has no author to ask and puts <c>while</c> on its own line, as it always did.
	/// </para>
	/// </remarks>
	private static bool WhileJoinsBody(DoStatementSyntax node, PrintContext context)
	{
		if (node.Statement is BlockSyntax block)
			return context.AuthorJoined(block.CloseBraceToken.Span.End, node.WhileKeyword.SpanStart);

		return !WantsBraces(node.Statement, context) && context.Options.PreserveSingleLineStatements && context.AuthorJoined(node.SpanStart, node.Span.End);
	}

	public static void ForStatement(ForStatementSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		// A line the author broke in the header, just inside the parentheses or next to a semicolon or a comma,
		// stays at the column they gave it, moved as far as the keyword's line moved, as dotnet format leaves it.
		// Curb joined it (issue #355). Under deterministic layout nothing is broken as written.
		var lines = -1;
		if (context.AuthorBroke(node.OpenParenToken.Span.End, node.CloseParenToken.SpanStart))
		{
			lines = context.EnterContinuation();
			arena.LineShiftAnchor(lines);
		}

		TokenPrinter.Print(node.ForKeyword, context);
		Spacing.AfterControlFlowKeyword(context);
		TokenPrinter.Print(node.OpenParenToken, context);

		// The broken lines sit inside a level of indent, which an aligned line ignores. It is where they go when
		// Curb moved the keyword's line, which leaves the register no source line to measure.
		using (lines >= 0 ? arena.Indent() : default)
		{
			if (IsEmptyForHeader(node))
				PrintEmptyForHeader(node, lines, context);
			else
				PrintForHeader(node, lines, context);
		}

		var beforeClose = lines >= 0 ? ForHeaderLine(node.CloseParenToken.GetPreviousToken().Span.End, node.CloseParenToken, lines, context) : int.MinValue;
		// `for (;;)` spaces its `)` by the semicolon option, as PrintEmptyForHeader says.
		if (beforeClose == int.MinValue && IsEmptyForHeader(node))
			Spacing.AfterForSemicolon(context);
		else if (beforeClose == int.MinValue)
			Spacing.InsideControlFlowParens(context);

		if (lines >= 0)
			context.ExitContinuation();

		TokenPrinter.Print(node.CloseParenToken, context);
		EmbeddedStatement(node.Statement, node.CloseParenToken.Span.End, context);
	}

	/// <summary>True for <c>for (;;)</c>, which Roslyn spaces by a rule of its own.</summary>
	private static bool IsEmptyForHeader(ForStatementSyntax node) =>
		node is { Declaration: null, Initializers.Count: 0, Condition: null, Incrementors.Count: 0 };

	/// <summary>
	/// Breaks before <paramref name="next"/> where the author broke the line ahead of it in a <c>for</c> header, and
	/// returns the offset of that line, or <see cref="int.MinValue"/> where it did not. A blank line the author left
	/// there stays, as dotnet format keeps it.
	/// </summary>
	private static int ForHeaderLine(int previousEnd, SyntaxToken next, int lines, PrintContext context)
	{
		if (lines < 0 || !context.AuthorBroke(previousEnd, next.SpanStart))
			return int.MinValue;

		BreakBeforeFirstToken(previousEnd, next, context);
		return ContinuationLine(next, lines, context);
	}

	/// <summary>
	/// Emits the inside of <c>for (;;)</c>, up to the space before its <c>)</c>: <c>for (; ; )</c> by default.
	/// </summary>
	/// <remarks>
	/// The parenthesis option plays no part: Roslyn's empty-header rule comes before it and reads only
	/// the two semicolon options, so <c>(</c> takes the before-semicolon space and <c>)</c> the
	/// after-semicolon one.
	/// </remarks>
	private static void PrintEmptyForHeader(ForStatementSyntax node, int lines, PrintContext context)
	{
		if (ForHeaderLine(node.OpenParenToken.Span.End, node.FirstSemicolonToken, lines, context) == int.MinValue)
			Spacing.BeforeForSemicolon(context);
		TokenPrinter.Print(node.FirstSemicolonToken, context);
		Spacing.BetweenEmptyForSemicolons(context);
		TokenPrinter.Print(node.SecondSemicolonToken, context);
	}

	/// <summary>Emits the inside of a <c>for</c> header with at least one clause, up to the space before its <c>)</c>.</summary>
	/// <remarks>
	/// A space before a semicolon belongs to the clause in front of it, and an empty clause has none:
	/// <c>(</c> or the previous semicolon meets it directly. After a semicolon the space is written
	/// even when the next clause is empty, except before <c>)</c>, which only the parenthesis option
	/// spaces. That is how dotnet format writes <c>for (; a;)</c> and <c>for (var i = 0; ;)</c>.
	/// Each clause below a line the author broke keeps its own continuation lines at their offset from
	/// that line, the last one broken.
	/// </remarks>
	private static void PrintForHeader(ForStatementSyntax node, int lines, PrintContext context)
	{
		var arena = context.Arena;
		var offset = int.MinValue;

		var first = lines >= 0 ? ForHeaderLine(node.OpenParenToken.Span.End, node.OpenParenToken.GetNextToken(), lines, context) : int.MinValue;
		if (first == int.MinValue)
			Spacing.InsideControlFlowParens(context);
		else
			offset = first;

		// The separators are printed here, as the incrementors' are below: an initializer list is a bare
		// separated list with no node of its own to print them, so `for (i = 0, j = 10; …)` lost its
		// comma and verification refused the file (issue #150). A declaration's declarators print theirs.
		if (node.Declaration is not null)
		{
			using (offset != int.MinValue ? arena.AlignedIndent(lines, offset) : default)
				Node.Print(node.Declaration, context);
		}
		PrintForClauseList(node.Initializers, lines, ref offset, context);

		if (node.Declaration is not null || node.Initializers.Count > 0)
		{
			var initializersEnd = node.Initializers.Count > 0 ? node.Initializers[^1].Span.End : node.Declaration!.Span.End;
			ForHeaderSemicolon(initializersEnd, node.FirstSemicolonToken, lines, ref offset, context);
		}
		else
			TokenPrinter.Print(node.FirstSemicolonToken, context);

		var afterFirst = lines >= 0
			? ForHeaderLine(node.FirstSemicolonToken.Span.End, node.Condition?.GetFirstToken() ?? node.SecondSemicolonToken, lines, context)
			: int.MinValue;
		if (afterFirst == int.MinValue)
			Spacing.AfterForSemicolon(context);
		else
			offset = afterFirst;

		if (node.Condition is not null)
		{
			using (offset != int.MinValue ? arena.AlignedIndent(lines, offset) : default)
				Node.Print(node.Condition, context);
			ForHeaderSemicolon(node.Condition.Span.End, node.SecondSemicolonToken, lines, ref offset, context);
		}
		else
			TokenPrinter.Print(node.SecondSemicolonToken, context);

		if (node.Incrementors.Count > 0)
		{
			var afterSecond = lines >= 0
				? ForHeaderLine(node.SecondSemicolonToken.Span.End, node.Incrementors[0].GetFirstToken(), lines, context)
				: int.MinValue;
			if (afterSecond == int.MinValue)
				Spacing.AfterForSemicolon(context);
			else
				offset = afterSecond;
		}
		PrintForClauseList(node.Incrementors, lines, ref offset, context);
	}

	/// <summary>A semicolon of a <c>for</c> header that follows a clause, on a line of its own where the author put it there.</summary>
	private static void ForHeaderSemicolon(int previousEnd, SyntaxToken semicolon, int lines, ref int offset, PrintContext context)
	{
		var line = ForHeaderLine(previousEnd, semicolon, lines, context);
		if (line == int.MinValue)
			Spacing.BeforeForSemicolon(context);
		else
			offset = line;
		TokenPrinter.Print(semicolon, context);
	}

	/// <summary>A <c>for</c> header's initializers or incrementors, with the lines the author broke next to their commas.</summary>
	private static void PrintForClauseList(SeparatedSyntaxList<ExpressionSyntax> list, int lines, ref int offset, PrintContext context)
	{
		var arena = context.Arena;
		for (var i = 0; i < list.Count; i++)
		{
			using (offset != int.MinValue ? arena.AlignedIndent(lines, offset) : default)
				Node.Print(list[i], context);
			if (i >= list.SeparatorCount)
				continue;

			var separator = list.GetSeparator(i);
			var before = ForHeaderLine(list[i].Span.End, separator, lines, context);
			if (before != int.MinValue)
				offset = before;
			TokenPrinter.Print(separator, context);

			var after = lines >= 0 ? ForHeaderLine(separator.Span.End, list[i + 1].GetFirstToken(), lines, context) : int.MinValue;
			if (after == int.MinValue)
				arena.Synthetic(SyntheticText.Space);
			else
				offset = after;
		}
	}

	public static void ForEachStatement(ForEachStatementSyntax node, PrintContext context) => CommonForEachStatement(node, node.Type, context);

	public static void ForEachVariableStatement(ForEachVariableStatementSyntax node, PrintContext context) =>
		CommonForEachStatement(node, node.Variable, context);

	/// <summary>
	/// <c>foreach</c> and <c>await foreach</c>, over a variable or a deconstruction. <paramref name="first"/> is
	/// the node the parentheses open on: the variable's type, or the deconstruction.
	/// </summary>
	private static void CommonForEachStatement(CommonForEachStatementSyntax node, SyntaxNode first, PrintContext context)
	{
		var arena = context.Arena;

		TokenPrinter.PrintIfPresent(node.AwaitKeyword, context);
		if (node.AwaitKeyword.RawKind != 0)
			arena.Synthetic(SyntheticText.Space);

		// A break the author put just inside the parentheses stays, as an `if` condition's does (issue #346).
		if (BrokeInsideParens(node.OpenParenToken, first, node.Expression, node.CloseParenToken, context))
		{
			ConditionHeader(node.ForEachKeyword, node.OpenParenToken, first, node.CloseParenToken, context, node);
		}
		else
		{
			TokenPrinter.Print(node.ForEachKeyword, context);
			Spacing.AfterControlFlowKeyword(context);
			TokenPrinter.Print(node.OpenParenToken, context);
			Spacing.InsideControlFlowParens(context);
			ForEachContents(node, context);
			Spacing.InsideControlFlowParens(context);
			TokenPrinter.Print(node.CloseParenToken, context);
		}

		EmbeddedStatement(node.Statement, node.CloseParenToken.Span.End, context);
	}

	/// <summary>What a <c>foreach</c> holds between its parentheses: <c>var x in xs</c>.</summary>
	private static void ForEachContents(CommonForEachStatementSyntax node, PrintContext context)
	{
		var arena = context.Arena;
		if (node is ForEachStatementSyntax single)
		{
			Node.Print(single.Type, context);
			arena.Synthetic(SyntheticText.Space);
			TokenPrinter.Print(single.Identifier, context);
		}
		else
		{
			Node.Print(((ForEachVariableStatementSyntax)node).Variable, context);
		}

		arena.Synthetic(SyntheticText.Space);
		TokenPrinter.Print(node.InKeyword, context);
		arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Expression, context);
	}

	/// <summary>
	/// True when the author broke the line just after <paramref name="openParen"/> or just before
	/// <paramref name="closeParen"/>, around contents running from <paramref name="first"/> to
	/// <paramref name="last"/>. False under deterministic layout.
	/// </summary>
	private static bool BrokeInsideParens(SyntaxToken openParen, SyntaxNode first, SyntaxNode last, SyntaxToken closeParen, PrintContext context) =>
		context.AuthorBroke(openParen.Span.End, first.SpanStart) || context.AuthorBroke(last.Span.End, closeParen.SpanStart);

	public static void TryStatement(TryStatementSyntax node, PrintContext context)
	{
		// `try { Call(); } catch { }` written on one line stays on one line. A try whose blocks the
		// author broke does not, even where a brace and the following `catch` share a line — what
		// the option preserves is a single-line statement, not a single-line join.
		if (context.Options.PreserveSingleLineStatements && context.AuthorJoined(node.SpanStart, node.Span.End))
		{
			using (context.Arena.ForceFlat())
				PrintTryStatement(node, context);
			return;
		}

		PrintTryStatement(node, context);
	}

	private static void PrintTryStatement(TryStatementSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		TokenPrinter.Print(node.TryKeyword, context);
		PrintClauseBody(node.Block, node.TryKeyword.Span.End, context);

		foreach (var catchClause in node.Catches)
		{
			// Whatever precedes a catch is a block, so there is always a brace to join.
			BeforeContinuation(context.Options.NewLineBeforeCatch, followsABrace: true, context);
			TokenPrinter.Print(catchClause.CatchKeyword, context);

			if (catchClause.Declaration is not null)
			{
				Spacing.AfterControlFlowKeyword(context);
				TokenPrinter.Print(catchClause.Declaration.OpenParenToken, context);
				Spacing.InsideControlFlowParens(context);
				Node.Print(catchClause.Declaration.Type, context);
				if (catchClause.Declaration.Identifier.RawKind != 0)
				{
					arena.Synthetic(SyntheticText.Space);
					TokenPrinter.Print(catchClause.Declaration.Identifier, context);
				}

				Spacing.InsideControlFlowParens(context);
				TokenPrinter.Print(catchClause.Declaration.CloseParenToken, context);
			}

			if (catchClause.Filter is { } filter)
			{
				arena.Synthetic(SyntheticText.Space);

				// A break the author put just inside the parentheses stays, as an `if` condition's does
				// (issue #410). Only then, so a filter written on one line prints exactly as before.
				if (
					context.AuthorBroke(filter.OpenParenToken.Span.End, filter.FilterExpression.SpanStart) || context.AuthorBroke(
						filter.FilterExpression.Span.End,
						filter.CloseParenToken.SpanStart
					)
				)
					ConditionHeader(filter.WhenKeyword, filter.OpenParenToken, filter.FilterExpression, filter.CloseParenToken, context);
				else
				{
					TokenPrinter.Print(filter.WhenKeyword, context);
					Spacing.AfterControlFlowKeyword(context);
					TokenPrinter.Print(filter.OpenParenToken, context);
					Spacing.InsideControlFlowParens(context);
					Node.Print(filter.FilterExpression, context);
					Spacing.InsideControlFlowParens(context);
					TokenPrinter.Print(filter.CloseParenToken, context);
				}
			}

			var headerEnd = catchClause.Filter?.CloseParenToken.Span.End ?? catchClause.Declaration?.CloseParenToken.Span.End ?? catchClause
				.CatchKeyword
				.Span
				.End;
			PrintClauseBody(catchClause.Block, headerEnd, context);
		}

		if (node.Finally is null)
			return;

		BeforeContinuation(context.Options.NewLineBeforeFinally, followsABrace: true, context);
		TokenPrinter.Print(node.Finally.FinallyKeyword, context);
		PrintClauseBody(node.Finally.Block, node.Finally.FinallyKeyword.Span.End, context);
	}

	/// <summary>The block of a <c>try</c>, <c>catch</c> or <c>finally</c>.</summary>
	/// <remarks>
	/// A block written whole on its keyword's line stays there, as an embedded statement's does:
	/// <c>try { Run(); }</c> above a <c>catch (E) { Log(); }</c> on the next line is left alone by dotnet
	/// format, and Curb moved each brace below its keyword, leaving <c>{ Run(); }</c> on a line of its own
	/// (issue #235). With <c>csharp_preserve_single_line_statements = false</c> only the <c>try</c> block moves
	/// down: dotnet format leaves a <c>catch</c> or <c>finally</c> block on its keyword's line whatever either
	/// preserve option says, which is <see cref="HeaderJoinSurvives"/>'s rule. An empty block written whole on
	/// its keyword's line keeps the <c>{ }</c> rule <see cref="PrintStatementBody"/> gives it, and so does every
	/// empty block at a width. With no width, one the author broke is laid out like any other body, as dotnet
	/// format leaves it: <c>catch</c> then <c>{</c> then <c>}</c> came back as <c>catch { }</c> (issue #364).
	/// </remarks>
	private static void PrintClauseBody(BlockSyntax block, int headerEnd, PrintContext context)
	{
		if (HeaderJoinSurvives(block, context) && !IsEmptyBraces(block) && context.AuthorJoined(headerEnd, block.Span.End))
		{
			context.Arena.Synthetic(SyntheticText.Space);
			using (context.Arena.ForceFlat())
				Node.Print(block, context);
			return;
		}

		PrintStatementBody(block, BraceStyle.ControlBlocks, context, alwaysJoinsEmpty: !context.AuthorBroke(headerEnd, block.Span.End));
	}

	public static void UsingStatement(UsingStatementSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		TokenPrinter.PrintIfPresent(node.AwaitKeyword, context);
		if (node.AwaitKeyword.RawKind != 0)
			arena.Synthetic(SyntheticText.Space);

		// A break the author put just inside the parentheses stays, as an `if` condition's does (issue #346).
		SyntaxNode? resource = node.Declaration is null ? node.Expression : node.Declaration;
		if (resource is not null && BrokeInsideParens(node.OpenParenToken, resource, resource, node.CloseParenToken, context))
		{
			ConditionHeader(node.UsingKeyword, node.OpenParenToken, resource, node.CloseParenToken, context);
		}
		else
		{
			TokenPrinter.Print(node.UsingKeyword, context);
			Spacing.AfterControlFlowKeyword(context);
			TokenPrinter.Print(node.OpenParenToken, context);
			Spacing.InsideControlFlowParens(context);
			Node.Print(node.Declaration, context);
			Node.Print(node.Expression, context);
			Spacing.InsideControlFlowParens(context);
			TokenPrinter.Print(node.CloseParenToken, context);
		}

		// Chained `using (a) using (b) { }` is a sequence, not a nesting: every using in the chain guards the
		// same block, and none of them is the body of the one before it. So each takes its own line at the
		// same indent unless somebody has asked, in as many words, for the author's line to be kept.
		//
		// That asking is csharp_preserve_single_line_statements written out and set to true, which is why this
		// reads the raw option rather than the resolved one. Previously the chain joined unconditionally, so
		// an explicit false was ignored (issue #89). Resolving the option would fix that much and still leave
		// the larger half wrong: it defaults to true, so a repository with no .editorconfig — or one that
		// never mentions this key — would go on having its usings pulled onto one line, which is a rewrite
		// nobody asked for and not the shape IDE0055 expects. An absent key therefore splits, an explicit
		// false splits, and only an explicit true hands the decision back to the author's own line breaks.
		if (node.Statement is UsingStatementSyntax chained)
		{
			if (context.Options.PreserveSingleLineStatementsOption == true && context.AuthorJoined(node.CloseParenToken.Span.End, chained.SpanStart))
				arena.Synthetic(SyntheticText.Space);
			else
				arena.HardLine();

			Node.Print(node.Statement, context);
			return;
		}

		EmbeddedStatement(node.Statement, node.CloseParenToken.Span.End, context);
	}

	/// <summary>A <c>goto</c> target — <c>label:</c> followed by the statement it names.</summary>
	/// <remarks>
	/// The caller has already emitted the line the label sits on, at the ordinary statement indent,
	/// so moving the label left means re-emitting that indent from inside a shallower scope rather
	/// than adding a break of its own.
	/// </remarks>
	public static void LabeledStatement(LabeledStatementSyntax node, PrintContext context)
	{
		var arena = context.Arena;
		var placement = context.Options.IndentLabels;

		// The comments above a label one less than the current indent stay where the statements
		// are, as dotnet format leaves them; they went out with the label. A flush_left label takes
		// its comments to column zero with it.
		var commentsStayIn = LabelCommentsSitALevelIn(node.Identifier, context);
		if (commentsStayIn)
			TokenPrinter.PrintLeadingTrivia(node.Identifier, context);

		// flush_left is column zero rather than a level relative to anything, so it needs the scope
		// that ignores the enclosing indent instead of one that shifts it.
		using (placement == LabelIndent.FlushLeft ? arena.IndentToRoot() : arena.Indent(placement == LabelIndent.OneLessThanCurrent ? -1 : 0))
		{
			arena.HardLine(DocFlags.Reindent);
			if (commentsStayIn)
				TokenPrinter.PrintWithoutLeadingTrivia(node.Identifier, context);
			else
				TokenPrinter.Print(node.Identifier, context);
			TokenPrinter.Print(node.ColonToken, context);
		}

		arena.HardLine();
		Node.Print(node.Statement, context);
	}

	/// <summary>
	/// True when <paramref name="token"/> names a label printed one less than the current indent,
	/// whose comments sit a level in from it.
	/// </summary>
	internal static bool LabelCommentsSitALevelIn(SyntaxToken token, PrintContext context) =>
		context.Options.IndentLabels == LabelIndent.OneLessThanCurrent && token.Parent is LabeledStatementSyntax label && label.Identifier == token;

	public static void FixedStatement(FixedStatementSyntax node, PrintContext context)
	{
		// A break the author put just inside the parentheses stays, as an `if` condition's does (issue #346).
		if (BrokeInsideParens(node.OpenParenToken, node.Declaration, node.Declaration, node.CloseParenToken, context))
		{
			ConditionHeader(node.FixedKeyword, node.OpenParenToken, node.Declaration, node.CloseParenToken, context);
		}
		else
		{
			TokenPrinter.Print(node.FixedKeyword, context);
			Spacing.AfterControlFlowKeyword(context);
			TokenPrinter.Print(node.OpenParenToken, context);
			Spacing.InsideControlFlowParens(context);
			Node.Print(node.Declaration, context);
			Spacing.InsideControlFlowParens(context);
			TokenPrinter.Print(node.CloseParenToken, context);
		}

		EmbeddedStatement(node.Statement, node.CloseParenToken.Span.End, context);
	}

	/// <summary>A block that is a statement of its own rather than the body of one.</summary>
	/// <remarks>
	/// <c>{ }</c> or <c>{ a++; }</c> written on one line stays there under
	/// <c>csharp_preserve_single_line_blocks</c>, as dotnet format leaves it; Curb opened it out (issue
	/// #152), and in a switch section too (issue #325). A body never comes here: its owner decides, through
	/// <see cref="PrintStatementBody"/>. Asked of the braces rather than of the body, so
	/// <c>csharp_empty_block_style</c>, which lays out empty bodies, leaves an empty one as it is (issue #337).
	/// </remarks>
	public static void BareBlock(BlockSyntax node, PrintContext context)
	{
		using (context.Arena.ForceFlatIf(KeepsOneLine(node.OpenBraceToken, node.CloseBraceToken, context)))
			Block(node, context);
	}

	/// <summary><c>unsafe { … }</c>.</summary>
	/// <remarks>
	/// The block is an embedded statement as far as dotnet format is concerned: <c>unsafe { }</c> written on
	/// one line stays there under <c>csharp_preserve_single_line_statements</c>, and moves below the keyword
	/// without it (issue #152).
	/// </remarks>
	public static void UnsafeStatement(UnsafeStatementSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.UnsafeKeyword, context);
		EmbeddedStatement(node.Block, node.UnsafeKeyword.Span.End, context);
	}

	/// <summary><c>checked { … }</c> and <c>unchecked { … }</c>, laid out as <see cref="UnsafeStatement"/> is.</summary>
	/// <remarks>
	/// Printed verbatim until issue #151, which matched dotnet format by accident with the defaults and
	/// kept the block on the keyword's line with <c>csharp_preserve_single_line_statements = false</c>.
	/// </remarks>
	public static void CheckedStatement(CheckedStatementSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.Keyword, context);
		EmbeddedStatement(node.Block, node.Keyword.Span.End, context);
	}

	public static void LockStatement(LockStatementSyntax node, PrintContext context)
	{
		ConditionHeader(node.LockKeyword, node.OpenParenToken, node.Expression, node.CloseParenToken, context);
		EmbeddedStatement(node.Statement, node.CloseParenToken.Span.End, context);
	}

	/// <summary>A <c>switch</c> statement's keyword and its governing expression, kept on one line.</summary>
	private static void SwitchHeader(SwitchStatementSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.SwitchKeyword, context);
		Spacing.AfterControlFlowKeyword(context);

		if (node.OpenParenToken.RawKind != 0)
		{
			TokenPrinter.Print(node.OpenParenToken, context);
			Spacing.InsideControlFlowParens(context);
			Node.Print(node.Expression, context);
			Spacing.InsideControlFlowParens(context);
			TokenPrinter.Print(node.CloseParenToken, context);
		}
		else
		{
			Node.Print(node.Expression, context);
		}
	}

	public static void SwitchStatement(SwitchStatementSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		// A case label is not a statement, so dotnet format moves its continuation lines as far as the
		// line `switch` starts on moved, not as far as the label itself moved — see CaseLabelContinuation.
		var labelAnchor = HasBrokenPatternLabel(node, context) ? context.EnterContinuation() : -1;
		if (labelAnchor >= 0)
			arena.LineShiftAnchor(labelAnchor);

		// A break the author put just inside the parentheses stays, as an `if` condition's does: dotnet format
		// keeps both, and Curb joined them (issue #338). Only then, so a header written on one line, and every
		// header under deterministic layout, prints exactly as before.
		var parens = node.OpenParenToken.RawKind != 0;
		var brokeAfterOpen = parens && context.AuthorBroke(node.OpenParenToken.Span.End, node.Expression.SpanStart);
		var brokeBeforeClose = parens && context.AuthorBroke(node.Expression.Span.End, node.CloseParenToken.SpanStart);
		if (brokeAfterOpen || brokeBeforeClose)
			ConditionHeader(node.SwitchKeyword, node.OpenParenToken, node.Expression, node.CloseParenToken, context);
		else
			SwitchHeader(node, context);

		// A switch on one line necessarily has each statement on its label's line, which is
		// csharp_preserve_single_line_statements' business rather than the block option's — so
		// dotnet format expands it as soon as either is off, and so does Curb.
		var oneLine = context.Options.PreserveSingleLineStatements && KeepsOneLine(node.OpenBraceToken, node.CloseBraceToken, context);

		using (arena.ForceFlatIf(oneLine))
		{
			if (oneLine)
				arena.Synthetic(SyntheticText.Space);
			else
				BeforeOpenBrace(BraceStyle.ControlBlocks, context);

			PrintSwitchBody(node, labelAnchor, context);
		}

		if (labelAnchor >= 0)
			context.ExitContinuation();
	}

	/// <summary>Whether any of the switch's pattern labels spans lines the author broke.</summary>
	private static bool HasBrokenPatternLabel(SwitchStatementSyntax node, PrintContext context)
	{
		foreach (var section in node.Sections)
		{
			foreach (var label in section.Labels)
			{
				if (label is CasePatternSwitchLabelSyntax && SpansLines(label, context))
					return true;
			}
		}

		return false;
	}

	private static void PrintSwitchBody(SwitchStatementSyntax node, int labelAnchor, PrintContext context)
	{
		var arena = context.Arena;
		TokenPrinter.Print(node.OpenBraceToken, context);

		// The gap before a section's first label (csharp_blank_lines_before_case) and the gap after
		// its labels, before its first statement (csharp_blank_lines_after_case) are two independent
		// positions, not two rules over the same gap the way Block's before/after_block_statements
		// are — a section's content and its own label never overlap the way one statement's "after"
		// and the next one's "before" can, so there is no minimum to take the larger of here.
		//
		// csharp_blank_lines_around_block_case_section and _around_multiline_case_section are not
		// implemented — ReSharper's own two further refinements over before/after_case, applying only
		// when a section's own body is a `{ }` block or spans more than one statement respectively.
		// Both default to zero (measured directly against jb, same as before/after_case), so nothing
		// here is a default-behaviour gap; picked up only if a real need for the finer distinction
		// shows up, not spun up speculatively.
		var previousSectionEnd = node.OpenBraceToken.Span.End;
		var firstSection = true;
		foreach (var section in node.Sections)
		{
			using (arena.Indent(context.Options.IndentSwitchLabels ? 1 : 0))
			{
				var labelEnd = 0;
				var firstLabel = true;
				foreach (var label in section.Labels)
				{
					if (firstLabel && !firstSection)
					{
						arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
						context.BlankLines(context.CodeSeparation(previousSectionEnd, EffectiveStart(label), context.Options.BlankLinesBeforeCase));
					}
					else
						arena.HardLine();

					var outerLabelAnchor = context.CaseLabelContinuation;
					context.CaseLabelContinuation = labelAnchor;
					Node.Print(label, context);
					context.CaseLabelContinuation = outerLabelAnchor;
					labelEnd = label.Span.End;
					firstLabel = false;
				}

				// dotnet format decides once for the section, from its first statement: a section that opens
				// with a block answers to csharp_indent_case_contents_when_block, statements after the block
				// included, and any other to csharp_indent_case_contents, blocks included (issue #326).
				var indented = SectionIndented(section, context);
				var firstStatement = true;
				foreach (var statement in section.Statements)
				{
					// `case 1: break;` — a statement on its label's line stays there.
					if (context.Options.PreserveSingleLineStatements && context.AuthorJoined(labelEnd, statement.Span.End))
					{
						arena.Synthetic(SyntheticText.Space);
						using (arena.ForceFlat())
							Node.Print(statement, context);
						labelEnd = statement.Span.End;
						firstStatement = false;
						continue;
					}

					using (arena.Indent(indented ? 1 : 0))
					{
						arena.HardLine(DocFlags.OnlyIfNotAtLineStart);

						// The same separation a block gives its statements. Without it a switch
						// section dropped every blank line between its statements — and dropping one
						// between a trailing comment and the comment below it then let the
						// align-under-a-trailing-comment rule fire on the *next* run, which is how
						// most of roslyn's remaining unsettled files began. csharp_blank_lines_after_
						// case only reaches the first statement in the section — the label-to-content
						// gap, not statement-to-statement within it.
						var minimum = firstStatement ? context.Options.BlankLinesAfterCase : 0;
						context.BlankLines(context.CodeSeparation(labelEnd, EffectiveStart(statement), minimum));

						// csharp_indent_braces puts a section's block's `{` a level in, level with what the block
						// holds and its `}`, in dotnet format; a comment above the brace stays where it was.
						if (context.Options.IndentBraces && statement is BlockSyntax block)
						{
							CommentsAboveBlock(block.OpenBraceToken, context);
							using (arena.Indent())
								arena.HardLine(DocFlags.Reindent);
						}

						Node.Print(statement, context);
					}

					labelEnd = statement.Span.End;
					firstStatement = false;
				}

				previousSectionEnd = labelEnd;
				firstSection = false;
			}
		}

		// A comment above the closing brace goes where the last section's statements are, as dotnet format
		// puts it, and with no section where a label would be. Curb printed it with the brace, left of the
		// labels, and dotnet format moved it back in (issue #230). The blank line above it is kept, as a
		// block keeps its own.
		if (TokenPrinter.HasLeadingContent(node.CloseBraceToken))
		{
			using (arena.Indent(SwitchClosingCommentIndent(node, context)))
			{
				if (!NextStartsWithRegionBoundary(node.CloseBraceToken))
				{
					arena.HardLine(DocFlags.OnlyIfNotAtLineStart);
					if (context.BlankLinesBetween(previousSectionEnd, EffectiveTriviaStart(node.CloseBraceToken)) > 0)
						arena.HardLine();
				}

				TokenPrinter.PrintLeadingTrivia(node.CloseBraceToken, context, trailingBreak: false);
			}
		}

		using (arena.IndentIf(context.Options.IndentBraces))
			arena.HardLine(DocFlags.Reindent);

		TokenPrinter.PrintWithoutLeadingTrivia(node.CloseBraceToken, context);
	}

	/// <summary>The levels in from a switch's braces that a comment above its closing brace sits.</summary>
	/// <remarks>
	/// The indent of the last section's statements; see <see cref="SectionIndented"/>. With no sections, the
	/// labels' indent, and so for an <c>#endregion</c>, which dotnet format lines up with the labels it closes
	/// over.
	/// </remarks>
	private static int SwitchClosingCommentIndent(SwitchStatementSyntax node, PrintContext context)
	{
		var levels = context.Options.IndentSwitchLabels ? 1 : 0;
		if (node.Sections.Count == 0 || NextStartsWithRegionBoundary(node.CloseBraceToken))
			return levels;

		return SectionIndented(node.Sections[^1], context) ? levels + 1 : levels;
	}

	/// <summary>Whether a switch section's statements sit a level in from its labels.</summary>
	/// <remarks>
	/// <c>csharp_indent_case_contents_when_block</c> when the section's first statement is a block,
	/// <c>csharp_indent_case_contents</c> otherwise, including for a section with no statements. The answer
	/// holds for every statement in the section, as in dotnet format.
	/// </remarks>
	private static bool SectionIndented(SwitchSectionSyntax section, PrintContext context) =>
		section.Statements.Count > 0 && section.Statements[0] is BlockSyntax ? context.Options.IndentCaseContentsWhenBlock : context.Options.IndentCaseContents;

	public static void ThrowStatement(ThrowStatementSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.ThrowKeyword, context);
		if (node.Expression is not null)
			ValueAfterKeyword(node.ThrowKeyword, node.Expression, context);
		TokenPrinter.Print(node.SemicolonToken, context);
	}

	public static void YieldStatement(YieldStatementSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.YieldKeyword, context);
		context.Arena.Synthetic(SyntheticText.Space);
		TokenPrinter.Print(node.ReturnOrBreakKeyword, context);
		if (node.Expression is not null)
			ValueAfterKeyword(node.ReturnOrBreakKeyword, node.Expression, context);
		TokenPrinter.Print(node.SemicolonToken, context);
	}

	/// <summary>
	/// Prints the value a <c>return</c>, <c>throw</c> or <c>yield return</c> introduces: after a space,
	/// or on the line below where the author put it there.
	/// </summary>
	/// <remarks>
	/// A value below the keyword moves as far as the keyword's line moved, which is where dotnet format
	/// leaves it, at whatever column the author chose. Joining it back onto the keyword lengthened the
	/// line, and the continuation lines of a chain it started kept a column measured from a line that
	/// was no longer there (issue #117). A comment ahead of the value goes on the value's column.
	/// The value's own lines, a call's arguments or an initializer's braces, sit as far in from the
	/// value's line as they would from the indent, however deep the author put it. Should the anchor
	/// have nothing to measure from, the value falls back to one level in.
	/// </remarks>
	private static void ValueAfterKeyword(SyntaxToken keyword, ExpressionSyntax value, PrintContext context)
	{
		if (!context.AuthorBroke(keyword.Span.End, value.SpanStart))
		{
			// Under a width the author's break is not read, but a trailing `// comment` still ends the
			// keyword's line. The value goes one level in, as a value after `=` does, rather than at
			// the column the comment's break left it: the statement's.
			if (EndsWithLineComment(keyword))
			{
				using (context.Arena.Indent())
				{
					context.Arena.HardLine();
					Node.Print(value, context);
				}

				return;
			}

			context.Arena.Synthetic(SyntheticText.Space);
			Node.Print(value, context);
			return;
		}

		// The keyword's line is already open, so the anchor measures it now. A keyword that sat
		// mid-line in the source measures as unmoved, and the value keeps its source column.
		var anchor = context.EnterContinuation();
		context.Arena.LineShiftAnchor(anchor);
		using (context.Arena.Indent())
		{
			var offset = ContinuationLine(value.GetFirstToken(), anchor, context);
			using (context.Arena.AlignedIndent(anchor, offset))
				Node.Print(value, context);
		}

		context.ExitContinuation();
	}

	/// <summary>Covers <c>break;</c>, <c>continue;</c> and the empty statement.</summary>
	/// <remarks>
	/// C# 15's labeled <c>break outer;</c> and <c>continue outer;</c> put an identifier between the keyword and the
	/// semicolon. <see cref="Tokens"/> emits tokens with nothing between them, so the label gets the one space a
	/// keyword needs before a name.
	/// </remarks>
	public static void KeywordStatement(StatementSyntax node, PrintContext context)
	{
		var previousWasKeyword = false;

		foreach (var token in node.DescendantTokens())
		{
			if (token.Span.Length == 0)
				continue;

			if (previousWasKeyword && token.IsKind(SyntaxKind.IdentifierToken))
				context.Arena.Synthetic(SyntheticText.Space);

			TokenPrinter.Print(token, context);
			previousWasKeyword = token.IsKind(SyntaxKind.BreakKeyword) || token.IsKind(SyntaxKind.ContinueKeyword);
		}
	}

	public static void LocalFunctionStatement(LocalFunctionStatementSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);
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

		if (node.Body is not null)
		{
			if (!TryPrintExpressionBody(node.Body, context.Options.ExpressionBodiedLocalFunctions, context))
			{
				// The methods flag, not the local_functions one. Measured against dotnet format, which
				// the fixed-point property makes authoritative: `methods` alone moves a local
				// function's brace, and `local_functions` alone moves nothing. Curb reading the
				// documented flag meant its output was not a fixed point for anyone who set
				// `methods` — the same resolution as indexers and events, and found the same way.
				var commented = CommentsBelowConstraints(node.Body.OpenBraceToken, context);
				PrintBody(node.Body, BraceStyle.Methods, context, belowClause: commented || HeaderWasBroken(null, node.ConstraintClauses, context));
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

	public static void GlobalStatement(GlobalStatementSyntax node, PrintContext context) => Node.Print(node.Statement, context);

	public static void CaseSwitchLabel(CaseSwitchLabelSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.Keyword, context);
		context.Arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Value, context);
		TokenPrinter.Print(node.ColonToken, context);
	}

	public static void CasePatternSwitchLabel(CasePatternSwitchLabelSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		TokenPrinter.Print(node.Keyword, context);
		arena.Synthetic(SyntheticText.Space);
		Node.Print(node.Pattern, context);

		if (node.WhenClause is not null)
		{
			// A `when` the author put on a line of its own stays there, as does a condition below it, measured
			// from the switch like any other line of a case label (issue #410).
			var anchor = context.CaseLabelContinuation;
			var when = node.WhenClause.WhenKeyword;
			var whenBelow = anchor >= 0 && context.AuthorBroke(node.Pattern.Span.End, when.SpanStart);
			if (whenBelow)
				ContinuationLine(when, anchor, context);
			else
				arena.Synthetic(SyntheticText.Space);

			TokenPrinter.Print(when, context);

			if (anchor >= 0 && context.AuthorBroke(when.Span.End, node.WhenClause.Condition.SpanStart))
			{
				var offset = ContinuationLine(node.WhenClause.Condition.GetFirstToken(), anchor, context);
				using (arena.AlignedIndent(anchor, offset))
					Node.Print(node.WhenClause.Condition, context);
			}
			else
			{
				arena.Synthetic(SyntheticText.Space);
				Node.Print(node.WhenClause.Condition, context);
			}
		}

		TokenPrinter.Print(node.ColonToken, context);
	}

	public static void DefaultSwitchLabel(DefaultSwitchLabelSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.Keyword, context);
		TokenPrinter.Print(node.ColonToken, context);
	}
}
