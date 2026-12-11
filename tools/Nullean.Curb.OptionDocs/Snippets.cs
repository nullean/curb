namespace Nullean.Curb.OptionDocs;

/// <summary>Shared C# snippet fixtures used when generating option reference examples.</summary>
public static class Snippets
{
    public static IReadOnlyDictionary<string, string> All { get; } = new Dictionary<string, string>
    {
        ["basic_method"] = """
            namespace N;

            public class Widget
            {
                public int Value { get; set; }

                public int Double()
                {
                    return Value * 2;
                }
            }

            """,

        ["class_with_method"] = """
            namespace N;

            public class Widget : Base, IWidget
            {
                public int X { get; set; }

                public void Run()
                {
                    X = X + 1;
                }
            }

            """,

        ["if_else"] = """
            namespace N;

            public class Widget
            {
                public string Classify(int n)
                {
                    if (n > 0)
                    {
                        return "positive";
                    }
                    else if (n < 0)
                    {
                        return "negative";
                    }
                    else
                    {
                        return "zero";
                    }
                }
            }

            """,

        ["try_catch"] = """
            namespace N;

            public class Widget
            {
                public int Parse(string s)
                {
                    try
                    {
                        return int.Parse(s);
                    }
                    catch (FormatException)
                    {
                        return 0;
                    }
                    finally
                    {
                        Console.WriteLine("done");
                    }
                }
            }

            """,

        ["object_init"] = """
            namespace N;

            public class Widget
            {
                public object Make()
                {
                    return new Point { X = 1, Y = 2, Z = 3 };
                }
            }

            """,

        ["anonymous_type"] = """
            namespace N;

            public class Widget
            {
                public object Describe()
                {
                    return new { Name = "curb", Version = 1, Active = true };
                }
            }

            """,

        ["query"] = """
            using System.Collections.Generic;
            using System.Linq;

            namespace N;

            public class Widget
            {
                public IEnumerable<int> Even(List<int> nums)
                {
                    return from n in nums where n % 2 == 0 orderby n select n;
                }
            }

            """,

        ["switch_stmt"] = """
            namespace N;

            public class Widget
            {
                public string Name(int code)
                {
                    switch (code)
                    {
                        case 1:
                            return "one";
                        case 2:
                        {
                            var msg = "two";
                            return msg;
                        }
                        default:
                            return "other";
                    }
                }
            }

            """,

        ["goto_label"] = """
            namespace N;

            public class Widget
            {
                public void Run(bool skip)
                {
                    if (skip)
                        goto end;
                    Console.WriteLine("working");
                end:
                    Console.WriteLine("done");
                }
            }

            """,

        ["cast"] = """
            namespace N;

            public class Widget
            {
                public int Narrow(object o)
                {
                    return (int)o;
                }
            }

            """,

        ["binary_ops"] = """
            namespace N;

            public class Widget
            {
                public bool Check(int a, int b, int c)
                {
                    return a > 0 && b > 0 && c > 0 && a + b > c && a + c > b && b + c > a;
                }
            }

            """,

        ["declaration"] = """
            namespace N;

            public class Widget
            {
                public void Run()
                {
                    int x = 1;
                    string name = "curb";
                    bool active = true;
                }
            }

            """,

        ["call_args"] = """
            namespace N;

            public class Widget
            {
                public void Register(string name, int value, bool active, string tag)
                {
                }

                public void Run()
                {
                    Register("curb", 42, true, "formatter");
                }
            }

            """,

        ["method_decl"] = """
            namespace N;

            public class Widget
            {
                public void Register(string name, int value, bool active, string tag)
                {
                    Console.WriteLine(name);
                }
            }

            """,

        ["lambda_block"] = """
            namespace N;

            public class Widget
            {
                public void Run()
                {
                    Action<int> log = x =>
                    {
                        Console.WriteLine(x);
                    };
                    log(1);
                }
            }

            """,

        ["unary"] = """
            namespace N;

            public class Widget
            {
                public int Negate(int x)
                {
                    int a = -x;
                    bool b = !(x > 0);
                    int c = ~x;
                    return a + c;
                }
            }

            """,

        ["ternary"] = """
            namespace N;

            public class Widget
            {
                public int Clamp(int x)
                {
                    return x > 0 ? x : 0;
                }
            }

            """,

        ["for_loop"] = """
            namespace N;

            public class Widget
            {
                public int Sum(int n)
                {
                    int total = 0;
                    for (int i = 0; i < n; i++)
                    {
                        total += i;
                    }
                    return total;
                }
            }

            """,

        ["single_line_block"] = """
            namespace N;

            public class Widget
            {
                public int X { get; set; }
                public string Name { get; set; } = "";
                public void Empty() { }
            }

            """,

        ["long_chain"] = """
            using System.Text;

            namespace N;

            public class Widget
            {
                public string Build()
                {
                    return new StringBuilder().Append("Hello").Append(", ").Append("World").Append("!").ToString();
                }
            }

            """,

        ["indexer"] = """
            namespace N;

            public class Widget
            {
                private int[] _data = new int[10];

                public int this[int index]
                {
                    get { return _data[index]; }
                    set { _data[index] = value; }
                }

                public int First => _data[0];
            }

            """,

        ["generic_constraint"] = """
            namespace N;

            public class Widget
            {
                public T Max<T>(T a, T b) where T : IComparable<T>
                {
                    return a.CompareTo(b) >= 0 ? a : b;
                }
            }

            """,

        ["constructor_init"] = """
            namespace N;

            public class Base
            {
                public Base(string name) { }
            }

            public class Widget : Base
            {
                public Widget(string name, int value) : base(name)
                {
                    Value = value;
                }

                public int Value { get; }
            }

            """,

        ["expression_body"] = """
            namespace N;

            public class Widget
            {
                public int Value { get; set; }

                public int Double()
                {
                    return Value * 2;
                }

                public string Describe()
                {
                    return $"Widget({Value})";
                }
            }

            """,

        ["constructor_expr"] = """
            namespace N;

            public class Widget
            {
                public int Value { get; }

                public Widget(int value)
                {
                    Value = value;
                }
            }

            """,

        ["property"] = """
            namespace N;

            public class Widget
            {
                private int _value;

                public int Value
                {
                    get { return _value; }
                    set { _value = value; }
                }

                public string Name
                {
                    get { return "widget"; }
                }
            }

            """,

        ["simple_enum"] = """
            namespace N;

            public enum Status { Active, Inactive, Pending }

            """,

        // The keys need a width, and with one an empty `{ }` body breaks onto its own line, so the method
        // has an expression body to stay single-line.
        ["attributed_method"] = """
            namespace N;

            public class Widget
            {
                [Obsolete]
                public void OldWay() => Console.WriteLine("old");

                [Obsolete("use NewWay")]
                public string OldName { get; set; } = "";
            }

            """,

        ["members"] = """
            namespace N;

            public class Widget
            {
                private int _x;

                private string _name = "";


                public int X
                {
                    get { return _x; }
                    set { _x = value; }
                }

                public void Run()
                {
                    int a = 1;


                    int b = 2;
                    Console.WriteLine(a + b);
                }

                public void Stop()
                {
                    Console.WriteLine("stop");
                }
            }

            """,

        ["near_braces"] = """
            namespace N;

            public class Widget
            {

                private int _x;

                public void Run()
                {

                    int a = 1;
                    Console.WriteLine(a);
                }
            }

            """,

        ["usings"] = """
            using System;
            using Foo.Bar;
            using System.Collections.Generic;

            namespace N;

            public class Widget { }

            """,

        ["modifiers"] = """
            namespace N;

            public class Widget
            {
                public static readonly int Max = 100;
                static public int Count;
                private protected virtual void Run() { }
            }

            """,

        ["namespace_block"] = """
            using System;

            namespace N
            {
                public class Widget
                {
                    public void Run() { }
                }
            }

            """,

        ["array_init"] = """
            namespace N;

            public class Widget
            {
                public int[] Make()
                {
                    return new int[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
                }
            }

            """,
    };

