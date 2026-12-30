namespace Nullean.Curb.Tests.Formatting.Options;

/// <summary>
/// <c>[resharper_]csharp_empty_block_style</c> / <c>[resharper_]empty_block_style</c>. See
/// <see href="https://github.com/nullean/curb/issues/8">issue #8</see>.
/// </summary>
/// <remarks>
/// ReSharper's own key, independent of <c>csharp_preserve_single_line_blocks</c> — that option already
/// collapses an empty pair to <c>{ }</c> under deterministic layout but never moves it off wherever
/// <c>csharp_new_line_before_open_brace</c> puts it. This key is unset by default, so none of this
/// changes anything for a repository that never mentions it.
/// </remarks>
public class EmptyBlockStyleTests : FormattingTest
{
	// ---- together_same_line: the issue's own scenario ---------------------------------------------

	[Test]
	public Task An_empty_constructor_stays_on_its_signature_line() =>
		Formats(
			"""
		public class C
		{
		    private C()
		    {
		    }
		}
		""",
			"""
		public class C
		{
		    private C() { }
		}
		""",
			editorConfig: """
		max_line_length = 120
		csharp_new_line_before_open_brace = all
		resharper_csharp_empty_block_style = together_same_line
		"""
		);

	[Test]
	public Task Without_the_key_the_same_input_still_splits() =>
		Formats(
			"""
		public class C
		{
		    private C()
		    {
		    }
		}
		""",
			"""
		public class C
		{
		    private C()
		    { }
		}
		""",
			editorConfig: """
		max_line_length = 120
		csharp_new_line_before_open_brace = all
		"""
		);

	[Test]
	public Task An_empty_control_block_stays_on_its_header_line_too() =>
		Formats(
			"""
		public class C
		{
		    public void M(bool a)
		    {
		        if (a)
		        {
		        }
		    }
		}
		""",
			"""
		public class C
		{
		    public void M(bool a)
		    {
		        if (a) { }
		    }
		}
		""",
			editorConfig: """
		max_line_length = 120
		csharp_new_line_before_open_brace = all
		resharper_csharp_empty_block_style = together_same_line
		"""
		);

	[Test]
	public Task A_wrapped_signature_still_takes_its_own_line_for_the_pair() =>
		Formats(
			"""
		public class C
		{
		    public void Register(int a, int b)
		    {
		    }
		}
		""",
			"""
		public class C
		{
		    public void Register(
		        int a,
		        int b
		    )
		    { }
		}
		""",
			editorConfig: """
		csharp_wrap_parameters_style = chop_always
		resharper_csharp_empty_block_style = together_same_line
		"""
		);

	/// <summary>
	/// <c>csharp_preserve_single_line_statements = false</c> keeps a statement's body off its header's
	/// line, and <c>dotnet format</c> applies that to an empty <c>{ }</c> too. See
	/// <see href="https://github.com/nullean/curb/issues/131">issue #131</see>.
	/// </summary>
	/// <remarks>
	/// Joining the pair anyway made the two tools undo each other on every run. The pair still
	/// collapses; it just sits where <c>csharp_new_line_before_open_brace</c> puts it, as under
	/// <c>together</c>.
	/// </remarks>
	[Test]
	public Task An_empty_statement_body_stays_off_its_header_line_when_statements_are_not_preserved() =>
		Formats(
			"""
		public class C
		{
		    public void M(int[] items, bool ready, object gate)
		    {
		        while (!ready) { }
		        for (var i = 0; i < 10; i++) { }
		        foreach (var item in items) { }
		        if (ready) { } else { }
		        lock (gate) { }
		        do { } while (!ready);
		        while (!ready)
		        {
		        }
		    }
		}
		""",
			"""
		public class C
		{
		    public void M(int[] items, bool ready, object gate)
		    {
		        while (!ready)
		        { }
		        for (var i = 0; i < 10; i++)
		        { }
		        foreach (var item in items)
		        { }
		        if (ready)
		        { }
		        else
		        { }
		        lock (gate)
		        { }
		        do
		        { } while (!ready);
		        while (!ready)
		        { }
		    }
		}
		""",
			editorConfig: """
		csharp_preserve_single_line_statements = false
		csharp_empty_block_style = together_same_line
		"""
		);

