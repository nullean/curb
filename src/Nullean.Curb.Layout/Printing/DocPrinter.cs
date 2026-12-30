using Nullean.Curb.Documents;

namespace Nullean.Curb.Printing;

/// <summary>
/// Lays a document arena out into text.
/// </summary>
/// <remarks>
/// <para>
/// Because documents are stored in preorder, printing is a single forward walk over the array with a
/// stack of <i>scopes</i> rather than a stack of pending commands: a scope records where a region
/// ends and what indent and mode apply inside it, and is popped when the cursor passes its end.
/// Nothing is pushed per child, and the walk has perfect locality.
/// </para>
/// <para>
/// A scope may also carry a resume point, which is how constructs that emit only one of several
/// branches — <see cref="DocKind.IfBreak"/> and <see cref="DocKind.ConditionalGroup"/> — skip the
/// branches they did not take.
/// </para>
/// </remarks>
internal sealed class DocPrinter<TLanguage> where TLanguage : struct, ILayoutLanguage
{
	private readonly struct Scope(int end, int indent, PrintMode mode, int resume, bool suppressWidth, int align)
	{
		public readonly int End = end;
		public readonly int Indent = indent;
		public readonly PrintMode Mode = mode;

		/// <summary>Columns on top of <see cref="Indent"/>'s levels, set by an aligned indent; may be negative.</summary>
		public readonly int Align = align;

		/// <summary>Where to continue once this scope closes, or -1 to just carry on.</summary>
		public readonly int Resume = resume;

		/// <summary>Inside an <see cref="DocKind.AlwaysFits"/>: emit, but do not count toward the width.</summary>
		public readonly bool SuppressWidth = suppressWidth;
	}

	private readonly BreakPropagation _breaks = new();
	private Scope[] _scopes = new Scope[64];
	private PrintMode[] _groupModes = new PrintMode[64];
	private int _depth;

	private DocArena _arena = null!;
	private ReadOnlyMemory<char> _source;
	private OutputBuffer _output = null!;
	private Indenter _indenter = null!;
	private string _endOfLine = "\n";
	private int _width;
	private int _column;
	private int _tabWidth = 4;
	private bool _useTabs;
	private bool _trimTrailingWhitespace;

	/// <summary>Columns captured by <see cref="DocKind.Anchor"/>, read back by an aligned break.</summary>
	private int[] _anchors = new int[8];

	/// <summary>
	/// Line-shift registers anchored before the current line had any text, waiting for its first.
	/// </summary>
	private int[] _pendingAnchors = new int[8];
	private int _pendingAnchorCount;

	/// <summary>Whether the current line has had any text written to it.</summary>
	private bool _lineOpen;

	/// <summary>Where in the source the current line's first text came from, or -1 if it was synthetic.</summary>
	private int _lineSource;

	/// <summary>Where in the output the current line's first text was written.</summary>
	private int _lineOutputStart;

	/// <summary>
	/// For each line written so far whose first text came from the source: where in the source that
	/// text starts, and the line's indent in columns. Read back by a source-line anchor.
	/// </summary>
	/// <remarks>
	/// A line whose first text was synthetic, such as the <c>=&gt;</c> of an expression body a conversion
	/// wrote, is recorded at its first source text instead, with its indent complemented so that only
	/// <see cref="IndentOfLineContaining"/> answers from it.
	/// </remarks>
	private int[] _lineStarts = new int[256];
	private int[] _lineIndents = new int[256];
	private int _lineCount;

	/// <summary>The indent of the current line while it holds synthetic text and no source text yet, or -1.</summary>
	private int _syntheticLineIndent = -1;

	/// <summary>
	/// The source offsets <see cref="DocArena.Watch"/> asked about, sorted and distinct, and the output line each
	/// landed on, or -1 for one whose text was never printed as its own run of source.
	/// </summary>
	private int[] _watchPositions = new int[16];
	private int[] _watchLines = new int[16];
	private int _watchCount;

	/// <summary>How far the output has been scanned for line breaks, and how many it held.</summary>
	private int _watchScanned;
	private int _watchScannedLines;

	// --- round-trip risk tracking ------------------------------------------------------------
	private int _lastSourceEnd;
	private bool _lineMustEnd;

	/// <summary>
	/// True from the break that ends a trailing <c>//</c> comment until anything else is written.
	/// </summary>
	/// <remarks>
	/// The next break in that window is the same break as the comment's, so it re-indents the line
	/// the comment opened instead of opening another. See <see cref="DocArena.LineCommentBreak"/>.
	/// </remarks>
	private bool _lineCommentBroke;

	/// <summary>A <see cref="SyntheticText.MergingSpace"/> not yet written.</summary>
	private bool _pendingSpace;

	/// <summary>
	/// The source offset a <see cref="SyntheticText.Glue"/> holds the next text against, or -1.
	/// </summary>
	/// <remarks>
	/// Until the next text, a space is held back as pending rather than written. If that text starts
	/// at this offset the space is dropped, and otherwise it is written as usual.
	/// </remarks>
	private int _gluedTo = -1;

	/// <summary>
	/// True when this document could have changed the token stream, so the output is worth
	/// re-parsing.
	/// </summary>
	/// <remarks>
	/// Re-parsing every file to prove nothing broke doubles the cost of a run. But the only damage
	/// re-parsing can find is a changed token boundary, and the printer knows where that risk is: it
	/// happens when two things separated in the source come out adjacent, with characters that lex
	/// together. Tracking that during printing costs a comparison per emitted run and lets the
	/// expensive check become a targeted fallback rather than a blanket tax.
	/// </remarks>
	public bool RoundTripAtRisk { get; private set; }

