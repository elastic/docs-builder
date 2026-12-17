// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Changelog.Tests.Changelogs.BundleLoading;

/// <summary>
/// What the loader says about an amend that asks for something that does nothing or shows an entry twice, and about amend names that leave the order open.
/// The merged entries stay what they were; only the warnings are new.
/// </summary>
public class BundleAmendChecksTests
{
	private const string Folder = "/docs/releases";

	private const string Parent =
		"""
		products:
		- product: elasticsearch
		  target: 9.3.0
		entries:
		- file:
		    name: 100.yaml
		    checksum: aaa
		  title: First
		  type: feature
		  products:
		  - product: elasticsearch
		    target: 9.3.0
		- file:
		    name: 200.yaml
		    checksum: bbb
		  title: Second
		  type: feature
		  products:
		  - product: elasticsearch
		    target: 9.3.0
		""";

	private static string Remove(string name, string? checksum) =>
		$"""
		products:
		- product: elasticsearch
		  target: 9.3.0
		exclude-entries:
		- file:
		    name: {name}
		    checksum: {checksum}
		""";

	private static string Add(string name, string title) =>
		$"""
		products:
		- product: elasticsearch
		  target: 9.3.0
		entries:
		- file:
		    name: {name}
		    checksum: ccc
		  title: {title}
		  type: feature
		  products:
		  - product: elasticsearch
		    target: 9.3.0
		""";

	private static (IReadOnlyList<LoadedBundle> Loaded, List<string> Warnings) Load(params (string Name, string Yaml)[] files)
	{
		var fileSystem = new MockFileSystem();
		fileSystem.Directory.CreateDirectory(Folder);
		foreach (var (name, yaml) in files)
			fileSystem.File.WriteAllText($"{Folder}/{name}", yaml);

		var warnings = new List<string>();
		return (new BundleLoader(fileSystem).LoadBundles(Folder, warnings.Add), warnings);
	}

	[Test]
	public void LoadBundles_AmendRemovesAnEntryTheBundleHas_DoesNotWarn()
	{
		var (loaded, warnings) = Load(("9.3.0.yaml", Parent), ("9.3.0.amend-1.yaml", Remove("100.yaml", "aaa")));

		loaded.Single().Entries.Select(e => e.Title).Should().Equal("Second");
		warnings.Should().BeEmpty();
	}

	[Test]
	public void LoadBundles_AmendRemovesAnEntryThatIsNotThere_Warns()
	{
		var (loaded, warnings) = Load(("9.3.0.yaml", Parent), ("9.3.0.amend-1.yaml", Remove("300.yaml", "zzz")));

		loaded.Single().Entries.Should().HaveCount(2);
		warnings.Should().Equal(
			"Amend '9.3.0.amend-1.yaml' removes '300.yaml', but '9.3.0.yaml' has no such entry at that point (an earlier amend may have removed it). Check the file name and checksum in exclude-entries, or delete the line."
		);
	}

	[Test]
	public void LoadBundles_AmendRemovesAnEntryWithAnotherChecksum_WarnsThatItStays()
	{
		var (loaded, warnings) = Load(("9.3.0.yaml", Parent), ("9.3.0.amend-1.yaml", Remove("100.yaml", "zzz")));

		loaded.Single().Entries.Should().HaveCount(2);
		warnings.Should().ContainSingle().Which.Should().Contain("has an entry with that name but another checksum, so it stays");
	}

	[Test]
	public void LoadBundles_SecondAmendRemovesWhatTheFirstRemoved_WarnsOnTheSecond()
	{
		var (_, warnings) = Load(
			("9.3.0.yaml", Parent),
			("9.3.0.amend-1.yaml", Remove("100.yaml", "aaa")),
			("9.3.0.amend-2.yaml", Remove("100.yaml", "aaa"))
		);

		warnings.Should().ContainSingle().Which.Should().StartWith("Amend '9.3.0.amend-2.yaml' removes '100.yaml'");
	}

