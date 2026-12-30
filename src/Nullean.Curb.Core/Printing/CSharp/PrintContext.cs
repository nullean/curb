using System.Buffers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Nullean.Curb.Documents;

namespace Nullean.Curb.Printing.CSharp;

/// <summary>
/// Per-file state threaded through every syntax printer.
/// </summary>
/// <remarks>
/// A class rather than a struct: it is passed to every printer call and carries mutable counters, so
/// copying it would be both wasteful and wrong. The options it holds are a struct and are read
/// through helpers, never poked at directly by a printer.
/// </remarks>
internal sealed class PrintContext(DocArena arena, CSharpSource parsed, string source, FormatOptions options)
{
	public DocArena Arena { get; } = arena;

	public SourceText Text { get; } = parsed.Text;

	public bool HasDirectives { get; } = parsed.Root.ContainsDirectives;

	/// <summary>The string <see cref="Text"/> was made from, for reading a run of it as a span.</summary>
	/// <remarks>Indexing <see cref="SourceText"/> is a virtual call per character.</remarks>
	private readonly string _source = source;

	public FormatOptions Options { get; } = options;

	/// <summary>Tokens emitted by a printer that understands them.</summary>
	/// <summary>
	/// Source span whose content was reordered, or default if nothing was.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Reordering breaks the content verifier's linear compare, which is the point of it. Recording
	/// the spans lets the verifier switch to a multiset compare over exactly those regions and stay
	/// strict everywhere else, rather than being switched off for the file.
	/// </para>
	/// <para>
	/// A list rather than a single span because modifier ordering permutes a run per declaration,
	/// where using sorting permutes one block per file. Null in every file that reorders nothing,
	/// which is nearly all of them; entries arrive in source order, since printing walks the tree
	/// that way.
	/// </para>
	/// </remarks>
	public List<TextSpan>? ReorderedSpans { get; private set; }

	/// <summary>Records a region whose content was deliberately permuted.</summary>
	public void Reordered(TextSpan span) => (ReorderedSpans ??= []).Add(span);

	/// <summary>True when the using block was sorted, which the token comparer handles specially.</summary>
	public bool UsingsReordered { get; set; }

	/// <summary>True when any declaration's modifiers were put in the configured order.</summary>
	public bool ModifiersReordered { get; set; }

	/// <summary>True when a body was given braces the source did not have.</summary>
	public bool BracesAdded { get; set; }

	/// <summary>
	/// True when <c>csharp_prefer_braces = when_multiline</c> asks about the printed layout rather than the source's.
	/// </summary>
	/// <remarks>
	/// With a width the printer, not the author, decides where a body breaks, so whether it is multi-line is a fact
	/// about the output. See <see cref="BraceCandidates"/>.
	/// </remarks>
	public bool BracesFollowLayout { get; } = options.PreferBraces == BraceRequirement.WhenMultiline && options.MaxLineLength != FormatOptions.Off;

	/// <summary>
	/// Keys of the unbraced bodies, or chains of them, that the previous run printed across lines and that this
	/// run therefore braces. Null unless <see cref="BracesFollowLayout"/>.
	/// </summary>
	public HashSet<int>? ForcedBraces { get; init; }

	/// <summary>
	/// The unbraced bodies this run printed, with the source positions that say whether each one wrapped.
	/// Null unless <see cref="BracesFollowLayout"/>.
	/// </summary>
	/// <remarks>
	/// The decision cannot be taken while the document is built, because whether a body wraps is the printer's to
	/// say, and a conditional group would have to print the body twice, which is not safe for a printer that hands
	/// out each comment and alignment once. So the formatter prints, asks which candidates broke, braces them and
	/// prints again until none is new. Braces are only ever added, and a body that did not wrap is laid out the
	/// same with its neighbours braced, so it settles in a run or two, and the text it settles on is a fixed point:
	/// the next run finds the braced bodies braced and the others on one line.
	/// </remarks>
	public List<BraceCandidate>? BraceCandidates { get; private set; }