	public void Print(DocArena arena, ReadOnlyMemory<char> source, in LayoutOptions options, OutputBuffer output)
	{
		_arena = arena;
		_source = source;
		_output = output;
		_indenter = new Indenter(options.UseTabs, options.IndentSize, options.TabWidth);
		_tabWidth = Math.Max(1, options.TabWidth);
		_useTabs = options.UseTabs;
		_endOfLine = options.ResolveEndOfLine();
		_width = options.MaxLineLength;
		_trimTrailingWhitespace = options.TrimTrailingWhitespace;
		_column = 0;
		_depth = 0;
		_lastSourceEnd = -1;
		_lineMustEnd = false;
		_lineCommentBroke = false;
		_pendingSpace = false;
		_gluedTo = -1;
		_lineOpen = false;
		_pendingAnchorCount = 0;
		_lineCount = 0;
		_syntheticLineIndent = -1;
		RoundTripAtRisk = false;
		PrepareWatches(arena);

		_breaks.Run(arena);
		EnsureGroupModes(arena.Count);

		RunSegment(0, arena.Count, 0, 0, PrintMode.Break, false);

		// insert_final_newline terminates the last line; a file with no lines has nothing to
		// terminate, so an empty result stays empty rather than becoming a lone newline.
		if (options.InsertFinalNewLine && output.Length > 0)
		{
			if (options.KeepTrailingNewLines)
				output.EnsureTrailingNewLine(_endOfLine);
			else
				output.EnsureSingleTrailingNewLine(_endOfLine);
		}
		else
			output.RemoveTrailingNewLines();
	}

	/// <summary>
	/// The zero-based output line the source text starting at <paramref name="offset"/> was printed on, or -1 when
	/// nothing was asked about it or it was never printed as a run of its own.
	/// </summary>
	/// <remarks>Only meaningful after <see cref="Print"/>, for an offset given to <see cref="DocArena.Watch"/> beforehand.</remarks>
	public int WatchedLine(int offset)
	{
		var index = _watchCount == 0 ? -1 : Array.BinarySearch(_watchPositions, 0, _watchCount, offset);
		return index < 0 ? -1 : _watchLines[index];
	}

	private void PrepareWatches(DocArena arena)
	{
		var watched = arena.Watched;
		_watchCount = 0;
		_watchScanned = 0;
		_watchScannedLines = 0;
		if (watched.IsEmpty)
			return;

		if (_watchPositions.Length < watched.Length)
		{
			_watchPositions = new int[watched.Length];
			_watchLines = new int[watched.Length];
		}

		watched.CopyTo(_watchPositions);
		Array.Sort(_watchPositions, 0, watched.Length);

		// Distinct, so a binary search finds the one slot an offset owns.
		var distinct = 0;
		for (var i = 0; i < watched.Length; i++)
		{
			if (distinct > 0 && _watchPositions[distinct - 1] == _watchPositions[i])
				continue;
			_watchPositions[distinct] = _watchPositions[i];
			_watchLines[distinct++] = -1;
		}

		_watchCount = distinct;
	}

	/// <summary>Records the line a watched run of source text starts on, the first time it is printed.</summary>
	/// <remarks>
	/// The output is append-only apart from trailing whitespace, so each line break is counted once: a watch asks
	/// only for the breaks since the one before it.
	/// </remarks>
	private void NoteWatched(int offset)
	{
		var index = Array.BinarySearch(_watchPositions, 0, _watchCount, offset);
		if (index < 0 || _watchLines[index] >= 0)
			return;

		var written = _output.Written;
		var at = Math.Max(written.Length, _watchScanned);
		if (at > _watchScanned)
		{
			_watchScannedLines += written[_watchScanned..at].Count('\n');
			_watchScanned = at;
		}

		_watchLines[index] = _watchScannedLines;
	}

