// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Nullean.Entities;

namespace Elastic.Documentation.ReleaseNotes;

/// <summary>
/// The changelog files of one directory that a change touches, with the files already there: the paths whose entries must be unique per pull request.
/// Notes and other files are not entries and do not count.
/// </summary>
public sealed record ChangelogFileSet(IReadOnlyList<string> Paths) : IHaveConstraints<ChangelogFileSet>
{
	public static ConstraintSet<ChangelogFileSet> Constraints => ChangelogFileSetConstraints.All;

	/// <summary>The entry files of the set grouped by pull request number, in path order, for every number that has more than one.</summary>
	public IReadOnlyList<(int PrNumber, IReadOnlyList<string> Paths)> Duplicates() =>
		[
			.. Paths
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.Select(path => (Path: path, Name: ChangelogFileName.Parse(System.IO.Path.GetFileName(path))))
				.Where(f => f.Name is EntryFile)
				.GroupBy(f => ((EntryFile)f.Name).PrNumber)
				.Where(g => g.Count() > 1)
				.OrderBy(g => g.Key)
				.Select(g => (g.Key, (IReadOnlyList<string>)[.. g.Select(f => f.Path).Order(StringComparer.Ordinal)]))
		];
}

/// <summary>Every rule a <see cref="ChangelogFileSet"/> satisfies.</summary>
[Constraints<ChangelogFileSet>]
public static partial class ChangelogFileSetConstraints
{
	public static readonly Constraint<ChangelogFileSet> OneEntryFilePerPullRequest = Constraints<ChangelogFileSet>.Check(
		set =>
			[
				.. set.Duplicates().Select(
					d => Violation.Error(
						$"PR #{d.PrNumber} has more than one changelog file: {string.Join(", ", d.Paths)}. " +
							"Each pull request has one entry, and only one of these files is kept in the release notes. " +
							"Merge them into one file or delete all but one."
					)
				)
			]
	).Describe("A pull request has at most one changelog entry file in a directory.");
}
