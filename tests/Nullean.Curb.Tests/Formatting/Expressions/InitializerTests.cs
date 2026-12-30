namespace Nullean.Curb.Tests.Formatting.Expressions;

/// <summary>Object creation, initializers, collections, tuples and patterns.</summary>
public class InitializerTests : FormattingTest
{
	// ---- object creation ----------------------------------------------------------------------

	[Test]
	public Task Object_creation() =>
		Unchanged("""
		public class C
		{
		    public void M()
		    {
		        var value = new Thing();
		    }
		}
		""");

	// A creation whose argument list the author broke, with the initializer's brace on its own line, had
	// two breaks ahead of that brace: one aimed at the list's group, one for where the author put it.
	// Printed together they left a blank line, issue #195.
	[Test]
	public Task Broken_arguments_keep_the_initializer_brace_on_the_next_line() =>
		Unchanged(
			"""
		public class C
		{
		    public static Settings Create() =>
		        new Settings(
		            "first")
		        {
		            Value = 1,
		        };
		}
		"""
		);

	[Test]
	public Task Broken_arguments_of_a_creation_passed_as_an_argument_keep_the_initializer_brace_on_the_next_line() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        list.Add(new Settings(
		            "first")
		        {
		            Value = 1,
		        });
		    }
		}
		"""
		);

	[Test]
	public Task Broken_arguments_of_an_implicit_creation_keep_the_initializer_brace_on_the_next_line() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        Settings value = new(
		            "first")
		        {
		            Value = 1,
		        };
		    }
		}
		"""
		);

	[Test]
	public Task Broken_arguments_of_a_with_expression_keep_the_initializer_brace_on_the_next_line() =>
		Unchanged(
			"""
		public class C
		{
		    public Settings M()
		    {
		        return Make(
		            "first") with
		        {
		            Value = 1,
		        };
		    }
		}
		"""
		);

	// A creation that hugs a block-bodied lambda spans lines because the block does, and dotnet format then
	// puts the initializer's brace on a line of its own. The hugged list gives the brace no group to aim at,
	// so with a width it stayed on the `}))` line, where dotnet format moved it (issue #240).
	[Test]
	public Task Issue_240_an_initializer_after_a_hugged_block_lambda_keeps_its_own_line_at_a_width() =>
		Unchanged(
			"""
		public class C
		{
		    public HttpClient M()
		    {
		        return new HttpClient(new Stub(async request =>
		        {
		            await Task.Yield();
		            return new HttpResponseMessage();
		        }))
		        { BaseAddress = new Uri("https://example.test") };
		    }
		}
		""",
			editorConfig: "max_line_length = 120"
		);

	// The block opens out at a width wherever the author put it, and the brace follows it down.
	[Test]
	public Task Issue_240_an_initializer_follows_a_block_lambda_the_width_opened_out() =>
		Formats(
			"""
		public class C
		{
		    public HttpClient M()
		    {
		        return new HttpClient(new Stub(async request => { await Task.Yield(); return new HttpResponseMessage(); })) { BaseAddress = new Uri("https://example.test") };
		    }
		}
		""",
			"""
		public class C
		{
		    public HttpClient M()
		    {
		        return new HttpClient(new Stub(async request =>
		        {
		            await Task.Yield();
		            return new HttpResponseMessage();
		        }))
		        { BaseAddress = new Uri("https://example.test") };
		    }
		}
		""",
			editorConfig: "max_line_length = 120"
		);

	// The same question through each other path a hugged block reaches the creation by: a trailing callback
	// after other arguments, an anonymous method, a callback inside an expression-bodied lambda, a `with`,
	// and an empty block, which deterministic layout opens below its arrow too.
	[Test]
	public Task Issue_240_every_hugged_block_sends_the_initializer_below_at_a_width() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		        var a = new Holder(1, () =>
		        {
		            Foo();
		        }) { X = 1 };
		        var b = new Holder(delegate
		        {
		            Foo();
		        }) { X = 1 };
		        var c = new Holder(x => x.Add(() =>
		        {
		            Foo();
		        })) { X = 1 };
		        var d = Make(() =>
		        {
		            Foo();
		        }) with { X = 1 };
		        var e = new Holder(() => { }) { X = 1 };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var a = new Holder(1, () =>
		        {
		            Foo();
		        })
		        { X = 1 };
		        var b = new Holder(delegate
		        {
		            Foo();
		        })
		        { X = 1 };
		        var c = new Holder(x => x.Add(() =>
		        {
		            Foo();
		        }))
		        { X = 1 };
		        var d = Make(() =>
		        {
		            Foo();
		        }) with
		        { X = 1 };
		        var e = new Holder(() =>
		        { })
		        { X = 1 };
		    }
		}
		""",
			editorConfig: "max_line_length = 120"
		);

	// The block stays on the arrow's line here, so the creation does not span lines and the brace stays.
	[Test]
	public Task Issue_240_an_initializer_after_a_one_line_block_stays_on_its_line_at_a_width() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var e = new Holder(() => { }) { X = 1 };
		    }
		}
		""",
			editorConfig: """
			max_line_length = 120
			csharp_new_line_before_open_brace = types,methods,object_collection_array_initializers
			"""
		);

	[Test]
	public Task Broken_arguments_followed_by_a_comment_keep_the_initializer_brace_on_the_next_line() =>
		Unchanged(
			"""
		public class C
		{
		    public Settings M()
		    {
		        return new Settings(
		            "first") // comment
		        {
		            Value = 1,
		        };
		    }
		}
		"""
		);

	[Test]
	public Task Broken_arguments_with_one_member_per_line_keep_the_initializer_brace_on_the_next_line() =>
		Unchanged(
			"""
		public class C
		{
		    public Settings M()
		    {
		        return new Settings(
		            "first")
		        {
		            Value = 1,
		        };
		    }
		}
		""",
			editorConfig: "csharp_new_line_before_members_in_object_initializers = true"
		);

	[Test]
	public Task Object_creation_with_arguments() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var value = new Thing(first, second);
		    }
		}
		"""
		);

	[Test]
	public Task Implicit_object_creation() =>
		Unchanged("""
		public class C
		{
		    public void M()
		    {
		        Thing value = new();
		    }
		}
		""");

	[Test]
	public Task Object_initializer_on_one_line() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var value = new Thing { First = 1, Second = 2 };
		    }
		}
		"""
		);

	[Test]
	public Task Object_initializer_across_lines_puts_the_brace_on_its_own_line() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var value = new Thing
		        {
		            First = 1,
		            Second = 2,
		        };
		    }
		}
		"""
		);

	[Test]
	public Task Nested_object_initializer() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var value = new Thing { Inner = new Other { Value = 1 } };
		    }
		}
		"""
		);

	[Test]
	public Task Collection_initializer() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var value = new List<int> { 1, 2, 3 };
		    }
		}
		"""
		);

	[Test]
	public Task Dictionary_initializer() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var value = new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 };
		    }
		}
		"""
		);

	[Test]
	public Task Array_creation() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var value = new int[] { 1, 2, 3 };
		    }
		}
		"""
		);

	[Test]
	public Task Implicit_array_creation() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var value = new[] { 1, 2, 3 };
		    }
		}
		"""
		);

	[Test]
	public Task Empty_array_creation() =>
		Unchanged("""
		public class C
		{
		    public void M()
		    {
		        var value = new int[0];
		    }
		}
		""");

	[Test]
	public Task Array_size_expression_keeps_operator_spacing() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		        var value = new int[count+1];
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var value = new int[count + 1];
		    }
		}
		"""
		);

	[Test]
	public Task Collection_expression() =>
		Unchanged("""
		public class C
		{
		    public void M()
		    {
		        int[] value = [1, 2, 3];
		    }
		}
		""");

	[Test]
	public Task Empty_collection_expression() =>
		Unchanged("""
		public class C
		{
		    public void M()
		    {
		        int[] value = [];
		    }
		}
		""");

	[Test]
	public Task Spread_element_keeps_its_space() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        int[] value = [first, .. rest];
		    }
		}
		"""
		);

	[Test]
	public Task Nested_collection_expressions() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        int[][] value = [[1, 2], [3, 4]];
		    }
		}
		"""
		);

	[Test]
	public Task An_author_broken_collection_expression_keeps_its_bracket_on_its_own_line() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        int[] values =
		        [
		            alpha,
		            beta,
		        ];
		    }
		}
		"""
		);

	[Test]
	public Task A_reassigned_collection_expression_keeps_its_bracket_hugged_when_it_fits() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(int[] values)
		    {
		        values = [alpha, beta];
		    }
		}
		"""
		);

	[Test]
	public Task Anonymous_object() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var value = new { First = 1, Second = 2 };
		    }
		}
		"""
		);

	[Test]
	public Task With_expression() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var updated = original with { Value = 1 };
		    }
		}
		"""
		);

	[Test]
	public Task With_initializers_expand_when_single_line_wrapping_is_disabled() =>
		Formats(
			"""
		record Person(string Name, int Age);

		static class Example
		{
		    public static Person Rename(Person person)
		    {
		        var renamed = person with { Name = "Sam", Age = 1 };
		        return renamed with { Name = "Alex" };
		    }

		    public static Person Copy(Person person) { return person with { }; }

		    public static Person RenameInline(Person person) => person with { Name = "Sam" };
		}
		""",
			"""
		record Person(string Name, int Age);

		static class Example
		{
		    public static Person Rename(Person person)
		    {
		        var renamed = person with
		        {
		            Name = "Sam",
		            Age = 1
		        };
		        return renamed with
		        {
		            Name = "Alex"
		        };
		    }

		    public static Person Copy(Person person)
		    {
		        return person with
		        {
		        };
		    }

		    public static Person RenameInline(Person person) => person with { Name = "Sam" };
		}
		""",
			"""
		csharp_keep_existing_linebreaks = true
		csharp_new_line_before_open_brace = all
		csharp_new_line_before_members_in_object_initializers = true
		csharp_preserve_single_line_blocks = false
		csharp_preserve_single_line_statements = false
		"""
		);

	[Test]
	[Arguments(true, false)]
	[Arguments(false, true)]
	public Task Either_single_line_option_keeps_a_with_initializer_inline(bool preserveBlocks, bool preserveStatements) =>
		Unchanged(
			"""
		record Person(string Name);

		class Example
		{
		    Person Rename(Person person)
		    {
		        return person with { Name = "Sam" };
		    }
		}
		""",
			$"""
		csharp_preserve_single_line_blocks = {preserveBlocks}
		csharp_preserve_single_line_statements = {preserveStatements}
		"""
		);

	[Test]
	public Task With_members_expand_after_a_break_before_the_brace_even_when_statements_are_preserved() =>
		Formats(
			"""
		record Person(string Name, int Age);

		class Example
		{
		    Person Rename(Person person)
		    {
		        return person with
		        { Name = "Sam", Age = 1 };
		    }
		}
		""",
			"""
		record Person(string Name, int Age);

		class Example
		{
		    Person Rename(Person person)
		    {
		        return person with
		        {
		            Name = "Sam",
		            Age = 1
		        };
		    }
		}
		""",
			"""
		csharp_keep_existing_linebreaks = true
		csharp_new_line_before_members_in_object_initializers = false
		csharp_preserve_single_line_blocks = false
		csharp_preserve_single_line_statements = true
		"""
		);

	[Test]
	public Task With_initializers_expand_on_the_same_pass_as_their_containing_blocks() =>
		Formats(
			"""
		record Person(string Name);

		class Example
		{
		    Person Copy { get; } = new Person("Sam") with { };
		    System.Func<Person> Factory() => () => { return new Person("Sam") with { }; };
		}
		""",
			"""
		record Person(string Name);

		class Example
		{
		    Person Copy
		    {
		        get;
		    } = new Person("Sam") with
		    {
		    };
		    System.Func<Person> Factory() => () =>
		    {
		        return new Person("Sam") with
		        {
		        };
		    };
		}
		""",
			"""
		csharp_keep_existing_linebreaks = true
		csharp_preserve_single_line_blocks = false
		csharp_preserve_single_line_statements = false
		"""
		);

	[Test]
	public Task With_initializer_stays_inline_in_a_converted_single_line_expression_body() =>
		Formats(
			"""
		record Person(string Name);

		class Example
		{
		    Person Copy(Person person) { return person with { }; }
		}
		""",
			"""
		record Person(string Name);

		class Example
		{
		    Person Copy(Person person) => person with { };
		}
		""",
			"""
		csharp_keep_existing_linebreaks = true
		csharp_preserve_single_line_blocks = false
		csharp_preserve_single_line_statements = false
		csharp_style_expression_bodied_methods = when_on_single_line
		"""
		);

	[Test]
	public Task With_initializer_in_an_object_member_stays_compact_when_the_object_wraps() =>
		Formats(
			"""
		record R(int X, int Y);

		class C
		{
		    R Item;

		    C Copy(R p)
		    {
		        return new C { Item = p with { X = 10, Y = 20 } };
		    }
		}
		""",
			"""
		record R(int X, int Y);

		class C
		{
		    R Item;

		    C Copy(R p)
		    {
		        return new C
		        {
		            Item = p with { X = 10, Y = 20 }
		        };
		    }
		}
		""",
			"""
		max_line_length = 50
		csharp_keep_existing_linebreaks = true
		csharp_preserve_single_line_blocks = false
		csharp_preserve_single_line_statements = false
		"""
		);

	[Test]
	public Task With_initializers_stay_compact_inside_array_and_collection_elements() =>
		Unchanged(
			"""
		record R(int X, int Y);

		class C
		{
		    R[] CopyArray(R p)
		    {
		        return new[] { p with { X = 10, Y = 20 } };
		    }

		    R[] CopyCollection(R p)
		    {
		        return [
		            p with { X = 10, Y = 20 }
		        ];
		    }
		}
		""",
			"""
		csharp_keep_existing_linebreaks = true
		csharp_preserve_single_line_blocks = false
		csharp_preserve_single_line_statements = false
		"""
		);

	[Test]
	public Task With_initializer_in_a_compact_case_guard_stays_on_the_label_line() =>
		Unchanged(
			"""
		record R(int X, int Y);

		class C
		{
		    R Copy(R p)
		    {
		        switch (p)
		        {
		            case { } when p with { X = 10, Y = 20 } != null: return p;
		        }
		        return p;
		    }
		}
		""",
			"""
		csharp_keep_existing_linebreaks = true
		csharp_preserve_single_line_blocks = false
		csharp_preserve_single_line_statements = true
		"""
		);

	[Test]
	public Task With_initializer_in_a_switch_receiver_expands_on_the_first_pass() =>
		Formats(
			"""
		record R(int X, int Y);

		class C
		{
		    bool Check(R p)
		    {
		        return p with { X = 10, Y = 20 } switch { _ => true };
		    }
		}
		""",
			"""
		record R(int X, int Y);

		class C
		{
		    bool Check(R p)
		    {
		        return p with
		        {
		            X = 10,
		            Y = 20
		        } switch
		        {
		            _ => true
		        };
		    }
		}
		""",
			"""
		csharp_keep_existing_linebreaks = true
		csharp_preserve_single_line_blocks = false
		csharp_preserve_single_line_statements = true
		"""
		);

	[Test]
	public Task With_initializer_in_a_condition_indents_from_the_header_with_same_line_braces() =>
		Formats(
			"""
		record R(int X, int Y);

		class C {
		    R Copy(R p) {
		        if (p with { X = 10, Y = 20 } != null) {
		            return p;
		        }
		        return p;
		    }
		}
		""",
			"""
		record R(int X, int Y);

		class C {
		    R Copy(R p) {
		        if (p with {
		            X = 10,
		            Y = 20
		        } != null) {
		            return p;
		        }
		        return p;
		    }
		}
		""",
			"""
		csharp_keep_existing_linebreaks = true
		csharp_new_line_before_open_brace = none
		csharp_preserve_single_line_blocks = false
		csharp_preserve_single_line_statements = false
		"""
		);

	// Issue #214: dotnet format opens a `with` initializer that spans lines out one member per line even
	// with csharp_new_line_before_members_in_object_initializers off: the key reaches object initializers
	// only. One on a single line stays there.
	[Test]
	public Task A_with_initializer_that_spans_lines_puts_each_member_on_its_own_line() =>
		Formats(
			"""
		public class C
		{
		    public void M(Customer customer)
		    {
		        var a = customer with
		        {
		            Name = customer.Name
		                .ToUpperInvariant(), Email = "x"
		        };
		        var b = customer with
		        {
		            Name = "a", Email = "x"
		        };
		        var c = customer with { Name = "a", Email = "x" };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M(Customer customer)
		    {
		        var a = customer with
		        {
		            Name = customer.Name
		                .ToUpperInvariant(),
		            Email = "x"
		        };
		        var b = customer with
		        {
		            Name = "a",
		            Email = "x"
		        };
		        var c = customer with { Name = "a", Email = "x" };
		    }
		}
		"""
		);

	// Issue #213: a creation's brace on a line of its own goes to the indent of the line its `new` (or
	// `with` receiver) is on, and what it holds follows it. In a query that is the `select` line; on the
	// statement's own line it is the statement's indent, as before. The members of `o` open out, which puts
	// `Nested = new` on a line of its own: the brace follows that line, not the one the source had it on.
	[Test]
	public Task A_brace_on_its_own_line_sits_at_the_indent_of_the_line_new_is_on() =>
		Formats(
			"""
		class C
		{
		    void M(int[] xs, Customer customer)
		    {
		        var h = from x in xs
		                select new
		            { x, y = 1 };
		        var k = from x in xs
		                select new Customer
		            { Name = "a" };
		        var i = xs.Select(x => new
		              { x });
		        var l = xs
		            .SelectMany(x => xs, (x, y) => new
		             { x, y })
		            .ToList();
		        var m = customer with
		          { Name = "a" };
		        var n = from x in xs
		                select new
		                {
		                    x,
		                    y = 1,
		                };
		        var o = new { customer.Id, Nested = new
		            { Flag = true } };
		    }
		}
		""",
			"""
		class C
		{
		    void M(int[] xs, Customer customer)
		    {
		        var h = from x in xs
		                select new
		                { x, y = 1 };
		        var k = from x in xs
		                select new Customer
		                { Name = "a" };
		        var i = xs.Select(x => new
		        { x });
		        var l = xs
		            .SelectMany(x => xs, (x, y) => new
		            { x, y })
		            .ToList();
		        var m = customer with
		        { Name = "a" };
		        var n = from x in xs
		                select new
		                {
		                    x,
		                    y = 1,
		                };
		        var o = new
		        {
		            customer.Id,
		            Nested = new
		            { Flag = true }
		        };
		    }
		}
		"""
		);

	// Issue #241: the same rule when it is the width, not the source, that puts the brace on its own line.
	// Deterministic layout never reads where the author put the brace, so the brace went to the statement's
	// indent and dotnet format moved it back under the `select`.
	[Test]
	public Task Issue_241_an_initializer_below_select_new_stays_under_the_select_at_a_width() =>
		Unchanged(
			"""
		public class C
		{
		    public List<Row> M(IEnumerable<KeyValuePair<int, string>> items, int minimum)
		    {
		        var rows = (from item in items
		                    where item.Key > minimum
		                    select new Row
		                    {
		                        Id = item.Key,
		                        FirstDescriptiveName = item.Value,
		                        SecondDescriptiveName = item.Value,
		                        ThirdDescriptiveName = item.Value,
		                    }).ToList();
		        return rows;
		    }
		}
		""",
			editorConfig: "max_line_length = 120"
		);

	// The width opens these out wherever the author put the brace: an object initializer and an anonymous
	// type below `select new`, with `let` and `orderby` ahead of the `select` too.
	[Test]
	public Task Issue_241_a_brace_the_width_opens_out_sits_under_the_select() =>
		Formats(
			"""
		public class C
		{
		    public void M(IEnumerable<KeyValuePair<int, string>> items, int minimum)
		    {
		        var rows = (from item in items where item.Key > minimum select new Row { Id = item.Key, FirstDescriptiveName = item.Value, SecondDescriptiveName = item.Value }).ToList();
		        var anon = (from item in items where item.Key > minimum select new { Id = item.Key, FirstDescriptiveName = item.Value, SecondDescriptiveName = item.Value, Third = 3 }).ToList();
		        var lets = from item in items let name = item.Value orderby item.Key descending select new Row { Id = item.Key, FirstDescriptiveName = name, SecondDescriptiveName = name, Third = name };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M(IEnumerable<KeyValuePair<int, string>> items, int minimum)
		    {
		        var rows = (from item in items
		                    where item.Key > minimum
		                    select new Row
		                    {
		                        Id = item.Key,
		                        FirstDescriptiveName = item.Value,
		                        SecondDescriptiveName = item.Value
		                    }).ToList();
		        var anon = (from item in items
		                    where item.Key > minimum
		                    select new
		                    {
		                        Id = item.Key,
		                        FirstDescriptiveName = item.Value,
		                        SecondDescriptiveName = item.Value,
		                        Third = 3
		                    }).ToList();
		        var lets = from item in items
		                   let name = item.Value
		                   orderby item.Key descending
		                   select new Row
		                   {
		                       Id = item.Key,
		                       FirstDescriptiveName = name,
		                       SecondDescriptiveName = name,
		                       Third = name
		                   };
		    }
		}
		""",
			editorConfig: "max_line_length = 120"
		);

	// The anchor's scope must not hide what trails the initializer from the width: joined, this line runs
	// to 143 columns once its trailing comment is counted.
	[Test]
	public Task Issue_241_an_initializer_measures_the_comment_after_it() =>
		Unchanged(
			"""
		class C
		{
		    object M()
		    {
		        var lines = new List<OrderLine>
		        {
		            new OrderLine("A-248", 1, 9.99m),
		            new OrderLine("B-895", 2, 19.5m),
		            new("C-22", 3, 0.25m),
		        }; // fast path
		        return lines;
		    }
		}
		""",
			editorConfig: "max_line_length = 140"
		);

	// ---- tuples -------------------------------------------------------------------------------

	[Test]
	public Task Tuple_expression() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		        var value = (first,second);
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var value = (first, second);
		    }
		}
		"""
		);

	[Test]
	public Task Named_tuple_elements() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        var value = (First: 1, Second: 2);
		    }
		}
		"""
		);

	[Test]
	public Task Tuple_type() =>
		Unchanged(
			"""
		public class C
		{
		    public (int First, string Second) M()
		    {
		        return (1, "two");
		    }
		}
		"""
		);

	// ---- patterns -----------------------------------------------------------------------------

	[Test]
	public Task Is_pattern_with_a_declaration() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(object value)
		    {
		        if (value is string text)
		        {
		            Call(text);
		        }
		    }
		}
		"""
		);

	[Test]
	public Task Property_pattern() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(object value)
		    {
		        if (value is Thing { First: 1 })
		        {
		            Call();
		        }
		    }
		}
		"""
		);

	[Test]
	public Task Nested_property_pattern() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(object value)
		    {
		        if (value is Thing { Inner: Other { Value: 1 } })
		        {
		            Call();
		        }
		    }
		}
		"""
		);

	[Test]
	public Task Combined_patterns() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(object value)
		    {
		        if (value is > 0 and < 10)
		        {
		            Call();
		        }
		    }
		}
		"""
		);

	[Test]
	public Task Negated_pattern() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(object value)
		    {
		        if (value is not null)
		        {
		            Call();
		        }
		    }
		}
		"""
		);

	[Test]
	public Task Or_pattern() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(object value)
		    {
		        if (value is 1 or 2 or 3)
		        {
		            Call();
		        }
		    }
		}
		"""
		);

	[Test]
	public Task List_pattern() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(int[] value)
		    {
		        if (value is [1, 2, .. var rest])
		        {
		            Call(rest);
		        }
		    }
		}
		"""
		);

	[Test]
	public Task Positional_pattern() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(object value)
		    {
		        if (value is Point(1, 2))
		        {
		            Call();
		        }
		    }
		}
		"""
		);

	[Test]
	public Task Var_pattern() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(object value)
		    {
		        if (value is var captured)
		        {
		            Call(captured);
		        }
		    }
		}
		"""
		);

	[Test]
	public Task Discard_pattern_in_a_switch_expression() =>
		Unchanged(
			"""
		public class C
		{
		    public string M(object value)
		    {
		        return value switch
		        {
		            int => "number",
		            _ => "other",
		        };
		    }
		}
		"""
		);

	// ---- LINQ ---------------------------------------------------------------------------------

	/// <summary>
	/// Continuation clauses align under <c>from</c> — measured against real <c>dotnet format</c>, which
	/// does the same regardless of indent style. The three tests below used to be skipped with a claim
	/// that this diverged from dotnet format; it does not. A flat, one-level-deeper indent (what a
	/// human is likely to type first) is therefore the input, not the expectation.
	/// </summary>
	[Test]
	public Task Query_expression_clauses_go_one_per_line() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		        var result = from item in items
		            where item > 0
		            orderby item descending
		            select item;
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var result = from item in items
		                     where item > 0
		                     orderby item descending
		                     select item;
		    }
		}
		"""
		);

	[Test]
	public Task Query_with_a_let_clause() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		        var result = from item in items
		            let doubled = item * 2
		            select doubled;
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var result = from item in items
		                     let doubled = item * 2
		                     select doubled;
		    }
		}
		"""
		);

	[Test]
	public Task Query_with_a_group_clause() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		        var result = from item in items
		            group item by item.Key;
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var result = from item in items
		                     group item by item.Key;
		    }
		}
		"""
		);

	// ---- comment-only initializers -----------------------------------------------------------

	[Test]
	public Task Object_initializer_holding_only_comments_keeps_them() =>
		Unchanged(
			// The comments are the closing brace's leading trivia. The empty `{ }` shape skipped it, so
			// they were dropped and the verifier refused the file rather than format it.
			"""
		public class C
		{
		    public void M()
		    {
		        var args = new Args
		        {
		            // TenantId = tenantId,
		            // UserId = userId
		        };
		        Enqueue(args);
		    }
		}
		"""
		);

	[Test]
	public Task Array_initializer_holding_only_a_block_comment_keeps_it() =>
		Unchanged(
			"""
		public class C
		{
		    private int[] _values = new int[]
		    {
		        /* none yet */
		    };
		}
		"""
		);

	[Test]
	public Task Comment_only_initializer_is_reindented_to_member_level() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		        var args = new Args
		        {
		  // TenantId = tenantId
		        };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var args = new Args
		        {
		            // TenantId = tenantId
		        };
		    }
		}
		"""
		);

	// ---- an initializer after an expression body's arrow (issue #197) -------------------------------

	[Test]
	public Task Issue_197_an_initializer_below_a_hugging_paren_is_a_level_in() =>
		Formats(
			// The arrow's line is a level deeper than the member, and dotnet format places the braces from it.
			"""
		public class C
		{
		    public static C For(
		        string id) => new()
		    {
		        Id = id,
		        Child = new Inner
		        {
		            Name = id,
		        },
		    };
		}
		""",
			"""
		public class C
		{
		    public static C For(
		        string id) => new()
		        {
		            Id = id,
		            Child = new Inner
		            {
		                Name = id,
		            },
		        };
		}
		"""
		);

	[Test]
	public Task Issue_197_an_initializer_below_a_paren_on_its_own_line_stays_at_the_member() =>
		Unchanged(
			"""
		public class C
		{
		    public static C For(
		        string id
		    ) => new()
		    {
		        Id = id,
		    };

		    public static C Other(string id) => new()
		    {
		        Id = id,
		    };

		    public C Property => new()
		    {
		        Id = "",
		    };
		}
		"""
		);

	[Test]
	public Task Issue_197_every_owner_with_a_parameter_list_follows_the_arrow_line() =>
		Unchanged(
			"""
		public class C
		{
		    public C(
		        string id) => Id = new()
		        {
		            Id = id,
		        };

		    public static C operator +(
		        C a, C b) => new()
		        {
		            Id = "",
		        };

		    public static implicit operator C(
		        string id) => new()
		        {
		            Id = id,
		        };

		    public void Host()
		    {
		        C Local(
		            string id) => new()
		            {
		                Id = id,
		            };
		    }
		}
		"""
		);

	[Test]
	public Task Issue_197_other_bodies_with_braces_of_their_own_follow_the_arrow_line() =>
		Unchanged(
			"""
		public class C
		{
		    public C With(
		        string id) => this with
		        {
		            Id = id,
		        };

		    public object Anonymous(
		        string id) => new
		        {
		            Id = id,
		        };

		    public bool Pattern(
		        string id) => id is C
		        {
		            Id: "a",
		        };

		    public async Task<C> Awaited(
		        string id) => await new C
		        {
		            Id = id,
		        };

		    public C Chained(
		        string id) => new C
		        {
		            Id = id,
		        }.Clone();

		    public C Wrapped(
		        string id) => Wrap(new C
		        {
		            Id = id,
		        });

		    public C Conditional(
		        string id) => id is null ? null : new C
		        {
		            Id = id,
		        };

		    public C Thrown(
		        string id) => throw new C
		        {
		            Id = id,
		        };
		}
		"""
		);

	[Test]
	public Task Issue_197_collection_and_array_initializers_stay_where_the_author_put_them() =>
		Unchanged(
			// dotnet format moves an object initializer with the arrow's line and leaves these two alone.
			"""
		public class C
		{
		    public static List<int> Items(
		        string id) => new()
		    {
		        1,
		    };

		    public static int[] Numbers(
		        string id) => new[]
		    {
		        1,
		    };
		}
		"""
		);

	[Test]
	public Task Issue_197_a_body_ending_in_an_initializer_stays_at_a_one_line_member() =>
		Unchanged(
			// The other half of the same disagreement: Curb hung these a level in and dotnet format took them back.
			"""
		public class C
		{
		    public C Fallback(string id) => id ?? new()
		    {
		        Id = id,
		    };

		    public C Cast(string id) => (C)new()
		    {
		        Id = id,
		    };

		    public C Thrown(string id) => throw new C
		    {
		        Id = id,
		    };
		}
		"""
		);

	[Test]
	public Task Issue_197_a_forced_hug_indents_only_a_list_that_broke() =>
		Formats(
			// The empty list and the property print no group of their own, so they must not read an earlier member's.
			"""
		public class C
		{
		    public static C For(
		        string id
		    ) => new()
		    {
		        Id = id,
		    };

		    public static C Empty() => new()
		    {
		        Id = "",
		    };

		    public C Property => new()
		    {
		        Id = "",
		    };
		}
		""",
			"""
		public class C
		{
		    public static C For(
		        string id) => new()
		        {
		            Id = id,
		        };

		    public static C Empty() => new()
		    {
		        Id = "",
		    };

		    public C Property => new()
		    {
		        Id = "",
		    };
		}
		""",
			editorConfig: "csharp_wrap_before_declaration_rpar = false"
		);

	[Test]
	public Task Issue_197_a_converted_body_settles_where_the_next_run_puts_it() =>
		Formats(
			"""
		public class C
		{
		    public static C For(
		        string id)
		    {
		        return new()
		        {
		            Id = id,
		        };
		    }
		}
		""",
			"""
		public class C
		{
		    public static C For(
		        string id) => new()
		        {
		            Id = id,
		        };
		}
		""",
			editorConfig: "csharp_style_expression_bodied_methods = true"
		);

	// ---- a with expression after a comment ------------------------------------------------------------

	[Test]
	public Task A_with_after_a_comment_puts_its_brace_on_the_next_line_with_a_width() =>
		Formats(
			// The comment starts `with` on a line of its own, and dotnet format then moves the `{` to the next one.
			// Deterministic layout cannot read the author's break, so it left `with { A = 1 }` on the line, which
			// dotnet format rewrote (issue #275). Without a comment the expression still joins.
			"""
		public record R(int A, int B);

		public class C
		{
		    public R M(R r)
		    {
		        var e = r
		            /* why */
		            with { A = 1 };
		        var f = r // why
		            with { A = 1, B = 2 };
		        var g = r
		            with { A = 1 };
		        return g;
		    }
		}
		""",
			"""
		public record R(int A, int B);

		public class C
		{
		    public R M(R r)
		    {
		        var e = r
		        /* why */
		        with
		        { A = 1 };
		        var f = r // why
		        with
		        { A = 1, B = 2 };
		        var g = r with { A = 1 };
		        return g;
		    }
		}
		""",
			editorConfig: "max_line_length = 120"
		);

	[Test]
	public Task A_with_after_a_comment_puts_its_brace_on_the_next_line() =>
		Formats(
			"""
		public record R(int A, int B);

		public class C
		{
		    public R M(R r)
		    {
		        var e = r
		            /* why */
		            with { A = 1 };
		        var f = r // why
		            with { A = 1, B = 2 };
		        var g = r
		            with { A = 1 };
		        return g;
		    }
		}
		""",
			"""
		public record R(int A, int B);

		public class C
		{
		    public R M(R r)
		    {
		        var e = r
		            /* why */
		            with
		        { A = 1 };
		        var f = r // why
		            with
		        { A = 1, B = 2 };
		        var g = r
		            with
		        { A = 1 };
		        return g;
		    }
		}
		"""
		);

	[Test]
	public Task A_with_the_author_broke_onto_its_own_line_stays_there() =>
		Formats(
			// dotnet format leaves the `with` line where the author put it, at any column, and only moves the `{`
			// below it. Curb joined `with` onto the line above, or pulled it back to the statement's indent (issue
			// #305). A statement Curb re-indents takes its `with` line along with it.
			"""
		public record R(int A, int B);

		public class C
		{
		    public R M(R r)
		    {
		        var a = r
		                with { A = 1 };
		          var b = r
		              with { A = 1 };
		        var c = r
		            with
		            {
		                A = 1,
		                B = 2,
		            };
		        Take(r
		            with { A = 1 });
		        Take(
		            r
		                with { B = 2 });
		        return r
		            with { };
		    }

		    public R N(R r) =>
		        r
		            with { A = 2 };

		    void Take(R r) { }
		}
		""",
			"""
		public record R(int A, int B);

		public class C
		{
		    public R M(R r)
		    {
		        var a = r
		                with
		        { A = 1 };
		        var b = r
		            with
		        { A = 1 };
		        var c = r
		            with
		        {
		            A = 1,
		            B = 2,
		        };
		        Take(r
		            with
		        { A = 1 });
		        Take(
		            r
		                with
		            { B = 2 });
		        return r
		            with
		        { };
		    }

		    public R N(R r) =>
		        r
		            with
		        { A = 2 };

		    void Take(R r) { }
		}
		"""
		);

	// ---- empty initializers (issue #356) -------------------------------------------------------

	// An empty initializer or collection the author opened out stays opened out, wherever they put its
	// brace, as dotnet format leaves it. Joined to `{ }`, it was opened out again by dotnet format under
	// csharp_preserve_single_line_blocks = false, so the output depended on running Curb last.
	private const string OpenedOutEmptyInitializers =
		"""
		using System.Collections.Generic;

		public record R(int X);

		public class C
		{
		    public void M(R r)
		    {
		        var c = new C
		        {
		        };
		        var l = new List<int>
		        {
		        };
		        var a = new int[]
		        {
		        };
		        var b = new int[] {
		        };
		        var o = new
		        {
		        };
		        var d = r with
		        {
		        };
		        C e = new()
		        {
		        };
		        int[] x =
		        [
		        ];
		        int[] y = [
		        ];
		        Use(new C
		        {
		        });
		    }
		}
		""";

	[Test]
	public Task Issue_356_an_empty_initializer_the_author_opened_out_stays_opened_out() => Unchanged(OpenedOutEmptyInitializers);

	[Test]
	public Task Issue_356_an_empty_initializer_the_author_opened_out_stays_opened_out_without_single_line_blocks() =>
		Unchanged(OpenedOutEmptyInitializers, editorConfig: "csharp_preserve_single_line_blocks = false");

	// dotnet format moves the brace of an opened-out object or collection initializer below the `new`, and
	// leaves an array's where it is.
	[Test]
	public Task Issue_356_an_empty_initializer_opened_out_on_the_new_line_takes_its_brace_below() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		        var c = new C {
		        };
		        var l = new List<int> {
		        };
		        var a = new int[] {
		        };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var c = new C
		        {
		        };
		        var l = new List<int>
		        {
		        };
		        var a = new int[] {
		        };
		    }
		}
		"""
		);

	// The closing bracket of an opened-out empty collection keeps the offset the author gave it, and a
	// comment inside keeps its own, as dotnet format leaves both.
	[Test]
	public Task Issue_356_an_empty_collection_expression_keeps_its_lines_as_written() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        int[] x = [
		            ];
		        int[] y =
		        [
		            // none yet
		        ];
		    }
		}
		"""
		);

	// Under a width, an empty initializer whose brace has to go to a line of its own opens out, as an
	// anonymous type's does: dotnet format opens out a `{ }` on a line of its own under
	// csharp_preserve_single_line_blocks = false. One that fits stays `{ }`.
	[Test]
	public Task Issue_356_an_empty_initializer_moved_below_its_creation_opens_out_at_a_width() =>
		WithAndWithout(
			"""
		public class C
		{
		    public void M()
		    {
		        var l = new List<int> { };
		        var c = new C { };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var l = new List<int>
		        {
		        };
		        var c = new C { };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var l = new List<int>
		        {
		        };
		        var c = new C { };
		    }
		}
		""",
			"csharp_preserve_single_line_blocks = false",
			editorConfig: "max_line_length = 30"
		);

	// The brace goes below the creation because its argument list opened out, from outside the
	// initializer's own group, which stays flat. The line inside the braces is aimed at that list too, so
	// the `}` follows the brace down rather than leaving `{ }` for dotnet format to open out.
	[Test]
	public Task Issue_356_an_empty_initializer_below_opened_out_arguments_opens_out_at_a_width() =>
		WithAndWithout(
			"""
		public class C
		{
		    public void M()
		    {
		        var c = new Container(firstArgument, secondArgument) { };
		        Container d = new(firstArgument, secondArgument) { };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var c = new Container(
		            firstArgument,
		            secondArgument
		        )
		        {
		        };
		        Container d = new(
		            firstArgument,
		            secondArgument
		        )
		        {
		        };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        var c = new Container(
		            firstArgument,
		            secondArgument
		        )
		        {
		        };
		        Container d = new(
		            firstArgument,
		            secondArgument
		        )
		        {
		        };
		    }
		}
		""",
			"csharp_preserve_single_line_blocks = false",
			editorConfig: "max_line_length = 30"
		);
}
