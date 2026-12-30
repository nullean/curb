using System.Buffers;

namespace Nullean.Curb.Documents;

/// <summary>
/// The pooled buffer documents are built into, plus the writer that builds them.
/// </summary>
/// <remarks>
/// <para>
/// Printers construct documents by opening and closing scopes rather than returning node objects.
/// Opening writes a placeholder and returns its index; closing patches that placeholder's subtree
/// length in place — the same trick a binary serialiser uses for length prefixes, and O(1).
/// </para>
/// <para>
/// One arena is reused for every file in a run: <see cref="Reset"/> sets a counter back to zero.
/// That is what keeps a whole-repository format at near-zero steady-state allocation.
/// </para>
/// </remarks>
internal sealed class DocArena
{
	private Doc[] _docs;
	private int _count;
	private ushort _nextGroupId = 1;

	/// <summary>Roughly how many document slots a character of source turns into, used to pre-size the buffer.</summary>
	private const double SlotsPerSourceChar = 0.3;

	public DocArena(int capacity = 1024) => _docs = ArrayPool<Doc>.Shared.Rent(Math.Max(capacity, 16));

	public int Count => _count;

	public ReadOnlySpan<Doc> Docs => _docs.AsSpan(0, _count);

	public Doc this[int index] => _docs[index];

	/// <summary>Clears the arena for reuse, optionally pre-sizing for a source of the given length.</summary>
	public void Reset(int sourceLength = 0)
	{
		_count = 0;
		_nextGroupId = 1;
		_watchedCount = 0;
		_externalTexts?.Clear();

		var wanted = (int)(sourceLength * SlotsPerSourceChar);
		if (wanted > _docs.Length)
			Grow(wanted);
	}

	private int[] _watched = [];
	private int _watchedCount;

	/// <summary>Source offsets whose output line the caller wants to know after printing, in no particular order.</summary>
	internal ReadOnlySpan<int> Watched => _watched.AsSpan(0, _watchedCount);

	/// <summary>
	/// Asks the printer to remember the output line the source text starting at <paramref name="offset"/> lands on.
	/// </summary>
	/// <remarks>
	/// A decision that depends on how the printer laid something out, such as whether a body wrapped, cannot be
	/// taken while the document is built. The caller watches the positions it will need, prints, and reads the
	/// answers back with <c>DocPrinter.WatchedLine</c>. Costs nothing for a file that watches nothing.
	/// </remarks>
	public void Watch(int offset)
	{
		if (_watchedCount == _watched.Length)
			Array.Resize(ref _watched, Math.Max(16, _watched.Length * 2));
		_watched[_watchedCount++] = offset;
	}

	/// <summary>Allocates a fresh group id. Ids are dense so the printer can map them to modes with an array.</summary>
	public ushort NextGroupId() => _nextGroupId++;

	// ---- leaves ---------------------------------------------------------------------------------

	/// <summary>Emits a span of the original source verbatim.</summary>
	public void SourceText(int offset, int length, DocFlags flags = DocFlags.None) => Add(new Doc(DocKind.SrcText, a: offset, b: length, flags: flags));

	/// <summary>Emits one of the fixed <see cref="SyntheticText"/> strings.</summary>
	public void Synthetic(int id) => Add(new Doc(DocKind.SynText, a: id));

	/// <summary>Text the configuration supplied, such as a <c>file_header_template</c> line.</summary>
	public void ExternalText(string text)
	{
		_externalTexts ??= [];
		_externalTexts.Add(text);
		Add(new Doc(DocKind.ExternalText, a: _externalTexts.Count - 1));
	}

	/// <summary>Emits a header comment line: <c>// </c> and the text, or a bare <c>//</c> when empty.</summary>
	public void HeaderLine(string text) => ExternalText(text.Length == 0 ? "//" : "// " + text);

	private List<string>? _externalTexts;

	/// <summary>The configuration-supplied strings this document references.</summary>
	public IReadOnlyList<string> ExternalTexts => (IReadOnlyList<string>?)_externalTexts ?? [];

	/// <summary>A space when flat, a newline when broken.</summary>
	public void Line(DocFlags flags = DocFlags.None) => AddLine(LineType.Normal, flags);

	/// <summary>Nothing when flat, a newline when broken.</summary>
	public void SoftLine(DocFlags flags = DocFlags.None) => AddLine(LineType.Soft, flags);

	/// <summary>Always a newline; forces enclosing groups to break.</summary>
	public void HardLine(DocFlags flags = DocFlags.None) => AddLine(LineType.Hard, flags);

