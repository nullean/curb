using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Nullean.Curb.Documents;
using Nullean.Curb.Options;

namespace Nullean.Curb.Printing.CSharp;

/// <summary>Printers for declarations and the statements that carry them.</summary>
internal static partial class Printers
{
	public static void FieldDeclaration(BaseFieldDeclarationSyntax node, PrintContext context)
	{
		if (context.Options.SpaceAroundDeclarationStatements == DeclarationSpacing.Ignore)
		{
			PrintVerbatim(node, context);
			return;
		}

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);

		// An event field carries `event` as its own token rather than as a modifier, so printing
		// only the modifiers drops the keyword entirely.
		if (node is EventFieldDeclarationSyntax eventField)
		{
			TokenPrinter.Print(eventField.EventKeyword, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		Node.Print(node.Declaration, context);
		TokenPrinter.Print(node.SemicolonToken, context);
	}

	public static void LocalDeclarationStatement(LocalDeclarationStatementSyntax node, PrintContext context)
	{
		if (context.Options.SpaceAroundDeclarationStatements == DeclarationSpacing.Ignore)
		{
			PrintVerbatim(node, context);
			return;
		}

		PrintAttributeLists(node.AttributeLists, context);

		if (node.AwaitKeyword.RawKind != 0)
		{
			TokenPrinter.Print(node.AwaitKeyword, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		if (node.UsingKeyword.RawKind != 0)
		{
			TokenPrinter.Print(node.UsingKeyword, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		// A local's `ref readonly` is grammar too, and dotnet format leaves it alone.
		PrintModifiers(node.Modifiers, context, reorder: false);
		Node.Print(node.Declaration, context);
		TokenPrinter.Print(node.SemicolonToken, context);
	}

	/// <summary>A declaration's type and its declarators: <c>int a = 1, b = 2</c>.</summary>
	/// <remarks>
	/// A line the author broke between two declarators, after the comma or before it, stays broken at the
	/// column they gave it, moved as far as the declaration's first line moved, as dotnet format leaves it.
	/// Curb joined it (issue #350).
	/// </remarks>
	public static void VariableDeclaration(VariableDeclarationSyntax node, PrintContext context)
	{
		var variables = node.Variables;
		var register = BrokeBetweenDeclarators(variables, context) ? ClaimLinesAsWritten(node, context) : -1;

		DeclarationType(node.Type, context);

		// The broken lines sit inside a level of indent, which an aligned line ignores. It is where they go
		// when Curb moved the declaration's first line, which leaves the register no source line to measure.
		for (var i = 0; i < variables.Count; i++)
		{
			var variable = variables[i];
			var previousEnd = i > 0 ? variables.GetSeparator(i - 1).Span.End : 0;
			if (register >= 0 && i > 0 && context.AuthorBroke(previousEnd, variable.SpanStart))
			{
				using (context.Arena.Indent())
				{
					// With the blank line the author left there, as dotnet format keeps it.
					var offset = MemberContinuationLine(previousEnd, variable, register, context, element: false);
					using (context.Arena.AlignedIndent(register, offset))
						Node.Print(variable, context);
				}
			}
			else
			{
				if (i > 0)
					context.Arena.Synthetic(SyntheticText.Space);
				Node.Print(variable, context);
			}

			if (i >= variables.SeparatorCount)
				continue;
			var separator = variables.GetSeparator(i);
			using (register >= 0 ? context.Arena.Indent() : default)
				LineAsWritten(variable.Span.End, separator, register, context);
			TokenPrinter.Print(separator, context);
		}

		ReleaseLinesAsWritten(register, context);
	}

	/// <summary>True when the author broke a line next to a comma between two declarators. False under deterministic layout.</summary>
	private static bool BrokeBetweenDeclarators(SeparatedSyntaxList<VariableDeclaratorSyntax> variables, PrintContext context)
	{
		for (var i = 0; i < variables.SeparatorCount; i++)
		{
			var separator = variables.GetSeparator(i);
			if (context.AuthorBroke(variables[i].Span.End, separator.SpanStart) || context.AuthorBroke(separator.Span.End, variables[i + 1].SpanStart))
				return true;
		}

		return false;
	}

	public static void VariableDeclarator(VariableDeclaratorSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.Identifier, context);

		if (node.ArgumentList is not null)
			Node.Print(node.ArgumentList, context);

		if (node.Initializer is not null)
			Node.Print(node.Initializer, context);
	}

	public static void EqualsValueClause(EqualsValueClauseSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		// An `=` the author put on a line of its own stays there; see OperatorBelowOperand.
		if (OperatorBelowOperand(node.EqualsToken, node.Value, declarator: true, context))
			return;

		arena.Synthetic(SyntheticText.Space);

		// A value the author put below the `=` stays there. The group further down cannot keep it: with
		// no width it never breaks, so `_comparers =` / `new(…)` was joined — issue #102. That includes a
		// value with brackets of its own, such as `[1, 2, 3]`, `new Options { … }` or a block lambda,
		// which BringsOwnBlock below would hug to the `=` — issue #107.
		if (context.AuthorBroke(node.EqualsToken.Span.End, node.Value.SpanStart))
		{
			ValueBelowOperator(node.EqualsToken, node.Value, context);
			return;
		}

		TokenPrinter.Print(node.EqualsToken, context);

		// A value that brings its own braces or brackets already positions its contents, so adding a
		// continuation indent here would shift the whole construct one level right of where it
		// belongs. Only a plain expression needs the hanging indent.
		//
		// A value that starts on the `=` line and continues below counts too: breaking after the `=`
		// as well would push the whole thing right and add a line nobody asked for.
		//
		// The test is where the value *starts*, not whether it spans lines. Reflow may have broken
		// after the `=` itself on an earlier run, and asking "does this span lines" would then read
		// Curb's own output back as intent and hug it — formatting twice would not settle.
		// The third case is deterministic mode's, and it is the same reasoning one step further out: the
		// hanging indent exists so that a value with nowhere to break has somewhere to go. A call or a
		// member chain has its own break opportunities and positions its own continuations, so breaking
		// after the `=` as well buys a wasted line and — worse — makes the value fit, which is how
		// `var ok = a && b && c;` stopped chopping when csharp_wrap_chained_binary_expressions asked it to.
		//
		// Only when there is no author to ask. In preservation mode a value the author put below the `=`
		// has to stay there, and this would join it.
		if (
			BringsOwnBlock(node.Value) || context.AuthorJoined(node.EqualsToken.Span.End, node.Value.SpanStart) ||
			(!context.Options.KeepExistingLinebreaks && BreaksWithoutHelp(node.Value))
		)
		{
			arena.Synthetic(SyntheticText.Space);
			Node.Print(node.Value, context);
			return;
		}

		using (arena.Group())
		using (arena.Indent())
		{
			arena.Line();
			Node.Print(node.Value, context);
		}
	}

	/// <summary>
	/// True for a value that carries break opportunities of its own, so it needs no hanging indent.
	/// </summary>
	/// <remarks>
	/// Weaker than <see cref="BringsOwnBlock"/>: these do not position their *contents* at a level of their
	/// own, they merely have somewhere to break. That is enough to make the break after the <c>=</c>
	/// redundant, and consulted in deterministic mode only — see the call site for why.
	/// </remarks>
	private static bool BreaksWithoutHelp(ExpressionSyntax? value) => value switch
	{
		// Looks through to the awaited value: `await dynamoDb.PutItemAsync(…)` has the same break
		// opportunities `dynamoDb.PutItemAsync(…)` does, the `await` keyword adds none of its own
		// and hides none of the call's.
		AwaitExpressionSyntax awaitExpression => BreaksWithoutHelp(awaitExpression.Expression),

		InvocationExpressionSyntax or MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or ConditionalAccessExpressionSyntax or BinaryExpressionSyntax or ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax
		// A ternary breaks at its own ? and :, one indent in from wherever it starts. Breaking
		// after the = as well nests those a level deeper than the assignment they belong to —
		// issue #34.
		or ConditionalExpressionSyntax
		// An assignment prints its own left side, operator and OperandOnRight-driven right
		// side — `context.EnvironmentVariables[k] = v` inside a lambda body needs the arrow
		// attached to it the same way, not hung on a line of its own only for the assignment
		// to then decide its own break from a level it does not belong at.
		or AssignmentExpressionSyntax => true,

		_ => false,
	};

	/// <summary>
	/// Prints <paramref name="operatorToken"/> and a <paramref name="value"/> the author put on a line below
	/// it, as far in from the operator's line as they put it.
	/// </summary>
	/// <remarks>
	/// <c>dotnet format</c> leaves that line at whatever indent it has, so the offset is read from the
	/// source: a bracket at the declaration's own level, one level in, or deeper all stay put, and a
	/// statement Curb re-indents takes the value along with it. The value's own lines follow it. Where
	/// the operator's line has no source line to measure from, the value sits one level in. The operator
	/// prints inside that indent so that a trailing <c>// note</c> on it ends its line at the value's
	/// level.
	/// </remarks>
	private static void ValueBelowOperator(SyntaxToken operatorToken, ExpressionSyntax value, PrintContext context)
	{
		var arena = context.Arena;
		var anchor = context.EnterContinuation();
		arena.LineShiftAnchor(anchor);

		using (arena.Indent())
		{
			TokenPrinter.Print(operatorToken, context);
			var offset = ContinuationLine(value.GetFirstToken(), anchor, context);
			using (arena.AlignedIndent(anchor, offset))
				Node.Print(value, context);
		}

		context.ExitContinuation();
	}

	/// <summary>
	/// Prints an <paramref name="operatorToken"/> the author put on a line of its own below its left operand,
	/// then <paramref name="value"/>, and says whether it did. Returns false, printing nothing, otherwise.
	/// </summary>
	/// <remarks>
	/// <c>dotnet format</c> leaves a line that starts with <c>=</c> or <c>+=</c> where it is, and shifts it only
	/// with the line above, so joining it lengthened a line the author had wrapped on purpose (issue #410). A
	/// binary chain's operator-first lines are kept the same way. The value follows on the operator's line, or
	/// below it as far in as the author put it, and its own lines sit as far in from that as they would from the
	/// indent.
	/// </remarks>
	/// <param name="operatorToken">The <c>=</c> of a declarator or the operator of an assignment.</param>
	/// <param name="value">The right-hand side.</param>
	/// <param name="declarator">A declarator's <c>=</c>, which keeps its spaces under every spacing option.</param>
	/// <param name="context">Per-file printing state.</param>
	private static bool OperatorBelowOperand(SyntaxToken operatorToken, ExpressionSyntax value, bool declarator, PrintContext context)
	{
		if (!context.AuthorBroke(operatorToken.GetPreviousToken().Span.End, operatorToken.SpanStart))
			return false;

		var arena = context.Arena;
		var anchor = context.EnterContinuation();
		arena.LineShiftAnchor(anchor);

		var offset = ContinuationLine(operatorToken, anchor, context);
		TokenPrinter.Print(operatorToken, context);

		using (arena.AlignedIndent(anchor, offset))
		{
			if (context.AuthorBroke(operatorToken.Span.End, value.SpanStart))
			{
				var valueOffset = ContinuationLine(value.GetFirstToken(), anchor, context);
				using (arena.AlignedIndent(anchor, valueOffset))
					Node.Print(value, context);
			}
			else
			{
				if (declarator)
					arena.Synthetic(SyntheticText.Space);
				else
					Spacing.BeforeOperator(context);
				Node.Print(value, context);
			}
		}

		context.ExitContinuation();
		return true;
	}

	/// <summary>True for values whose own layout supplies the indentation of their contents.</summary>
	internal static bool BringsOwnBlock(ExpressionSyntax? value) => value switch
	{
		// A lambda or delegate with a block body; an expression-bodied one is a plain value.
		AnonymousFunctionExpressionSyntax function => function.Block is not null,
		ObjectCreationExpressionSyntax creation => creation.Initializer is not null,
		ImplicitObjectCreationExpressionSyntax creation => creation.Initializer is not null,
		ArrayCreationExpressionSyntax creation => creation.Initializer is not null,
		ImplicitArrayCreationExpressionSyntax => true,
		InitializerExpressionSyntax => true,
		CollectionExpressionSyntax => true,
		AnonymousObjectCreationExpressionSyntax => true,
		SwitchExpressionSyntax => true,
		QueryExpressionSyntax => true,
		WithExpressionSyntax => true,
		_ => false,
	};

	public static void PropertyDeclaration(PropertyDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);
		DeclarationType(node.Type, context);

		if (node.ExplicitInterfaceSpecifier is not null)
			ExplicitInterfaceSpecifier(node.ExplicitInterfaceSpecifier, context);

		TokenPrinter.Print(node.Identifier, context);

		if (TryPrintExpressionProperty(node.AccessorList, context.Options.ExpressionBodiedProperties, context))
			return;

		Node.Print(node.AccessorList, context);

		if (node.ExpressionBody is not null)
		{
			arena.Synthetic(SyntheticText.Space);
			Node.Print(node.ExpressionBody, context);
		}

		if (node.Initializer is not null)
			Node.Print(node.Initializer, context);

		TokenPrinter.PrintIfPresent(node.SemicolonToken, context);
	}

	/// <summary>
	/// Accessors collapse onto one line when they fit — <c>{ get; set; }</c> — and break otherwise.
	/// </summary>
	/// <remarks>
	/// With reflow off, which is the default, a group is always flat, so an accessor list the author
	/// kept on one line stays there, which matches csharp_preserve_single_line_blocks, whose default is
	/// also true. One they opened out stays opened out.
	/// </remarks>
	public static void AccessorList(AccessorListSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		// Neither key that expands an accessor list may be guarded on the source still having it on
		// one line, because unlike every other block this printer *joins* a list that fits. Guarding
		// is self-cancelling: expanding on the first run leaves the source multi-line, so the second
		// run declines to expand and the group flattens it straight back.
		//
		// That was already true of preserve_single_line_blocks before either of these keys existed —
		// measured on the corpus at 455 non-idempotent files and 43 that dotnet format then moved.
		// Dropping the guard takes those to 2 and 41, so it is an improvement on both axes rather than
		// a trade; the remaining two are a separate shape and left standing.
		//
		// Guarding the other way is safe, and with no width it is the only thing standing between an
		// accessor list the author opened out and a group that is always flat: `{` / `get => _value;` /
		// `set => …;` / `}` came back as one line, where dotnet format never joins lines (issue #24).
		// It opens such a list out itself, braces on lines of their own, and keeps the accessors' own
		// breaks — which is what expanding prints, and expanding leaves the list spanning lines.
		var expand = !context.Options.PlaceSimpleAccessorholderOnSingleLine || !context.Options.PreserveSingleLineBlocks || context.AuthorBroke(
			node.OpenBraceToken.SpanStart,
			node.CloseBraceToken.SpanStart
		);

		// `Value` / `{ get; set; }` keeps its one-line list on a line of its own, as dotnet format does.
		// Outside the group, so the break the author made before the brace does not open out the list.
		var braceLineOnly = !expand && BraceOnOwnLine(BraceStyle.Properties, context) && context.AuthorBroke(
			node.OpenBraceToken.GetPreviousToken().Span.End,
			node.OpenBraceToken.SpanStart
		);
		if (braceLineOnly)
			BeforeOpenBrace(BraceStyle.Properties, context);

		using (arena.Group())
		{
			// Every accessor list answers to the properties flag, an indexer's and an event's included.
			//
			// Not what the option's documentation implies, and not what this used to do — it read the
			// indexers and events flags for those two. Measured against dotnet format, which is what
			// the fixed-point property makes authoritative: with `properties` set and neither of the
			// others, it puts an indexer's and an event's brace on its own line; with `indexers` or
			// `events` set and not `properties`, it puts neither. So those two flags govern nothing
			// here, and Curb reading them meant its output was not a fixed point for anyone who set
			// `properties` alone. verifyexpectations is what surfaced it.
			const BraceStyle construct = BraceStyle.Properties;
			if (expand)
				BeforeOpenBrace(construct, context);
			else if (!braceLineOnly)
				BeforeOpenBraceWhenBroken(construct, context);

			TokenPrinter.Print(node.OpenBraceToken, context);

			using (arena.Indent())
			{
				var previousEnd = node.OpenBraceToken.Span.End;
				for (var i = 0; i < node.Accessors.Count; i++)
				{
					var accessor = node.Accessors[i];

					// Expanding moves the accessors off the declaration's line but keeps ones the
					// author wrote together together: `{ get; set; }` becomes three lines, not four.
					//
					// csharp_blank_lines_around_accessor overrides that joining rather than layering
					// under it: a blank line cannot exist mid-line, so asking for one between two
					// accessors implies un-joining them, the same way jb itself does. Left out of the
					// join/flatten path entirely rather than gated behind `expand` — zero by default,
					// so every other file takes the branch below exactly as before this option existed.
					if (i == 0)
						Edge();
					else if (context.Options.BlankLinesAroundAccessor > 0)
					{
						arena.HardLine();
						context.BlankLines(context.DeclarationSeparation(previousEnd, EffectiveStart(accessor), context.Options.BlankLinesAroundAccessor));
					}
					else if (expand && context.AuthorJoined(previousEnd, accessor.SpanStart))
						arena.Synthetic(SyntheticText.Space);
					else
						arena.Line();

					Node.Print(accessor, context);
					previousEnd = accessor.Span.End;
				}
			}

			using (arena.IndentIf(context.Options.IndentBraces))
				Edge();
		}

		TokenPrinter.Print(node.CloseBraceToken, context);

		void Edge()
		{
			if (expand)
				arena.HardLine();
			else
				arena.Line();
		}
	}

	/// <summary>The <c>event T Name { add { } remove { } }</c> form; the field form is a FieldDeclaration.</summary>
	public static void EventDeclaration(EventDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);
		TokenPrinter.Print(node.EventKeyword, context);
		arena.Synthetic(SyntheticText.Space);
		DeclarationType(node.Type, context);

		if (node.ExplicitInterfaceSpecifier is not null)
			ExplicitInterfaceSpecifier(node.ExplicitInterfaceSpecifier, context);

		TokenPrinter.Print(node.Identifier, context);

		if (node.AccessorList is not null)
			Node.Print(node.AccessorList, context);

		TokenPrinter.PrintIfPresent(node.SemicolonToken, context);
	}

	public static void AccessorDeclaration(AccessorDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);
		TokenPrinter.Print(node.Keyword, context);

		if (node.Body is not null)
		{
			if (!TryPrintExpressionBody(node.Body, context.Options.ExpressionBodiedAccessors, context))
				PrintBody(node.Body, BraceStyle.Accessors, context);
			return;
		}

		if (node.ExpressionBody is not null)
		{
			arena.Synthetic(SyntheticText.Space);
			Node.Print(node.ExpressionBody, context);
		}

		TokenPrinter.PrintIfPresent(node.SemicolonToken, context);
	}

	public static void ConstructorDeclaration(ConstructorDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);
		TokenPrinter.Print(node.Identifier, context);
		Spacing.BeforeDeclarationParens(context);
		Node.Print(node.ParameterList, context);

		if (node.Initializer is not null)
		{
			// ` : base(...)` — the colon needs air on both sides, unless it has been given a line: by the
			// option, or by the author when the option is unset (issue #196).
			var colon = node.Initializer.ColonToken;
			var sameLine = context.Options.PlaceConstructorInitializerOnSameLine;
			using (arena.Indent())
			{
				if (sameLine != true && context.AuthorBroke(node.ParameterList.Span.End, colon.SpanStart))
				{
					using (AuthorClauseLine(colon, context))
						PrintConstructorInitializer(node.Initializer, context);
					context.ExitContinuation();
				}
				else
				{
					if (sameLine == false)
						arena.HardLine();
					else
						arena.Synthetic(SyntheticText.Space);
					PrintConstructorInitializer(node.Initializer, context);
				}
			}
		}

		if (node.Body is not null)
		{
			if (!TryPrintExpressionBody(node.Body, context.Options.ExpressionBodiedConstructors, context))
			{
				// dotnet format never wraps anything from an initializer's `:` to the body's `}` that the author
				// wrote on one line, whatever csharp_preserve_single_line_blocks says (issue #309).
				var joinedToInitializer = node.Initializer is not null && context.AuthorJoined(
					node.Initializer.ColonToken.SpanStart,
					node.Body.CloseBraceToken.Span.End
				);
				PrintBody(node.Body, BraceStyle.Methods, context, context.ParameterListGroup, keepsOneLine: joinedToInitializer);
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

	private static void PrintConstructorInitializer(ConstructorInitializerSyntax initializer, PrintContext context)
	{
		TokenPrinter.Print(initializer.ColonToken, context);
		context.Arena.Synthetic(SyntheticText.Space);
		TokenPrinter.Print(initializer.ThisOrBaseKeyword, context);
		Spacing.BeforeCallParens(context);

		// Named, because when there is an initializer it is *its* closing parenthesis the body
		// follows, not the parameter list's. Wrapping it here rather than reading whichever
		// argument list happened to be printed last, which a nested call would win.
		var initializerGroup = context.Arena.NextGroupId();
		using (context.Arena.Group(initializerGroup))
			Node.Print(initializer.ArgumentList, context);

		context.ParameterListGroup = initializerGroup;
	}

	/// <summary>
	/// <c>~Widget() { ... }</c>. No key converts between block and expression body here — dotnet
	/// format's own expression-bodied family (IDE0021-0027/IDE0061) has no destructor case at all — so
	/// whichever the author wrote is what prints, the same "as written" shape the seven keyed
	/// constructs fall back to when their own option is unset.
	/// </summary>
	public static void DestructorDeclaration(DestructorDeclarationSyntax node, PrintContext context)
	{
		var arena = context.Arena;

		PrintAttributeLists(node.AttributeLists, context);
		PrintModifiers(node.Modifiers, context);
		TokenPrinter.Print(node.TildeToken, context);
		TokenPrinter.Print(node.Identifier, context);
		Spacing.BeforeDeclarationParens(context);
		Node.Print(node.ParameterList, context);

		if (node.Body is not null)
		{
			PrintBody(node.Body, BraceStyle.Methods, context, context.ParameterListGroup);
			return;
		}

		if (node.ExpressionBody is not null)
		{
			arena.Synthetic(SyntheticText.Space);
			Node.Print(node.ExpressionBody, context);
		}

		TokenPrinter.PrintIfPresent(node.SemicolonToken, context);
	}

	public static void AttributeList(AttributeListSyntax node, PrintContext context)
	{
		TokenPrinter.Print(node.OpenBracketToken, context);

		if (node.Target is not null)
		{
			// `assembly:` / `return:` — the keyword is a contextual one and must not weld to the name.
			TokenPrinter.Print(node.Target.Identifier, context);
			TokenPrinter.Print(node.Target.ColonToken, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		for (var i = 0; i < node.Attributes.Count; i++)
		{
			Node.Print(node.Attributes[i], context);
			if (i >= node.Attributes.SeparatorCount)
				continue;
			TokenPrinter.Print(node.Attributes.GetSeparator(i), context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		TokenPrinter.Print(node.CloseBracketToken, context);
	}

	public static void Attribute(AttributeSyntax node, PrintContext context)
	{
		Tokens(node.Name, context);

		if (node.ArgumentList is null)
			return;

		Spacing.BeforeCallParens(context);

		// An argument list the author broke keeps their breaks, as an invocation's does. Printed flat
		// it was joined onto one line however long — issue #102. Each line they broke stays at the column
		// they gave it, moved only as far as the attribute's line moved, where dotnet format leaves it;
		// a level in from that line pulled a hand-aligned argument back (issue #270). Claimed ahead of
		// the `(`, as an invocation's is.
		var arguments = node.ArgumentList.Arguments;
		var register = arguments.Count > 0 ? ClaimLinesAsWritten(node.ArgumentList, context) : -1;
		TokenPrinter.Print(node.ArgumentList.OpenParenToken, context);

		if (register >= 0)
		{
			var open = node.ArgumentList.OpenParenToken;
			using (context.Arena.Indent())
			{
				var offset = int.MinValue;
				if (context.AuthorBroke(open.Span.End, arguments[0].SpanStart))
					offset = ContinuationLine(arguments[0].GetFirstToken(), register, context);
				else
					Spacing.InsideCallParens(context);

				PrintSeparated(arguments, context, asWritten: true, open.Span.End, lineShift: register, offset: offset);
			}

			if (!LineAsWritten(arguments[^1].Span.End, node.ArgumentList.CloseParenToken, register, context))
				Spacing.InsideCallParens(context);

			TokenPrinter.Print(node.ArgumentList.CloseParenToken, context);
			ReleaseLinesAsWritten(register, context);
			return;
		}

		if (arguments.Count == 0)
		{
			Spacing.InsideEmptyCallParens(context);
			TokenPrinter.Print(node.ArgumentList.CloseParenToken, context);
			return;
		}

		// Nothing here is the author's to keep, so the list wraps to the width as an invocation's does: a
		// group around its arguments, which break onto lines of their own one level in when the attribute
		// does not fit. Printed flat it ran past the limit however long, because nothing in it could
		// break (issue #413). With no width the group never breaks, so the list stays on one line.
		using (context.Arena.Group())
		{
			using (context.Arena.Indent())
			{
				Spacing.InsideCallParensBreakable(context);
				PrintSeparated(arguments, context, fill: context.Options.WrapArgumentsStyle == WrapStyle.WrapIfLong);
			}

			if (context.Options.WrapBeforeInvocationRpar == false)
				Spacing.InsideCallParens(context);
			else
				Spacing.InsideCallParensBreakable(context);
		}

		TokenPrinter.Print(node.ArgumentList.CloseParenToken, context);
	}

	public static void AttributeArgument(AttributeArgumentSyntax node, PrintContext context)
	{
		if (node.NameEquals is not null)
		{
			TokenPrinter.Print(node.NameEquals.Name.Identifier, context);
			context.Arena.Synthetic(SyntheticText.Space);
			TokenPrinter.Print(node.NameEquals.EqualsToken, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		if (node.NameColon is not null)
		{
			Tokens(node.NameColon, context);
			context.Arena.Synthetic(SyntheticText.Space);
		}

		Node.Print(node.Expression, context);
	}
}