	/// <summary>
	/// Walks <c>[start, end)</c> under one freshly pushed scope, and returns once that scope has
	/// closed.
	/// </summary>
	/// <remarks>
	/// The whole document is one call from <see cref="Print"/> with <c>[0, count)</c>. A construct that
	/// needs to make more than one flat-or-broken decision within itself — today, only
	/// <see cref="PrintFill"/> — calls back in in for one child at a time instead, which is safe because
	/// scopes are a stack: pushing more on top while an outer call is still on it is exactly what a
	/// stack is for, and <paramref name="start"/>/<paramref name="end"/> bound each call to its own
	/// slice of the arena regardless of how deep it is nested.
	/// </remarks>
	private void RunSegment(int start, int end, int indent, int align, PrintMode mode, bool suppressWidth)
	{
		var baseDepth = _depth;
		Push(new Scope(end, indent, mode, -1, suppressWidth, align));

		var i = start;
		while (i < end)
		{
			// Close every scope the cursor has passed, honouring resume points as we go. Bounded to
			// this call's own scopes: an outer call's scopes below baseDepth are none of this one's
			// business, and closing past them would pop a scope this call never pushed.
			while (_depth > baseDepth + 1 && i >= _scopes[_depth - 1].End)
			{
				var closed = _scopes[--_depth];
				if (closed.Resume > i)
					i = closed.Resume;
			}

			if (i >= end)
				break;

			var scope = _scopes[_depth - 1];
			var doc = _arena[i];

			switch (doc.Kind)
			{
				case DocKind.Null:
				case DocKind.BreakParent:
				case DocKind.Concat:
					i++;
					break;

				case DocKind.SrcText:
					{
						var text = _source.Span.Slice(doc.A, doc.B);
						if (_gluedTo >= 0)
						{
							if (_gluedTo == doc.A)
								_pendingSpace = false;
							_gluedTo = -1;
						}

						if (!_lineOpen)
							OpenLine(text, doc.A);
						else if (_syntheticLineIndent >= 0)
							RecordLine(doc.A, ~_syntheticLineIndent);
						// Before the weld check, which reads the character this text lands after.
						WritePendingSpace(text, scope.SuppressWidth);
						TrackRoundTripRisk(doc, text);
						if (_watchCount != 0)
							NoteWatched(doc.A);
						Emit(text, doc.Flags, scope.SuppressWidth);
						_lastSourceEnd = doc.A + doc.B;
						i++;
						break;
					}

				case DocKind.SynText:
					// A space meant to follow the token on its own line has nothing left to separate:
					// the comment's break already wrote the next line's indent. Written anyway, it
					// pushed a `{` under csharp_new_line_before_open_brace = none one column right.
					if (_lineCommentBroke && doc.A is SyntheticText.Space or SyntheticText.MergingSpace)
					{
						i++;
						break;
					}

					if (doc.A == SyntheticText.Glue)
					{
						_gluedTo = doc.B;
						_pendingSpace = false;
					}
					else if (doc.A == SyntheticText.MergingSpace || (doc.A == SyntheticText.Space && _gluedTo >= 0))
						_pendingSpace = true;
					else
					{
						if (!_lineOpen)
							OpenLine(TLanguage.SyntheticTable[doc.A], -1);
						Emit(TLanguage.SyntheticTable[doc.A], doc.Flags, scope.SuppressWidth);
					}
					i++;
					break;

				case DocKind.ExternalText:
					if (!_lineOpen)
						OpenLine(_arena.ExternalTexts[doc.A], -1);
					Emit(_arena.ExternalTexts[doc.A], doc.Flags, scope.SuppressWidth);
					i++;
					break;

				case DocKind.Anchor:
					if (doc.A >= _anchors.Length)
						Array.Resize(ref _anchors, Math.Max(doc.A + 1, _anchors.Length * 2));
					if (doc.B == Doc.AnchorAtColumn)
						_anchors[doc.A] = OutputColumn();
					else if (doc.B == Doc.AnchorAtSourceColumn)
						_anchors[doc.A] = 0;
					else if (doc.B < 0)
						_anchors[doc.A] = IndentOfLineStartingAt(Doc.SourceLinePosition(doc.B));
					else if (doc.B > Doc.AnchorAtLineShift)
						_anchors[doc.A] = IndentOfLineContaining(Doc.ContainingLinePosition(doc.B));
					else if (_lineOpen)
						_anchors[doc.A] = LineShift(anchoredAtLineStart: false);
					else
					{
						// Nothing on the line yet says which source line it is; the first text will.
						_anchors[doc.A] = Doc.AnchorUnset;
						if (_pendingAnchorCount == _pendingAnchors.Length)
							Array.Resize(ref _pendingAnchors, _pendingAnchors.Length * 2);
						_pendingAnchors[_pendingAnchorCount++] = doc.A;
					}

					i++;
					break;

				case DocKind.Trim:
					_pendingSpace = false;
					_gluedTo = -1;
					_column -= _output.TrimTrailingWhitespace();
					i++;
					break;

				case DocKind.Line:
					PrintLine(doc, scope);
					i++;
					break;

				case DocKind.Indent:
					{
						// An indent aimed at another group applies only when that group broke. A
						// group the walk has not reached has no mode, and an indent nobody asked for
						// is the safer of the two answers.
						if (doc.GroupId != 0 && _groupModes[doc.GroupId] != PrintMode.Break)
						{
							Push(new Scope(i + doc.Length, scope.Indent, scope.Mode, -1, scope.SuppressWidth, scope.Align));
							i++;
							break;
						}

						if (doc.Flags.HasFlag(DocFlags.AlignToAnchor))
						{
							// The subtree's lines sit as far in from the column an aligned break with
							// the same register and offset lands on as they would from the indent:
							// Prettier's align, with the width only known at print time.
							var anchor = _anchors[doc.B & ((1 << Doc.AnchorOffsetShift) - 1)];
							var shift = anchor == Doc.AnchorUnset
								? scope.Align
								: Math.Max(0, anchor + (doc.B >> Doc.AnchorOffsetShift)) - _indenter.ColumnsFor(scope.Indent);
							Push(new Scope(i + doc.Length, scope.Indent, scope.Mode, -1, scope.SuppressWidth, shift));
							i++;
							break;
						}

						if (doc.B == Doc.IndentToRoot)
						{
							Push(new Scope(i + doc.Length, 0, scope.Mode, -1, scope.SuppressWidth, 0));
							i++;
							break;
						}

						Push(new Scope(i + doc.Length, Math.Max(0, scope.Indent + doc.B), scope.Mode, -1, scope.SuppressWidth, scope.Align));
						i++;
						break;
					}

				case DocKind.ForceFlat:
					Push(new Scope(i + doc.Length, scope.Indent, PrintMode.ForceFlat, -1, scope.SuppressWidth, scope.Align));
					i++;
					break;

				case DocKind.AlwaysFits:
					Push(new Scope(i + doc.Length, scope.Indent, scope.Mode, -1, true, scope.Align));
					i++;
					break;

				case DocKind.Group:
					{
						var groupMode = ResolveGroupMode(i, doc, scope);
						if (doc.GroupId != 0)
							_groupModes[doc.GroupId] = groupMode;
						Push(new Scope(i + doc.Length, scope.Indent, groupMode, -1, scope.SuppressWidth, scope.Align));
						i++;
						break;
					}

				case DocKind.ConditionalGroup:
					{
						var chosen = ChooseOption(i, doc, scope);
						var conditionalMode = _breaks.IsBroken(i) ? PrintMode.Break : PrintMode.Flat;
						if (doc.GroupId != 0)
							_groupModes[doc.GroupId] = conditionalMode;

						Push(new Scope(chosen + _arena[chosen].Length, scope.Indent, conditionalMode, i + doc.Length, scope.SuppressWidth, scope.Align));
						i = chosen;
						break;
					}

				case DocKind.IfBreak:
					{
						var targetBroken = doc.GroupId != 0 ? _groupModes[doc.GroupId] == PrintMode.Break : scope.Mode == PrintMode.Break;

						var flatStart = i + 1;
						var breakStart = flatStart + doc.A;
						var chosen = targetBroken ? breakStart : flatStart;

						Push(new Scope(chosen + _arena[chosen].Length, scope.Indent, scope.Mode, i + doc.Length, scope.SuppressWidth, scope.Align));
						i = chosen;
						break;
					}

				case DocKind.Fill:
					PrintFill(i, doc, scope);
					i += doc.Length;
					break;

				default:
					// Every DocKind is handled above, so this is unreachable today. It throws rather
					// than skipping so that a kind added later fails loudly here instead of being
					// silently dropped from the output.
					throw new InvalidOperationException($"doc {i} has unhandled kind {doc.Kind}");
			}
		}

		// Pop back to where this call started. The loop above only pops scopes strictly finished
		// before `end`; the one pushed here closes exactly at `end`, so it — and, defensively, anything
		// still open under it — is popped explicitly rather than by one more iteration that never runs.
		_depth = baseDepth;
	}