	/// <summary>The hard line that ends a trailing <c>//</c> comment.</summary>
	/// <remarks>
	/// The comment has to end its line, but the printer that owns the token usually breaks after it
	/// too, and two breaks open a blank line that the next run then preserves. Each printer used to
	/// guard its own break against that, and every list, attribute and argument printer that did not
	/// grew a blank line after a commented element. This break instead tells the layout printer that
	/// the next break, whoever emits it, is the same one: that break reuses the line and only
	/// re-indents it.
	/// </remarks>
	public void LineCommentBreak(DocFlags flags = DocFlags.None) => Add(new Doc(DocKind.Line, a: (int)LineType.Hard, b: Doc.EndsLineComment, flags: flags));

	/// <summary>
	/// Keeps the text at <paramref name="sourceOffset"/> against what was just written, as the source
	/// has it. See <see cref="SyntheticText.Glue"/>.
	/// </summary>
	public void GlueTo(int sourceOffset) => Add(new Doc(DocKind.SynText, a: SyntheticText.Glue, b: sourceOffset));

	/// <summary>Always a newline emitted at column 0, for content that must not be re-indented.</summary>
	public void LiteralLine(DocFlags flags = DocFlags.None) => AddLine(LineType.Literal, flags);

	/// <summary>
	/// A literal line that reproduces the ending the source had here rather than the configured one.
	/// </summary>
	/// <remarks>
	/// For newlines that are part of a string literal's value. A raw or verbatim string's line
	/// endings are content: rewriting them changes the string the program builds, and changes the
	/// token's own text, which is why the re-parse comparer reports it as a changed token.
	/// </remarks>
	public void SourceLine(bool crLf) => Add(new Doc(DocKind.Line, a: (int)LineType.Literal, b: crLf ? Doc.CrLfEnding : Doc.LfEnding));

	/// <summary>
	/// A newline, but only when the group <paramref name="groupId"/> names ended up broken.
	/// </summary>
	/// <remarks>
	/// The third of the aimed primitives, and the one a construct needs when its choice is between a
	/// real break and none — where <see cref="IfBreak"/> cannot help, because a hard line inside the
	/// branch that is *not* taken still forces every enclosing group to break: break propagation
	/// prefix-sums the whole subtree and cannot know which branch will print.
	///
	/// Emitting nothing when the named group is flat is the point: this is the difference between
	/// putting a brace on its own line and leaving it where it is.
	/// </remarks>
	public void LineIfBroken(ushort groupId, DocFlags flags = DocFlags.None) => AddLine(LineType.Hard, flags, groupId);

	/// <summary>Forces every enclosing group to break without emitting anything.</summary>
	public void BreakParent() => Add(new Doc(DocKind.BreakParent));

	/// <summary>Trims trailing whitespace already written.</summary>
	public void Trim() => Add(new Doc(DocKind.Trim));

	private void AddLine(LineType type, DocFlags flags, ushort groupId = 0) => Add(new Doc(DocKind.Line, a: (int)type, flags: flags, groupId: groupId));

	// ---- scopes ---------------------------------------------------------------------------------

	public DocScope Concat() => Open(new Doc(DocKind.Concat));

	public DocScope Group(ushort groupId = 0) => Open(new Doc(DocKind.Group, groupId: groupId));

	/// <summary>Opens a named group only when <paramref name="condition"/> holds.</summary>
	/// <remarks>Writes no document at all otherwise, so a construct nobody aims at costs nothing.</remarks>
	public DocScope GroupIf(bool condition, ushort groupId) => condition ? Group(groupId) : default;

	public DocScope ConditionalGroup(ushort groupId = 0) => Open(new Doc(DocKind.ConditionalGroup, groupId: groupId));

	/// <summary>
	/// Opens a <see cref="DocKind.Fill"/>. Write alternating <see cref="FillScope.Item"/> and
	/// <see cref="FillScope.Separator"/> children, item first, ending on an item.
	/// </summary>
	/// <remarks>
	/// Unlike <see cref="Group"/>, which is all-flat-or-all-broken, a fill measures each item and the
	/// pair it forms with the one after it independently, so a list packs as many items onto a line as
	/// fit and only breaks where the next one would not — <c>csharp_wrap_*_style = wrap_if_long</c>.
	/// </remarks>
	public FillScope Fill()
	{
		var index = _count;
		Add(new Doc(DocKind.Fill));
		return new FillScope(this, index);
	}

	/// <summary>Shifts the subtree by <paramref name="levels"/>, which may be negative.</summary>
	public DocScope Indent(int levels = 1) => Open(new Doc(DocKind.Indent, b: levels));