	/// <summary>Remembers an unbraced body, and asks the printer to note the lines its header and body land on.</summary>
	public void AddBraceCandidate(int key, int headerStart, int headerEnd, int bodyStart, int bodyEnd)
	{
		(BraceCandidates ??= []).Add(new BraceCandidate(key, headerStart, headerEnd, bodyStart, bodyEnd));
		if (headerStart >= 0)
		{
			Arena.Watch(headerStart);
			Arena.Watch(headerEnd);
		}

		Arena.Watch(bodyStart);
		Arena.Watch(bodyEnd);
	}

	/// <summary>
	/// Adds the keys of the candidates that printed across lines to <paramref name="forced"/>, and says whether any
	/// was new. A candidate the printer could not place, because its text was emitted verbatim, is left as it was.
	/// </summary>
	public bool ForceWrappedBodies(DocPrinter<CSharpLayout> printer, HashSet<int> forced)
	{
		var added = false;
		if (BraceCandidates is null)
			return false;

		foreach (var candidate in BraceCandidates)
		{
			if (forced.Contains(candidate.Key))
				continue;
			if (!Wrapped(printer, candidate.HeaderStart, candidate.HeaderEnd) && !Wrapped(printer, candidate.BodyStart, candidate.BodyEnd))
				continue;
			added |= forced.Add(candidate.Key);
		}

		return added;
	}

	private static bool Wrapped(DocPrinter<CSharpLayout> printer, int start, int end)
	{
		if (start < 0)
			return false;

		var first = printer.WatchedLine(start);
		var last = printer.WatchedLine(end);
		return first >= 0 && last >= 0 && first != last;
	}

	/// <summary>
	/// The group id of the parameter list most recently printed, or 0 before there is one.
	/// </summary>
	/// <remarks>
	/// So an expression body can indent itself against whether its own parameter list wrapped, which
	/// is a decision taken on this run rather than one readable from the source. Set by ParameterList
	/// and read by ArrowExpressionClause, which the printer always reaches in that order.
	/// </remarks>
	public ushort ParameterListGroup { get; set; }

	/// <summary>
	/// The group id of the argument list most recently finished, or 0 if it had none.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The same trick as <see cref="ParameterListGroup"/>, for the object creation that has to decide
	/// where its trailing initializer's brace goes: <c>dotnet format</c> puts that brace on its own line
	/// whenever the creation opened out, and "did the creation open out" is a decision taken on this run.
	/// </para>
	/// <para>
	/// Written as the last act of printing a list, which is what makes it the *outermost* list's id.
	/// Argument lists nest, so an inner list writes its own id first and the enclosing one overwrites
	/// it on the way out — which is the id the creation printer is asking about.
	/// </para>
	/// </remarks>
	public ushort ArgumentListGroup { get; set; }

	/// <summary>
	/// The group of the most recently printed construct that brings its own braces, or 0.
	/// </summary>
	/// <remarks>
	/// For the shape an argument list declines to lay out: <c>new HttpClient(new SocketsHttpHandler
	/// { … })</c> gets no list group at all, because the sole argument positions its own contents. The
	/// creation's trailing initializer still has to know whether any of that opened out, so what it aims
	/// at is the argument's own group instead of the list's.
	/// </remarks>
	public ushort OwnBlockGroup { get; set; }

	/// <summary>
	/// The group enclosing the type member about to be printed, attribute sections included, or 0.
	/// </summary>
	/// <remarks>
	/// <para>
	/// What <c>csharp_place_*_attribute_on_same_line = if_owner_is_single_line</c> aims at. The attribute
	/// has to be inside the same measurement as the member, or the question is circular: joining the
	/// attribute lengthens the line, which changes whether the member fits, which decides whether to join
	/// the attribute. One group makes that a single decision instead of an argument between two runs.
	/// </para>
	/// <para>
	/// Cleared by the first reader, which is what keeps it to the member it was set for. A local function
	/// nested in a method body has attributes of its own and no group of its own, and would otherwise aim
	/// at whatever member it happened to be inside.
	/// </para>
	/// </remarks>
	public ushort MemberGroup { get; set; }