    public static IReadOnlyDictionary<string, string> BadSnippets { get; } = new Dictionary<string, string>
    {
        // ---- Core -----------------------------------------------------------------------
        ["indent_style"] = """
            namespace N;

            public class Widget
            {
            	public int Value { get; set; }

            	public int Double()
            	{
            		return Value * 2;
            	}
            }

            """,

        // ---- Spacing --------------------------------------------------------------------
        ["csharp_space_after_cast"] = """
            namespace N;

            public class Widget
            {
                public int Narrow(object o, double d)
                {
                    int x = (int) o;
                    float y = (float) d;
                    return x + (int) y;
                }
            }

            """,

        ["csharp_space_after_keywords_in_control_flow_statements"] = """
            namespace N;

            public class Widget
            {
                public int Count(int n)
                {
                    int total = 0;
                    for(int i = 0; i < n; i++)
                    {
                        if(i % 2 == 0)
                            total++;
                    }
                    while(total > 100)
                        total /= 2;
                    return total;
                }
            }

            """,

        ["csharp_space_before_colon_in_inheritance_clause"] = """
            namespace N;

            public interface IWidget { }

            public class Widget: IWidget
            {
                public void Run() { }
            }

            """,

        ["csharp_space_after_colon_in_inheritance_clause"] = """
            namespace N;

            public interface IWidget { }

            public class Widget :IWidget
            {
                public void Run() { }
            }

            """,

        ["csharp_space_around_binary_operators"] = """
            namespace N;

            public class Widget
            {
                public bool Check(int a, int b, int c)
                {
                    return a>0&&b>0&&c>0&&a+b>c;
                }
            }

            """,

        ["csharp_space_around_declaration_statements"] = """
            namespace N;

            public class Widget
            {
                public void Run()
                {
                    int  x=1;
                    string  name="curb";
                    bool  active=true;
                }
            }

            """,

        ["csharp_space_after_comma"] = """
            namespace N;

            public class Widget
            {
                public void Register(string name,int value,bool active)
                {
                    Console.WriteLine(name,value,active);
                }
            }

            """,

        ["csharp_space_before_comma"] = """
            namespace N;

            public class Widget
            {
                public void Register(string name ,int value ,bool active)
                {
                    Console.WriteLine(name ,value ,active);
                }
            }

            """,

        ["csharp_space_between_parentheses"] = """
            namespace N;

            public class Widget
            {
                public string Classify(int n)
                {
                    if ( n > 0 )
                        return "positive";
                    else if ( n < 0 )
                        return "negative";
                    return "zero";
                }
            }

            """,

        ["csharp_space_between_method_declaration_parameter_list_parentheses"] = """
            namespace N;

            public class Widget
            {
                public void Register( string name, int value, bool active )
                {
                    Console.WriteLine(name);
                }
            }

            """,

        ["csharp_space_between_method_declaration_empty_parameter_list_parentheses"] = """
            namespace N;

            public class Widget
            {
                public void Reset( )
                {
                    Console.WriteLine("reset");
                }
            }

            """,

        ["csharp_space_between_method_declaration_name_and_open_parenthesis"] = """
            namespace N;

            public class Widget
            {
                public void Register (string name, int value)
                {
                    Console.WriteLine (name);
                }
            }

            """,

        ["csharp_space_between_method_call_parameter_list_parentheses"] = """
            namespace N;

            public class Widget
            {
                public void Run()
                {
                    Console.WriteLine( "hello" );
                    Math.Max( 1, 2 );
                }
            }

            """,

        ["csharp_space_between_method_call_empty_parameter_list_parentheses"] = """
            namespace N;

            public class Widget
            {
                public void Run()
                {
                    var s = ToString( );
                    var h = GetHashCode( );
                }
            }

            """,

        ["csharp_space_between_method_call_name_and_opening_parenthesis"] = """
            namespace N;

            public class Widget
            {
                public void Run()
                {
                    Console.WriteLine ("hello");
                    Math.Max (1, 2);
                }
            }

            """,

        ["csharp_space_before_open_square_brackets"] = """
            namespace N;

            public class Widget
            {
                public int Get()
                {
                    int [] arr = new int [10];
                    arr [0] = 1;
                    return arr [0];
                }
            }

            """,

        ["csharp_space_between_empty_square_brackets"] = """
            namespace N;

            public class Widget
            {
                private int[ ] _data = new int[ ] { 1, 2, 3 };
            }

            """,

        ["csharp_space_between_square_brackets"] = """
            namespace N;

            public class Widget
            {
                private int[] _data = new int[10];

                public int Get(int i) => _data[ i ];

                public void Set(int i, int v) { _data[ i ] = v; }
            }

            """,

        ["csharp_space_before_dot"] = """
            using System.Text;

            namespace N;

            public class Widget
            {
                public string Build()
                {
                    return new StringBuilder() .Append("Hello") .Append(", ") .ToString();
                }
            }

            """,

        ["csharp_space_after_dot"] = """
            using System.Text;

            namespace N;

            public class Widget
            {
                public string Build()
                {
                    return new StringBuilder(). Append("Hello"). Append(", "). ToString();
                }
            }

            """,

        ["csharp_space_before_semicolon_in_for_statement"] = """
            namespace N;

            public class Widget
            {
                public int Sum(int n)
                {
                    int total = 0;
                    for (int i = 0 ;i < n ;i++)
                        total += i;
                    return total;
                }
            }

            """,

        ["csharp_space_after_semicolon_in_for_statement"] = """
            namespace N;

            public class Widget
            {
                public int Sum(int n)
                {
                    int total = 0;
                    for (int i = 0;i < n;i++)
                        total += i;
                    return total;
                }
            }

            """,

        // ---- NewLines -------------------------------------------------------------------
        ["csharp_new_line_before_else"] = """
            namespace N;

            public class Widget
            {
                public string Classify(int n)
                {
                    if (n > 0) {
                        return "positive";
                    } else if (n < 0) {
                        return "negative";
                    } else {
                        return "zero";
                    }
                }
            }

            """,

        ["csharp_new_line_before_catch"] = """
            namespace N;

            public class Widget
            {
                public int Parse(string s)
                {
                    try {
                        return int.Parse(s);
                    } catch (FormatException) {
                        return 0;
                    }
                }
            }

            """,

        ["csharp_new_line_before_finally"] = """
            namespace N;

            public class Widget
            {
                public int Parse(string s)
                {
                    try {
                        return int.Parse(s);
                    } catch (FormatException) {
                        return 0;
                    } finally {
                        Console.WriteLine("done");
                    }
                }
            }

            """,

        // Both keys act only on an initializer the author already opened out, so the snippet opens it.
        ["csharp_new_line_before_members_in_object_initializers"] = """
            namespace N;

            public class Point { public int X; public int Y; public int Z; }

            public class Widget
            {
                public Point Make() => new Point
                {
                    X = 1, Y = 2,
                    Z = 3,
                };
            }

            """,

        ["csharp_new_line_before_members_in_anonymous_types"] = """
            namespace N;

            public class Widget
            {
                public object Describe()
                {
                    return new
                    {
                        Name = "curb", Version = 1,
                        Active = true,
                    };
                }
            }

            """,

        ["csharp_new_line_between_query_expression_clauses"] = """
            using System.Collections.Generic;
            using System.Linq;

            namespace N;

            public class Widget
            {
                public IEnumerable<int> Even(List<int> nums)
                {
                    return from n in nums where n % 2 == 0 orderby n select n;
                }
            }

            """,

        // One construct per value, every brace on its owner's line, so each value moves only its own.
        ["csharp_new_line_before_open_brace"] = """
            using System;

            namespace N;

            public class Widget {
                private int _x;

                public int X {
                    get {
                        return _x;
                    }
                    set {
                        _x = value;
                    }
                }

                public event EventHandler Changed {
                    add {
                    }
                    remove {
                    }
                }

                public void Run() {
                    if (X > 0) {
                        X--;
                    }

                    var point = new {
                        X = 1,
                    };
                    var copy = new Widget {
                        X = 1,
                    };
                    Action log = delegate {
                        Console.WriteLine(point);
                    };
                    Func<int, int> twice = n => {
                        return n * 2;
                    };
                }
            }

            """,

        // ---- Indentation ---------------------------------------------------------------
        ["csharp_indent_case_contents"] = """
            namespace N;

            public class Widget
            {
                public string Name(int code)
                {
                    switch (code)
                    {
                        case 1:
                        return "one";
                        case 2:
                        {
                        var msg = "two";
                        return msg;
                        }
                        default:
                        return "other";
                    }
                }
            }

            """,

        ["csharp_indent_switch_labels"] = """
            namespace N;

            public class Widget
            {
                public string Name(int code)
                {
                    switch (code)
                    {
                    case 1:
                        return "one";
                    case 2:
                    {
                        var msg = "two";
                        return msg;
                    }
                    default:
                        return "other";
                    }
                }
            }

            """,

        ["csharp_indent_block_contents"] = """
            namespace N;

            public class Widget
            {
                public void Run()
                {
            int x = 1;
            int y = 2;
            Console.WriteLine(x + y);
                }
            }

            """,

        ["csharp_indent_braces"] = """
            namespace N;

            public class Widget
            {
                public void Run()
                {
                    Console.WriteLine("hello");
                }
            }

            """,

        ["csharp_indent_case_contents_when_block"] = """
            namespace N;

            public class Widget
            {
                public string Name(int code)
                {
                    switch (code)
                    {
                        case 2:
                        {
                        var msg = "two";
                        return msg;
                        }
                        default:
                            return "other";
                    }
                }
            }

            """,

        ["csharp_indent_labels"] = """
            namespace N;

            public class Widget
            {
                public void Run(bool skip)
                {
                    if (skip)
                        goto end;
                    Console.WriteLine("working");
                        end:
                    Console.WriteLine("done");
                }
            }

            """,

        // ---- ExpressionBodies ----------------------------------------------------------
        ["csharp_style_expression_bodied_methods"] = """
            namespace N;

            public class Widget
            {
                public int Value { get; set; }

                public int Double() { return Value * 2; }

                public string Describe() { return $"Widget({Value})"; }
            }

            """,

        ["csharp_style_expression_bodied_constructors"] = """
            namespace N;

            public class Widget
            {
                public int Value { get; }

                public Widget(int value) { Value = value; }
            }

            """,

        ["csharp_style_expression_bodied_operators"] = """
            namespace N;

            public class Widget
            {
                public int Value { get; }

                public Widget(int value) { Value = value; }

                public static Widget operator+(Widget a, Widget b) { return new Widget(a.Value + b.Value); }
            }

            """,

        ["csharp_style_expression_bodied_local_functions"] = """
            namespace N;

            public class Widget
            {
                public int Compute(int a, int b)
                {
                    int Add(int x, int y) { return x + y; }
                    return Add(a, b);
                }
            }

            """,

        ["csharp_style_expression_bodied_accessors"] = """
            namespace N;

            public class Widget
            {
                private int _value;

                public int Value
                {
                    get { return _value; }
                    set { _value = value; }
                }
            }

            """,

        ["csharp_style_expression_bodied_properties"] = """
            namespace N;

            public class Widget
            {
                private int _value;

                public int Value
                {
                    get { return _value; }
                }

                public string Name
                {
                    get { return "widget"; }
                }
            }

            """,

        ["csharp_style_expression_bodied_indexers"] = """
            namespace N;

            public class Widget
            {
                private int[] _data = new int[10];

                public int this[int index]
                {
                    get { return _data[index]; }
                }
            }

            """,

        // ---- Usings --------------------------------------------------------------------
        ["dotnet_sort_system_directives_first"] = """
            using Foo.Bar;
            using System;
            using Baz.Qux;
            using System.Collections.Generic;

            namespace N;

            public class Widget { }

            """,

        ["dotnet_separate_import_directive_groups"] = """
            using System;
            using System.Collections.Generic;
            using Foo.Bar;
            using Baz.Qux;

            namespace N;

            public class Widget { }

            """,

        ["csharp_using_directive_placement"] = """
            using System;
            using System.Collections.Generic;

            namespace N
            {
                public class Widget { }
            }

            """,

        // ---- ModifiersAndBraces --------------------------------------------------------
        ["csharp_prefer_braces"] = """
            namespace N;

            public class Widget
            {
                public string Classify(int n)
                {
                    if (n > 0)
                        return "positive";
                    else if (n < 0)
                        return "negative";
                    else
                        return "zero";
                }
            }

            """,

        ["csharp_style_namespace_declarations"] = """
            using System;

            namespace N
            {
                public class Widget
                {
                    public void Run() { }
                }
            }

            """,

        // ---- TrailingCommas ------------------------------------------------------------
        ["csharp_trailing_comma_in_multiline_lists"] = """
            namespace N;

            public class Widget
            {
                public int[] Make()
                {
                    return new int[]
                    {
                        1,
                        2,
                        3
                    };
                }
            }

            """,

        ["csharp_trailing_comma_in_singleline_lists"] = """
            namespace N;

            public class Widget
            {
                public void Run()
                {
                    var list = new List<int> { 1, 2, 3 };
                    Register("curb", 42, true, "formatter");
                }

                private void Register(string a, int b, bool c, string d) { }
            }

            """,

        // ---- BlankLines ----------------------------------------------------------------
        ["csharp_keep_blank_lines_in_declarations"] = """
            namespace N;

            public class Widget
            {
                private int _x;



                private string _name = "";



                public int X { get; set; }
            }

            """,

        ["csharp_keep_blank_lines_in_code"] = """
            namespace N;

            public class Widget
            {
                public void Run()
                {
                    int a = 1;



                    int b = 2;



                    Console.WriteLine(a + b);
                }
            }

            """,

        ["csharp_blank_lines_around_invocable"] = """
            namespace N;

            public class Widget
            {
                public void Run()
                {
                    Console.WriteLine("run");
                }
                public void Stop()
                {
                    Console.WriteLine("stop");
                }
                public void Reset()
                {
                    Console.WriteLine("reset");
                }
            }

            """,

        ["csharp_blank_lines_around_type"] = """
            namespace N;

            public class Outer
            {
                public class Inner1 { }
                public class Inner2 { }
                public class Inner3 { }
            }

            """,

        ["csharp_blank_lines_around_property"] = """
            namespace N;

            public class Widget
            {
                public int X { get; set; }
                public int Y { get; set; }
                public int Z { get; set; }
            }

            """,

        ["csharp_blank_lines_around_field"] = """
            namespace N;

            public class Widget
            {
                private int _x;
                private int _y;
                private int _z;
            }

            """,

        ["csharp_blank_lines_inside_type"] = """
            namespace N;

            public class Widget
            {
                public int X { get; set; }
                public void Run() { }
            }

            """,

        ["csharp_blank_lines_around_namespace"] = """
            namespace A
            {
                public class Widget { }
            }
            namespace B
            {
                public class Gadget { }
            }

            """,

        ["csharp_blank_lines_after_using_list"] = """
            using System;
            namespace N;

            public class Widget { }

            """,

        ["csharp_blank_lines_after_file_scoped_namespace_directive"] = """
            using System;

            namespace N;
            public class Widget { }

            """,

        // ---- Wrapping ------------------------------------------------------------------
        ["csharp_preserve_single_line_blocks"] = """
            namespace N;

            public class Widget
            {
                public int X { get; set; }
                public string Name { get; set; } = "";
                public void Empty() { }
            }

            """,

        ["csharp_preserve_single_line_statements"] = """
            namespace N;

            public class Widget
            {
                public int Clamp(int n)
                {
                    if (n < 0) return 0;
                    if (n > 100) return 100;
                    return n;
                }
            }

            """,

        ["csharp_place_simple_accessorholder_on_single_line"] = """
            namespace N;

            public class Widget
            {
                public int X { get; set; }

                public string Name
                {
                    get;
                    set;
                }
            }

            """,

        // Both values leave an expanded enum alone; false is the one that expands a one-line enum.
        ["csharp_place_simple_enum_on_single_line"] = """
            namespace N;

            public enum Status { Active, Inactive, Pending }

            """,

        // Each key moves the ) of a list the author broke: one method or call per position.
        ["csharp_wrap_before_declaration_rpar"] = """
            namespace N;

            public class Widget
            {
                public void Move(
                    int x,
                    int y)
                {
                }

                public void Resize(
                    int width,
                    int height
                )
                {
                }
            }

            """,

        ["csharp_wrap_before_invocation_rpar"] = """
            namespace N;

            public class Widget
            {
                public void Run()
                {
                    Move(
                        1,
                        2);
                    Resize(
                        640,
                        480
                    );
                }

                private void Move(int x, int y) { }

                private void Resize(int width, int height) { }
            }

            """,

        ["csharp_keep_existing_linebreaks"] = """
            using System.Text;

            namespace N;

            public class Widget
            {
                public string Build(string name)
                {
                    var greeting = new StringBuilder()
                        .Append("Hello, ")
                        .Append(name);
                    return string.Join(", ",
                        greeting,
                        "!");
                }
            }

            """,

        ["csharp_wrap_before_arrow_with_expressions"] = """
            namespace N;

            public class Widget
            {
                public int Value { get; set; }

                public string Describe() => $"Widget {Value} of {Value * 2}, built by the widget factory";
            }

            """,

        ["csharp_wrap_before_binary_opsign"] = """
            namespace N;

            public class Widget
            {
                public bool IsValid(string name, int count)
                {
                    return name.Length > 0 && count > 0 && count < 100 && name != "none" && name != "all";
                }
            }

            """,

        ["csharp_place_field_attribute_on_same_line"] = """
            using System;

            namespace N;

            public class Widget
            {
                [NonSerialized]
                private int _cache;

                [field: NonSerialized]
                public event EventHandler? Changed;
            }

            """,

        ["csharp_place_event_attribute_on_same_line"] = """
            using System;

            namespace N;

            public class Widget
            {
                [NonSerialized]
                private int _cache;

                [field: NonSerialized]
                public event EventHandler? Changed;
            }

            """,

        // One chain that fits in the companion width and one that doesn't, so chop_always (breaks both)
        // and chop_if_long (breaks the long one) differ.
        ["csharp_wrap_chained_method_calls"] = """
            using System.Text;

            namespace N;

            public class Widget
            {
                public string Short()
                {
                    return new StringBuilder().Append("Hi").Append("!").ToString();
                }

                public string Long()
                {
                    return new StringBuilder().Append("Hello").Append(", ").Append("World").Append("!").ToString();
                }
            }

            """,

        // Each of these four has one list that fits in the companion width and one that doesn't, so
        // chop_always (breaks both), chop_if_long (breaks the long one) and wrap_if_long (packs the long
        // one) all differ.
        ["csharp_wrap_arguments_style"] = """
            namespace N;

            public class Widget
            {
                public void Run()
                {
                    Register("curb", 42, true, "formatter");
                    Register("a widget with a much longer name", 4200, false, "a formatter tag");
                }

                private void Register(string name, int value, bool active, string tag)
                {
                    Console.WriteLine(name);
                }
            }

            """,

        ["csharp_wrap_parameters_style"] = """
            namespace N;

            public class Widget
            {
                public void Move(int x, int y)
                {
                    Console.WriteLine(x);
                }

                public void Register(string name, int value, bool active, string tag, string owner)
                {
                    Console.WriteLine(name);
                }
            }

            """,

        ["csharp_wrap_chained_binary_expressions"] = """
            namespace N;

            public class Widget
            {
                public bool Small(int a, int b)
                {
                    return a > 0 && b > 0;
                }

                public bool Check(int a, int b, int c)
                {
                    return a > 0 && b > 0 && c > 0 && a + b > c && a + c > b && b + c > a && a != b;
                }
            }

            """,

        ["csharp_wrap_object_and_collection_initializer_style"] = """
            namespace N;

            public class Widget
            {
                public object Make()
                {
                    var small = new Point { X = 1, Y = 2 };
                    return new Point { X = 1000, Y = 2000, Z = 3000, Label = "a point with a long label" };
                }
            }

            """,

        // Formatted when IDE0055 applies, left as written when it doesn't: an untidy snippet shows both.
        ["dotnet_diagnostic.ide0055.severity"] = """
            namespace N;

            public class Widget
            {
                public int Value { get; set; }

                public int Double( )
                {
                    return Value*2;
                }
            }

            """,

        ["generated_code"] = """
            namespace N;

            public class Widget
            {
                public int Value { get; set; }

                public int Double( )
                {
                    return Value*2;
                }
            }

            """,
    };