	/// <summary>Places the subtree at column 0 regardless of the enclosing indent.</summary>
	public DocScope IndentToRoot() => Open(new Doc(DocKind.Indent, b: Doc.IndentToRoot));

	/// <summary>Opens an indent scope only when <paramref name="condition"/> holds.</summary>
	/// <remarks>
	/// Writes no document at all when the condition is false, so an option that is off costs nothing
	/// — which matters for the several brace sites that consult csharp_indent_braces, since almost
	/// nobody turns it on and every one of them is on the hot path.
	/// </remarks>
	public DocScope IndentIf(bool condition, int levels = 1) => condition ? Indent(levels) : default;

	/// <summary>
	/// Opens an indent scope only when the group <paramref name="groupId"/> names ends up broken.
	/// </summary>
	/// <remarks>
	/// The conditional half of an <c>IfBreak</c> without its duplication: an <c>IfBreak</c> has to
	/// hold both renderings of whatever it wraps, so indenting a large subtree that way would build
	/// it into the arena twice. This wraps it once and shifts it, or does not.
	///
	/// The group has to be one the printer reaches first — a parameter list ahead of the arrow body
	/// that hangs off it — since a mode is only known once its group has been entered.
	/// </remarks>
	public DocScope IndentIfBroken(ushort groupId, int levels = 1) => Open(new Doc(DocKind.Indent, b: levels, groupId: groupId));

	/// <summary>Captures the current output column into <paramref name="register"/>.</summary>
	public void Anchor(int register) => Add(new Doc(DocKind.Anchor, a: register, b: Doc.AnchorAtColumn));

	/// <summary>
	/// Captures into <paramref name="register"/> how far the line the output is on has moved from its
	/// source position — see <see cref="Doc.AnchorAtLineShift"/>.
	/// </summary>
	/// <remarks>
	/// For a continuation that keeps the offset the author gave it from the line its construct started
	/// on: an <see cref="AlignedLine"/> reading the register with the continuation's source indent as
	/// its offset lands where <c>dotnet format</c> would leave it.
	/// </remarks>
	public void LineShiftAnchor(int register) => Add(new Doc(DocKind.Anchor, a: register, b: Doc.AnchorAtLineShift));

	/// <summary>
	/// Captures into <paramref name="register"/> a shift of zero — see <see cref="Doc.AnchorAtSourceColumn"/>.
	/// </summary>
	/// <remarks>
	/// For lines <c>dotnet format</c> leaves at the column the author gave them however far the line above
	/// moved: an <see cref="AlignedLine"/> reading the register with a line's source indent as its offset
	/// writes that indent back.
	/// </remarks>
	public void SourceColumnAnchor(int register) => Add(new Doc(DocKind.Anchor, a: register, b: Doc.AnchorAtSourceColumn));

	/// <summary>
	/// Captures into <paramref name="register"/> the indent of the output line, already written, that
	/// starts with the source text at <paramref name="position"/> — see <see cref="Doc.AnchorAtSourceLine"/>.
	/// </summary>
	/// <remarks>
	/// For a break that lands at the indent of the line an enclosing construct starts on, however
	/// deep the scope it is printed from.
	/// </remarks>
	public void SourceLineAnchor(int register, int position) => Add(new Doc(DocKind.Anchor, a: register, b: Doc.AnchorAtSourceLine(position)));

	/// <summary>
	/// Captures into <paramref name="register"/> the indent of the output line, already written, that holds
	/// the source text at <paramref name="position"/> — see <see cref="Doc.AnchorAtContainingLine"/>.
	/// </summary>
	public void ContainingLineAnchor(int register, int position) => Add(new Doc(DocKind.Anchor, a: register, b: Doc.AnchorAtContainingLine(position)));

	/// <summary>
	/// A hard break that indents to a column captured by <see cref="Anchor"/>, shifted by
	/// <paramref name="offset"/> columns. A register <see cref="LineShiftAnchor"/> left unset breaks to
	/// the enclosing indent instead.
	/// </summary>
	public void AlignedLine(int register, int offset = 0) =>
		Add(new Doc(DocKind.Line, a: (int)LineType.Hard, b: register | (offset << Doc.AnchorOffsetShift), flags: DocFlags.AlignToAnchor));