	/// <summary>
	/// Packs a <see cref="DocKind.Fill"/>'s alternating item/separator children onto a line, breaking a
	/// separator only when the pair it joins would not fit.
	/// </summary>
	/// <remarks>
	/// <para>
	/// The decision is the same one Prettier's <c>fill</c> makes, adapted to run incrementally rather
	/// than by recursing on "the rest": for every item but the last, measure the item together with its
	/// trailing separator and the item after it (<c>pairFits</c>). If that fits, both print flat — the
	/// separator stays a space. If not, the separator breaks, and the item alone still prints flat when
	/// it fits by itself; only an item that does not even fit alone prints broken.
	/// </para>
	/// <para>
	/// <see cref="Fits"/> already measures "flat here, then whatever follows up to the next real break"
	/// — exactly what a fill decision needs — so no new measurement primitive was needed, only this
	/// orchestration. Reusing it for a range that does not start where the enclosing scope's own
	/// candidate started is why <see cref="Fits"/> takes explicit bounds rather than reading them off
	/// the scope.
	/// </para>
	/// </remarks>
	private void PrintFill(int index, in Doc doc, in Scope scope)
	{
		var end = index + doc.Length;

		// Already decided flat, or no width to exceed, and nothing inside forces a break regardless:
		// every item and separator prints flat without spending a Fits call on each pair — the same
		// short-circuit ResolveGroupMode takes for a nested group. Guarded on HasHardBreak because an
		// unconditional line — most commonly a trailing // comment on an element — renders as a bare
		// space rather than the newline it must be once it is reached inside a scope already
		// committed to flat (see PrintLine), the same reason ResolveGroupMode checks IsBroken before
		// either of its own shortcuts; a fill's items are not a group ResolveGroupMode ever resolves,
		// so nothing else stands between one and that failure mode.
		if (!_breaks.HasHardBreak(index, end))
		{
			if (scope.Mode is PrintMode.Flat or PrintMode.ForceFlat)
			{
				RunSegment(index + 1, end, scope.Indent, scope.Align, scope.Mode, scope.SuppressWidth);
				return;
			}

			if (_width == LayoutOptions.Off)
			{
				RunSegment(index + 1, end, scope.Indent, scope.Align, PrintMode.Flat, scope.SuppressWidth);
				return;
			}
		}

		var child = index + 1;
		while (child < end)
		{
			var itemStart = child;
			var itemEnd = itemStart + _arena[itemStart].Length;

			if (itemEnd >= end)
			{
				// The last item: no separator follows it, so there is no pair to look ahead to.
				var lastMode = !_breaks.HasHardBreak(itemStart, itemEnd) && Fits(itemStart, itemEnd, scope) ? PrintMode.Flat : PrintMode.Break;
				RunSegment(itemStart, itemEnd, scope.Indent, scope.Align, lastMode, scope.SuppressWidth);
				break;
			}

			var sepStart = itemEnd;
			var sepEnd = sepStart + _arena[sepStart].Length;
			var nextItemEnd = sepEnd + _arena[sepEnd].Length;

			var pairFits = !_breaks.HasHardBreak(itemStart, nextItemEnd) && Fits(itemStart, nextItemEnd, scope);
			var itemFitsAlone = !_breaks.HasHardBreak(itemStart, itemEnd) && Fits(itemStart, itemEnd, scope);
			var itemMode = pairFits || itemFitsAlone ? PrintMode.Flat : PrintMode.Break;
			var sepMode = pairFits ? PrintMode.Flat : PrintMode.Break;

			RunSegment(itemStart, itemEnd, scope.Indent, scope.Align, itemMode, scope.SuppressWidth);
			RunSegment(sepStart, sepEnd, scope.Indent, scope.Align, sepMode, scope.SuppressWidth);

			// To the item just printed, past its own separator — not past the next item too, which
			// this iteration only measured as pairFits's lookahead and never actually printed.
			child = sepEnd;
		}
	}