    /// <summary>
    /// Settings a key's examples need before the key can act, keyed by the key. They are printed in
    /// every example's <c>.editorconfig</c> block, and apply to Before as well as After, so the only
    /// difference between the two is the key itself.
    /// </summary>
    /// <remarks>
    /// Most are a width: these keys act only when a line is being broken, or only in deterministic
    /// layout, which the CLI refuses without one.
    /// </remarks>
    public static IReadOnlyDictionary<string, string[]> Companions { get; } = new Dictionary<string, string[]>
    {
        ["csharp_keep_existing_linebreaks"] = ["max_line_length = 80"],
        ["csharp_wrap_chained_method_calls"] = ["max_line_length = 80"],
        ["csharp_wrap_after_dot_in_method_calls"] = ["max_line_length = 80"],
        ["csharp_wrap_before_first_method_call"] = ["max_line_length = 80"],
        ["csharp_wrap_before_arrow_with_expressions"] = ["max_line_length = 80"],
        ["csharp_wrap_before_binary_opsign"] = ["max_line_length = 80", "csharp_wrap_chained_binary_expressions = chop_if_long"],
        ["csharp_wrap_chained_binary_expressions"] = ["max_line_length = 80"],
        ["csharp_wrap_parameters_style"] = ["max_line_length = 80"],
        ["csharp_wrap_arguments_style"] = ["max_line_length = 80"],
        ["csharp_wrap_object_and_collection_initializer_style"] = ["max_line_length = 80"],
        ["csharp_place_method_attribute_on_same_line"] = ["max_line_length = 80"],
        ["csharp_place_field_attribute_on_same_line"] = ["max_line_length = 80"],
        ["csharp_place_property_attribute_on_same_line"] = ["max_line_length = 80"],
        ["csharp_place_event_attribute_on_same_line"] = ["max_line_length = 80"],
        // Either value of this key turns sorting on, so the example sorts on both sides to show the separation alone.
        ["dotnet_separate_import_directive_groups"] = ["dotnet_sort_system_directives_first = true"],
    };