	[Test]
	public void LoadBundles_AmendAddsAnEntryTheBundleAlreadyLists_WarnsAndKeepsBoth()
	{
		var (loaded, warnings) = Load(("9.3.0.yaml", Parent), ("9.3.0.amend-1.yaml", Add("100.yaml", "First again")));

		loaded.Single().Entries.Should().HaveCount(3);
		warnings.Should().Equal(
			"Amend '9.3.0.amend-1.yaml' adds '100.yaml', which '9.3.0.yaml' already lists, so it appears twice. Delete it from the amend, or remove the first one with exclude-entries."
		);
	}

	[Test]
	public void LoadBundles_AmendAddsANewEntryOrReAddsARemovedOne_DoesNotWarn()
	{
		var (loaded, warnings) = Load(
			("9.3.0.yaml", Parent),
			("9.3.0.amend-1.yaml", Remove("100.yaml", "aaa")),
			("9.3.0.amend-2.yaml", Add("100.yaml", "First, revised")),
			("9.3.0.amend-3.yaml", Add("300.yaml", "Third"))
		);

		loaded.Single().Entries.Select(e => e.Title).Should().Equal("Second", "First, revised", "Third");
		warnings.Should().BeEmpty();
	}

	[Test]
	public void LoadBundles_TwoAmendsWithTheSameNumber_WarnsAndAppliesThemInNameOrder()
	{
		var forward = Load(
			("9.3.0.yaml", Parent),
			("9.3.0.amend-01.yaml", Add("300.yaml", "Third")),
			("9.3.0.amend-1.yaml", Add("400.yaml", "Fourth"))
		);
		var reverse = Load(
			("9.3.0.yaml", Parent),
			("9.3.0.amend-1.yaml", Add("400.yaml", "Fourth")),
			("9.3.0.amend-01.yaml", Add("300.yaml", "Third"))
		);

		var expected = new[] { "First", "Second", "Third", "Fourth" };
		forward.Loaded.Single().Entries.Select(e => e.Title).Should().Equal(expected);
		reverse.Loaded.Single().Entries.Select(e => e.Title).Should().Equal(expected);
		forward.Warnings.Should().Equal(reverse.Warnings);
		forward
			.Warnings
			.Should()
			.Equal(
				"Amends '9.3.0.amend-01.yaml' and '9.3.0.amend-1.yaml' have the same number, so they are applied in name order. Give each its own number to make the order explicit."
			);
	}

	[Test]
	public void LoadBundles_AmendNumberedZero_Warns()
	{
		var (_, warnings) = Load(("9.3.0.yaml", Parent), ("9.3.0.amend-0.yaml", Add("300.yaml", "Third")));

		warnings.Should().ContainSingle().Which.Should().StartWith("Amend '9.3.0.amend-0.yaml' has no usable number");
	}

	[Test]
	public void LoadBundles_OneBundleWithAnOddAmend_DoesNotStopTheOtherBundles()
	{
		var other = Parent.Replace("9.3.0", "9.4.0");
		var (loaded, warnings) = Load(
			("9.3.0.yaml", Parent),
			("9.3.0.amend-1.yaml", Remove("300.yaml", "zzz")),
			("9.4.0.yaml", other),
			("9.4.0.amend-1.yaml", Remove("100.yaml", "aaa")),
			("9.5.0.yaml", "products: [unclosed")
		);

		loaded.Select(b => b.Version).Should().BeEquivalentTo(["9.3.0", "9.4.0"]);
		loaded.Single(b => b.Version == "9.4.0").Entries.Should().ContainSingle();
		warnings.Count.Should().Be(2);
		warnings.Should().ContainSingle(w => w.StartsWith("Amend '9.3.0.amend-1.yaml'", StringComparison.Ordinal));
	}

	[Test]
	public void LoadBundlesFromContent_AmendRemovesAnEntryThatIsNotThere_Warns()
	{
		var warnings = new List<string>();

		var loaded = new BundleLoader(new MockFileSystem()).LoadBundlesFromContent(
			[("9.3.0.yaml", Parent), ("9.3.0.amend-1.yaml", Remove("300.yaml", "zzz"))],
			warnings.Add
		);

		loaded.Should().ContainSingle();
		warnings.Should().ContainSingle().Which.Should().StartWith("Amend '9.3.0.amend-1.yaml' removes '300.yaml'");
	}
}
