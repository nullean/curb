namespace Nullean.Curb.Tests.Formatting.Declarations;

/// <summary>Fields, properties, constructors, indexers, operators, events and delegates.</summary>
public class MemberTests : FormattingTest
{
	// ---- fields -------------------------------------------------------------------------------

	[Test]
	public Task Field() => Unchanged("""
		public class C
		{
		    public int Value;
		}
		""");

	[Test]
	public Task Field_with_an_initializer() =>
		Formats(
			"""
		public class C
		{
		    public int Value=1;
		}
		""",
			"""
		public class C
		{
		    public int Value = 1;
		}
		"""
		);

	[Test]
	public Task Several_declarators_on_one_field() =>
		Formats(
			"""
		public class C
		{
		    public int First,Second;
		}
		""",
			"""
		public class C
		{
		    public int First, Second;
		}
		"""
		);

	[Test]
	public Task Const_field() => Unchanged("""
		public class C
		{
		    public const int Value = 1;
		}
		""");

	[Test]
	public Task Static_readonly_field() => Unchanged("""
		public class C
		{
		    private static readonly int Value = 1;
		}
		""");

	// ---- properties ---------------------------------------------------------------------------

	[Test]
	public Task Auto_property_stays_on_one_line() => Unchanged("""
		public class C
		{
		    public int Value { get; set; }
		}
		""");

	[Test]
	public Task Auto_property_with_init() => Unchanged("""
		public class C
		{
		    public int Value { get; init; }
		}
		""");

	[Test]
	public Task Get_only_property() => Unchanged("""
		public class C
		{
		    public int Value { get; }
		}
		""");

	[Test]
	public Task Property_with_an_initializer() => Unchanged("""
		public class C
		{
		    public int Value { get; set; } = 1;
		}
		""");

	[Test]
	public Task Expression_bodied_property() => Unchanged("""
		public class C
		{
		    public int Value => 1;
		}
		""");

	[Test]
	public Task Property_with_accessor_bodies() =>
		Unchanged(
			"""
		public class C
		{
		    private int _value;

		    public int Value
		    {
		        get
		        {
		            return _value;
		        }
		        set
		        {
		            _value = value;
		        }
		    }
		}
		"""
		);

	[Test]
	public Task Property_with_expression_bodied_accessors() =>
		Unchanged(
			"""
		public class C
		{
		    private int _value;

		    public int Value
		    {
		        get => _value;
		        set => _value = value;
		    }
		}
		"""
		);

	// Issue #24: with no width an accessor list the author opened out stays opened out. dotnet format
	// puts its braces on lines of their own and keeps the accessors' own breaks.
	[Test]
	public Task Accessor_list_opened_out_keeps_accessors_the_author_joined() =>
		Unchanged(
			"""
		public class C
		{
		    private int _value;

		    public int Value
		    {
		        get => _value; set => _value = value;
		    }

		    public event System.Action Changed
		    {
		        add { }
		        remove { }
		    }
		}
		"""
		);

	[Test]
	public Task Accessor_list_spanning_lines_gets_its_braces_on_lines_of_their_own() =>
		Formats(
			"""
		public class C
		{
		    private int _value;

		    public int First {
		        get => _value;
		        set => _value = value;
		    }

		    public int Second { get => _value;
		        set => _value = value; }

		    public int Third { get; set;
		    }
		}
		""",
			"""
		public class C
		{
		    private int _value;

		    public int First
		    {
		        get => _value;
		        set => _value = value;
		    }

		    public int Second
		    {
		        get => _value;
		        set => _value = value;
		    }

		    public int Third
		    {
		        get; set;
		    }
		}
		"""
		);

	[Test]
	public Task One_line_accessor_list_on_a_line_of_its_own_stays_there() =>
		Unchanged("""
		public class C
		{
		    public int Value
		    { get; set; }
		}
		""");

	[Test]
	public Task One_line_accessor_list_below_its_declaration_joins_it_with_braces_on_the_same_line() =>
		Formats(
			"""
		public class C
		{
		    public int Value
		    { get; set; }

		    public int Other {
		        get; set; }
		}
		""",
			"""
		public class C {
		    public int Value { get; set; }

		    public int Other {
		        get; set;
		    }
		}
		""",
			"csharp_new_line_before_open_brace = none"
		);

	[Test]
	public Task Property_with_a_private_setter() => Unchanged("""
		public class C
		{
		    public int Value { get; private set; }
		}
		""");

	[Test]
	public Task Required_property() => Unchanged("""
		public class C
		{
		    public required int Value { get; set; }
		}
		""");

	// ---- constructors -------------------------------------------------------------------------