	/// <summary>
	/// The node whose continuation lines an enclosing printer already indented, or null.
	/// </summary>
	/// <remarks>
	/// A binary chain — flattened by <c>csharp_wrap_chained_binary_expressions</c>, or left to the
	/// ordinary per-operator recursion when that key is off — applies its own indent so an assignment
	/// or a <c>return</c>, which supply none, still get one. An <c>if</c>/<c>while</c>/<c>do</c>
	/// condition already sits inside the indent that opens out its parentheses, so without this the
	/// chain's indent would stack on top of it. Set by <see cref="Printers.ConditionHeader"/> for the
	/// top of the condition, and relayed one link at a time down a uniform chain's left spine by
	/// <see cref="Printers.BinaryExpression"/> so every operand — not just the first — lands at that
	/// one level. Compared by reference and cleared by the first reader, so a chain further inside the
	/// condition — behind a cast or a prefix operator's own parentheses — is a different node and
	/// still gets its own indent. A broken ternary at the top of the condition reads it the same way.
	/// </remarks>
	public SyntaxNode? IndentedCondition { get; set; }

	/// <summary>The statement of a block body being printed as an expression body, while it is.</summary>
	/// <remarks>
	/// It no longer starts a line of its own: what it holds now hangs off the member's arrow, so a
	/// construct that measures from the enclosing statement's line measures from the member's instead,
	/// as it will on the next run, which reads the expression body back.
	/// </remarks>
	public StatementSyntax? ConvertedStatement { get; set; }

	/// <summary>Source spans a rewrite legitimately dropped, or null when nothing was dropped.</summary>
	/// <remarks>
	/// Expression bodies are the only thing that drops source today: a block's braces and its
	/// <c>return</c> go, and <c>=&gt;</c> arrives. Declaring the spans lets the content check skip
	/// exactly those characters and stay strict over everything else, rather than the whole file
	/// being excused because one member was rewritten.
	/// </remarks>
	public List<TextSpan>? DroppedSpans { get; private set; }

	/// <summary>Records source that a rewrite deliberately did not emit.</summary>
	public void Dropped(TextSpan span) => (DroppedSpans ??= []).Add(span);

	/// <summary>
	/// How many <c>=&gt;</c> the printer put in that the source did not have.
	/// </summary>
	/// <remarks>
	/// Declared rather than inferred from what was dropped, because the two do not correspond: a
	/// property collapsed from a block getter drops two opening braces — the accessor list's and the
	/// getter's — and adds one arrow, while a getter that already used an arrow drops braces and adds
	/// none, since the source's own arrow carries over.
	/// </remarks>
	public int ArrowsAdded { get; set; }

	/// <summary>True when a block body was replaced by an expression body.</summary>
	public bool ExpressionBodyAdded { get; set; }

	/// <summary>
	/// The compilation unit's using directives, when they are to be printed inside the namespace.
	/// </summary>
	/// <remarks>Set by the compilation unit just before it prints the namespace, and taken by it.</remarks>
	public UsingRange UsingsToPlaceInside { get; set; }

	/// <summary>Takes the held directives, leaving none behind.</summary>
	public UsingRange TakeUsingsToPlaceInside()
	{
		var held = UsingsToPlaceInside;
		UsingsToPlaceInside = default;
		return held;
	}

	/// <summary>
	/// The file's name, without its directory, or null when the caller did not supply a path.
	/// </summary>
	/// <remarks>Read only for the <c>{fileName}</c> placeholder in <c>file_header_template</c>.</remarks>
	public string? FileName { get; init; }

	/// <summary>True when a file header was written that the source did not already carry, verbatim.</summary>
	/// <remarks>Covers both an inserted header and one that replaced a mismatched <c>//</c> block.</remarks>
	public bool FileHeaderAdded { get; set; }

	/// <summary>
	/// The <see cref="SyntaxToken.SpanStart"/> of the token whose leading trivia should have its
	/// first <see cref="HeaderSkipCount"/> entries skipped, or 0 when nothing is pending.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Set by the file-header printer when it replaces a mismatched header or an existing run of
	/// blank lines: those trivia entries belong to the compilation unit's first token, but that
	/// token is not always the first one <see cref="TokenPrinter"/> reaches — moving using
	/// directives inside a namespace defers printing them until after the namespace itself, so a
	/// one-shot "skip whatever comes next" flag would apply to the wrong token's trivia. Matching on
	/// <see cref="SyntaxToken.SpanStart"/> instead makes the skip find its token wherever printing
	/// visits it.
	/// </para>
	/// <para>Consumed (and reset to 0) the first time it matches, so it never fires twice.</para>
	/// </remarks>
	public int HeaderSkipTokenPosition { get; set; }