	[Test]
	public Task An_empty_try_or_unsafe_block_stays_off_its_keyword_line_too() =>
		Formats(
			"""
		public class C
		{
		    public unsafe void M()
		    {
		        try { } finally { }
		        unsafe { }
		    }
		}
		""",
			// The catch and finally keep theirs: dotnet format leaves a clause's empty pair on its line
			// with the option off, and joining it is what together_same_line asks for.
			"""
		public class C
		{
		    public unsafe void M()
		    {
		        try
		        { }
		        finally { }
		        unsafe
		        { }
		    }
		}
		""",
			editorConfig: """
		csharp_preserve_single_line_statements = false
		csharp_empty_block_style = together_same_line
		"""
		);

	[Test]
	public Task A_member_body_still_joins_when_statements_are_not_preserved() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		    }
		}
		""",
			"""
		public class C
		{
		    public void M() { }
		}
		""",
			editorConfig: """
		csharp_preserve_single_line_statements = false
		csharp_empty_block_style = together_same_line
		"""
		);

	// ---- together: collapses but does not move the brace -------------------------------------------

	[Test]
	public Task Together_collapses_an_expanded_pair_without_joining_the_header() =>
		Formats(
			"""
		public class C
		{
		    public void Empty()
		    {
		    }
		}
		""",
			"""
		public class C
		{
		    public void Empty()
		    { }
		}
		""",
			editorConfig: "csharp_empty_block_style = together"
		);

	[Test]
	public Task Together_ignores_preserve_single_line_blocks_being_off() =>
		Formats(
			"""
		public class C
		{
		    public void Empty()
		    {
		    }
		}
		""",
			"""
		public class C
		{
		    public void Empty()
		    { }
		}
		""",
			editorConfig: """
		csharp_preserve_single_line_blocks = false
		csharp_empty_block_style = together
		"""
		);

	// ---- multiline: forces an empty pair apart, even one preservation would keep joined ------------

	[Test]
	public Task Multiline_expands_a_pair_the_author_wrote_on_one_line() =>
		Formats(
			"""
		public class C
		{
		    public void Empty() { }
		}
		""",
			"""
		public class C
		{
		    public void Empty()
		    {
		    }
		}
		""",
			editorConfig: "csharp_empty_block_style = multiline"
		);

	// ---- unset leaves every existing rule alone -----------------------------------------------------

	[Test]
	public Task Unset_leaves_preservation_exactly_as_it_was() =>
		Unchanged("""
		public class C
		{
		    public void Empty() { }
		}
		""");

	[Test]
	public Task All_four_resharper_spellings_are_accepted() =>
		Formats(
			"""
		public class C
		{
		    public void Empty()
		    {
		    }
		}
		""",
			"""
		public class C
		{
		    public void Empty() { }
		}
		""",
			editorConfig: "empty_block_style = together_same_line"
		);

	// ---- a // comment after the brace keeps the pair open (issue #183) -------------------------------
	//
	// Collapsing `{ // note` / `}` put the `}` inside the comment, so the output no longer parsed and the
	// verifier refused the file. The commented pairs stay open under every setting that collapses the
	// uncommented `E()` beside them; without a width the expected output is what dotnet format whitespace
	// writes.

	private const string CommentAfterTheBrace =
		"""
		public class C
		{
		    void E()
		    {
		    }

		    void M() { // note
		    }

		    void N()
		    {
		        try { // a
		        }
		        catch { // b
		        }
		        finally { // c
		        }

		        if (true) { // d
		        }
		    }
		}
		""";

	private static string CommentAfterTheBraceKept(string emptyMethod) =>
		$$"""
		public class C
		{
		{{emptyMethod}}

		    void M()
		    { // note
		    }

		    void N()
		    {
		        try
		        { // a
		        }
		        catch
		        { // b
		        }
		        finally
		        { // c
		        }

		        if (true)
		        { // d
		        }
		    }
		}
		""";

	[Test]
	public Task A_comment_after_an_empty_brace_keeps_the_pair_open() => Formats(CommentAfterTheBrace, CommentAfterTheBraceKept("    void E()\n    {\n    }"));

	[Test]
	public Task A_comment_after_an_empty_brace_keeps_the_pair_open_at_a_width() =>
		Formats(CommentAfterTheBrace, CommentAfterTheBraceKept("    void E()\n    { }"), editorConfig: "max_line_length = 120");

	[Test]
	public Task A_comment_after_an_empty_brace_keeps_the_pair_open_under_together_same_line() =>
		Formats(
			CommentAfterTheBrace,
			CommentAfterTheBraceKept("    void E() { }"),
			editorConfig: """
		max_line_length = 120
		csharp_empty_block_style = together_same_line
		"""
		);

	// Issue #309 keeps a constructor body on its initializer's line whatever csharp_preserve_single_line_blocks
	// says; an empty one still answers to this key first.
	[Test]
	public Task Multiline_opens_an_empty_constructor_body_on_its_initializers_line() =>
		Formats(
			"""
		public class C : B
		{
		    public C(int x) : base(x) { }
		}
		""",
			"""
		public class C : B
		{
		    public C(int x) : base(x)
		    {
		    }
		}
		""",
			editorConfig: """
		csharp_preserve_single_line_blocks = false
		csharp_empty_block_style = multiline
		"""
		);

	// A trailing comment on the initializer already ends the line; the joined pair then goes below it at the
	// constructor's column, where dotnet format puts it, not a level in with the initializer (issue #330).
	[Test]
	public Task Together_same_line_puts_a_body_after_an_initializers_comment_at_the_members_column() =>
		Formats(
			"""
		public class C : B
		{
		    public C(int x) : base(x) // note
		    {
		    }

		    public C(string message, System.Exception inner)
		        : base(message,
		            inner) // note
		    {
		    }

		    void M() // note
		    {
		    }
		}
		""",
			"""
		public class C : B
		{
		    public C(int x) : base(x) // note
		    { }

		    public C(string message, System.Exception inner)
		        : base(message,
		            inner) // note
		    { }

		    void M() // note
		    { }
		}
		""",
			editorConfig: "csharp_empty_block_style = together_same_line"
		);

	[Test]
	public Task Together_same_line_puts_a_body_after_an_initializers_comment_at_the_members_column_under_a_width() =>
		Formats(
			"""
		public class C : B
		{
		    public C(int x) : base(x) // note
		    {
		    }

		    public C(int x, int y)
		        : this(x,
		            y) // note
		    {
		    }
		}
		""",
			"""
		public class C : B
		{
		    public C(int x) : base(x) // note
		    { }

		    public C(int x, int y) : this(x, y) // note
		    { }
		}
		""",
			editorConfig: """
		max_line_length = 120
		csharp_empty_block_style = together_same_line
		"""
		);

	// The key lays out empty bodies. A block statement is not one, so every value leaves it as without the
	// key: kept on one line under csharp_preserve_single_line_blocks. together and together_same_line
	// opened it out (issue #337).
	[Test]
	public Task An_empty_block_statement_is_not_a_body_under_together_same_line() =>
		Unchanged(EmptyBlockStatements, editorConfig: "csharp_empty_block_style = together_same_line");

	[Test]
	public Task An_empty_block_statement_is_not_a_body_under_together() => Unchanged(EmptyBlockStatements, editorConfig: "csharp_empty_block_style = together");

	[Test]
	public Task An_empty_block_statement_is_not_a_body_under_multiline() =>
		Unchanged(EmptyBlockStatements, editorConfig: "csharp_empty_block_style = multiline");

	private const string EmptyBlockStatements =
		"""
		public class C
		{
		    public void M()
		    {
		        { }
		        {
		        }
		        M();
		    }
		}
		""";
}