	/// <summary>
	/// Shifts the subtree so its lines sit as far in from the column an <see cref="AlignedLine"/> with
	/// the same <paramref name="register"/> and <paramref name="offset"/> lands on as they would from the
	/// enclosing indent. A register <see cref="LineShiftAnchor"/> left unset shifts nothing.
	/// </summary>
	/// <remarks>
	/// Prettier's <c>align</c>, for an operand that follows an aligned break: without it the operand's
	/// own lines — an initializer's braces, a call's arguments — fell back to the enclosing indent,
	/// to the left of the line they belong to.
	/// </remarks>
	public DocScope AlignedIndent(int register, int offset) =>
		Open(new Doc(DocKind.Indent, b: register | (offset << Doc.AnchorOffsetShift), flags: DocFlags.AlignToAnchor));

	/// <summary>
	/// A break opportunity that lands on a captured column when it is taken, and is a space when it
	/// is not.
	/// </summary>
	/// <remarks>
	/// The soft half of <see cref="AlignedLine"/>. A query whose clauses fit stays on one line; one
	/// that does not gets them under the <c>from</c>, which is where dotnet format puts them however
	/// the break came about.
	/// </remarks>
	public void AlignedBreakOpportunity(int register) => Add(new Doc(DocKind.Line, a: (int)LineType.Normal, b: register, flags: DocFlags.AlignToAnchor));

	public DocScope ForceFlat() => Open(new Doc(DocKind.ForceFlat));

	/// <summary>Opens a force-flat scope only when <paramref name="condition"/> holds.</summary>
	public DocScope ForceFlatIf(bool condition) => condition ? ForceFlat() : default;

	public DocScope AlwaysFits() => Open(new Doc(DocKind.AlwaysFits));

	/// <summary>
	/// Opens an <see cref="DocKind.IfBreak"/>. Write exactly two branches inside it, flat first,
	/// each via <see cref="IfBreakScope.Branch"/>.
	/// </summary>
	public IfBreakScope IfBreak(ushort groupId = 0)
	{
		var index = _count;
		Add(new Doc(DocKind.IfBreak, groupId: groupId));
		return new IfBreakScope(this, index);
	}

	private DocScope Open(Doc doc)
	{
		var index = _count;
		Add(doc);
		return new DocScope(this, index);
	}

	internal void Close(int index)
	{
		var doc = _docs[index];
		var length = _count - index;

		if (doc.Kind is DocKind.Concat or DocKind.ConditionalGroup or DocKind.Fill)
		{
			// Count direct children by walking the subtree one child at a time.
			var children = 0;
			for (var i = index + 1; i < _count; i += _docs[i].Length)
				children++;
			_docs[index] = new Doc(doc.Kind, length, doc.A, children, doc.GroupId, doc.Flags);
			return;
		}

		_docs[index] = doc.WithLength(length);
	}

	internal void CloseIfBreak(int index)
	{
		var flatLength = _count > index + 1 ? _docs[index + 1].Length : 0;
		_docs[index] = _docs[index].WithLength(_count - index).WithA(flatLength);
	}

	private void Add(Doc doc)
	{
		if (_count == _docs.Length)
			Grow(_docs.Length * 2);
		_docs[_count++] = doc;
	}

	private void Grow(int capacity)
	{
		var next = ArrayPool<Doc>.Shared.Rent(capacity);
		_docs.AsSpan(0, _count).CopyTo(next);
		ArrayPool<Doc>.Shared.Return(_docs);
		_docs = next;
	}
}

/// <summary>Closes a document scope, patching its subtree length, when disposed.</summary>
internal readonly struct DocScope(DocArena arena, int index) : IDisposable
{
	/// <summary>A default scope holds no arena — see <see cref="DocArena.IndentIf"/> — and closes nothing.</summary>
	public void Dispose() => arena?.Close(index);
}

/// <summary>Writes the two branches of an <see cref="DocKind.IfBreak"/>. Flat branch first.</summary>
internal readonly struct IfBreakScope(DocArena arena, int index) : IDisposable
{
	/// <summary>Opens one branch. Call twice: first the flat branch, then the broken one.</summary>
	public DocScope Branch() => arena.Concat();

	public void Dispose() => arena.CloseIfBreak(index);
}

/// <summary>
/// Writes the alternating item/separator children of a <see cref="DocKind.Fill"/>.
/// </summary>
/// <remarks>
/// <see cref="Item"/> and <see cref="Separator"/> are identical scopes — the printer tells them apart
/// by position, not by kind — so the two names exist only to make a call site read as what it means.
/// </remarks>
internal readonly struct FillScope(DocArena arena, int index) : IDisposable
{
	/// <summary>One item: the content that gets packed onto a line.</summary>
	public DocScope Item() => arena.Concat();

	/// <summary>What sits between two items — typically a comma or operator plus a break opportunity.</summary>
	public DocScope Separator() => arena.Concat();

	public void Dispose() => arena.Close(index);
}