	/// <summary>How many leading trivia entries to skip on the token named by <see cref="HeaderSkipTokenPosition"/>.</summary>
	public int HeaderSkipCount { get; set; }

	/// <summary>True when a block namespace was rewritten as a file-scoped one.</summary>
	public bool NamespaceUnwrapped { get; set; }

	/// <summary>
	/// Regions the file suppressed with <c>#pragma warning disable IDE0055</c>, or null for none.
	/// </summary>
	/// <remarks>Null in every file that has no such pragma, which is nearly all of them.</remarks>
	public List<TextSpan>? Suppressed { get; init; }

	/// <summary>
	/// True when the gap between two positions lies wholly inside a suppressed region, where its blank
	/// lines are the author's and are emitted as written with the trivia (see
	/// <see cref="FormattingSuppression.IsSuppressedTrivia"/>).
	/// </summary>
	public bool GapSuppressed(int endOfPrevious, int startOfNext) =>
		Suppressed is { } suppressed && endOfPrevious >= 0 && startOfNext >= endOfPrevious && FormattingSuppression.Covers(
			suppressed,
			TextSpan.FromBounds(endOfPrevious, startOfNext)
		);

	public int PrintedTokens { get; set; }

	/// <summary>The last token emitted by <see cref="TokenPrinter.Print"/>, for avoiding a Roslyn tree walk.</summary>
	public SyntaxToken PreviousToken { get; set; }

	/// <summary>
	/// Shared trailer buffer for chain printing. Each <c>TryPrintChain</c> frame records its base
	/// index, appends to this list, and truncates back on exit — nested chains append past the outer
	/// frame's slice and clean up only what they added, so re-entrancy is safe.
	/// </summary>
	public List<SyntaxNode> TrailerBuffer { get; } = [];

	/// <summary>Tokens emitted verbatim because no printer handles their node yet.</summary>
	public int VerbatimTokens { get; set; }

	/// <summary>How deep the printer recursion currently is, so runaway nesting fails cleanly.</summary>
	public int Depth { get; set; }

	/// <summary>The first anchor register a broken binary expression's continuation lines use.</summary>
	/// <remarks>Above the trailing-comment and query registers, which are fixed.</remarks>
	private const int FirstContinuationRegister = 2;

	private int _continuationDepth;

	/// <summary>
	/// Claims an anchor register for one broken binary expression, nested inside any already claimed.
	/// </summary>
	/// <remarks>
	/// An aligned line packs its register below <see cref="Doc.AnchorOffsetShift"/> and its offset above
	/// it, so a register of 256 or more would corrupt the offset. Nothing here bounds the depth: the
	/// recursion limit in <see cref="Node"/> (200) fails first. Raising that limit needs a check here.
	/// </remarks>
	public int EnterContinuation() => FirstContinuationRegister + _continuationDepth++;

	/// <summary>Releases the register <see cref="EnterContinuation"/> claimed last.</summary>
	public void ExitContinuation() => _continuationDepth--;

	/// <summary>
	/// The register a case label's broken patterns and chains read their continuation lines against, instead of
	/// claiming their own, or -1 outside a case label.
	/// </summary>
	/// <remarks>
	/// dotnet format measures those lines from the line the <c>switch</c> starts on, not the label's
	/// own, so a label it re-indents leaves its continuation lines where they were.
	/// </remarks>
	public int CaseLabelContinuation { get; set; } = -1;

	private int _alignedTriviaPosition = -1;
	private int _alignedTriviaRegister;
	private int _alignedTriviaOffset;
	private bool _alignedTriviaElement;
	private bool _alignedTriviaAsWritten;

