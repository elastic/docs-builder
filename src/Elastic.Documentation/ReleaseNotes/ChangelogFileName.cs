// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using Nullean.Entities;

namespace Elastic.Documentation.ReleaseNotes;

/// <summary>
/// The name of a file in a changelog directory: an entry (<c>{pr}.yaml</c>, <c>{pr}-{slug}.yml</c>), a note (<c>note-{slug}.yml</c>)
/// or something else. A name says which kind it is, so no caller checks a prefix or a leading digit itself.
/// </summary>
public closed record ChangelogFileName(string Name) : IHaveConstraints<ChangelogFileName>
{
	public const string NotePrefix = "note-";

	/// <summary>The extension an entry the tool writes carries.</summary>
	public const string CanonicalExtension = ".yaml";

	public static ConstraintSet<ChangelogFileName> Constraints => ChangelogFileNameConstraints.All;

	/// <summary>
	/// Every dash-separated numeric segment at the start of the name, before the extension (<c>14-15-x.yaml</c> is 14 and 15).
	/// Matching an entry to a pull request by file name has always read all of them; <see cref="EntryFile.PrNumber"/> reads only the first.
	/// </summary>
	public IReadOnlyList<int> LeadingNumbers
	{
		get
		{
			var stem = Name;
			var extensionIndex = stem.LastIndexOf('.');
			if (extensionIndex > 0)
				stem = stem[..extensionIndex];

			var numbers = new List<int>();
			foreach (var segment in stem.Split('-'))
			{
				if (segment.Length > 0 && segment.All(char.IsAsciiDigit) && int.TryParse(segment, out var number))
					numbers.Add(number);
				else
					break;
			}

			return numbers;
		}
	}

	/// <summary>Whether the name ends in <c>.yaml</c> or <c>.yml</c>.</summary>
	public bool HasYamlExtension => HasYamlExtensionOn(Name);

	/// <summary>The name an entry for <paramref name="pullRequest"/> is stored under, in the pool and on disk.</summary>
	public static string Canonical(int pullRequest) => string.Create(CultureInfo.InvariantCulture, $"{pullRequest}{CanonicalExtension}");

	/// <summary>The name an entry for <paramref name="pullRequest"/> is stored under; <paramref name="pullRequest"/> is the text of a number or a marker's <c>link</c>.</summary>
	public static string Canonical(string? pullRequest) => $"{pullRequest}{CanonicalExtension}";

	/// <summary>The two names an entry for <paramref name="pullRequest"/> can have, in the order they are looked up.</summary>
	public static IReadOnlyList<string> Spellings(string? pullRequest) => [$"{pullRequest}.yaml", $"{pullRequest}.yml"];

	/// <summary>Classifies a leaf file name (no directory part).</summary>
	public static ChangelogFileName Parse(string name)
	{
		if (name.StartsWith(NotePrefix, StringComparison.OrdinalIgnoreCase))
			return new NoteFile(name);

		return TryReadPrNumber(name, out var number) ? new EntryFile(name, number) : new OtherFile(name);
	}

	public static bool HasYamlExtensionOn(string path) =>
		path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase);

	/// <summary>
	/// Reads the leading pull request number: digits, then the end of the name or a dash. A path is accepted; its directory is ignored.
	/// </summary>
	public static bool TryReadPrNumber(string path, out int prNumber)
	{
		prNumber = 0;
		var stem = Path.GetFileNameWithoutExtension(path);
		if (string.IsNullOrEmpty(stem))
			return false;
		var i = 0;
		while (i < stem.Length && char.IsDigit(stem[i]))
			i++;
		if (i == 0 || (i < stem.Length && stem[i] != '-'))
			return false;
		return int.TryParse(stem[..i], out prNumber) && prNumber > 0;
	}
}

/// <summary>A changelog entry: its name starts with the number of the pull request it is for.</summary>
public sealed record EntryFile(string Name, int PrNumber) : ChangelogFileName(Name);

/// <summary>A note that is not tied to a pull request: <c>note-{slug}.yml</c>.</summary>
public sealed record NoteFile(string Name) : ChangelogFileName(Name);

/// <summary>A file in a changelog directory that is neither an entry nor a note.</summary>
public sealed record OtherFile(string Name) : ChangelogFileName(Name);

/// <summary>Every rule a <see cref="ChangelogFileName"/> satisfies, in the order they are reported.</summary>
[Constraints<ChangelogFileName>]
public static partial class ChangelogFileNameConstraints
{
	public static readonly Constraint<ChangelogFileName> EntryNameStartsWithItsNumber = Constraints<ChangelogFileName>.Check(
		f => f is EntryFile e && !(ChangelogFileName.TryReadPrNumber(e.Name, out var number) && number == e.PrNumber)
			? [Violation.Error($"'{f.Name}' is an entry file but does not start with pull request number {e.PrNumber}.")]
			: []
	).Describe("An entry file name starts with its positive pull request number, followed by the end of the name or a dash.");

	public static readonly Constraint<ChangelogFileName> NoteNameIsNotAnEntry = Constraints<ChangelogFileName>.Check(
		f => f is NoteFile && ChangelogFileName.TryReadPrNumber(f.Name, out _)
			? [Violation.Error($"'{f.Name}' is a note file but reads as an entry.")]
			: []
	).Describe("A note file name starts with 'note-', never with a pull request number.");
}