    /// <summary>
    /// Keys whose examples all start from the snippet as written rather than from the default's output.
    /// </summary>
    /// <remarks>
    /// <c>csharp_keep_existing_linebreaks</c> has no default of its own: it follows <c>max_line_length</c>,
    /// so with the width its examples need, the default's output has already joined the lines <c>true</c>
    /// would keep, and both examples would show that joined output twice.
    /// </remarks>
    public static IReadOnlySet<string> StartFromInput { get; } = new HashSet<string>
    {
        "csharp_keep_existing_linebreaks",
    };

    /// <summary>
    /// What a key does, for a key whose effect a code block can't show. The page carries this in place
    /// of Before and After blocks that would be identical.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Unshown { get; } = new Dictionary<string, string>
    {
        ["charset"] =
            "`utf-8` writes the file without a byte-order mark and `utf-8-bom` writes it with one. Curb reads and " +
            "writes UTF-8 either way, so a code block can't show the difference. With the key unset, each file keeps " +
            "the mark it arrived with. The other EditorConfig values (`latin1`, `utf-16be`, `utf-16le`) are reported " +
            "as unrecognised, since re-encoding a file is not a formatting change.",
        ["end_of_line"] =
            "`lf` and `crlf` write every line ending in the file that way. `auto`, which is also what an unset key " +
            "means, writes the platform's own (`Environment.NewLine`). A code block can't show the difference. With " +
            "the key unset, `dotnet format` writes the platform's ending wherever it rewrites a line break, around a " +
            "file header of two or more lines for one, and keeps each other line's own, so on macOS or Linux it leaves " +
            "a CRLF file with some lines in LF. It leaves Curb's output, all in the platform's ending, alone.",
        ["insert_final_newline"] =
            "`true` ends the file with a newline, adding one if it's missing. `false` removes the newline after the " +
            "last line. With the key unset, the file keeps whether it ends with a newline, as it does in " +
            "`dotnet format`. A code block can't show the difference.",
    };