	/// <summary>
	/// Lines the comments ahead of <paramref name="token"/> up with it, on the continuation line an
	/// <see cref="DocArena.AlignedLine"/> with the same register and offset puts it on.
	/// </summary>
	/// <remarks>
	/// Matched on position, like <see cref="HeaderSkipTokenPosition"/>, because the token may be the
	/// first of an operand printed several printers further down.
	/// </remarks>
	/// <param name="token">The token whose leading comments to line up.</param>
	/// <param name="register">The anchor register the continuation line reads.</param>
	/// <param name="offset">The column offset the continuation line reads it with.</param>
	/// <param name="element">
	/// The token starts a collection or initializer element. dotnet format leaves a comment there on the
	/// element's line even directly under a trailing comment, which it aligns under elsewhere.
	/// </param>
	/// <param name="asWritten">
	/// Each comment keeps the column the author gave it rather than taking the token's, moved as far as the
	/// line <paramref name="register"/> reads moved: dotnet format leaves a comment between the elements of a
	/// collection or array initializer, or of a collection expression, where it was (issue #307).
	/// </param>
	public void AlignLeadingTrivia(SyntaxToken token, int register, int offset, bool element = false, bool asWritten = false)
	{
		_alignedTriviaPosition = token.SpanStart;
		_alignedTriviaRegister = register;
		_alignedTriviaOffset = offset;
		_alignedTriviaElement = element || asWritten;
		_alignedTriviaAsWritten = asWritten;
	}

	/// <summary>Consumes what <see cref="AlignLeadingTrivia"/> recorded, if it was for <paramref name="token"/>.</summary>
	public bool TryTakeLeadingTriviaAlignment(SyntaxToken token, out int register, out int offset, out bool element, out bool asWritten)
	{
		register = _alignedTriviaRegister;
		offset = _alignedTriviaOffset;
		element = _alignedTriviaElement;
		asWritten = _alignedTriviaAsWritten;
		if (_alignedTriviaPosition != token.SpanStart)
			return false;

		_alignedTriviaPosition = -1;
		return true;
	}

	private int _elementBracePosition = -1;
	private int _elementBraceRegister;

	/// <summary>
	/// Places the initializer brace <paramref name="brace"/> on its source line's offset from the line
	/// <paramref name="register"/> reads, for an element of a collection kept as the author broke it.
	/// </summary>
	/// <remarks>
	/// The element prints its own initializer several printers further down, so this is matched on
	/// position, like <see cref="AlignLeadingTrivia"/>.
	/// </remarks>
	public void AlignElementBrace(SyntaxToken brace, int register)
	{
		_elementBracePosition = brace.SpanStart;
		_elementBraceRegister = register;
	}

	/// <summary>Consumes what <see cref="AlignElementBrace"/> recorded, if it was for <paramref name="brace"/>.</summary>
	public bool TryTakeElementBraceAlignment(SyntaxToken brace, out int register)
	{
		register = _elementBraceRegister;
		if (_elementBracePosition != brace.SpanStart)
			return false;

		_elementBracePosition = -1;
		return true;
	}

	/// <summary>
	/// Benchmark-only: make unhandled nodes emit one document per token instead of one verbatim span
	/// per line.
	/// </summary>
	/// <remarks>
	/// The verbatim path is much cheaper than a real printer — a whole class body can collapse to a
	/// handful of documents. Timing a partially-covered formatter therefore flatters it. Setting this
	/// forces every token through the same per-token emission a finished printer would use, which
	/// gives an honest upper bound on the cost of full printer coverage. Output layout is meaningless
	/// in this mode; only its cost is.
	/// </remarks>
	public bool ExpandUnhandled { get; init; }

	/// <summary>
	/// When set, records how many tokens each unhandled <c>SyntaxKind</c> accounted for, so printer
	/// work can be aimed at whatever is actually costing coverage rather than guessed at.
	/// </summary>
	public Dictionary<int, int>? UnhandledByKind { get; init; }

	/// <summary>Share of tokens that went through a real printer. The number M2 exists to drive up.</summary>
	public double Coverage => PrintedTokens + VerbatimTokens == 0 ? 1 : (double)PrintedTokens / (PrintedTokens + VerbatimTokens);

