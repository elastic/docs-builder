// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.Text.RegularExpressions;
using Nullean.Entities;

namespace Elastic.Documentation.ReleaseNotes;

/// <summary>
/// The name of a file in a bundle directory: a bundle (<c>9.3.0.yaml</c>), a numbered amend (<c>9.3.0.amend-1.yaml</c>)
/// or the sidecar the changelog scrubber owns (<c>9.3.0.amend-notes.yaml</c>).
/// </summary>
public closed partial record BundleFileName(string Path) : IHaveConstraints<BundleFileName>
{
	public static ConstraintSet<BundleFileName> Constraints => BundleFileNameConstraints.All;

	/// <summary>The path with the amend suffix removed and the amend's own extension kept; null for a bundle.</summary>
	public string? ParentPath => this is AmendedBundleFile a ? string.Concat(Path.AsSpan(0, a.SuffixIndex), a.Extension) : null;

	/// <summary>Reads a bare file name or a full path.</summary>
	public static BundleFileName Parse(string path)
	{
		var match = AmendSuffixRegex().Match(path);
		if (!match.Success)
			return new BundleFile(path);

		var kind = match.Groups[1].Value;
		var extension = match.Groups[2].Value;
		if (kind.Equals("notes", StringComparison.OrdinalIgnoreCase))
			return new AmendNotesFile(path, match.Index, extension);

		// A number too large for an int is still an amend; it just has no usable number.
		var number = int.TryParse(kind, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;
		return new NumberedAmendFile(path, match.Index, extension, number);
	}

	/// <summary>The name of numbered amend <paramref name="number"/> of a bundle called <paramref name="parentStem"/>, with the parent's extension.</summary>
	public static string NumberedAmendName(string parentStem, int number, string extension) =>
		string.Create(CultureInfo.InvariantCulture, $"{parentStem}.amend-{number}{extension}");

	/// <summary>The name of the scrubber-owned amend sidecar of a bundle called <paramref name="parentStem"/>.</summary>
	public static string AmendNotesName(string parentStem, string extension) => $"{parentStem}.amend-notes{extension}";

	// Matches both numbered amends (.amend-1.yaml) and the scrubber-owned notes sidecar (.amend-notes.yaml).
	[GeneratedRegex(@"\.amend-(\d+|notes)(\.ya?ml)$", RegexOptions.IgnoreCase, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex AmendSuffixRegex();
}

/// <summary>A bundle: any file that is not an amend.</summary>
public sealed record BundleFile(string Path) : BundleFileName(Path);

/// <summary>A sidecar that changes a bundle that has shipped.</summary>
public abstract record AmendedBundleFile(string Path, int SuffixIndex, string Extension) : BundleFileName(Path);

/// <summary>An amend made with <c>release amend</c>. <see cref="Number"/> is 0 when the suffix is not a number an int can hold.</summary>
public sealed record NumberedAmendFile(string Path, int SuffixIndex, string Extension, int Number) : AmendedBundleFile(
	Path,
	SuffixIndex,
	Extension
);

/// <summary>The sidecar the changelog scrubber writes for notes that arrived after a release shipped. Nobody edits it.</summary>
public sealed record AmendNotesFile(string Path, int SuffixIndex, string Extension) : AmendedBundleFile(Path, SuffixIndex, Extension);

/// <summary>Every rule a <see cref="BundleFileName"/> satisfies.</summary>
[Constraints<BundleFileName>]
public static partial class BundleFileNameConstraints
{
	public static readonly Constraint<BundleFileName> AmendHasAParentBundle = Constraints<BundleFileName>.Check(
		f => f is AmendedBundleFile a && a.SuffixIndex - (f.Path.Length - System.IO.Path.GetFileName(f.Path).Length) <= 0
			? [Violation.Error($"'{f.Path}' is an amend but names no parent bundle.")]
			: []
	).Describe(
		"An amend is named after its parent bundle: the parent's name, '.amend-' and a number or 'notes', then the parent's extension."
	);
}