    /// <summary>
    /// A note for one value in a C# key's Values table, where the value does something a reader would
    /// not guess from its name.
    /// </summary>
    public static IReadOnlyDictionary<(string Key, string Value), string> ValueNotes { get; } = new Dictionary<(string Key, string Value), string>
    {
        [("csharp_new_line_before_open_brace", "events")] =
            "Accepted, but moves no brace on its own: an event's braces follow `properties`, as in `dotnet format`.",
        [("csharp_new_line_before_open_brace", "object_collection_array_initializers")] =
            "Moves an object initializer's brace. A collection or array initializer's brace stays where it was written, as in `dotnet format`.",
        [("csharp_new_line_before_members_in_object_initializers", "false")] =
            "Leaves the members where they were written. It doesn't join them onto one line, and neither does `dotnet format`.",
        [("csharp_new_line_before_members_in_anonymous_types", "false")] =
            "Leaves the members where they were written, whatever `csharp_new_line_before_members_in_object_initializers` " +
            "says. It doesn't join them onto one line, and neither does `dotnet format`.",
        [("csharp_wrap_before_first_method_call", "true")] =
            "What Curb does with the key unset: once a chain breaks, its receiver gets a line of its own.",
        [("dotnet_sort_system_directives_first", "false")] =
            "Sorts the usings alphabetically, `System` ones included. Leave the key unset to keep them as written.",
        [("dotnet_separate_import_directive_groups", "false")] =
            "Still sorts the usings, `System` first unless `dotnet_sort_system_directives_first` says otherwise. " +
            "Leave the key unset to keep them as written.",
        [("dotnet_separate_import_directive_groups", "true")] =
            "Also sorts the usings, `System` first unless `dotnet_sort_system_directives_first` says otherwise.",
        [("dotnet_diagnostic.ide0055.severity", "none")] = "Curb leaves the file as written. `dotnet format whitespace` still formats it.",
        [("dotnet_diagnostic.ide0055.severity", "silent")] = "Formats the file, the same as `warning`.",
        [("dotnet_diagnostic.ide0055.severity", "suggestion")] = "Formats the file, the same as `warning`.",
        [("dotnet_diagnostic.ide0055.severity", "error")] = "Formats the file, the same as `warning`.",
        [("generated_code", "true")] = "Curb leaves the file as written.",
    };

