// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using CsCheck;
using Elastic.Documentation.ReleaseNotes;
using Nullean.Entities.CsCheck;

namespace Elastic.Documentation.Tests.Domain;

/// <summary>The names of files in a changelog directory and in a bundle directory, and the rules each kind follows.</summary>
public class ChangelogFileNameConstraintsTests
{
	private static readonly Gen<string> Extensions = Gen.OneOf(".yaml", ".yml", ".YAML");
	private static readonly Gen<string> Slugs = Gen
		.String
		.AlphaNumeric
		.Where(s => s.Length > 0 && !char.IsDigit(s[0]))
		.Select(s => s.ToLowerInvariant());

	private static readonly Gen<ChangelogFileName> ChangelogNames = Gen.OneOf(
		Gen.Int[1, 999_999].Select(Extensions, (n, e) => ChangelogFileName.Parse($"{n}{e}")),
		Gen.Int[1, 999_999].Select(Slugs, Extensions, (n, s, e) => ChangelogFileName.Parse($"{n}-{s}{e}")),
		Slugs.Select(Extensions, (s, e) => ChangelogFileName.Parse($"note-{s}{e}")),
		Slugs.Select(Extensions, (s, e) => ChangelogFileName.Parse($"{s}{e}"))
	);

	private static readonly Gen<BundleFileName> BundleNames = Gen.OneOf(
		Slugs.Select(Extensions, (s, e) => BundleFileName.Parse($"{s}{e}")),
		Slugs.Select(Gen.Int[1, 99], Extensions, (s, n, e) => BundleFileName.Parse(BundleFileName.NumberedAmendName(s, n, e))),
		Slugs.Select(Extensions, (s, e) => BundleFileName.Parse(BundleFileName.AmendNotesName(s, e)))
	);

	private static readonly Gen<ChangelogFileSet> FileSets = Gen
		.Int[1, 999_999]
		.List[0, 8]
		.Select(
			Slugs.List[8, 8],
			Extensions.List[8, 8],
			(numbers, slugs, extensions) => new ChangelogFileSet([
				.. numbers.Distinct().Select((n, i) => $"docs/changelog/{n}-{slugs[i]}{extensions[i]}")
			])
		);

	public static IEnumerable<Func<AxisCase>> ChangelogAxes() =>
		AutoTest
			.For(ChangelogFileName.Constraints, ChangelogNames)
			.Seed(RunSeed.Value)
			.Options(o => o.Use(ChangelogNames))
			.CounterExamples(new Dictionary<string, Func<ChangelogFileName, ChangelogFileName>>
			{
				[ChangelogFileName.Ids.EntryNameStartsWithItsNumber] = _ => new EntryFile("fix.yaml", 5),
				[ChangelogFileName.Ids.NoteNameIsNotAnEntry] = _ => new NoteFile("12-x.yaml")
			})
			.AsDataSource();

	public static IEnumerable<Func<AxisCase>> BundleAxes() =>
		AutoTest
			.For(BundleFileName.Constraints, BundleNames)
			.Seed(RunSeed.Value)
			.Options(o => o.Use(BundleNames))
			.CounterExamples(new Dictionary<string, Func<BundleFileName, BundleFileName>>
			{
				[BundleFileName.Ids.AmendHasAParentBundle] = _ => new NumberedAmendFile(".amend-1.yaml", 0, ".yaml", 1)
			})
			.AsDataSource();

	public static IEnumerable<Func<AxisCase>> FileSetAxes() =>
		AutoTest
			.For(ChangelogFileSet.Constraints, FileSets)
			.Seed(RunSeed.Value)
			.Options(o => o.Use(FileSets))
			.CounterExamples(new Dictionary<string, Func<ChangelogFileSet, ChangelogFileSet>>
			{
				[ChangelogFileSet.Ids.OneEntryFilePerPullRequest] =
					_ => new ChangelogFileSet(["docs/changelog/7-a.yaml", "docs/changelog/7-b.yml"])
			})
			.AsDataSource();

	/// <summary>
	/// Law: a pull request has at most one entry file in a directory; notes do not count.
	/// Consequence if broken: two files upload to the same key and one entry is silently dropped.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(FileSetAxes))]
	public Task FileSet_EveryDeclaredAxisHolds(AxisCase axis) => axis.RunAsync();

	[Test]
	public void FileSet_NotesAndOtherFilesNeverCountAsDuplicates() =>
		new ChangelogFileSet(["a/note-x.yml", "a/note-x.yaml", "a/readme.yaml", "a/readme.yml"]).Duplicates().Should().BeEmpty();

