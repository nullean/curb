namespace Nullean.Curb.Tests.Formatting.Expressions;

/// <summary>
/// Breaks in a bracketed argument list, the <c>:</c> after a block lambda in a ternary, and a lambda
/// block's offset stay where <c>dotnet format whitespace</c> leaves them. See
/// <see href="https://github.com/nullean/curb/issues/124">issue #124</see>,
/// <see href="https://github.com/nullean/curb/issues/134">issue #134</see>,
/// <see href="https://github.com/nullean/curb/issues/135">issue #135</see> and, for the <c>)</c> or <c>]</c>
/// after a block lambda that ends a tuple or an element access,
/// <see href="https://github.com/nullean/curb/issues/299">issue #299</see>,
/// <see href="https://github.com/nullean/curb/issues/351">issue #351</see> and
/// <see href="https://github.com/nullean/curb/issues/352">issue #352</see>.
/// </summary>
public class BracketAndLambdaBlockTests : FormattingTest
{
	// Issue #124: a bracketed argument list the author broke keeps its breaks.

	[Test]
	public Task A_broken_element_access_is_kept() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(int[] arr, int[][] grid, int[]? maybe, int[,] two)
		    {
		        Foo(arr[
		            0]);
		        var x = arr[
		            0];
		        var y = arr[
		            0
		        ];
		        var w = maybe?[
		            0];
		        var v = two[0,
		            1];
		        var u = two[
		            0,
		            1];
		    }
		}
		"""
		);

	[Test]
	public Task Nested_and_chained_brackets_keep_their_breaks() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(int[] arr, int[][] grid)
		    {
		        var y = grid[
		            0][
		            1];
		        var z = grid[arr[
		            0]];
		        var t = arr[Foo(
		            a)];
		        var d = new Dictionary<int, int>
		        {
		            [
		                1] = 2,
		        };
		    }
		}
		"""
		);

	[Test]
	public Task A_joined_element_access_stays_joined() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(int[] arr, int[,] two)
		    {
		        var x = arr[0];
		        var v = two[0, 1];
		    }
		}
		"""
		);

	[Test]
	public Task A_reindented_element_access_moves_with_its_statement() =>
		Formats(
			"""
		public class C
		{
		    public void M(int[] arr)
		    {
		            var x = arr[
		                0];
		    }
		}
		""",
			"""
		public class C
		{
		    public void M(int[] arr)
		    {
		        var x = arr[
		            0];
		    }
		}
		"""
		);

	[Test]
	public Task A_broken_element_access_with_tabs_is_kept() =>
		Unchanged(
			"public class C\n{\n\tpublic void M(int[] arr)\n\t{\n\t\tvar x = arr[\n\t\t\t0];\n\t\tFoo(arr[\n\t\t\t  0]);\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	// Issue #134: the `:` after a block lambda goes to the indent of the line its statement, lambda,
	// member, switch arm or initializer element starts on.

	[Test]
	public Task A_colon_after_a_block_lambda_on_a_later_argument_line_goes_to_the_statement() =>
		Formats(
			"""
		public class C
		{
		    public void M(bool enabled)
		    {
		        Register(
		            enabled ? () =>
		            {
		                Run();
		            }
		            : null);
		        Register(a,
		            enabled ? () =>
		            {
		                Run();
		            } : null);
		        var r = Outer(
		            Inner(
		                enabled ? () =>
		                {
		                    Run();
		                } : null));
		    }

		    Action P => Wrap(
		        enabled ? () =>
		        {
		            Run();
		        } : null);
		}
		""",
			"""
		public class C
		{
		    public void M(bool enabled)
		    {
		        Register(
		            enabled ? () =>
		            {
		                Run();
		            }
		        : null);
		        Register(a,
		            enabled ? () =>
		            {
		                Run();
		            }
		        : null);
		        var r = Outer(
		            Inner(
		                enabled ? () =>
		                {
		                    Run();
		                }
		        : null));
		    }

		    Action P => Wrap(
		        enabled ? () =>
		        {
		            Run();
		        }
		    : null);
		}
		"""
		);

	[Test]
	public Task A_colon_after_a_block_lambda_goes_to_its_lambda_arm_or_initializer_line() =>
		Formats(
			"""
		public class C
		{
		    public void M(bool enabled, int value)
		    {
		        Register(
		            x => x ? () =>
		            {
		                Run();
		            } : null);
		        var o = new Options
		        {
		            Handler = enabled ? () =>
		            {
		                Run();
		            } : null,
		        };
		        var s = value switch
		        {
		            1 => enabled ? () =>
		            {
		                Run();
		            } : null,
		            _ => null,
		        };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M(bool enabled, int value)
		    {
		        Register(
		            x => x ? () =>
		            {
		                Run();
		            }
		            : null);
		        var o = new Options
		        {
		            Handler = enabled ? () =>
		            {
		                Run();
		            }
		            : null,
		        };
		        var s = value switch
		        {
		            1 => enabled ? () =>
		            {
		                Run();
		            }
		            : null,
		            _ => null,
		        };
		    }
		}
		"""
		);

	[Test]
	public Task A_colon_after_a_block_lambda_with_a_trailing_comment_goes_to_the_statement() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(bool enabled)
		    {
		        Register(
		            enabled ? () =>
		            {
		                Run();
		            } // note
		        : null);
		    }
		}
		"""
		);

	[Test]
	public Task A_reindented_statement_takes_the_colon_with_it() =>
		Formats(
			"""
		public class C
		{
		    public void M(bool enabled)
		    {
		            Register(
		                enabled ? () =>
		                {
		                    Run();
		                } : null);
		    }
		}
		""",
			"""
		public class C
		{
		    public void M(bool enabled)
		    {
		        Register(
		            enabled ? () =>
		            {
		                Run();
		            }
		        : null);
		    }
		}
		"""
		);

	[Test]
	public Task A_colon_after_a_block_lambda_goes_to_the_statement_with_tabs() =>
		Formats(
			"public class C\n{\n\tpublic void M(bool enabled)\n\t{\n\t\tRegister(\n\t\t\tenabled ? () =>\n\t\t\t{\n\t\t\t\tRun();\n\t\t\t} : null);\n\t}\n}",
			"public class C\n{\n\tpublic void M(bool enabled)\n\t{\n\t\tRegister(\n\t\t\tenabled ? () =>\n\t\t\t{\n\t\t\t\tRun();\n\t\t\t}\n\t\t: null);\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	// Issue #205: with a width the ternary breaks before `?` and `:`, but a `:` after a block lambda
	// still goes to the statement's line, where dotnet format puts it in every layout.
	[Test]
	public Task Under_a_width_a_colon_after_a_block_lambda_goes_to_the_statement() =>
		Formats(
			"""
		public class C
		{
		    public void M(bool enabled)
		    {
		        Register(
		            enabled ? () =>
		            {
		                Run();
		            } : null);
		        Action a = enabled ? () =>
		        {
		            Run();
		        } : null;
		        var s = value switch
		        {
		            1 => enabled ? () =>
		            {
		                Run();
		            } : null,
		            _ => null,
		        };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M(bool enabled)
		    {
		        Register(
		            enabled
		                ? () =>
		                {
		                    Run();
		                }
		        : null
		        );
		        Action a = enabled
		            ? () =>
		            {
		                Run();
		            }
		        : null;
		        var s = value switch
		        {
		            1 =>
		                enabled
		                    ? () =>
		                    {
		                        Run();
		                    }
		            : null,
		            _ => null,
		        };
		    }
		}
		""",
			editorConfig: "max_line_length = 120"
		);

	[Test]
	public Task A_colon_after_a_block_lambda_in_a_body_converted_to_an_arrow_goes_to_the_member() =>
		Formats(
			// The statement it measured from becomes the member's expression body, so on the next run the
			// member's line is the one it finds. Measuring from the statement on the converting run moved the
			// `:` on the second.
			"""
		public class C
		{
		    public void M(bool enabled)
		    {
		        Register(
		            enabled ? () =>
		            {
		                Run();
		            } : null);
		    }
		}
		""",
			"""
		public class C
		{
		    public void M(bool enabled) =>
		        Register(
		            enabled
		                ? () =>
		                {
		                    Run();
		                }
		    : null
		        );
		}
		""",
			editorConfig: "max_line_length = 120\ncsharp_style_expression_bodied_methods = true"
		);

	// Issue #135: a lambda block keeps the offset the author gave it from the line the lambda
	// starts on.

	[Test]
	public Task A_lambda_block_indented_past_its_line_stays_there() =>
		Unchanged(
			"""
		public class C
		{
		    public void M(bool enabled)
		    {
		        Action a = () =>
		            {
		                Run();
		            };
		        Register(() =>
		            {
		                Run();
		            });
		        Register(x, () =>
		            {
		                Run();
		            });
		        Action b = enabled ? () =>
		            {
		                Run();
		            }
		        : null;
		        Action e = delegate
		            {
		                Run();
		            };
		    }
		}
		"""
		);

	[Test]
	public Task A_lambda_block_at_any_offset_stays_there() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        Action c = () =>
		                {
		                    Run();
		                };
		        Action d = () =>
		          {
		              Run();
		          };
		        Action g = () =>
		    {
		        Run();
		    };
		        Register(() =>
		            {
		                Register(() =>
		                    {
		                        Run();
		                    });
		            });
		    }
		}
		"""
		);

	[Test]
	public Task A_block_lambda_argument_the_author_put_on_its_own_line_stays_there() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        Register(
		            () =>
		            {
		                Run();
		            });
		        Register(
		            () =>
		                {
		                    Run();
		                });
		        On(
		            "click", () =>
		            {
		                Run();
		            });
		        Register(() =>
		        {
		            Run();
		        }
		        );
		        Register(
		            new Options
		            {
		                A = 1,
		            });
		    }
		}
		"""
		);

	[Test]
	public Task A_joined_block_lambda_argument_still_hugs() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        On("click", () =>
		        {
		            Run();
		        });
		        Register(new Options
		        {
		            A = 1,
		        });
		    }
		}
		"""
		);

	// Issue #144: a block callback after a break between two arguments keeps that break, at the
	// column the author gave the argument.

	[Test]
	public Task A_callback_after_a_break_between_arguments_keeps_the_break() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        On("click",
		            () =>
		            {
		                Run();
		            });
		        On("click",
		            "button", () =>
		            {
		                Run();
		            });
		        On("click", "button",
		            () =>
		            {
		                Run();
		            });
		        On("click", // why
		            () =>
		            {
		                Run();
		            });
		    }
		}
		"""
		);

	[Test]
	public Task A_callback_after_a_break_keeps_the_author_s_column() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        On("click",
		                () =>
		                {
		                    Run();
		                });
		        On("click",
		            () =>
		                {
		                    Run();
		                });
		        Outer(Inner("click",
		            () =>
		            {
		                Run();
		            }));
		        Outer("a",
		            Inner("click",
		                () =>
		                {
		                    Run();
		                }));
		    }
		}
		"""
		);

	[Test]
	public Task A_callback_first_or_before_a_trailing_argument_keeps_its_breaks() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        On(() =>
		        {
		            Run();
		        },
		            "click");
		        On("click",
		            () =>
		            {
		                Run();
		            },
		            "x");
		    }
		}
		"""
		);

	[Test]
	public Task A_callback_after_a_break_takes_its_brace_onto_a_line_of_its_own() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		        On("click",
		            () => {
		                Run();
		            });
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        On("click",
		            () =>
		            {
		                Run();
		            });
		    }
		}
		"""
		);

	[Test]
	public Task A_reindented_statement_takes_its_callback_with_it() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		            On("click",
		                () =>
		                {
		                    Run();
		                });
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        On("click",
		            () =>
		            {
		                Run();
		            });
		    }
		}
		"""
		);

	[Test]
	public Task A_callback_after_a_break_keeps_its_column_with_tabs() =>
		Unchanged(
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tOn(\"click\",\n\t\t\t() =>\n\t\t\t{\n\t\t\t\tRun();\n\t\t\t});\n\t\tOn(\"click\",\n\t\t   () =>\n\t\t   {\n\t\t\t   Run();\n\t\t   });\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	[Test]
	public Task A_reindented_statement_takes_its_callback_with_it_with_tabs() =>
		Formats(
			"public class C\n{\n\tpublic void M()\n\t{\n\t\t\tOn(\"click\",\n\t\t\t\t() =>\n\t\t\t\t{\n\t\t\t\t\tRun();\n\t\t\t\t});\n\t}\n}",
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tOn(\"click\",\n\t\t\t() =>\n\t\t\t{\n\t\t\t\tRun();\n\t\t\t});\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	// A middle argument's own continuation keeps the offset the author gave it from the argument's
	// line, as it does in a list without a callback. It had gone a level in from the argument, which
	// also moved the line a callback's block keeps its offset from.

	[Test]
	public Task A_middle_argument_keeps_its_continuation_before_a_callback() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        On("a", Make(1,
		                     2),
		            () =>
		            {
		                Run();
		            });
		        On("a", Make(1,
		                2),
		            () =>
		            {
		                Run();
		            });
		        On("a",
		            Make(1,
		                     2),
		            () =>
		            {
		                Run();
		            });
		        On("a", x.Where(y => y > 0)
		                 .Select(y => y),
		            () =>
		            {
		                Run();
		            });
		    }
		}
		"""
		);

	[Test]
	public Task A_callback_on_a_continued_argument_s_line_keeps_its_block() =>
		Unchanged(
			"""
		public class C
		{
		    public void M()
		    {
		        On(Make(1,
		                2), () =>
		        {
		            Run();
		        });
		        On("a", Make(1,
		                     2), () =>
		        {
		            Run();
		        });
		        On("a", Make(1, 2), Make(3,
		            4), () =>
		        {
		            Run();
		        });
		    }
		}
		"""
		);

	[Test]
	public Task A_reindented_statement_takes_a_middle_argument_s_continuation_with_it() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		      On("a", Make(1,
		                   2),
		          () =>
		          {
		              Run();
		          });
		            On("a",
		                Make(1,
		                         2),
		                () =>
		                {
		                    Run();
		                });
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        On("a", Make(1,
		                     2),
		            () =>
		            {
		                Run();
		            });
		        On("a",
		            Make(1,
		                     2),
		            () =>
		            {
		                Run();
		            });
		    }
		}
		"""
		);

	[Test]
	public Task A_middle_argument_keeps_its_continuation_before_a_callback_with_tabs() =>
		Formats(
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tOn(\"a\", Make(1,\n\t\t             2),\n\t\t\t() =>\n\t\t\t{\n\t\t\t\tRun();\n\t\t\t});\n\t\tOn(\"a\",\n\t\t\tMake(1,\n\t\t\t\t\t 2),\n\t\t\t() =>\n\t\t\t{\n\t\t\t\tRun();\n\t\t\t});\n\t\t\tOn(\"a\", Make(1,\n\t\t\t             2),\n\t\t\t\t() =>\n\t\t\t\t{\n\t\t\t\t\tRun();\n\t\t\t\t});\n\t}\n}",
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tOn(\"a\", Make(1,\n\t\t\t\t\t 2),\n\t\t\t() =>\n\t\t\t{\n\t\t\t\tRun();\n\t\t\t});\n\t\tOn(\"a\",\n\t\t\tMake(1,\n\t\t\t\t\t 2),\n\t\t\t() =>\n\t\t\t{\n\t\t\t\tRun();\n\t\t\t});\n\t\tOn(\"a\", Make(1,\n\t\t\t\t\t 2),\n\t\t\t() =>\n\t\t\t{\n\t\t\t\tRun();\n\t\t\t});\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	// A statement moved off its label's line takes a lambda block that was flush with that line
	// nowhere: the block keeps its column, a level left of the call. dotnet format breaks after
	// `case 1:` and leaves the block at its column in just this way. Pinned so the shape is a decision
	// rather than an accident. The statement on the `if` line stays there, as dotnet format leaves it
	// (issue #145), and so does its block.

	[Test]
	public Task A_lambda_block_keeps_its_column_when_its_statement_leaves_the_line() =>
		Formats(
			"""
		public class C
		{
		    public void M(bool c, int x)
		    {
		        if (c) Register(() =>
		        {
		            Run();
		        });
		        switch (x)
		        {
		            case 1: Register(() =>
		            {
		                Run();
		            });
		                break;
		        }
		    }
		}
		""",
			"""
		public class C
		{
		    public void M(bool c, int x)
		    {
		        if (c) Register(() =>
		        {
		            Run();
		        });
		        switch (x)
		        {
		            case 1:
		                Register(() =>
		            {
		                Run();
		            });
		                break;
		        }
		    }
		}
		"""
		);

	[Test]
	public Task A_reindented_statement_takes_its_lambda_block_with_it() =>
		Formats(
			"""
		public class C
		{
		    public void M()
		    {
		            Action a = () =>
		                {
		                    Run();
		                };
		    }
		}
		""",
			"""
		public class C
		{
		    public void M()
		    {
		        Action a = () =>
		            {
		                Run();
		            };
		    }
		}
		"""
		);

	[Test]
	public Task A_lambda_block_off_the_tab_stops_keeps_its_column() =>
		Formats(
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tAction a = () =>\n\t\t\t{\n\t\t\t\tRun();\n\t\t\t};\n\t\tAction b = () =>\n\t\t  {\n\t\t      Run();\n\t\t  };\n\t}\n}",
			"public class C\n{\n\tpublic void M()\n\t{\n\t\tAction a = () =>\n\t\t\t{\n\t\t\t\tRun();\n\t\t\t};\n\t\tAction b = () =>\n\t\t  {\n\t\t\t  Run();\n\t\t  };\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	// ---- a comment between the arrow and the block ----------------------------------------------------

	[Test]
	public Task A_comment_above_a_lambda_block_goes_to_the_statement_indent() =>
		Formats(
			// dotnet format writes the comment at the statement's indent and leaves the brace where it was. The
			// block was printed on the comment's line, so a `//` comment swallowed its brace and the file was
			// refused (issue #273).
			"""
		using System;

		public class C
		{
		    public void M()
		    {
		        Action f = () =>
		            // why
		            { };
		        Action g = () =>
		            /* why */
		            { };
		        Action h = delegate
		            // why
		            {
		                M();
		            };
		        Use(x =>
		            // why
		            { });
		    }

		    private void Use(Action<int> a) { }
		}
		""",
			"""
		using System;

		public class C
		{
		    public void M()
		    {
		        Action f = () =>
		        // why
		            { };
		        Action g = () =>
		        /* why */
		            { };
		        Action h = delegate
		        // why
		            {
		                M();
		            };
		        Use(x =>
		        // why
		            { });
		    }

		    private void Use(Action<int> a) { }
		}
		"""
		);

	// A `//` comment after the arrow leaves the brace where the author put it, as without the comment, and
	// moves it as far as the statement's line moved. Curb moved it to the statement's indent (issue #323).
	[Test]
	public Task A_trailing_comment_after_the_arrow_leaves_the_brace_where_it_was() =>
		Formats(
			"""
		using System;

		public class C
		{
		      public void M()
		      {
		            Use(x => // why
		                {
		                    M();
		                });
		            Action<int> a = x => // why
		      {
		          M();
		      };
		            Use(delegate (int x) // why
		                    {
		                    M();
		                    });
		      }

		      private void Use(Action<int> a) { }
		}
		""",
			"""
		using System;

		public class C
		{
		    public void M()
		    {
		        Use(x => // why
		            {
		                M();
		            });
		        Action<int> a = x => // why
		  {
		      M();
		  };
		        Use(delegate (int x) // why
		                {
		                    M();
		                });
		    }

		    private void Use(Action<int> a) { }
		}
		"""
		);

	[Test]
	public Task A_comment_above_a_lambda_block_goes_to_the_statement_indent_with_a_width() =>
		Formats(
			"""
		using System;

		public class C
		{
		    public void M()
		    {
		        Action f = () =>
		            // why
		            { };
		        Action g = () =>
		            /* why */
		            { };
		        Action h = delegate
		            // why
		            {
		                M();
		            };
		        Use(x =>
		            // why
		            { });
		    }

		    private void Use(Action<int> a) { }
		}
		""",
			"""
		using System;

		public class C
		{
		    public void M()
		    {
		        Action f = () =>
		        // why
		        { };
		        Action g = () =>
		        /* why */
		        { };
		        Action h = delegate
		        // why
		        {
		            M();
		        };
		        Use(x =>
		        // why
		        { });
		    }

		    private void Use(Action<int> a)
		    { }
		}
		""",
			editorConfig: "max_line_length = 120"
		);

	[Test]
	public Task A_comment_above_a_lambda_block_ends_its_line_when_the_brace_has_none() =>
		Formats(
			// The brace has no line of its own to end the comment's, so the comment's break is the brace's.
			"""
		using System;

		public class C
		{
		    public void M()
		    {
		        Action f = () =>
		            // why
		            { };
		        Action g = () =>
		            /* why */
		            { };
		        Action h = delegate
		            // why
		            {
		                M();
		            };
		        Use(x =>
		            // why
		            { });
		    }

		    private void Use(Action<int> a) { }
		}
		""",
			"""
		using System;

		public class C {
		    public void M() {
		        Action f = () =>
		        // why
		        { };
		        Action g = () =>
		        /* why */
		        { };
		        Action h = delegate
		        // why
		        {
		            M();
		        };
		        Use(x =>
		        // why
		        { });
		    }

		    private void Use(Action<int> a) { }
		}
		""",
			editorConfig: "csharp_new_line_before_open_brace = none"
		);

	[Test]
	public Task A_comment_above_an_empty_lambda_block_keeps_it_off_the_comment_line_when_empty_blocks_join() =>
		Formats(
			// together_same_line joins an empty pair to the arrow's line, with a space. After a comment that space
			// went onto the comment's line, and a `//` comment swallowed the brace.
			"""
		using System;

		public class C
		{
		    public void M()
		    {
		        Action f = () =>
		            // why
		            { };
		        Action g = () =>
		            /* why */
		            { };
		        Action h = delegate
		            // why
		            {
		                M();
		            };
		        Use(x =>
		            // why
		            { });
		    }

		    private void Use(Action<int> a) { }
		}
		""",
			"""
		using System;

		public class C
		{
		    public void M()
		    {
		        Action f = () =>
		        // why
		        { };
		        Action g = () =>
		        /* why */
		        { };
		        Action h = delegate
		        // why
		            {
		                M();
		            };
		        Use(x =>
		        // why
		        { });
		    }

		    private void Use(Action<int> a) { }
		}
		""",
			editorConfig: "csharp_empty_block_style = together_same_line"
		);

	// Issue #377: a tuple that is itself an element of a collection or array initializer starts its own line,
	// and dotnet format leaves its `)` after the `}`. An indexer-keyed element still moves it, to that line's indent.

	[Test]
	public Task A_tuple_that_is_an_initializer_element_keeps_its_paren_after_the_block_lambda() =>
		Unchanged(
			"""
		using System;
		using System.Collections.Generic;

		public class C
		{
		    public void M()
		    {
		        var list = new List<(Type, Action)>
		        {
		            (typeof(C), () =>
		            {
		                M();
		            }),
		        };
		        var array = new (int, Action)[]
		        {
		            (1, () =>
		            {
		                M();
		            }),
		        };
		    }
		}
		"""
		);

	[Test]
	public Task A_keyed_initializer_element_puts_the_tuples_paren_at_its_own_line() =>
		Formats(
			"""
		using System;
		using System.Collections.Generic;

		public class C
		{
		    public void M()
		    {
		        var map = new Dictionary<int, (int, Action)>
		        {
		            [1] = (1, () =>
		            {
		                M();
		            }),
		        };
		    }
		}
		""",
			"""
		using System;
		using System.Collections.Generic;

		public class C
		{
		    public void M()
		    {
		        var map = new Dictionary<int, (int, Action)>
		        {
		            [1] = (1, () =>
		            {
		                M();
		            }
		            ),
		        };
		    }
		}
		"""
		);

	// Issue #299: a tuple whose last element is a block lambda gets its `)` on a line of its own, at the
	// indent of the line the enclosing statement, lambda or member starts on, as the ternary's `:` above.

	[Test]
	public Task The_paren_after_a_block_lambda_ending_a_tuple_goes_to_the_statement() =>
		Formats(
			"""
		public class C
		{
		    public object M(string dir)
		    {
		        Run(() =>
		        {
		            var t = (dir, () =>
		            {
		                Use(dir);
		            });
		        });
		        var u = Wrap(
		            Wrap((dir, async () =>
		            {
		                Use(dir);
		            })));
		        var v = (dir, () =>
		        {
		            Use(dir);
		        }
		                    );
		        var w = (dir, delegate
		        {
		            Use(dir);
		        }).Item1;
		        return (dir, () =>
		        {
		            Use(dir);
		        });
		    }

		    public object P => (1, x =>
		    {
		        Use(x);
		    });
		}
		""",
			"""
		public class C
		{
		    public object M(string dir)
		    {
		        Run(() =>
		        {
		            var t = (dir, () =>
		            {
		                Use(dir);
		            }
		            );
		        });
		        var u = Wrap(
		            Wrap((dir, async () =>
		            {
		                Use(dir);
		            }
		        )));
		        var v = (dir, () =>
		        {
		            Use(dir);
		        }
		        );
		        var w = (dir, delegate
		        {
		            Use(dir);
		        }
		        ).Item1;
		        return (dir, () =>
		        {
		            Use(dir);
		        }
		        );
		    }

		    public object P => (1, x =>
		    {
		        Use(x);
		    }
		    );
		}
		"""
		);

	[Test]
	public Task The_paren_after_a_block_lambda_ending_a_tuple_goes_to_the_statement_with_tabs() =>
		Formats(
			"public class C\n{\n\tpublic object M(string dir)\n\t{\n\t\treturn (dir, () =>\n\t\t{\n\t\t\tUse(dir);\n\t\t});\n\t}\n}",
			"public class C\n{\n\tpublic object M(string dir)\n\t{\n\t\treturn (dir, () =>\n\t\t{\n\t\t\tUse(dir);\n\t\t}\n\t\t);\n\t}\n}",
			editorConfig: "indent_style = tab"
		);

	[Test]
	public Task A_block_lambda_that_does_not_end_a_tuple_keeps_what_follows_its_brace() =>
		Unchanged(
			// dotnet format leaves a call's `)` after the `}`, a tuple's `,`, a parenthesized expression's
			// `)`, a lambda kept on one line, and a tuple ending in a call that takes the lambda.
			"""
		public class C
		{
		    public object M(string dir)
		    {
		        Run(dir, () =>
		        {
		            Use(dir);
		        });
		        var a = (() =>
		        {
		            Use(dir);
		        }, dir);
		        var b = (Action)(() =>
		        {
		            Use(dir);
		        });
		        var c = (dir, Wrap(() =>
		        {
		            Use(dir);
		        }));
		        return (dir, x => { Use(x); });
		    }
		}
		"""
		);

	[Test]
	public Task Under_a_width_the_paren_after_a_block_lambda_ending_a_tuple_goes_to_the_statement() =>
		Formats(
			"""
		public class C
		{
		    public object M(string dir)
		    {
		        Use(1,
		            (dir, () =>
		            {
		                Use(dir);
		            }));
		        return (dir, x => { Use(x); });
		    }
		}
		""",
			"""
		public class C
		{
		    public object M(string dir)
		    {
		        Use(
		            1,
		            (dir, () =>
		            {
		                Use(dir);
		            }
		        )
		        );
		        return (dir, x =>
		        {
		            Use(x);
		        }
		        );
		    }
		}
		""",
			editorConfig: "max_line_length = 120"
		);

	// Issue #351: an element access whose last argument is a block lambda gets its `]` on a line of its own,
	// at the same indent as a tuple's `)`.

	[Test]
	public Task The_bracket_after_a_block_lambda_ending_an_element_access_goes_to_the_statement() =>
		Formats(
			"""
		public class C
		{
		    public object M(string dir)
		    {
		        var h = this[() =>
		        {
		            Use(dir);
		        }];
		        var i = this[dir, () =>
		        {
		            Use(dir);
		        }].ToString();
		        Use(1,
		            this?[delegate
		            {
		                Use(dir);
		            }]);
		        return this[() =>
		        {
		            Use(dir);
		        }
		                    ];
		    }
		}
		""",
			"""
		public class C
		{
		    public object M(string dir)
		    {
		        var h = this[() =>
		        {
		            Use(dir);
		        }
		        ];
		        var i = this[dir, () =>
		        {
		            Use(dir);
		        }
		        ].ToString();
		        Use(1,
		            this?[delegate
		            {
		                Use(dir);
		            }
		        ]);
		        return this[() =>
		        {
		            Use(dir);
		        }
		        ];
		    }
		}
		"""
		);

	[Test]
	public Task A_block_lambda_that_does_not_end_an_element_access_keeps_its_bracket() =>
		Unchanged(
			"""
		public class C
		{
		    public object M(string dir)
		    {
		        var a = this[() =>
		        {
		            Use(dir);
		        }, dir];
		        var b = this[Wrap(() =>
		        {
		            Use(dir);
		        })];
		        return this[x => { Use(x); }];
		    }
		}
		"""
		);

	[Test]
	public Task Under_a_width_the_bracket_after_a_block_lambda_goes_to_the_statement() =>
		Formats(
			"""
		public class C
		{
		    public object M(string dir)
		    {
		        return this[x => { Use(x); }];
		    }
		}
		""",
			"""
		public class C
		{
		    public object M(string dir)
		    {
		        return this[x =>
		        {
		            Use(x);
		        }
		        ];
		    }
		}
		""",
			editorConfig: "max_line_length = 120"
		);

	// Issue #352: a block held on one line below its `=>` ends its line as an opened-out one does, so the
	// tuple's `)`, the ternary's `:` and the element access's `]` after it go to the statement too.

	[Test]
	public Task A_one_line_block_below_its_arrow_ends_its_line() =>
		Formats(
			"""
		public class C
		{
		    public object M(bool enabled, string dir)
		    {
		        var t = (dir, () =>
		        { });
		        var u = (dir, () =>
		        { Use(dir); });
		        Action a = enabled ? () =>
		        { } : null;
		        Action b = enabled ? () =>
		        { Use(dir); } : null;
		        return this[() =>
		        { }];
		    }
		}
		""",
			"""
		public class C
		{
		    public object M(bool enabled, string dir)
		    {
		        var t = (dir, () =>
		        { }
		        );
		        var u = (dir, () =>
		        { Use(dir); }
		        );
		        Action a = enabled ? () =>
		        { }
		        : null;
		        Action b = enabled ? () =>
		        { Use(dir); }
		        : null;
		        return this[() =>
		        { }
		        ];
		    }
		}
		"""
		);

	[Test]
	public Task A_lambda_on_one_line_keeps_what_follows_its_brace() =>
		Unchanged(
			"""
		public class C
		{
		    public object M(bool enabled, string dir)
		    {
		        var t = (dir, () => { });
		        Action a = enabled ? () => { Use(dir); } : null;
		        return this[() => { }];
		    }
		}
		"""
		);

	[Test]
	public Task Under_a_width_an_empty_block_below_its_arrow_ends_its_line() =>
		Formats(
			"""
		public class C
		{
		    public object M(bool enabled, string dir)
		    {
		        var t = (dir, () =>
		        {
		        });
		        Action a = enabled ? () => { } : null;
		        return this[() =>
		        {
		        }];
		    }
		}
		""",
			"""
		public class C
		{
		    public object M(bool enabled, string dir)
		    {
		        var t =
		            (dir, () =>
		            { }
		        );
		        Action a = enabled
		            ? () =>
		            { }
		        : null;
		        return this[() =>
		        { }
		        ];
		    }
		}
		""",
			editorConfig: "max_line_length = 120"
		);
}