    public static IReadOnlyDictionary<string, string> DemoValues { get; } = new Dictionary<string, string>
    {
        ["csharp_blank_lines_around_invocable"] = "1",
        ["csharp_blank_lines_around_type"] = "1",
        ["csharp_blank_lines_around_property"] = "1",
        ["csharp_blank_lines_around_field"] = "1",
        ["csharp_blank_lines_inside_type"] = "1",
        ["csharp_blank_lines_around_namespace"] = "1",
        ["csharp_blank_lines_after_using_list"] = "1",
        ["max_line_length"] = "80",
        ["file_header_template"] = "Copyright (c) Example Corp.\\nLicensed under the MIT license.",
        ["xml_max_blank_lines_between_tags"] = "0",
    };

    /// <summary>Project-file fixtures for the XML keys' examples.</summary>
    public static IReadOnlyDictionary<string, string> Xml { get; } = new Dictionary<string, string>
    {
        ["xml_project"] = """
            <Project Sdk="Microsoft.NET.Sdk">
                <PropertyGroup>
                  <TargetFramework>net10.0</TargetFramework>
                    <Description>
                      Kept exactly as written: MSBuild reads this whitespace.
                    </Description>
                </PropertyGroup>



              <ItemGroup>
                <PackageReference Include="A"/>
                <PackageReference   Include="B"   Version="1.0" />
              </ItemGroup>
            </Project>

            """,

        ["xml_attributes"] = """
            <Project>
                <Target Name="Pack"
                        DependsOnTargets="Build"
                        Condition="'$(IsPackable)' == 'true'">
                </Target>
            </Project>

            """,
    };

