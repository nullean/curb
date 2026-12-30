namespace Nullean.Curb.Tests.Formatting.Options;

/// <summary>
/// <c>csharp_prefer_braces = when_multiline</c> with a width: a body is braced when the printer wraps it, and only then
/// (issues #411 and #412). Every case also formats its own output, so each one proves the second run changes nothing.
/// </summary>
public class PreferBracesWrapTests : FormattingTest
{
	private const string Width80 = "csharp_prefer_braces = when_multiline\nmax_line_length = 80";
	private const string Width80Kept = Width80 + "\ncsharp_keep_existing_linebreaks = true";
	private const string Width120 = "csharp_prefer_braces = when_multiline\nmax_line_length = 120";

	[Test]
	[Arguments(Width120)]
	[Arguments(Width120 + "\ncsharp_keep_existing_linebreaks = true")]
	public Task A_width_alone_does_not_brace_bodies_that_fit(string editorConfig) =>
		Unchanged(
			// Issue #411: a width turned `when_multiline` into `true`.
			"""
		class C
		{
		    int M(int a)
		    {
		        if (a < 0)
		            return 1;
		        for (int i = 0; i < a; i++)
		            a--;
		        return a;
		    }
		}
		""",
			editorConfig
		);

	[Test]
	[Arguments(Width80)]
	[Arguments(Width80Kept)]
	public Task A_body_the_width_wraps_is_braced_in_the_first_run(string editorConfig) =>
		Formats(
			// Issue #412: run 1 wrapped the body and run 2 braced it. The second format in `Formats` is the proof.
			"""
		class C
		{
		    extern void Add(string first, string second);
		    string someLongArgumentName, anotherLongArgumentName;

		    void M(bool condition)
		    {
		        if (condition)
		            Add(someLongArgumentName + someLongArgumentName, anotherLongArgumentName);
		        if (condition)
		            Add("a", "b");
		    }
		}
		""",
			"""
		class C
		{
		    extern void Add(string first, string second);
		    string someLongArgumentName, anotherLongArgumentName;

		    void M(bool condition)
		    {
		        if (condition)
		        {
		            Add(
		                someLongArgumentName + someLongArgumentName,
		                anotherLongArgumentName
		            );
		        }
		        if (condition)
		            Add("a", "b");
		    }
		}
		""",
			editorConfig
		);

	[Test]
	public Task A_body_that_just_fits_stays_unbraced() =>
		Unchanged(
			// 80 columns exactly.
			"""
		class C
		{
		    void M(bool c)
		    {
		        if (c)
		            Add(aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, bbbbbbbbbbbbbbbbbbbbbbbbbbbbbb);
		    }
		}
		""",
			Width80
		);

	[Test]
	public Task A_body_one_column_too_wide_is_braced() =>
		Formats(
			"""
		class C
		{
		    void M(bool c)
		    {
		        if (c)
		            Add(aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa, bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb);
		    }
		}
		""",
			"""
		class C
		{
		    void M(bool c)
		    {
		        if (c)
		        {
		            Add(
		                aaaaaaaaaaaaaaaaaaaaaaaaaaaaaa,
		                bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
		            );
		        }
		    }
		}
		""",
			Width80
		);

	[Test]
	[Arguments(Width80)]
	[Arguments(Width80Kept)]
	public Task A_wrapped_clause_braces_the_whole_chain(string editorConfig) =>
		Formats(
			"""
		class C
		{
		    extern void Add(string first, string second);
		    string someLongArgumentName, anotherLongArgumentName;

		    void M(bool a, bool b)
		    {
		        if (a)
		            Add("a", "b");
		        else if (b)
		            Add(someLongArgumentName + someLongArgumentName, anotherLongArgumentName);
		        else
		            Add("c", "d");
		    }
		}
		""",
			"""
		class C
		{
		    extern void Add(string first, string second);
		    string someLongArgumentName, anotherLongArgumentName;

		    void M(bool a, bool b)
		    {
		        if (a)
		        {
		            Add("a", "b");
		        }
		        else if (b)
		        {
		            Add(
		                someLongArgumentName + someLongArgumentName,
		                anotherLongArgumentName
		            );
		        }
		        else
		        {
		            Add("c", "d");
		        }
		    }
		}
		""",
			editorConfig
		);

	[Test]
	public Task A_chain_whose_clauses_all_fit_stays_unbraced() =>
		Unchanged(
			"""
		class C
		{
		    extern void Add(string first, string second);
		    string someLongArgumentName, anotherLongArgumentName;

		    void M(bool a, bool b)
		    {
		        if (a)
		            Add("a", "b");
		        else if (b)
		            Add("c", "d");
		        else
		            Add("e", "f");
		    }
		}
		""",
			Width80
		);

	[Test]
	public Task A_header_the_width_wraps_braces_its_body() =>
		Formats(
			"""
		class C
		{
		    void M(bool someLongCondition, bool anotherLongCondition, bool aThirdOne)
		    {
		        if (someLongCondition && anotherLongCondition && aThirdOne && someLongCondition)
		            Add("a", "b");
		    }
		}
		""",
			"""
		class C
		{
		    void M(bool someLongCondition, bool anotherLongCondition, bool aThirdOne)
		    {
		        if (
		            someLongCondition && anotherLongCondition && aThirdOne &&
		            someLongCondition
		        )
		        {
		            Add("a", "b");
		        }
		    }
		}
		""",
			Width80
		);

	[Test]
	public Task A_body_that_wraps_inside_a_body_braces_both() =>
		Formats(
			// The outer body is the inner `if`, which spans two lines whether or not the inner body is braced.
			"""
		class C
		{
		    extern void Add(string first, string second);
		    string someLongArgumentName, anotherLongArgumentName;

		    void M(bool a, bool b)
		    {
		        foreach (var x in new[] { 1, 2 })
		            if (a)
		                Add("a", "b");
		        if (a)
		            if (b)
		                Add(someLongArgumentName + someLongArgumentName, anotherLongArgumentName);
		    }
		}
		""",
			"""
		class C
		{
		    extern void Add(string first, string second);
		    string someLongArgumentName, anotherLongArgumentName;

		    void M(bool a, bool b)
		    {
		        foreach (var x in new[] { 1, 2 })
		        {
		            if (a)
		                Add("a", "b");
		        }
		        if (a)
		        {
		            if (b)
		            {
		                Add(
		                    someLongArgumentName + someLongArgumentName,
		                    anotherLongArgumentName
		                );
		            }
		        }
		    }
		}
		""",
			Width80
		);

	[Test]
	public Task Bodies_the_width_does_not_wrap_keep_the_author_s_own_breaks_under_kept_line_breaks() =>
		Formats(
			// A body the author spread over lines is multi-line whatever the width does with it.
			"""
		class C
		{
		    bool M(bool a)
		    {
		        if (a)
		            return
		                true;
		        if (a)
		            return false;
		        return a;
		    }
		}
		""",
			"""
		class C
		{
		    bool M(bool a)
		    {
		        if (a)
		        {
		            return
		                true;
		        }
		        if (a)
		            return false;
		        return a;
		    }
		}
		""",
			Width80Kept
		);

	[Test]
	public Task Without_a_width_the_layout_is_not_asked() =>
		Unchanged(
			// No width, so nothing wraps and a long body stays on its line, unbraced.
			"""
		class C
		{
		    void M(bool condition, string someLongArgumentName, string anotherLongArgumentName)
		    {
		        if (condition)
		            Add(someLongArgumentName + someLongArgumentName, anotherLongArgumentName + anotherLongArgumentName);
		    }
		}
		""",
			"csharp_prefer_braces = when_multiline"
		);
}
