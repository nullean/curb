namespace Nullean.Curb.Tests.Formatting.Trivia;

/// <summary>
/// <c>#pragma warning disable IDE0055</c> — the region-level opt-out.
/// </summary>
/// <remarks>
/// .NET's own mechanism rather than one Curb invented: <c>dotnet format</c> has no ignore comment,
/// but Roslyn does honour this pragma in Format Document. Anything wholly inside a suppressed region
/// is emitted exactly as written, which is the same verbatim path the two <c>= ignore</c> spacing
/// options already take.
/// </remarks>
public class SuppressionTests : FormattingTest
{
	[Test]
	public Task A_suppressed_region_keeps_its_alignment() =>
		Unchanged(
			"""
		public class C
		{
		#pragma warning disable IDE0055
		    private static readonly int[] Grid =
		    {
		        1,   2,   3,
		        40,  50,  60,
		    };
		#pragma warning restore IDE0055
		}
		"""
		);

	[Test]
	public Task Code_outside_the_region_is_still_formatted() =>
		Formats(
			"""
		public class C
		{
		#pragma warning disable IDE0055
		    private int    Kept   =   1;
		#pragma warning restore IDE0055

		        private int    Normalised   =   2;
		}
		""",
			"""
		public class C
		{
		#pragma warning disable IDE0055
		    private int    Kept   =   1;
		#pragma warning restore IDE0055

		    private int Normalised = 2;
		}
		"""
		);

	[Test]
	public Task A_bare_disable_covers_every_rule_including_this_one() =>
		Unchanged(
			"""
		public class C
		{
		#pragma warning disable
		    private int    Kept   =   1;
		#pragma warning restore
		}
		"""
		);

	[Test]
	public Task A_pragma_for_another_rule_does_not_suppress_formatting() =>
		Formats(
			"""
		public class C
		{
		#pragma warning disable IDE0059
		    private int    Normalised   =   1;
		#pragma warning restore IDE0059
		}
		""",
			"""
		public class C
		{
		#pragma warning disable IDE0059
		    private int Normalised = 1;
		#pragma warning restore IDE0059
		}
		"""
		);

	[Test]
	public Task A_disable_that_is_never_restored_runs_to_the_end_of_the_file() =>
		Unchanged(
			// What the compiler does with an unrestored pragma, so it is what Curb does too.
			"""
		public class C
		{
		#pragma warning disable IDE0055
		    private int    First   =   1;
		    private int    Second   =   2;
		}
		"""
		);

