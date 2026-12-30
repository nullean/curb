using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Nullean.Curb.Cli;

namespace Nullean.Curb.Tests.Cli;

/// <summary>
/// What a positional list means. `curb format a.cs b.cs` used to format only `a.cs` and exit 0.
/// </summary>
public class TargetResolutionTests
{
	private static MockFileSystem Repo()
	{
		var fs = new MockFileSystem();
		fs.AddFile("/repo/a.cs", new MockFileData("class A {}"));
		fs.AddFile("/repo/b.cs", new MockFileData("class B {}"));
		fs.AddDirectory("/repo/src");
		return fs;
	}

	[Test]
	public void No_path_walks_the_current_directory()
	{
		CurbCommands.ResolveTargets(Repo(), [], null, out var target, out var files).Should().BeNull();
		target.Should().Be(".");
		files.Should().BeNull();
	}

	[Test]
	public void One_path_is_the_target_as_before()
	{
		CurbCommands.ResolveTargets(Repo(), ["/repo/src"], null, out var target, out var files).Should().BeNull();
		target.Should().Be("/repo/src");
		files.Should().BeNull();
	}

	[Test]
	public void Several_files_are_all_named_and_join_the_explicit_list()
	{
		var fs = Repo();
		CurbCommands.ResolveTargets(fs, ["/repo/a.cs", "/repo/b.cs"], ["/repo/c.cs"], out _, out var files).Should().BeNull();
		files.Should().Equal(["/repo/c.cs", fs.Path.GetFullPath("/repo/a.cs"), fs.Path.GetFullPath("/repo/b.cs")]);
	}

	[Test]
	public void A_directory_among_several_paths_is_refused_and_points_to_files()
	{
		var error = CurbCommands.ResolveTargets(Repo(), ["/repo/a.cs", "/repo/src"], null, out _, out _);
		error.Should().Contain("/repo/src").And.Contain("--files");
	}
}