	private void PrintLine(in Doc doc, in Scope scope)
	{
		var type = doc.LineType;

		// A line aimed at another group prints only if that group broke, and prints nothing at all
		// otherwise — see DocArena.LineIfBroken.
		if (doc.GroupId != 0 && _groupModes[doc.GroupId] != PrintMode.Break)
			return;

		// Only the first line after a trailing comment's break merges into it, whatever that line does.
		var mergesIntoCommentBreak = _lineCommentBroke;
		_lineCommentBroke = false;

		if (doc.Flags.HasFlag(DocFlags.OnlyIfNotAtLineStart) && _output.AtLineStart())
		{
			// A trailing comment opened this line at its own indent, and this break would have opened it
			// at this one's. The line is this break's, so it takes this break's indent, as a break without
			// the flag does below. A switch section's statement comes after its label's comment: kept at
			// the label's column, a comment above the statement read back on the next run as out of
			// shape and moved under the label's comment instead (issue #16).
			if (mergesIntoCommentBreak && scope.Mode is not (PrintMode.Flat or PrintMode.ForceFlat) && !doc.Flags.HasFlag(DocFlags.AlignToAnchor))
			{
				_output.TrimTrailingWhitespace();
				WriteIndent(scope);
			}

			return;
		}

		// A literal line is content, not layout: it breaks even inside a ForceFlat, and carries no
		// indent because whatever it sits inside (a raw string) owns its own leading whitespace.
		if (type == LineType.Literal)
		{
			// B says whose ending this is. A break between two lines of a comment or a disabled #if
			// branch takes the configured one; a newline inside a string literal keeps the source's,
			// because there it is a character of the value rather than layout.
			_output.Append(doc.B switch
			{
				Doc.LfEnding => "\n",
				Doc.CrLfEnding => "\r\n",
				_ => _endOfLine,
			});
			_column = 0;
			_lineMustEnd = false;
			_pendingSpace = false;
			_gluedTo = -1;
			_lineOpen = false;
			return;
		}

		// A trailing // comment still ends its line in a flat group. The group is flat only because the
		// comment is the last thing in it (see BreakPropagation), so this is the group's last line and
		// the next break after the group merges into it.
		//
		// In a ForceFlat too, because nothing may follow a // comment on its line. A one-line block's `}`
		// keeps its trailing comment inside the ForceFlat that holds the block on one line, and the space
		// written there put the `catch` that csharp_new_line_before_catch = false joins to that brace
		// inside the comment (issue #188). Where the comment is the last thing before a break of its own,
		// that break merges into this one and the output is what the space gave.
		var endsLineComment = BreakPropagation.IsLineCommentBreak(doc);

		if ((scope.Mode is PrintMode.ForceFlat or PrintMode.Flat) && !endsLineComment)
		{
			// The comment has already broken where this line would have put a space, so the line it
			// opened is this line's. It takes this line's indent rather than the comment's, which is
			// the statement's: `var y = // eq` / `a;` lost its continuation indent under a width.
			// Nothing has been written to it yet, so a break that follows still merges into it.
			if (mergesIntoCommentBreak)
			{
				_output.TrimTrailingWhitespace();
				WriteIndent(scope);
				_lineCommentBroke = true;
				return;
			}

			if (type is LineType.Normal or LineType.Hard)
			{
				// Held back until the glued text shows whether it is the one the source put there.
				if (_gluedTo >= 0)
				{
					_pendingSpace = true;
					return;
				}

				// The space this line writes is the one a pending space was waiting to merge with.
				_pendingSpace = false;
				_output.Append(' ');
				if (!scope.SuppressWidth)
					_column++;
			}
			return;
		}

		_pendingSpace = false;
		_gluedTo = -1;

		if (_trimTrailingWhitespace && !doc.Flags.HasFlag(DocFlags.NoTrim))
			_output.TrimTrailingWhitespace();

		// A trailing comment already ended this line, so a break here would open a blank one. Reuse
		// it at this break's own indent, which a closing brace needs: the comment broke to the
		// members' level, the brace belongs one out.
		if (doc.Flags.HasFlag(DocFlags.Reindent) || (mergesIntoCommentBreak && !doc.Flags.HasFlag(DocFlags.AlignToAnchor)))
		{
			// Reuse the current line when nothing has been written to it, so trivia that already
			// broke does not turn into a blank line.
			_output.TrimTrailingWhitespace();
			if (!_output.AtLineStart())
				_output.Append(_endOfLine);
			WriteIndent(scope);
			_lineMustEnd = false;
			_lineOpen = false;
			return;
		}

		if (doc.Flags.HasFlag(DocFlags.AlignToAnchor))
		{
			// The comment above has already ended its own line, so reuse it rather than opening
			// another — the same reason Reindent exists.
			_output.TrimTrailingWhitespace();
			if (!_output.AtLineStart())
				_output.Append(_endOfLine);

			var anchor = _anchors[doc.B & ((1 << Doc.AnchorOffsetShift) - 1)];
			_lineMustEnd = false;
			_lineOpen = false;
			if (anchor == Doc.AnchorUnset)
				WriteIndent(scope);
			else
				WriteColumns(Math.Max(0, anchor + (doc.B >> Doc.AnchorOffsetShift)));
			return;
		}

		_output.Append(_endOfLine);
		WriteIndent(scope);
		_lineMustEnd = false;
		_lineCommentBroke = endsLineComment;
		_lineOpen = false;
	}