	/// <summary>
	/// True when the two positions sit on the same source line, whatever the configuration says.
	/// </summary>
	/// <remarks>
	/// Private, which is the point. A printer deciding <em>where a line break goes</em> has to go through
	/// <see cref="AuthorBroke"/> or <see cref="AuthorJoined"/>, both of which answer "no evidence" under
	/// <c>csharp_keep_existing_linebreaks = false</c> so that the call site falls through to width. Leaving
	/// this reachable made that a review rule; hiding it makes it a compile error. Anything genuinely
	/// needing the raw answer — how far apart two comments are — reads <c>Text.Lines</c> itself, as
	/// <c>TokenPrinter</c> does.
	/// <para>
	/// One line lookup rather than two: <c>end</c> is on <c>start</c>'s line exactly when it falls inside that
	/// line's span, line break included — or sits at the very end of a last line that has no break.
	/// <c>TextLine.LineNumber</c> is itself another binary search, so comparing line numbers cost four.
	/// </para>
	/// </remarks>
	private bool OnSameLine(int start, int end)
	{
		// Most questions are about the few characters between two adjacent tokens — `, ` or ` (` —
		// where looking for a line break is far cheaper than a binary search over the line starts.
		if (start <= end && end - start <= ShortGap)
		{
			var gap = _source.AsSpan(start, end - start);
			var at = gap.IndexOfAny(LineBreaks);
			if (at < 0)
				return true;

			// A `\r\n` pair is one break, and the `\n` half still belongs to the line it ends.
			return gap[at] == '\r' && at == gap.Length - 1 && end < _source.Length && _source[end] == '\n';
		}

		var line = Text.Lines.GetLineFromPosition(start);
		return end >= line.Start && (end < line.EndIncludingLineBreak || (end == line.End && line.End == line.EndIncludingLineBreak));
	}

	/// <summary>The longest gap <see cref="OnSameLine"/> scans for a line break instead of looking its lines up.</summary>
	private const int ShortGap = 256;

	/// <summary>The characters <see cref="SourceText"/> ends a line on.</summary>
	private static readonly SearchValues<char> LineBreaks = SearchValues.Create("\r\n\u0085\u2028\u2029");

	/// <summary>The author put a break between these positions, and Curb honours it.</summary>
	/// <remarks>
	/// <para>
	/// One of the two doors onto the author's layout, and the reason they exist is
	/// <c>docs/layout-decisions.md</c>: a break rule may read layout the author owns and never layout
	/// Curb decides. Routing every such question through a named predicate is what makes the rule
	/// checkable — <c>OnSameLine</c> appearing in a break decision is now visible in review.
	/// </para>
	/// <para>
	/// False whenever <c>csharp_keep_existing_linebreaks</c> is off, so each call site falls through to
	/// the width-driven branch it already has. Which of the two predicates a site wants is decided by
	/// what it does with the answer, not by how the condition reads: a site that stays flat when the
	/// answer is true wants <see cref="AuthorJoined"/>.
	/// </para>
	/// </remarks>
	public bool AuthorBroke(int start, int end) => Options.KeepExistingLinebreaks && !OnSameLine(start, end);

	/// <summary>The author kept these positions on one line, and Curb honours it.</summary>
	/// <remarks>The other door; see <see cref="AuthorBroke"/>. Also false in deterministic mode.</remarks>
	public bool AuthorJoined(int start, int end) => Options.KeepExistingLinebreaks && OnSameLine(start, end);

	/// <summary>The columns one indent level occupies: a tab's width, or <c>indent_size</c> spaces.</summary>
	public int LevelColumns => Options.UseTabs ? Math.Max(1, Options.TabWidth) : Options.IndentSize;

	/// <summary>The indentation, in columns, of the source line holding <paramref name="position"/>.</summary>
	/// <remarks>Not a break decision, so it reads the source directly: it asks where a line starts, not whether it does.</remarks>
	public int SourceIndent(int position)
	{
		var line = Text.Lines.GetLineFromPosition(position);
		var tabWidth = Math.Max(1, Options.TabWidth);
		var columns = 0;
		for (var i = line.Start; i < line.End; i++)
		{
			var c = Text[i];
			if (c == ' ')
				columns++;
			else if (c == '\t')
				columns = columns - (columns % tabWidth) + tabWidth;
			else
				break;
		}

		return columns;
	}

