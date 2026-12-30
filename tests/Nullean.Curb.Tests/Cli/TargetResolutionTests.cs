using AwesomeAssertions;
using Nullean.Curb.Cli;

namespace Nullean.Curb.Tests.Cli;

/// <summary>
/// What a positional list means. `curb format a.cs b.cs` used to format only `a.cs` and exit 0, and
/// `curb check src tools tests` used to check only `src`.
/// </summary>
public class TargetResolutionTests
{
	[Test]
	public void No_path_walks_the_current_directory()
	{
		var run = CurbCommands.ResolveTargets([], null);
		run.Target.Should().Be(".");
		run.Targets.Should().BeNull();
	}

	[Test]
	public void One_path_is_the_target_as_before()
	{
		var run = CurbCommands.ResolveTargets(["src"], null);
		run.Target.Should().Be("src");
		run.Targets.Should().BeNull();
	}

	[Test]
	public void Several_paths_are_all_targets()
	{
		var run = CurbCommands.ResolveTargets(["src", "tools", "a.cs"], null);
		run.Targets.Should().Equal(["src", "tools", "a.cs"]);
	}

	[Test]
	public void Explicit_files_still_replace_the_paths()
	{
		var run = CurbCommands.ResolveTargets(["src", "tools"], ["/repo/a.cs"]);
		run.Targets.Should().BeNull();
		run.ExplicitFiles.Should().Equal(["/repo/a.cs"]);
	}
}