    /// <summary>Razor fixtures for the Razor key's examples.</summary>
    public static IReadOnlyDictionary<string, string> Razor { get; } = new Dictionary<string, string>
    {
        ["razor_attributes"] = """
            <div>
            <button class="btn btn-primary" type="button"
            @onclick="Save"
            disabled="@busy">
            Save
            </button>
            <InputText
            @bind-Value="name"
            placeholder="Name" />
            </div>

            """,
        ["razor_markup"] = """
            <div class="card">
            <h3>@Title</h3>
            @if (Items.Count > 0)
            {
            <ul>
            @foreach (var item in Items)
            {
            <li>@item</li>
            }
            </ul>
            }
            </div>

            """,
        ["razor_component"] = """
            @page "/counter"

            <h1>Counter</h1>
            <p role="status">Current count:   @currentCount</p>
            <button class="btn" @onclick="IncrementCount">Click me</button>

            @code {
              private int currentCount=0;

                  private void IncrementCount()
              {
                currentCount+=1;
              }
            }

            """,
    };

    /// <summary>A paragraph for a Razor key's page.</summary>
    public static IReadOnlyDictionary<string, string> RazorNotes { get; } = new Dictionary<string, string>
    {
        ["curb_razor_format_code_blocks"] =
            "Experimental. It has to be set in a section whose glob names Razor files, and `[*]`, `[**]` and `[*.*]` do not " +
            "count, so a catch-all section cannot turn it on by accident:\n\n```ini\n[*.{razor,cshtml}]\n" +
            "curb_razor_format_code_blocks = true\n```\n\nWithout it, Curb never reads a `.razor` or `.cshtml` file. With it, " +
            "only the C# inside `@code`, `@functions` and `@{ }` blocks changes: markup and expressions are never " +
            "touched, and a block that holds Razor markup is left as written. See [Razor](../../../workflow/razor.md).",
        ["curb_razor_format_markup"] =
            "Experimental, and only on top of `curb_razor_format_code_blocks`, from a section whose glob names Razor files:\n\n" +
            "```ini\n[*.{razor,cshtml}]\ncurb_razor_format_code_blocks = true\ncurb_razor_format_markup = true\n```\n\n" +
            "Each markup line goes one indent in per element and code block it sits in, as Microsoft's Razor formatter " +
            "puts it. Only a line's leading whitespace changes; the content of `<script>`, `<style>`, `<pre>` and " +
            "`<textarea>`, comments and continued attribute lines stay as written, and a file whose tags do not balance " +
            "is left alone. See [Razor](../../../workflow/razor.md).",
        ["razor_attribute_indent_style"] =
            "Microsoft's Razor formatter reads the same key with the same values, so one setting serves both. It " +
            "only applies with `curb_razor_format_markup`. A line inside a start tag that begins with its `>` or `/>` " +
            "goes where the tag's line does, C# continuing an attribute's value moves as far as the tag's line moved, " +
            "and text continuing a quoted value is kept as written, since its whitespace is part of the value. " +
            "With nothing after the tag's name on its line, `align_with_first` puts attributes a level in; " +
            "Microsoft's formatter, and `curb_razor_markup_engine_quirks`, align them with the tag instead. The " +
            "examples here are at `indent_size = 2`.",
        ["curb_razor_markup_engine_quirks"] =
            "Microsoft's Razor formatter indents by `tab_width` and ignores `indent_size`. Curb indents markup by " +
            "`indent_size`, as it does C#; this key makes it use `tab_width` instead, for a repository that wants its " +
            "Razor files to stay exactly as the IDE formats them. It also follows the IDE where a start tag has no " +
            "attribute on its own line: under `razor_attribute_indent_style = align_with_first` the attributes on the " +
            "lines after it align with the tag, rather than going a level in. The examples here are at `indent_size = 2`.",
    };

