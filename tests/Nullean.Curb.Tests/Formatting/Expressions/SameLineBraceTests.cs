namespace Nullean.Curb.Tests.Formatting.Expressions;

/// <summary>
/// With the braces of patterns, lambdas and anonymous types left on the line they open on
/// (<c>csharp_new_line_before_open_brace</c> without <c>lambdas</c>, <c>anonymous_types</c> or
/// <c>object_collection_array_initializers</c>), <c>dotnet format whitespace</c> leaves the author's block layout
/// alone: members one level in from the statement, the closing brace back on it. See
/// <see href="https://github.com/nullean/curb/issues/395">issue #395</see>, shapes 1 to 3. Each input here is clean
/// for <c>dotnet format whitespace --verify-no-changes</c>.
/// </summary>
public class SameLineBraceTests : FormattingTest
{
	private const string Braces = "csharp_new_line_before_open_brace = methods, types, control_blocks, local_functions";

	private const string Tabs = Braces + "\nindent_style = tab\ntab_width = 4\nindent_size = 4";

	[Test]
	public Task A_property_pattern_in_an_if_condition_keeps_its_members_one_level_in() =>
		Unchanged(
			"""
		class C
		{
		    bool M(object o)
		    {
		        if (o is Node {
		            Name: "x",
		            IsStatic: true
		        } node)
		        {
		            return node.Items != null;
		        }
		        return false;
		    }
		}
		""",
			editorConfig: Braces
		);

	[Test]
	public Task A_property_pattern_in_an_if_condition_keeps_its_members_one_level_in_with_tabs() =>
		Unchanged(
			"class C\n{\n\tbool M(object o)\n\t{\n\t\tif (o is Node {\n\t\t\tName: \"x\",\n\t\t\tIsStatic: true\n\t\t} node)\n\t\t{\n\t\t\treturn node.Items != null;\n\t\t}\n\t\treturn false;\n\t}\n}",
			editorConfig: Tabs
		);

	[Test]
	public Task A_creation_or_lambda_ending_an_if_condition_keeps_its_block_one_level_in() =>
		Unchanged(
			"""
		class C
		{
		    bool M(List<int> list)
		    {
		        if (Foo(new Node {
		            Name = "x",
		            IsStatic = true
		        }))
		        {
		            return true;
		        }
		        if (list.Any(x => {
		            return x > 0;
		        }))
		        {
		            return true;
		        }
		        return false;
		    }
		}
		""",
			editorConfig: Braces
		);

	[Test]
	public Task A_block_lambda_as_a_tuple_element_in_an_argument_keeps_its_body_one_level_in() =>
		Unchanged(
			"""
		class C
		{
		    void M(List<(int, Func<int>)> list)
		    {
		        list.Add((1, () => {
		            int x = 1;
		            return x;
		        }
		        ));
		    }
		}
		""",
			editorConfig: Braces
		);

	[Test]
	public Task A_block_lambda_as_a_tuple_element_in_an_argument_keeps_its_body_one_level_in_with_tabs() =>
		Unchanged(
			"class C\n{\n\tvoid M(List<(int, Func<int>)> list)\n\t{\n\t\tlist.Add((1, () => {\n\t\t\tint x = 1;\n\t\t\treturn x;\n\t\t}\n\t\t));\n\t}\n}",
			editorConfig: Tabs
		);

	[Test]
	public Task An_anonymous_type_after_select_keeps_the_alignment_of_its_query() =>
		Unchanged(
			"class C\n{\n\tobject M(int[] xs)\n\t{\n\t\treturn from x in xs\n\t\t\t   where x > 0\n\t\t\t   select new {\n\t\t\t\t   A = x,\n\t\t\t\t   B = Math.Abs(x)\n\t\t\t   };\n\t}\n}",
			editorConfig: Tabs
		);

	// nullean/curb#414: the same hang, in the places a condition or an argument list adds a level of its own.

	[Test]
	public Task A_property_pattern_in_a_chained_condition_keeps_its_members_one_level_in_from_the_statement() =>
		Unchanged(
			"""
		class P
		{
		    public int Kind, Input;
		}

		class C
		{
		    string M(object target, int major)
		    {
		        if (target is P {
		            Kind: 1,
		            Input: 2
		        } && major == 0)
		        {
		            return null;
		        }
		        if (major == 0 && major != 1 && target is P {
		            Kind: 1
		        })
		        {
		            return null;
		        }
		        while (target is P {
		            Kind: 1
		        } || target is P {
		            Input: 2
		        })
		        {
		        }
		        return null;
		    }
		}
		""",
			editorConfig: Braces
		);

	[Test]
	public Task A_property_pattern_in_an_argument_keeps_its_members_one_level_in_from_the_statement() =>
		Unchanged(
			"""
		class C
		{
		    void M(object target)
		    {
		        Check(target is P {
		            Kind: 1
		        }, 3);
		    }
		}
		""",
			editorConfig: Braces
		);

	[Test]
	public Task A_block_lambda_before_the_last_tuple_element_keeps_its_body_one_level_in() =>
		Unchanged(
			"""
		class C
		{
		    void M(List<(Func<int>, string)> list)
		    {
		        list.Add((() => {
		            var x = 1;
		            return x;
		        }, "name"));
		    }
		}
		""",
			editorConfig: Braces
		);

	[Test]
	public Task An_initializer_in_a_tuple_element_keeps_its_members_one_level_in() =>
		Unchanged(
			"""
		class C
		{
		    void M(object target)
		    {
		        Add((target, new P {
		            Kind = 1,
		            Input = 2
		        }), "name");
		    }
		}
		""",
			editorConfig: Braces
		);
}