	[Test]
	public Task Constructor() => Unchanged("""
		public class C
		{
		    public C()
		    {
		    }
		}
		""");

	[Test]
	public Task Constructor_with_parameters() =>
		Unchanged(
			"""
		public class C
		{
		    public C(int value)
		    {
		        Value = value;
		    }

		    public int Value;
		}
		"""
		);

	[Test]
	public Task Constructor_with_a_base_initializer() =>
		Unchanged("""
		public class C : Base
		{
		    public C(int value) : base(value)
		    {
		    }
		}
		""");

	[Test]
	public Task Constructor_with_a_this_initializer() =>
		Unchanged(
			"""
		public class C
		{
		    public C() : this(0)
		    {
		    }

		    public C(int value)
		    {
		    }
		}
		"""
		);

	[Test]
	public Task Static_constructor() => Unchanged("""
		public class C
		{
		    static C()
		    {
		    }
		}
		""");

	[Test]
	public Task Destructor() => Unchanged("""
		public class C
		{
		    ~C()
		    {
		    }
		}
		""");

	[Test]
	public Task A_destructor_is_actually_reformatted() =>
		Formats(
			// Destructors went entirely unprinted until this test existed — Unchanged above passed either
			// way, since UnhandledNode's verbatim fallback reproduces already-correct input identically to
			// a real printer. This one needs genuine reformatting to tell the two apart.
			"""
		public class C
		{
		~C(  )
		    {
		Cleanup();
		    }
		}
		""",
			"""
		public class C
		{
		    ~C()
		    {
		        Cleanup();
		    }
		}
		"""
		);

	// ---- indexers, operators, events, delegates -----------------------------------------------

	[Test]
	public Task Indexer() => Unchanged("""
		public class C
		{
		    public int this[int index] => index;
		}
		""");

	[Test]
	public Task Indexer_with_accessors() =>
		Unchanged(
			"""
		public class C
		{
		    public int this[int index]
		    {
		        get
		        {
		            return index;
		        }
		    }
		}
		"""
		);

	// Issue #201: dotnet format leaves each of these lines where the author broke them, and with no width
	// there is no reason to join them.
	[Test]
	public Task A_declaration_the_author_wrapped_stays_wrapped() =>
		Unchanged(
			"""
		public class T
		{
		    public int this[
		        int i] => i;

		    public int this[int i,
		        int j]
		    {
		        get => i;
		    }

		    public static T D1<
		        U>() => null;

		    public static T D3<U,
		        V>() => null;

		    public static
		        T D2(string id) => null;

		    public
		        static
		        int D4() => 0;
		}
		"""
		);

	[Test]
	public Task A_wrapped_declaration_line_moves_to_one_level_in() =>
		Formats(
			"""
		public class T
		{
		    public static
		 T D2(string id) => null;
		}
		""",
			"""
		public class T
		{
		    public static
		        T D2(string id) => null;
		}
		"""
		);

	// A type parameter list's lines stay at the author's column instead, as a type argument list's do and
	// as dotnet format leaves them (#232).
	[Test]
	public Task A_wrapped_type_parameter_line_keeps_its_column() =>
		Unchanged("""
		public class T
		{
		    public static T D1<
		  U>() => null;
		}
		""");

	// An indexer's parameter lines keep the author's column too, as a method's do and as dotnet format
	// leaves them (#256).
	[Test]
	public Task A_wrapped_indexer_parameter_line_keeps_its_column() =>
		Unchanged(
			"""
		public class T
		{
		    public int this[
		  int i,
		            int j] => i;

		    public int this[string a,
		                    string b] => 0;

		    public int this[long a
		                  , long b
		    ] => 0;
		}
		"""
		);

	[Test]
	public Task A_width_still_joins_a_wrapped_declaration_line() =>
		Formats(
			"""
		public class T
		{
		    public int this[
		        int i,
		        int j] => i;

		    public static T D1<
		        U>() => null;

		    public static
		        T D2(string id) => null;
		}
		""",
			"""
		public class T
		{
		    public int this[int i, int j] => i;

		    public static T D1<U>() => null;

		    public static T D2(string id) => null;
		}
		""",
			editorConfig: "max_line_length = 120"
		);

	// Issue #219: a C# 14 extension block's receiver has no name when the block holds static members only,
	// and nothing follows its type for a space to separate.
	[Test]
	public Task An_extension_block_with_an_unnamed_receiver_keeps_its_parenthesis() =>
		Unchanged(
			"""
		public static class Boxes
		{
		    extension<T>(Box<T>)
		    {
		        public static Box<T> Empty() => new();
		    }

		    extension<T>(Box<T> box)
		    {
		        public bool IsEmpty => box.Count == 0;
		    }
		}
		"""
		);