	[Test]
	public void FileSet_ReportsTheFilesOfEveryNumberThatRepeats() =>
		new ChangelogFileSet(["a/9-b.yml", "a/9-a.yaml", "a/3.yaml", "a/3.yml", "a/5.yaml", "a/9-a.yaml"])
			.Duplicates()
			.Select(d => $"{d.PrNumber}: {string.Join(" ", d.Paths)}")
			.Should()
			.Equal("3: a/3.yaml a/3.yml", "9: a/9-a.yaml a/9-b.yml");

	/// <summary>
	/// Law: an entry name starts with its pull request number, and a note starts with <c>note-</c>.
	/// Consequence if broken: an upload treats a note as an entry, or the other way round, and stores it under the wrong key.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(ChangelogAxes))]
	public Task Changelog_EveryDeclaredAxisHolds(AxisCase axis) => axis.RunAsync();

	/// <summary>
	/// Law: an amend is named after its parent bundle.
	/// Consequence if broken: an amend is merged into the wrong bundle, or a bundle is merged as an amend.
	/// </summary>
	[Test]
	[MethodDataSource(nameof(BundleAxes))]
	public Task Bundle_EveryDeclaredAxisHolds(AxisCase axis) => axis.RunAsync();

	[Test]
	public void AGeneratedName_IsReadBackAsTheKindItWasMadeAs()
	{
		ChangelogNames.Sample(f => ChangelogFileName.Parse(f.Name).GetType() == f.GetType());
		BundleNames.Sample(f => BundleFileName.Parse(f.Path).GetType() == f.GetType());
	}

	[Test]
	public void TheCanonicalName_IsReadBackAsAnEntryForThatPullRequest() =>
		Gen.Int[1, int.MaxValue].Sample(n => ChangelogFileName.Parse(ChangelogFileName.Canonical(n)) is EntryFile e && e.PrNumber == n);

	[Test]
	public void TheCanonicalName_IsTheYamlNameThePoolUses() => ChangelogFileName.Canonical(42).Should().Be("42.yaml");

	[Test]
	public void ANumberedAmendName_IsReadBackWithItsNumberAndParent() =>
		Slugs.Select(Gen.Int[1, 9999], Extensions).Sample((stem, n, ext) =>
		{
			var parsed = BundleFileName.Parse(BundleFileName.NumberedAmendName(stem, n, ext));
			return parsed is NumberedAmendFile a && a.Number == n && parsed.ParentPath == stem + ext;
		});

	[Test]
	[Arguments("42.yaml", "EntryFile", 42)]
	[Arguments("42.yml", "EntryFile", 42)]
	[Arguments("42-fix-it.yml", "EntryFile", 42)]
	[Arguments("note-known-issue.yml", "NoteFile", 0)]
	[Arguments("NOTE-x.yaml", "NoteFile", 0)]
	[Arguments("42fix.yaml", "OtherFile", 0)]
	[Arguments("0.yaml", "OtherFile", 0)]
	[Arguments("changelog.yml", "OtherFile", 0)]
	public void AName_IsClassified(string name, string kind, int number)
	{
		var parsed = ChangelogFileName.Parse(name);
		parsed.GetType().Name.Should().Be(kind);
		(parsed is EntryFile e ? e.PrNumber : 0).Should().Be(number);
	}

	/// <summary>
	/// The validator reads the first number of a name; matching an entry to a pull request reads every leading number.
	/// This pins today's difference so a change to either reading shows up here.
	/// </summary>
	[Test]
	public void LeadingNumbers_ReadsEverySegmentWhileTheEntryNumberReadsOne()
	{
		var name = ChangelogFileName.Parse("14-15-fix.yaml");
		name.LeadingNumbers.Should().Equal(14, 15);
		name.Should().BeOfType<EntryFile>().Which.PrNumber.Should().Be(14);
	}

	[Test]
	[Arguments("9.3.0.amend-1.yaml", "9.3.0.yaml")]
	[Arguments("docs/releases/9.3.0.amend-12.yml", "docs/releases/9.3.0.yml")]
	[Arguments("9.3.0.amend-notes.yaml", "9.3.0.yaml")]
	[Arguments("9.3.0.amend-draft.yaml", null)]
	[Arguments("9.3.0.yaml", null)]
	public void AnAmendName_HasItsParentBundle(string path, string? parent) => BundleFileName.Parse(path).ParentPath.Should().Be(parent);
}