	/// <summary>Writes the indentation <paramref name="scope"/> asks for at the start of a line.</summary>
	private void WriteIndent(in Scope scope)
	{
		if (scope.Align == 0)
		{
			_output.Append(_indenter.For(scope.Indent));
			_column = _indenter.ColumnsFor(scope.Indent);
		}
		else
			WriteColumns(Math.Max(0, _indenter.ColumnsFor(scope.Indent) + scope.Align));
	}

	/// <summary>Writes whitespace out to column <paramref name="target"/> at the start of a line.</summary>
	/// <remarks>
	/// Tabs as far as they reach, then spaces for the remainder — what dotnet format writes, and the
	/// only way to land on a column no tab stop falls on while still honouring indent_style. Under
	/// <c>indent_style = space</c> the loop simply never fires.
	/// </remarks>
	private void WriteColumns(int target)
	{
		var at = 0;
		while (_useTabs && at + _tabWidth <= target)
		{
			_output.Append('\t');
			at += _tabWidth;
		}

		for (; at < target; at++)
			_output.Append(' ');

		_column = target;
	}

	/// <summary>
	/// Notes where the current line's first text came from, and settles the line-shift anchors that
	/// were waiting for it.
	/// </summary>
	/// <remarks>Whitespace does not open the line; it is not what the line starts with.</remarks>
	private void OpenLine(ReadOnlySpan<char> text, int sourceStart)
	{
		var leading = 0;
		while (leading < text.Length && text[leading] is ' ' or '\t')
			leading++;

		if (leading == text.Length)
			return;

		_lineOpen = true;
		_lineSource = sourceStart < 0 ? -1 : sourceStart + leading;
		_lineOutputStart = _output.Length;
		_syntheticLineIndent = sourceStart < 0 && leading == 0 ? _column : -1;

		for (var i = 0; i < _pendingAnchorCount; i++)
			_anchors[_pendingAnchors[i]] = LineShift(anchoredAtLineStart: true);
		_pendingAnchorCount = 0;

		// Only a line whose indent is all in _column: text that brings whitespace of its own is not
		// what a source-line anchor asks about.
		if (_lineSource < 0 || leading > 0)
			return;

		RecordLine(_lineSource, _column);
	}

	/// <summary>Records a line for the source-line anchors; see <see cref="_lineStarts"/>.</summary>
	private void RecordLine(int sourceStart, int indent)
	{
		_syntheticLineIndent = -1;
		if (_lineCount == _lineStarts.Length)
		{
			Array.Resize(ref _lineStarts, _lineCount * 2);
			Array.Resize(ref _lineIndents, _lineCount * 2);
		}

		_lineStarts[_lineCount] = sourceStart;
		_lineIndents[_lineCount] = indent;
		_lineCount++;
	}

	/// <summary>
	/// The indent of the line already written that starts with the source text at
	/// <paramref name="position"/>, or <see cref="Doc.AnchorUnset"/> when none does.
	/// </summary>
	/// <remarks>
	/// Searched from the newest line back. Lines come out in source order, so the search stops at the
	/// first line that starts before <paramref name="position"/>: the construct then starts mid-line.
	/// </remarks>
	private int IndentOfLineStartingAt(int position)
	{
		for (var i = _lineCount - 1; i >= 0; i--)
		{
			// A line that starts with synthetic text does not start with the text at the position.
			if (_lineStarts[i] == position)
				return _lineIndents[i] >= 0 ? _lineIndents[i] : Doc.AnchorUnset;
			if (_lineStarts[i] < position)
				break;
		}

		return Doc.AnchorUnset;
	}

	/// <summary>
	/// The indent of the line already written that holds the source text at <paramref name="position"/>,
	/// or <see cref="Doc.AnchorUnset"/> when no line written so far starts with source text before it.
	/// </summary>
	/// <remarks>The last line that starts at or before the position, since lines come out in source order.</remarks>
	private int IndentOfLineContaining(int position)
	{
		for (var i = _lineCount - 1; i >= 0; i--)
		{
			if (_lineStarts[i] <= position)
				return _lineIndents[i] >= 0 ? _lineIndents[i] : ~_lineIndents[i];
		}

		return Doc.AnchorUnset;
	}