    /// <summary>A paragraph for an XML key's page, where the values alone do not say enough.</summary>
    public static IReadOnlyDictionary<string, string> XmlNotes { get; } = new Dictionary<string, string>
    {
        ["curb_xml_format"] =
            "On by default. The first run changes some project files, all of them whitespace, so `curb check` fails " +
            "until you run `curb format .` once. To turn XML formatting off for a whole repository, add a section for the files to the root " +
            "`.editorconfig`:\n\n```ini\n[*.{csproj,fsproj,vbproj,proj,props,targets,slnx,config}]\ncurb_xml_format = false\n```",
        ["curb_xml_extensions"] =
            "Accepts `.xml`, `.config`, `.nuspec`, `.resx`, `.runsettings`, `.ruleset`, `.xsd`, `.xsl`, `.xslt`, " +
            "`.manifest`, `.vsixmanifest`, `.xaml`, `.axaml`, `.wxs` and `.wxi`, with or without the dot. Files with " +
            "these extensions are formatted as generic XML, so whitespace in element-only content may be re-indented.",
        ["xml_max_blank_lines_between_tags"] =
            "Applies from any section, `[*]` included, since its name says it is XML's. The core keys do not: XML reads " +
            "them only from sections that name its files.",
        ["xml_space_before_self_closing"] =
            "Unset, each tag keeps whether it had a space, and several spaces become one. Solution files always get " +
            "one, the shape Visual Studio writes.",
        ["xml_attribute_indent"] =
            "Unset, an attribute on a line of its own keeps its offset from its element, so attributes aligned under the " +
            "first one stay aligned when the element is re-indented. A value's own continuation lines never move.",
    };
}