	[Test]
	public Task Operator() =>
		Unchanged(
			"""
		public class C
		{
		    public static C operator +(C left, C right)
		    {
		        return left;
		    }
		}
		"""
		);

	[Test]
	public Task Implicit_conversion_operator() =>
		Unchanged(
			"""
		public class C
		{
		    public static implicit operator int(C value)
		    {
		        return 0;
		    }
		}
		"""
		);

	[Test]
	public Task Explicit_conversion_operator() =>
		Unchanged(
			"""
		public class C
		{
		    public static explicit operator string(C value)
		    {
		        return null;
		    }
		}
		"""
		);

	[Test]
	public Task Event_field() => Unchanged("""
		public class C
		{
		    public event EventHandler Changed;
		}
		""");

	[Test]
	public Task Delegate_declaration() => Unchanged("""
		public delegate int Transform(int value);
		""");

	[Test]
	public Task Generic_delegate_declaration() => Unchanged("""
		public delegate TResult Transform<T, TResult>(T value);
		""");

	// ---- enums --------------------------------------------------------------------------------

	[Test]
	public Task Enum_members_one_per_line() => Unchanged("""
		public enum Colour
		{
		    Red,
		    Green,
		    Blue,
		}
		""");

	[Test]
	public Task Enum_with_explicit_values() => Unchanged("""
		public enum Colour
		{
		    Red = 1,
		    Green = 2,
		}
		""");

	[Test]
	public Task Enum_with_a_base_type() => Unchanged("""
		public enum Colour : byte
		{
		    Red,
		}
		""");

	[Test]
	public Task Empty_enum() => Unchanged("""
		public enum Colour
		{
		}
		""");

	[Test]
	public Task Enum_member_with_an_attribute() =>
		Unchanged("""
		public enum Colour
		{
		    [Obsolete]
		    Red,
		    Green,
		}
		""");

	[Test]
	public Task Blank_line_between_enum_members_is_kept() => Unchanged("""
		public enum Colour
		{
		    Red,

		    Green,
		}
		""");

	// Issue #287: an empty parameter list read the group of the last list that had parameters, so a
	// one-line body after a wrapped `M(int x,` moved below every later parameterless signature.
	[Test]
	public Task A_parameterless_members_body_ignores_an_earlier_wrapped_parameter_list() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(int x,
		                  int y)
		    {
		    }

		    public void O() { }

		    public C() { }

		    public int P() => 1;
		}
		"""
		);

	// Issue #365: a break the author put between a member's type and its name stays, at the column they gave
	// the name, moved as far as the type's line moved. So does one in a local declaration or local function.
	[Test]
	public Task A_break_between_a_type_and_its_name_is_kept() =>
		Formats(
			"""
		using System.Collections.Generic;

		public class C
		{
		    private static IEnumerable<(string Name, int Value)>
		        Find() =>
		        new List<(string, int)>();

		      public static IEnumerable<int>
		          Many(int a,
		               int b)
		      {
		            int
		                x = 1;

		            IEnumerable<int>
		                Local() => null;
		      }

		    public int // the count
		        Count => 1;

		    public int
		        this[int i] => i;

		    public static C
		        operator +(C a, C b) => a;

		    public int
		        Field;

		    public event System.Action
		        Changed;

		    public delegate int
		        D();
		}
		""",
			"""
		using System.Collections.Generic;

		public class C
		{
		    private static IEnumerable<(string Name, int Value)>
		        Find() =>
		        new List<(string, int)>();

		    public static IEnumerable<int>
		        Many(int a,
		             int b)
		    {
		        int
		            x = 1;

		        IEnumerable<int>
		            Local() => null;
		    }

		    public int // the count
		        Count => 1;

		    public int
		        this[int i] => i;

		    public static C
		        operator +(C a, C b) => a;

		    public int
		        Field;

		    public event System.Action
		        Changed;

		    public delegate int
		        D();
		}
		"""
		);

	[Test]
	public Task A_type_and_its_name_are_joined_under_a_width() =>
		Formats(
			"""
		using System.Collections.Generic;

		public class C
		{
		    private static IEnumerable<(string Name, int Value)>
		        Find() =>
		        new List<(string, int)>();

		    public int
		        Count => 1;

		    public int
		        Field;
		}
		""",
			"""
		using System.Collections.Generic;

		public class C
		{
		    private static IEnumerable<(string Name, int Value)> Find() => new List<(string, int)>();

		    public int Count => 1;

		    public int Field;
		}
		""",
			editorConfig: "max_line_length = 120"
		);
}
