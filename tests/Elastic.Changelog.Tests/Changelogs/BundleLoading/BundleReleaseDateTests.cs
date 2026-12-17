// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Changelog.Tests.Changelogs.BundleLoading;

/// <summary>A <c>release-date</c> that is not a date is dropped from the bundle, and the loader says so instead of dropping it silently.</summary>
public class BundleReleaseDateTests
{
	private const string Folder = "/docs/changelog/bundles";

	private static string Bundle(string version, string? releaseDate) =>
		$"""
		products:
		- product: elasticsearch
		  target: {version}
		{(releaseDate is null ? "" : $"release-date: {releaseDate}")}
		entries:
		- title: A feature
		  type: feature
		  products:
		  - product: elasticsearch
		    target: {version}
		""";

	private static (IReadOnlyList<LoadedBundle> Loaded, List<string> Warnings) LoadFolder(params (string Name, string Yaml)[] files)
	{
		var fileSystem = new MockFileSystem();
		fileSystem.Directory.CreateDirectory(Folder);
		foreach (var (name, yaml) in files)
			fileSystem.File.WriteAllText($"{Folder}/{name}", yaml);

		var warnings = new List<string>();
		return (new BundleLoader(fileSystem).LoadBundles(Folder, warnings.Add), warnings);
	}

	[Test]
	[Arguments("27 March 2026", "27 March 2026")]
	[Arguments("\"2026-3-7\"", "2026-3-7")]
	[Arguments("\"2026-03-27T00:00:00Z\"", "2026-03-27T00:00:00Z")]
	public void LoadBundles_ReleaseDateThatIsNotADate_WarnsNamingTheBundleAndTheValue(string written, string value)
	{
		var (loaded, warnings) = LoadFolder(("9.3.0.yaml", Bundle("9.3.0", written)));

		loaded.Should().ContainSingle().Which.Data.ReleaseDate.Should().BeNull();
		warnings
			.Should()
			.ContainSingle()
			.Which
			.Should()
			.Be(
				$"Bundle '9.3.0.yaml' has release-date '{value}', which is not a date, so no release date is shown. Write it as YYYY-MM-DD, for example 2026-03-27."
			);
	}

	[Test]
	[Arguments(null)]
	[Arguments("2026-03-27")]
	[Arguments("\"2026-03-27\"")]
	[Arguments("\"\"")]
	public void LoadBundles_ReleaseDateThatIsADateOrAbsent_DoesNotWarn(string? written)
	{
		var (loaded, warnings) = LoadFolder(("9.3.0.yaml", Bundle("9.3.0", written)));

		loaded.Should().ContainSingle();
		warnings.Should().BeEmpty();
	}

	[Test]
	public void LoadBundles_OneBundleWithABadReleaseDate_DoesNotStopTheOthers()
	{
		var (loaded, warnings) = LoadFolder(
			("9.3.0.yaml", Bundle("9.3.0", "soon")),
			("9.3.1.yaml", Bundle("9.3.1", "2026-03-27")),
			("9.3.2.yaml", "products: [unclosed")
		);

		loaded.Select(b => b.Version).Should().BeEquivalentTo(["9.3.0", "9.3.1"]);
		loaded.Single(b => b.Version == "9.3.1").Data.ReleaseDate.Should().Be(new DateOnly(2026, 3, 27));
		warnings.Count.Should().Be(2);
		warnings.Should().ContainSingle(w => w.Contains("9.3.0.yaml") && w.Contains("release-date 'soon'"));
		warnings.Should().ContainSingle(w => w.StartsWith("Failed to parse changelog bundle '9.3.2.yaml'", StringComparison.Ordinal));
	}

	[Test]
	public void LoadBundlesFromContent_ReleaseDateThatIsNotADate_Warns()
	{
		var warnings = new List<string>();

		var loaded = new BundleLoader(new MockFileSystem()).LoadBundlesFromContent([("9.3.0.yaml", Bundle("9.3.0", "soon"))], warnings.Add);

		loaded.Should().ContainSingle();
		warnings.Should().ContainSingle().Which.Should().StartWith("Bundle '9.3.0.yaml' has release-date 'soon'");
	}

	[Test]
	public void LoadBundles_FindingsGoToTheirOwnCallback_SoACallerCanReportThemAsWarnings()
	{
		var fileSystem = new MockFileSystem();
		fileSystem.Directory.CreateDirectory(Folder);
		fileSystem.File.WriteAllText($"{Folder}/9.3.0.yaml", Bundle("9.3.0", "soon"));
		var asErrors = new List<string>();
		var asWarnings = new List<string>();

		_ = new BundleLoader(fileSystem).LoadBundles(Folder, asErrors.Add, asWarnings.Add);

		asErrors.Should().BeEmpty();
		asWarnings.Should().ContainSingle();
	}
}