	[Test]
	public Task Statements_are_suppressed_as_well_as_members() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		#pragma warning disable IDE0055
		        var a   =   1;
		        var bb  =   22;
		#pragma warning restore IDE0055
		    }
		}
		"""
		);

	[Test]
	public Task The_format_id_suppresses_like_IDE0055() =>
		Unchanged(
			// `format` is the id Roslyn's formatter reads, so Format Document and dotnet format whitespace
			// honour it (issue #403).
			"""
		public class C
		{
		#pragma warning disable format
		    private int    Kept   =   1;
		#pragma warning restore format
		}
		"""
		);

	[Test]
	public Task A_region_after_a_blank_line_or_a_comment_still_suppresses() =>
		Formats(
			// The leading trivia of the first suppressed member starts at the blank line or the comment, so
			// the member is not "wholly inside" the region if its full span is tested (issue #403).
			"""
		public class C
		{
		    private int    plain   =   1;

		#pragma warning disable IDE0055
		    private int    AfterBlankLine   =   2;
		#pragma warning restore IDE0055
		    private int    between   =   3;
		    // a comment
		#pragma warning disable IDE0055
		    private int    AfterComment   =   4;
		#pragma warning restore IDE0055
		}
		""",
			"""
		public class C
		{
		    private int plain = 1;

		#pragma warning disable IDE0055
		    private int    AfterBlankLine   =   2;
		#pragma warning restore IDE0055
		    private int between = 3;
		    // a comment
		#pragma warning disable IDE0055
		    private int    AfterComment   =   4;
		#pragma warning restore IDE0055
		}
		"""
		);

	[Test]
	public Task A_region_that_ends_inside_a_statement_keeps_the_whole_statement() =>
		Unchanged(
			// Printing works on whole statements, so a region that cuts through one widens to it. The part
			// outside is already formatted, which keeps the case a fixed point of dotnet format (issue #403).
			"""
		public class C
		{
		    public void M(int a, int b)
		    {
		        System.Console.WriteLine(a + b,
		#pragma warning disable format
		            a   -   b);
		#pragma warning restore format
		    }
		}
		"""
		);

	[Test]
	public Task A_region_that_starts_inside_a_member_keeps_the_whole_member() =>
		Unchanged(
			"""
		public class C
		{
		    public int M(int a,
		#pragma warning disable format
		        int   b)
		    {
		        return a   +   b;
		    }
		#pragma warning restore format
		}
		"""
		);

	[Test]
	public Task A_file_with_no_pragma_is_untouched_by_any_of_this() =>
		Formats(
			"""
		public class C
		{
		        private int    X   =   1;
		}
		""",
			"""
		public class C
		{
		    private int X = 1;
		}
		"""
		);

	[Test]
	public Task A_comment_in_front_of_a_suppressed_token_stays_on_its_line() =>
		Unchanged(
			"""
		class C
		{
		    void M()
		    {
		#pragma warning disable format
		        /*kept as written*/;
		        /*k*/ int   y = 2;
		#pragma warning restore format
		    }
		}
		"""
		);

	[Test]
	public Task A_comment_after_the_region_closes_is_formatted_as_usual() =>
		Formats(
			"""
		class C
		{
		    void M()
		    {
		#pragma warning disable format
		        /*kept*/;
		#pragma warning restore format
		        /*moved*/;
		    }
		}
		""",
			"""
		class C
		{
		    void M()
		    {
		#pragma warning disable format
		        /*kept*/;
		#pragma warning restore format
		        /*moved*/
		        ;
		    }
		}
		"""
		);

	[Test]
	public Task Comments_and_blank_lines_between_suppressed_statements_stay_as_written() =>
		Unchanged(
			"""
		class C
		{
		    void M()
		    {
		#pragma warning disable format
		        var   x = 1;



		            //   odd indent
		        var   y = 2;
		#pragma warning restore format
		    }
		}
		"""
		);

	[Test]
	public Task A_whole_file_disable_keeps_the_trivia_between_top_level_items() =>
		FormatsExactly(
			"#pragma warning disable format\n// A header comment\n// \nusing System;\nnamespace N\n{\n    class   C\n    {\n    }\n}\n\n\n",
			"#pragma warning disable format\n// A header comment\n// \nusing System;\nnamespace N\n{\n    class   C\n    {\n    }\n}\n\n\n"
		);

	[Test]
	public Task A_whole_file_disable_keeps_the_blank_lines_after_the_usings() =>
		FormatsExactly(
			"#pragma warning disable format\nusing System;\n\n\n\nnamespace N { }\n",
			"#pragma warning disable format\nusing System;\n\n\n\nnamespace N { }\n"
		);

	[Test]
	public Task Blank_lines_at_the_end_are_collapsed_when_the_region_was_restored() =>
		FormatsExactly(
			"#pragma warning disable format\nclass   C { }\n#pragma warning restore format\n\n\n",
			"#pragma warning disable format\nclass   C { }\n#pragma warning restore format\n"
		);

	[Test]
	public Task A_using_directive_inside_a_region_keeps_its_spacing() =>
		FormatsExactly(
			"#pragma warning disable format\nusing   System;\nusing  static   System.Math;\nusing Foo   =   System.Text.StringBuilder;\n#pragma warning restore format\nnamespace N { }\n",
			"#pragma warning disable format\nusing   System;\nusing  static   System.Math;\nusing Foo   =   System.Text.StringBuilder;\n#pragma warning restore format\nnamespace N { }\n"
		);

	[Test]
	public Task A_trailing_comment_on_a_suppressed_statement_keeps_its_gap() =>
		FormatsExactly(
			"class C\n{\n    void M()\n    {\n#pragma warning disable format\n        int   x;   // c\n        x  =  1;\t// d\n        x  =  2;   /* e */   // f\n#pragma warning restore format\n    }\n}\n",
			"class C\n{\n    void M()\n    {\n#pragma warning disable format\n        int   x;   // c\n        x  =  1;\t// d\n        x  =  2;   /* e */   // f\n#pragma warning restore format\n    }\n}\n"
		);

	[Test]
	public Task Trailing_whitespace_on_the_last_suppressed_statement_stays() =>
		FormatsExactly(
			"class C\n{\n    void M()\n    {\n#pragma warning disable format\n        M(  );   \n#pragma warning restore format\n        M();\n    }\n}\n",
			"class C\n{\n    void M()\n    {\n#pragma warning disable format\n        M(  );   \n#pragma warning restore format\n        M();\n    }\n}\n"
		);

	[Test]
	public Task Trailing_whitespace_on_the_last_suppressed_member_stays() =>
		FormatsExactly(
			"class C\n{\n#pragma warning disable format\n    int  x;   \n    int  y;   // c   \n#pragma warning restore format\n    int z;\n}\n",
			"class C\n{\n#pragma warning disable format\n    int  x;   \n    int  y;   // c   \n#pragma warning restore format\n    int z;\n}\n"
		);

	[Test]
	public Task A_trailing_comment_on_the_last_token_of_a_whole_file_region_keeps_its_whitespace() =>
		FormatsExactly("#pragma warning disable format\nclass C {   }   // f   \n", "#pragma warning disable format\nclass C {   }   // f   \n");
}