	/// <summary>
	/// How far the current line has moved from its source line, in columns — see
	/// <see cref="Doc.AnchorAtLineShift"/>.
	/// </summary>
	/// <param name="anchoredAtLineStart">
	/// The anchored construct opened this line itself. If it did not open its source line too, Curb
	/// moved it here, and its continuation lines have nothing to keep their offset from.
	/// </param>
	private int LineShift(bool anchoredAtLineStart)
	{
		if (_lineSource < 0)
			return Doc.AnchorUnset;

		// A line that begins inside a multi-line token — the closing line of a raw or verbatim string,
		// `""".Replace(` — is that token's own text, written as it was, so it has not moved however far
		// the line the token opened on did. Measured against that line, the token's indent read as a
		// shift, and the lines anchored to it drifted a level on every run.
		var written = _output.Written;
		if (written[Math.Min(_lineOutputStart, written.Length)..].Contains('\n'))
			return 0;

		var source = _source.Span;
		var lineStart = _lineSource;
		while (lineStart > 0 && source[lineStart - 1] is ' ' or '\t')
			lineStart--;

		// Broken before mid-line, by Curb or by dotnet format alike: dotnet format leaves the lines
		// after it at their source columns.
		if (lineStart > 0 && source[lineStart - 1] != '\n')
			return anchoredAtLineStart ? Doc.AnchorUnset : 0;

		return IndentWidth(_output.Written[(_output.Written.LastIndexOf('\n') + 1)..]) - IndentWidth(source[lineStart.._lineSource]);
	}

	/// <summary>The width, in columns, of the spaces and tabs <paramref name="line"/> starts with.</summary>
	private int IndentWidth(ReadOnlySpan<char> line)
	{
		var columns = 0;
		for (var i = 0; i < line.Length && line[i] is ' ' or '\t'; i++)
			columns = line[i] == '\t' ? columns - (columns % _tabWidth) + _tabWidth : columns + 1;

		return columns;
	}

	/// <summary>
	/// Notes whether this run of text could have moved a token boundary, which is the only thing
	/// re-parsing the output would discover.
	/// </summary>
	private void TrackRoundTripRisk(in Doc doc, ReadOnlySpan<char> text)
	{
		if (RoundTripAtRisk || text.IsEmpty)
			return;

		// Source text after a // comment or a directive on the same line becomes part of that trivia.
		if (_lineMustEnd)
		{
			RoundTripAtRisk = true;
			return;
		}

		// A directive is only a directive when it starts its line.
		if (doc.Flags.HasFlag(DocFlags.IsDirective) && !_output.AtLineStart())
		{
			RoundTripAtRisk = true;
			return;
		}

		if ((doc.Flags & (DocFlags.LineComment | DocFlags.IsDirective)) != 0)
			_lineMustEnd = true;

		// Two runs that the source kept apart are only at risk if we have closed the gap. Runs that
		// were already adjacent in the source cannot weld — they lexed fine there and are unchanged.
		if (_lastSourceEnd < 0 || doc.A <= _lastSourceEnd)
			return;

		var previous = _output.LastChar();
		if (previous is '\0' or ' ' or '\t' or '\n' or '\r')
			return;

		if (TLanguage.CanWeld(previous, text[0]))
			RoundTripAtRisk = true;
	}

	private void Emit(ReadOnlySpan<char> text, DocFlags flags, bool suppressWidth)
	{
		WritePendingSpace(text, suppressWidth);
		_gluedTo = -1;
		_lineCommentBroke = false;
		_output.Append(text);

		// Directives are emitted but never counted: an #if must not push the code around it into
		// wrapping that it would not otherwise need.
		if (suppressWidth || flags.HasFlag(DocFlags.IsDirective))
			return;

		_column += TextWidth(text);
	}

	/// <summary>
	/// Writes a <see cref="SyntheticText.MergingSpace"/> still waiting, unless <paramref name="text"/>
	/// brings its own space.
	/// </summary>
	private void WritePendingSpace(ReadOnlySpan<char> text, bool suppressWidth)
	{
		if (!_pendingSpace || text.IsEmpty)
			return;

		_pendingSpace = false;
		if (text[0] == ' ')
			return;

		_output.Append(' ');
		if (!suppressWidth)
			_column++;
	}

	private PrintMode ResolveGroupMode(int index, in Doc doc, in Scope scope)
	{
		if (_breaks.IsBroken(index))
			return PrintMode.Break;

		// Already flat: nothing inside can reintroduce a break, so skip measuring.
		if (scope.Mode is PrintMode.Flat or PrintMode.ForceFlat)
			return scope.Mode;

		// With reflow off there is no width to exceed, so every unbroken group is flat.
		if (_width == LayoutOptions.Off)
			return PrintMode.Flat;

		return Fits(index, index + doc.Length, scope) ? PrintMode.Flat : PrintMode.Break;
	}

	/// <summary>Picks the first alternative that fits, falling back to the last and most expanded one.</summary>
	private int ChooseOption(int index, in Doc doc, in Scope scope)
	{
		var end = index + doc.Length;
		var last = index + 1;

		for (var option = index + 1; option < end; option += _arena[option].Length)
		{
			last = option;
			if (_width == LayoutOptions.Off || Fits(option, option + _arena[option].Length, scope))
				return option;
		}

		return last;
	}

