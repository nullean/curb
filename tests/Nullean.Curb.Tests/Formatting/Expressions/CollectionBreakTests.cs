namespace Nullean.Curb.Tests.Formatting.Expressions;

/// <summary>
/// Breaks the author placed around collection expressions, initializers and block lambdas stay where
/// they are with no width set, as <c>dotnet format whitespace</c> leaves them. See
/// <see href="https://github.com/nullean/curb/issues/107">issue #107</see> for a value below the
/// <c>=</c> and <see href="https://github.com/nullean/curb/issues/113">issue #113</see> for a
/// collection broken partway through.
/// </summary>
public class CollectionBreakTests : FormattingTest
{
	[Test]
	public Task Values_that_bring_their_own_brackets_stay_below_a_field_equals() =>
		Unchanged(
			"""
		public class C
		{
		    private int[] _numbers =
		        [1, 2, 3];

		    private Options _options =
		        new Options { Retries = 3 };

		    private Action _callback =
		        () =>
		        {
		            Run();
		        };
		}
		"""
		);

	[Test]
	public Task Values_that_bring_their_own_brackets_stay_below_a_local_equals() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        int[] numbers =
		            [1, 2, 3];
		        var options =
		            new Options { Retries = 3 };
		        var flags =
		            new[] { true, false };
		        int[] array =
		            { 1, 2, 3 };
		        var anonymous =
		            new { A = 1 };
		        Action callback =
		            () =>
		            {
		                Run();
		            };
		    }
		}
		"""
		);

	[Test]
	public Task Values_that_bring_their_own_brackets_stay_below_an_assignment() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        numbers =
		            [4, 5];
		        options =
		            new Options { Retries = 3 };
		        callback =
		            () =>
		            {
		                Run();
		            };
		    }
		}
		"""
		);

	[Test]
	public Task An_opened_out_creation_below_the_equals_keeps_its_braces_under_new() =>
		Unchanged(
			"""
		public class C
		{
		    private Options _options =
		        new Options
		        {
		            Retries = 3,
		        };

		    private List<int> _list =
		        new List<int>
		        {
		            1,
		            2,
		        };
		}
		"""
		);

	[Test]
	public Task A_trailing_comment_after_the_equals_keeps_the_value_below() =>
		Unchanged("""
		public class C
		{
		    private int[] _numbers = // the defaults
		        [1, 2, 3];
		}
		""");

	[Test]
	public Task An_array_initializer_brace_below_the_equals_keeps_its_own_line() =>
		Unchanged(
			"""
		public class C
		{
		    private static readonly int[] Numbers =
		    {
		        1,
		        2,
		    };
		}
		"""
		);

	/// <summary>
	/// A bracket below the <c>=</c> stays at whichever level the author put it, as <c>dotnet format</c>
	/// leaves it: the declaration's own, one level in, or deeper.
	/// </summary>
	[Test]
	public Task An_opened_out_collection_below_the_equals_keeps_the_level_the_author_gave_it() =>
		Unchanged(
			"""
		public class C
		{
		    private int[] _first =
		    [
		        1,
		        2,
		    ];

		    private int[] _second =
		        [
		            1,
		            2,
		        ];

		    private int[] _third =
		            [
		                1,
		            ];
		}
		"""
		);

	[Test]
	public Task Values_below_the_equals_keep_a_deeper_indent() =>
		Unchanged(
			"""
		public class C
		{
		    private int[] _numbers =
		            [1, 2, 3];

		    private Options _options =
		            new Options
		            {
		                Retries = 3,
		            };

		    private int _count =
		            Compute();
		}
		"""
		);

	/// <summary>
	/// <c>dotnet format</c> does not apply <c>csharp_new_line_before_open_brace</c> to a collection
	/// expression or to an array or collection initializer, so each bracket stays where the author put it.
	/// </summary>
	[Test]
	public Task Without_a_brace_line_collection_brackets_stay_where_the_author_put_them() =>
		Unchanged(
			"""
		public class C {
		    private int[] _numbers =
		        [
		            1,
		            2,
		        ];

		    private int[] _first =
		    [
		        1,
		    ];

		    private int[] _array =
		        {
		            1,
		            2,
		        };

		    private List<int> _list = new List<int>
		    {
		        1,
		    };
		}
		""",
			editorConfig: "csharp_new_line_before_open_brace = none"
		);

	[Test]
	public Task Values_below_the_equals_indent_with_tabs() =>
		Unchanged(
			"public class C\n{\n\tprivate int[] _numbers =\n\t\t[1, 2, 3];\n\n\tprivate Action _callback =\n\t\t() =>\n\t\t{\n\t\t\tRun();\n\t\t};\n}",
			editorConfig: "indent_style = tab"
		);

	[Test]
	public Task A_collection_the_author_broke_partway_keeps_its_brackets_on_the_equals_line() =>
		Unchanged(
			"""
		public class C
		{
		    public int[] M()
		    {
		        int[] a = [1,
		                2];
		        return a;
		    }
		}
		"""
		);

	[Test]
	public Task Collection_continuation_lines_keep_the_column_the_author_gave_them() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        int[] a = [1,
		            2];
		        int[] b = [1,
		                   2,
		                   3];
		        int[] c = [
		                1,
		              2,
		            ];
		    }
		}
		"""
		);

	// Issue #357: dotnet format moves the line a collection starts on, and the line just inside its `[`, but
	// leaves every line after a comma where the author put it, a `]` after a trailing comma included.
	[Test]
	public Task A_reindented_statement_leaves_its_collection_lines_after_a_comma() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		          int[] a = [1,
		                     2];
		    int[] b =
		        [
		            1,
		        ];
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        int[] a = [1,
		                     2];
		        int[] b =
		            [
		                1,
		        ];
		    }
		}
		"""
		);

	[Test]
	public Task Aligned_collection_lines_keep_their_column_with_tabs() =>
		Unchanged(
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tint[] a = [1,\n\t\t\t\t   2];\n\t\tint[] b =\n\t\t\t[\n\t\t\t\t1,\n\t\t\t];\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	[Test]
	public Task A_nested_aligned_collection_keeps_its_columns() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        int[][] a = [[1,
		                      2],
		                     [3]];
		        Use([1,
		             2]);
		    }
		}
		"""
		);

	[Test]
	public Task A_collection_keeps_each_break_where_the_author_put_it() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        int[] a = [
		            1, 2];
		        int[] b = [1, 2
		        ];
		        int[] c = [1,
		            2,];
		        int[] d = [
		            1,
		            2
		        ];
		        a = [1,
		            2];
		    }
		}
		"""
		);

	[Test]
	public Task A_nested_collection_keeps_its_partial_break() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        int[][] a = [[1,
		                2], [3]];
		    }
		}
		"""
		);

	[Test]
	public Task Comments_between_collection_elements_add_no_lines() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        int[] a = [1, // one
		            2];
		        int[] b = [1,
		            // two
		            2];
		        int[] c = [1, /* one */
		            2];
		    }
		}
		"""
		);

	[Test]
	public Task A_partially_broken_collection_indents_with_tabs() =>
		Unchanged("public class C\n{\n\tpublic void M()\n\t{\n\t\tint[] a = [1,\n\t\t\t2];\n\t}\n}", editorConfig: "indent_style = tab");

	[Test]
	public Task An_array_initializer_broken_inside_an_element_is_not_opened_out() =>
		Unchanged(
			"""
		public class C
		{
		    public bool[] Flags(bool a, bool b)
		    {
		        var flags = new[] { a ||
		                            b };
		        return flags;
		    }
		}
		"""
		);

	/// <summary>
	/// An element off the indent grid keeps its column, and its own lines keep theirs rather than
	/// following it off the grid. See <see href="https://github.com/nullean/curb/issues/138">issue #138</see>.
	/// </summary>
	[Test]
	public Task An_off_grid_element_leaves_its_argument_lines_where_they_are() =>
		Unchanged(
			"""
		public class C
		{
		    public object[] M()
		    {
		        var items = new object[]
		        {
		             Create(
		                1,
		                2),
		            Create(
		                3,
		                4),
		        };
		        return items;
		    }

		    private static object Create(int a, int b) => a + b;
		}
		"""
		);

	[Test]
	public Task Elements_two_and_three_columns_off_the_grid_leave_their_argument_lines_where_they_are() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var a = new object[]
		        {
		              Create(
		                3,
		                4),
		               Create(
		                5,
		                6),
		        };
		        object[] b =
		        [
		             Create(
		                 1,
		                 2),
		              Create(
		                  3,
		                  4),
		        ];
		    }
		}
		"""
		);

	[Test]
	public Task An_off_grid_element_leaves_its_argument_lines_where_they_are_with_tabs() =>
		Unchanged(
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tvar a = new object[]\n\t\t{\n\t\t\t Create(\n\t\t\t\t1,\n\t\t\t\t2),\n\t\t\t  Create(\n\t\t\t\t3,\n\t\t\t\t4),\n\t\t};\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	/// <summary>
	/// An element that shares the bracket's line leaves its argument lines where the author put them too,
	/// rather than one level in from the statement.
	/// </summary>
	[Test]
	public Task An_element_on_the_bracket_line_leaves_its_argument_lines_where_they_are() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        int[] a = [Make(
		                       1),
		            2];
		        int[] b = [Make(
		            1),
		            2];
		        int[] c = [0, Make(
		                          1),
		            2];
		        var d = new List<int> { Make(
		                                    1),
		            2 };
		        int[] e = [Make(
		                       Inner(
		                           1)),
		            2];
		    }
		}
		"""
		);

	[Test]
	public Task An_element_on_the_bracket_line_leaves_its_argument_lines_where_they_are_with_tabs() =>
		Unchanged(
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tint[] a = [Make(\n\t\t\t1),\n\t\t\t2];\n\t\tint[] b = [Make(\n\t\t\t\t1),\n\t\t\t2];\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	/// <summary>
	/// A creation element whose initializer brace the author put on a line of its own leaves that brace
	/// where they put it, with the initializer's lines following it, and keeps an initializer they wrote on
	/// that one line on it.
	/// </summary>
	[Test]
	public Task A_nested_object_initializer_in_a_collection_stays_where_the_author_put_it() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var a = new List<Person> { new Person
		        { Name = "a", } };
		        var b = new List<Person> { new Person
		            { Name = "a", } };
		        var c = new List<Person> { new Person
		        {
		            Name = "a",
		        } };
		        var d = new List<Person> { new Person
		        { Name = "a", }, new Person
		        { Name = "b", } };
		        var e = new List<Person> { new()
		        {
		            Name = "a",
		        } };
		        var f = new List<Person> { new Person(1)
		        {
		            Name = "a",
		        } };
		        List<Person> g = [new Person
		        {
		            Name = "a",
		        }];
		        var h = new List<Person>
		        {
		            new Person
		            { Name = "a", },
		            new Person
		                {
		                    Name = "b",
		                },
		        };
		    }
		}
		"""
		);

	[Test]
	public Task A_nested_object_initializer_in_a_collection_stays_where_the_author_put_it_with_tabs() =>
		Unchanged(
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tvar a = new List<Person> { new Person\n\t\t{ Name = \"a\", } };\n\t\tvar c = new List<Person> { new Person\n\t\t{\n\t\t\tName = \"a\",\n\t\t} };\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	[Test]
	public Task Initializer_continuation_lines_keep_the_column_the_author_gave_them() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var a = new[] { 1,
		                        2 };
		        var b = new List<int>
		          {
		               1,
		          };
		        var c = new[] {
		                1,
		           };
		    }

		    private static readonly int[] F =
		        {
		            1,
		          2,
		        };
		}
		"""
		);

	[Test]
	public Task Array_and_collection_initializers_keep_each_break_where_the_author_put_it() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var a = new[] { 1,
		            2 };
		        var b = new List<int> { 1,
		            2 };
		        int[] c = { 1,
		            2 };
		        var d = new[] { 1, // one
		            2 };
		        var e = new[] { new[] { 1,
		                2 }, new[] { 3 } };
		    }
		}
		"""
		);

	/// <summary>
	/// A blank line between two elements kept at the author's column survives, as it does between
	/// elements on the indent (see <c>BlankLineTests</c>), after a trailing comment too.
	/// </summary>
	[Test]
	public Task A_blank_line_between_elements_kept_at_their_column_is_kept() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        int[] a = [1,

		                   2];
		        var b = new List<int> { 1, // one

		            2 };
		        int[] c =
		        [
		            1,

		              2,
		        ];
		    }
		}
		"""
		);

	/// <summary>
	/// <c>dotnet format</c> opens out an object initializer that spans lines, so this one still does.
	/// </summary>
	[Test]
	public Task An_object_initializer_broken_inside_a_member_is_still_opened_out() =>
		Formats(
			"""
		public class C
		{
		    public void M(bool a, bool b)
		    {
		        var options = new Options { Flag = a ||
		            b };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M(bool a, bool b)
		    {
		        var options = new Options
		        {
		            Flag = a ||
		            b
		        };
		    }
		}
		"""
		);

	[Test]
	public Task Deterministic_layout_still_joins_what_fits() =>
		Formats(
			"""
		public class C
		{
		    private int[] _numbers =
		        [1, 2, 3];

		    private Options _options =
		        new Options { Retries = 3 };

		    public void M()
		    {
		        int[] a = [1,
		            2];
		        var b = new[] { 1,
		            2 };
		    }
		}
		""",
			"""
		public class C
		{
		    private int[] _numbers = [1, 2, 3];

		    private Options _options = new Options { Retries = 3 };

		    public void M()
		    {
		        int[] a = [1, 2];
		        var b = new[] { 1, 2 };
		    }
		}
		""",
			editorConfig: "max_line_length = 120"
		);

	/// <summary>
	/// A collection that opens on the <c>=&gt;</c> line stays there, with its elements one level in and its
	/// closing bracket at the member's level. See
	/// <see href="https://github.com/nullean/curb/issues/126">issue #126</see>.
	/// </summary>
	[Test]
	public Task A_collection_on_an_expression_body_arrow_line_stays_there() =>
		Unchanged(
			"""
		public class C
		{
		    public int[] L() => [
		        1,
		        2,
		    ];

		    public int[] Short() => [1, 2];

		    public int[] Values => [
		        1,
		        2,
		    ];
		}
		"""
		);

	[Test]
	public Task A_collection_on_a_lambda_or_switch_arm_arrow_line_stays_there() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(int k)
		    {
		        Func<int[]> f = () => [
		            1,
		            2,
		        ];
		        var x = k switch
		        {
		            0 => [
		                1,
		            ],
		            1 => [1, 2],
		            _ => new[] {
		                3,
		            },
		        };
		        Use(() => [
		            1,
		        ]);
		    }
		}
		"""
		);

	[Test]
	public Task Collections_and_initializers_on_an_arrow_line_keep_their_breaks() =>
		Unchanged(
			"""
		public class C
		{
		    public int[] Partial() => [1,
		        2];

		    public int[] Below() =>
		        [
		            1,
		        ];

		    public int[] Array() => new[] {
		        1,
		    };

		    public List<int> List() => new List<int>
		    {
		        1,
		    };
		}
		"""
		);

	[Test]
	public Task A_collection_on_an_arrow_line_indents_with_tabs() =>
		Unchanged(
			"public class C\n{\n\tpublic int[] L() => [\n\t\t1,\n\t\t2,\n\t];\n\n\tpublic void M()\n\t{\n\t\tFunc<int[]> f = () => [\n\t\t\t1,\n\t\t];\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	/// <summary>
	/// <c>dotnet format</c> aligns a comment under a trailing comment above it in a statement or an
	/// argument list, but leaves one between collection elements where it is.
	/// </summary>
	[Test]
	public Task A_comment_under_a_trailing_comment_between_elements_stays_where_it_is() =>
		Unchanged(
			"""
		public class C
		{
		    public int[] Values => [
		        1, // one
		        // two
		        2,
		    ];

		    public void M()
		    {
		        int[] a = [1, // one
		                   // two
		                   2];
		        var b = new[] {
		            1, // one
		            // two
		            2,
		        };
		        var c = new List<int>
		        {
		            1, // one
		            // two
		            2,
		        };
		    }
		}
		"""
		);

	[Test]
	public Task A_trailing_comment_after_the_arrow_adds_no_blank_line() =>
		Unchanged(
			"""
		public class C
		{
		    public int[] Values() => // the defaults
		        [1, 2];

		    public void M()
		    {
		        Func<int[]> f = () => // the defaults
		            [1, 2];
		    }
		}
		"""
		);

	[Test]
	public Task A_switch_arm_value_below_the_arrow_stays_there() =>
		Unchanged(
			"""
		public class C
		{
		    public int[] M(int k) => k switch
		    {
		        0 => // zero
		            [1],
		        1 =>
		            [2, 3],
		        _ => [],
		    };
		}
		"""
		);

	/// <summary>
	/// A dictionary initializer's brace stays on the line of its own the author gave it, at the column they gave it,
	/// as <c>dotnet format</c> leaves it. See <see href="https://github.com/nullean/curb/issues/137">issue #137</see>.
	/// </summary>
	[Test]
	public Task A_dictionary_initializer_keeps_its_brace_below_new() =>
		Unchanged(
			"""
		public class C
		{
		    private readonly Dictionary<string, int> _lookup =
		        new Dictionary<string, int>
		        {
		            { "a", 1 },
		            { "b", 2 },
		        };

		    public void M()
		    {
		        var lookup = new Dictionary<string, int>
		        {
		            { "a", 1 },
		        };
		        Use(new Dictionary<string, int>()
		        {
		            { "a", 1 },
		        });
		    }
		}
		"""
		);

	[Test]
	public Task A_reindented_statement_leaves_its_dictionary_brace_where_it_is() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		          var lookup = new Dictionary<string, int>
		      {
		            { "a", 1 },
		        };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var lookup = new Dictionary<string, int>
		      {
		            { "a", 1 },
		        };
		    }
		}
		"""
		);

	[Test]
	public Task A_dictionary_initializer_keeps_its_brace_below_new_with_tabs() =>
		Unchanged(
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tvar lookup = new Dictionary<string, int>\n\t\t{\n\t\t\t{ \"a\", 1 },\n\t\t};\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	// Issue #199: dotnet format keeps each line of a dictionary where it is but writes its indent in the
	// configured style. Written with spaces under tabs, the brace was joined onto `new` and the entries
	// kept their spaces.
	[Test]
	public Task Under_tabs_a_dictionary_written_with_spaces_keeps_its_columns_in_tabs() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		        var d = new Dictionary<int, int>
		        {
		            { 1, 2 },
		              { 3, 4 },
		        };
		        var grid = new int[,] { { 1, 2 },
		                                { 3, 4 } };
		    }
		}
		""",
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tvar d = new Dictionary<int, int>\n\t\t{\n\t\t\t{ 1, 2 },\n\t\t\t  { 3, 4 },\n\t\t};\n\t\tvar grid = new int[,] { { 1, 2 },\n\t\t\t\t\t\t\t\t{ 3, 4 } };\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	[Test]
	public Task Under_tabs_a_dictionary_line_after_a_comment_or_inside_a_string_is_left_as_written() =>
		Formats(
			// The two lines dotnet format does not restyle: one whose trivia holds a comment, and a string's
			// own content.
			"public class C\n{\n    public void M()\n    {\n        var d = new Dictionary<string, string>\n        {\n            { \"a\", \"b\" }, // one\n            { \"c\", @\"x\n        y\" },\n            { \"e\", \"f\" },\n            // own line\n            { \"g\", \"h\" },\n        };\n    }\n}",
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tvar d = new Dictionary<string, string>\n\t\t{\n\t\t\t{ \"a\", \"b\" }, // one\n            { \"c\", @\"x\n        y\" },\n\t\t\t{ \"e\", \"f\" },\n            // own line\n            { \"g\", \"h\" },\n\t\t};\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	[Test]
	public Task Under_spaces_a_dictionary_written_with_tabs_keeps_its_columns_in_spaces() =>
		Formats(
			"public class C\n{\n    public void M()\n    {\n        var d = new Dictionary<int, int>\n\t\t{\n\t\t\t{ 1, 2 },\n\t\t\t  { 3, 4 },\n\t\t};\n    }\n}",
			"""
		public class C
		{
		    public void M()
		    {
		        var d = new Dictionary<int, int>
		        {
		            { 1, 2 },
		              { 3, 4 },
		        };
		    }
		}
		"""
		);

	/// <summary>
	/// An initializer whose brace the author put on a line of its own, with every member on that line, stays as
	/// written. See <see href="https://github.com/nullean/curb/issues/136">issue #136</see>.
	/// </summary>
	[Test]
	public Task An_initializer_broken_only_before_its_brace_keeps_its_members_on_the_brace_line() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var list = new List<int>
		        { 1, 2 };
		        var array = new[]
		        { 1, 2 };
		        var sized = new int[]
		        { 1, 2 };
		        var options = new Options
		        { Retries = 3 };
		        Options implicitly = new()
		        { Retries = 3 };
		        var withArguments = new List<int>(2)
		        { 1, 2 };
		        var anonymous = new
		        { A = 1, B = 2 };
		        Use(new List<int>
		        { 1, 2 });
		    }
		}
		"""
		);

	[Test]
	public Task A_wrapped_creation_moves_a_one_line_initializer_below_it_without_opening_it_out() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		        var options = new Options(1,
		            2) { Retries = 3 };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var options = new Options(1,
		            2)
		        { Retries = 3 };
		    }
		}
		"""
		);

	// Issue #306: dotnet format leaves a comma the author put first on its line where it is, in a tuple
	// and a collection as in an argument list (#269), and moves it only as far as the line the list starts
	// on moved.
	[Test]
	public Task A_leading_comma_stays_first_on_its_line_in_a_tuple_or_collection() =>
		Unchanged(
			"""
		using System.Collections.Generic;

		public class C
		{
		    void M()
		    {
		        var t = (1
		          , 2
		          , 3);
		        var t2 = (1 // one
		          , 2);
		        var t3 = (
		            1
		          , 2
		        );
		        var l = new List<int> { 1
		          , 2 };
		        int[] a = { 1 // one
		          , 2 };
		        var b = new[] { 1
		                      , 2 };
		        var l2 = new List<int>
		        {
		            1
		          , 2
		              // two
		          , 3

		          , 4
		        };
		        List<int> e = [1
		          , 2];
		        List<int> e2 =
		        [
		            1
		          , 2 // two
		                // under two
		          , 3
		        ];
		    }
		}
		"""
		);

	// A tuple's comma line moves with the line the tuple starts on. A collection's stays at the column the
	// author gave it, as dotnet format leaves it (issue #357).
	[Test]
	public Task A_leading_comma_moves_with_its_line_in_a_tuple_but_not_in_a_collection() =>
		Formats(
			"""
		using System.Collections.Generic;

		public class C
		{
		  void M()
		  {
		      var t = (1
		        , 2);
		      List<int> l = new() { 1
		        , 2 };
		      int[] e =
		      [
		          1,
		            // one
		          2
		        , 3,
		      ];
		  }
		}
		""",
			"""
		using System.Collections.Generic;

		public class C
		{
		    void M()
		    {
		        var t = (1
		          , 2);
		        List<int> l = new() { 1
		        , 2 };
		        int[] e =
		        [
		            1,
		            // one
		          2
		        , 3,
		      ];
		    }
		}
		"""
		);

	[Test]
	public Task A_width_still_joins_a_comma_first_tuple_or_collection() =>
		Formats(
			"""
		using System.Collections.Generic;

		public class C
		{
		    void M()
		    {
		        var t = (1
		          , 2);
		        var l = new List<int> { 1
		          , 2 };
		        List<int> e = [1
		          , 2];
		    }
		}
		""",
			"""
		using System.Collections.Generic;

		public class C
		{
		    void M()
		    {
		        var t = (1, 2);
		        var l = new List<int> { 1, 2 };
		        List<int> e = [1, 2];
		    }
		}
		""",
			editorConfig: "max_line_length = 120"
		);

	/// <summary>
	/// Issue #307: <c>dotnet format</c> leaves a comment on its own line in a collection initializer, an
	/// array initializer or a collection expression at the column the author gave it, as it leaves the
	/// elements. In an object initializer and a tuple it moves the comment to the element's column.
	/// </summary>
	[Test]
	public Task A_comment_between_collection_elements_keeps_its_column() =>
		Unchanged(
			"""
		using System.Collections.Generic;

		public class C
		{
		    void M()
		    {
		        var l = new List<int>
		        {
		                // first
		            1,
		        // one
		            2, // two
		               // under two
		            3,
		                // before close
		        };
		        int[] a =
		        {
		            1,
		          /* one */
		            2,
		        };
		        var n = new List<C>
		        {
		            new C(),
		                // between
		            new C { X = 1 },
		        };
		        var m = new C
		        {
		            X = 1,
		            L =
		            {
		                1,
		                  // between
		                2,
		            },
		        };
		        List<int> e =
		        [
		              // first
		            1,
		              // one
		            2,
		          // before close
		        ];
		    }

		    int X;
		    List<int> L;
		}
		"""
		);

	[Test]
	public Task A_comment_between_object_initializer_or_tuple_elements_takes_the_element_column() =>
		Formats(
			"""
		public class C
		{
		    void M()
		    {
		        var o = new C
		        {
		            X = 1,
		         // between
		            Y = 2,
		        };
		        var t = (1,
		              // between
		            2);
		    }

		    int X, Y;
		}
		""",
			"""
		public class C
		{
		    void M()
		    {
		        var o = new C
		        {
		            X = 1,
		            // between
		            Y = 2,
		        };
		        var t = (1,
		            // between
		            2);
		    }

		    int X, Y;
		}
		"""
		);

	// The statement moves, and the initializer's brace, elements and comments stay at the columns the author
	// gave them, as dotnet format leaves them (issue #357).
	[Test]
	public Task A_comment_between_collection_elements_stays_when_its_statement_moves() =>
		Formats(
			"""
		using System.Collections.Generic;

		public class C
		{
		  void M()
		  {
		      var l = new List<int>
		      {
		          1,
		        // one
		          2,
		              // close
		      };
		  }
		}
		""",
			"""
		using System.Collections.Generic;

		public class C
		{
		    void M()
		    {
		        var l = new List<int>
		      {
		          1,
		        // one
		          2,
		              // close
		      };
		    }
		}
		"""
		);

	/// <summary>
	/// Issue #357: when the line an array creation starts on moves, dotnet format moves that line and leaves
	/// the element lines the author broke inside the braces at the columns they gave them.
	/// </summary>
	[Test]
	public Task A_moved_array_creation_leaves_its_element_lines_where_they_were() =>
		Formats(
			"""
		public class C
		{
		      public void M()
		      {
		            int[] h =
		                    new[] { 1,
		                        2 };
		            int[] k = new[] { 1,
		                2 };
		            int[] g =
		                    new[] { 1, 2 };
		      }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        int[] h =
		                new[] { 1,
		                        2 };
		        int[] k = new[] { 1,
		                2 };
		        int[] g =
		                new[] { 1, 2 };
		    }
		}
		"""
		);

	/// <summary>
	/// The rest of issue #357, form by form, as dotnet format leaves each in a statement that moves. Element,
	/// comma and comment lines stay in every array and collection initializer. A brace on a line of its own
	/// moves, except a collection initializer's. The closing brace stays, except an array creation's below
	/// a brace of its own, which moves with it and takes the comment above it along. In a collection expression
	/// the line just inside the `[` moves, and so does the `]` unless a trailing comma comes before it.
	/// </summary>
	[Test]
	public Task Initializer_lines_stay_where_dotnet_format_leaves_them_when_their_statement_moves() =>
		Formats(
			"""
		using System;
		using System.Collections.Generic;

		public class C
		{
		      public unsafe void M()
		      {
		            int[] a = new int[]
		            {
		                1,
		                2
		                // last
		            };
		            int[] b = new[]
		            {
		                1,
		                2
		            };
		            int[] c =
		            {
		                1, 2
		            };
		            Span<int> s = stackalloc int[]
		            {
		                1,
		                2
		            };
		            List<int> l = new List<int>
		            {
		                1,
		                2
		            };
		            List<int> n = new() {
		                1, // one
		                2 // two
		            };
		            int[] d = new int[] { 1,
		                /* two */ 2,
		                // three
		                3,
		            };
		            int[] e =
		            [
		                1,
		                2
		            ];
		            int[] f = [
		                1,
		                2,
		            ];
		      }
		}
		""",
			"""
		using System;
		using System.Collections.Generic;

		public class C
		{
		    public unsafe void M()
		    {
		        int[] a = new int[]
		        {
		                1,
		                2
		            // last
		        };
		        int[] b = new[]
		        {
		                1,
		                2
		            };
		        int[] c =
		        {
		                1, 2
		            };
		        Span<int> s = stackalloc int[]
		        {
		                1,
		                2
		            };
		        List<int> l = new List<int>
		            {
		                1,
		                2
		            };
		        List<int> n = new() {
		                1, // one
		                2 // two
		            };
		        int[] d = new int[] { 1,
		                /* two */ 2,
		                // three
		                3,
		            };
		        int[] e =
		        [
		            1,
		                2
		        ];
		        int[] f = [
		            1,
		                2,
		            ];
		    }
		}
		"""
		);

	[Test]
	public Task Initializer_lines_that_stay_keep_their_column_with_tabs() =>
		Formats(
			"public class C\n{\n\t\tpublic void M()\n\t\t{\n\t\t\t\tint[] h =\n\t\t\t\t\t\tnew[] { 1,\n\t\t\t\t\t\t    2 };\n\t\t\t\tint[] k = [1,\n                  2];\n\t\t\t\tvar l = new System.Collections.Generic.List<int>\n\t\t\t\t{\n\t\t\t\t\t1,\n\t\t\t\t      2\n\t\t\t\t};\n\t\t}\n}",
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tint[] h =\n\t\t\t\tnew[] { 1,\n\t\t\t\t\t\t\t2 };\n\t\tint[] k = [1,\n\t\t\t\t  2];\n\t\tvar l = new System.Collections.Generic.List<int>\n\t\t\t\t{\n\t\t\t\t\t1,\n\t\t\t\t\t  2\n\t\t\t\t};\n\t}\n}",
			editorConfig: "indent_style = tab"
		);
}