	/// <summary>Blank lines between two positions, capped at one — runs of blank lines collapse.</summary>
	/// <remarks>
	/// A negative <paramref name="endOfPrevious"/> is the sentinel a caller uses for "nothing precedes
	/// this, an earlier step already forced its own exact separation" — <c>Printers.Separate</c> already
	/// special-cased it locally; guarding it here too means every other caller of
	/// <see cref="DeclarationSeparation"/>/<see cref="CodeSeparation"/> gets the same safety without
	/// having to know about the convention, rather than crashing on
	/// <c>SourceText.Lines.GetLineFromPosition(-1)</c>.
	/// </remarks>
	public int BlankLinesBetween(int endOfPrevious, int startOfNext)
	{
		if (endOfPrevious < 0 || startOfNext <= endOfPrevious)
			return 0;
		// Inside a suppressed region the trivia carries the author's blank lines itself.
		if (GapSuppressed(endOfPrevious, startOfNext))
			return 0;
		var previousLine = Text.Lines.IndexOf(endOfPrevious);
		var nextLine = Text.Lines.IndexOf(startOfNext);
		return Math.Max(0, nextLine - previousLine - 1);
	}

	/// <summary>
	/// How many blank lines to emit between two members, given what the author left and what the
	/// configuration asks for.
	/// </summary>
	/// <remarks>
	/// The author's count, raised to <paramref name="minimum"/> and capped at
	/// <c>csharp_keep_blank_lines_in_declarations</c>. Both default to leaving Curb where it was: a
	/// minimum of none and a cap of one, which is the collapsing it has always done.
	/// </remarks>
	public int DeclarationSeparation(int endOfPrevious, int startOfNext, int minimum = 0)
	{
		if (GapSuppressed(endOfPrevious, startOfNext))
			return 0;
		var written = BlankLinesBetween(endOfPrevious, startOfNext);
		return Math.Min(Math.Max(written, minimum), Options.KeepBlankLinesInDeclarations);
	}

	/// <summary>
	/// The same between statements, capped by <c>csharp_keep_blank_lines_in_code</c>, and — unlike
	/// <see cref="DeclarationSeparation"/> — also floored to 0 by default: block and control-transfer
	/// statements are the only two shapes of statement Curb has a positional opinion about, via
	/// <paramref name="minimum"/>.
	/// </summary>
	public int CodeSeparation(int endOfPrevious, int startOfNext, int minimum = 0)
	{
		if (GapSuppressed(endOfPrevious, startOfNext))
			return 0;
		var written = BlankLinesBetween(endOfPrevious, startOfNext);
		return Math.Min(Math.Max(written, minimum), Options.KeepBlankLinesInCode);
	}

	/// <summary>Emits <paramref name="count"/> blank lines.</summary>
	public void BlankLines(int count)
	{
		for (var i = 0; i < count; i++)
			Arena.HardLine();

		if (count > 0)
			BlankLineBeforeTrivia = true;
	}

	/// <summary>
	/// True when <see cref="BlankLines"/> wrote a blank line since the last token's leading trivia was printed,
	/// so a comment the source had directly under a trailing comment is no longer under it.
	/// </summary>
	/// <remarks>
	/// Read and cleared by <see cref="TokenPrinter.PrintLeadingTrivia"/>. Aligned to the trailing comment
	/// anyway, the comment kept that column across the blank line a separator added, and the next run, which
	/// no longer found it directly under the trailing comment, moved it to the member's column (issue #188).
	/// </remarks>
	public bool BlankLineBeforeTrivia { get; set; }
}

/// <summary>An unbraced body <c>when_multiline</c> may still have to brace once the printer has laid it out.</summary>
/// <param name="Key">Names the body, or the <c>if</c> chain it belongs to, whose members are braced together.</param>
/// <param name="HeaderStart">Start of the header's first token, or -1 when the header is one token.</param>
/// <param name="HeaderEnd">Start of the header's last token.</param>
/// <param name="BodyStart">Start of the body's first token.</param>
/// <param name="BodyEnd">Start of the body's last token.</param>
internal readonly record struct BraceCandidate(int Key, int HeaderStart, int HeaderEnd, int BodyStart, int BodyEnd);