	/// <summary>
	/// Measures whether <c>[start, stop)</c> printed flat, plus whatever follows it up to the next
	/// break, still fits in the remaining columns.
	/// </summary>
	/// <remarks>
	/// The lookahead past <paramref name="stop"/> matters: a group that fits on its own can still be
	/// pushed over the limit by the text that trails it, and measuring only the group would wrap in
	/// the wrong place. Preorder makes "what comes next" simply the next index, so this is a forward
	/// scan rather than a walk back through a command stack.
	/// </remarks>
	private bool Fits(int start, int stop, in Scope scope)
	{
		var remaining = _width - _column;
		if (remaining < 0)
			return false;

		var enclosingEnd = scope.End;
		var i = start;

		while (i < enclosingEnd)
		{
			var doc = _arena[i];

			// Inside the candidate we are measuring a flat layout; past it, the enclosing mode
			// applies and a real break means we got to the end of the line intact.
			var flat = i < stop;

			switch (doc.Kind)
			{
				case DocKind.AlwaysFits:
					i += doc.Length;
					continue;

				case DocKind.SrcText:
					if (!doc.Flags.HasFlag(DocFlags.IsDirective))
						remaining -= TextWidth(_source.Span.Slice(doc.A, doc.B));
					break;

				case DocKind.SynText:
					remaining -= TextWidth(TLanguage.SyntheticTable[doc.A]);
					break;

				case DocKind.ExternalText:
					remaining -= TextWidth(_arena.ExternalTexts[doc.A]);
					break;

				case DocKind.Line:
					{
						var type = doc.LineType;
						if (type == LineType.Literal)
							return true;

						// Aimed at another group: it is a real break when that group broke, and not
						// there at all when it did not. Measuring it as an ordinary hard line would
						// charge a space for something that prints nothing.
						if (doc.GroupId != 0)
						{
							if (_groupModes[doc.GroupId] == PrintMode.Break)
								return true;
							break;
						}

						// A trailing comment's break ends the line whether the group is flat or not.
						if (BreakPropagation.IsLineCommentBreak(doc))
							return remaining >= 0;

						if (flat)
						{
							if (type is LineType.Normal or LineType.Hard)
								remaining--;
							break;
						}

						// A break in the trailing context ends the line, so everything so far fits.
						if (scope.Mode == PrintMode.Break)
							return true;

						if (type is LineType.Normal or LineType.Hard)
							remaining--;
						break;
					}

				case DocKind.IfBreak:
					{
						// Measure only the branch that would actually print — including when the
						// branch is chosen by another group's mode rather than by this scope's. The
						// print pass has always honoured doc.GroupId here; measurement did not, so an
						// aimed IfBreak was measured against the wrong branch and the group around it
						// could be sized for text it would never emit.
						//
						// A target the walk has not reached yet has no mode, and there is nothing
						// better to assume than the enclosing scope.
						var aimed = doc.GroupId != 0 && _groupModes[doc.GroupId] != PrintMode.Unset;
						var targetBroken = aimed ? _groupModes[doc.GroupId] == PrintMode.Break : !flat && scope.Mode == PrintMode.Break;
						var flatStart = i + 1;
						var chosen = targetBroken ? flatStart + doc.A : flatStart;
						var chosenLength = _arena[chosen].Length;

						// Skip the node and the branch not taken by measuring the chosen one in place.
						if (!Fits(chosen, chosen + chosenLength, scope))
							return false;

						i += doc.Length;
						continue;
					}

				default:
					break;
			}

			if (remaining < 0)
				return false;

			i++;
		}

		return remaining >= 0;
	}

	/// <summary>
	/// Columns a run of text occupies.
	/// </summary>
	/// <remarks>
	/// Surrogate pairs count once. East Asian wide characters should count twice; that table is not
	/// wired up yet and is tracked for when the syntax printers start handling string literals.
	/// </remarks>
	private int TextWidth(ReadOnlySpan<char> text) => TextWidth(text, _column);

	/// <summary>Columns a run of text occupies when it starts at column <paramref name="from"/>.</summary>
	private int TextWidth(ReadOnlySpan<char> text, int from)
	{
		var width = 0;
		for (var i = 0; i < text.Length; i++)
		{
			// A tab advances to the next stop rather than by one, wherever it appears — inside a
			// verbatim run as much as in an indent. Counting it as one character is what let lines
			// of tab-indented source measure narrower than they print.
			if (text[i] == '\t')
			{
				width += _tabWidth - ((from + width) % _tabWidth);
				continue;
			}

			// A source slice can carry a literal '\r' straight from a CRLF-checked-out file (e.g.
			// Windows with core.autocrlf=true) even when end_of_line is unset. It is a line-ending
			// byte, not a column of content, so it must not count toward the wrap width — otherwise
			// wrap decisions diverge between CRLF and LF checkouts of the same source.
			if (text[i] == '\r')
				continue;

			if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
				i++;

			width++;
		}

		return width;
	}

	/// <summary>The column the current line of output has reached.</summary>
	/// <remarks>
	/// Measured from the output rather than read from <see cref="_column"/>, which counts every character
	/// of text that spans lines, a verbatim or raw string, and so runs past the line such text ends on.
	/// An anchor taken there put a comment aligned under it far to the right of where dotnet format puts
	/// it. Only an anchor asks, and an anchor is rare, so walking back to the line start costs nothing.
	/// </remarks>
	private int OutputColumn()
	{
		var written = _output.Written;
		return TextWidth(written[(written.LastIndexOf('\n') + 1)..], 0);
	}

	private void Push(Scope scope)
	{
		if (_depth == _scopes.Length)
			Array.Resize(ref _scopes, _scopes.Length * 2);
		_scopes[_depth++] = scope;
	}

	private void EnsureGroupModes(int count)
	{
		if (_groupModes.Length < count + 1)
			_groupModes = new PrintMode[count + 1];

		// Filled rather than cleared: zero is Flat, and a group nobody has reached has not chosen
		// flat. One pass over a few hundred bytes per file.
		Array.Fill(_groupModes, PrintMode.Unset);
	}
}
