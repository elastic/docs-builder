// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Changelog.Bundling;

/// <summary>
/// The wording of the messages about amends, shared by <c>release amend</c> and the PR check so that an author sees the same
/// sentence in the terminal and in the PR comment. Each message says what is wrong and how to fix it, with the release version
/// and the file the author knows. Technical detail (URLs, HTTP status, exception text) goes to the verbose log, not here.
/// </summary>
public static class AmendMessages
{
	private const string TryAgain = "Try again in a few minutes. If it keeps happening, tell the docs team.";

	private static readonly string[] Ordinals =
	[
		"first",
		"second",
		"third",
		"fourth",
		"fifth",
		"sixth",
		"seventh",
		"eighth",
		"ninth",
		"tenth"
	];

	/// <summary>
	/// The release version an amend is about: the target of the parent bundle's first product, as <c>0.4.0</c>, or the stem of the
	/// parent file name when the bundle declares none.
	/// </summary>
	public static string VersionOf(IReadOnlyList<BundledProduct> products, string parentFileName) =>
		products.Select(p => p.Target).FirstOrDefault(target => !string.IsNullOrWhiteSpace(target))
			?? Path.GetFileNameWithoutExtension(parentFileName);

	/// <summary>"a", "a and b", "a, b and c".</summary>
	public static string List(IEnumerable<string> items)
	{
		var all = items.Distinct(StringComparer.Ordinal).ToList();
		return all.Count switch
		{
			0 => string.Empty,
			1 => all[0],
			_ => $"{string.Join(", ", all.Take(all.Count - 1))} and {all[^1]}"
		};
	}

	/// <summary>The entry the author means: by its title when it has one, otherwise by its position ("The second entry").</summary>
	public static string EntrySubject(int index, string? title) =>
		!string.IsNullOrWhiteSpace(title)
			? $"The entry `{Literal(title)}`"
			: index < Ordinals.Length ? $"The {Ordinals[index]} entry" : $"Entry {index + 1}";

	public static string NotReleased(string version, string parentFile) =>
		$"'{parentFile}' isn't a published release notes file, so {version} can't be amended. If {version} is released, use the published file name. If it isn't, add or edit its changelog files instead; they're included when it's released.";

	public static string ReleaseUnknown(string version, IReadOnlyCollection<RegistryUnavailable> unavailable) =>
		$"Couldn't check whether {version} is released because {List(unavailable.Select(u => u.Reason))}.{Closing(unavailable)}";

	public static string ExistingAmendsUnknown(string version, IReadOnlyCollection<RegistryUnavailable> unavailable) =>
		$"Couldn't check the existing amends of {version} ({string.Join("; ", unavailable.Select(u => $"{u.Product}: {u.Reason}"))}).{Closing(unavailable)}";

	/// <summary>The release of each product that has none yet, named by that product's own version, as the parent bundle declares it.</summary>
	public static string NotReleasedForProducts(
		IReadOnlyList<BundledProduct> products,
		string parentFileName,
		IEnumerable<string> unreleased
	)
	{
		var byVersion = unreleased
			.Distinct(StringComparer.Ordinal)
			.GroupBy(id => VersionOf([.. products.Where(p => string.Equals(p.ProductId, id, StringComparison.Ordinal))], parentFileName))
			.ToList();
		var where = string.Join("; ", byVersion.Select(g => $"{g.Key} for {List(g)}"));
		return $"Not released yet: {where}. The amend only takes effect there once it is.";
	}

	public static string NotPublishedYet(string file, bool canForce) =>
		canForce
			? $"'{file}' hasn't been published yet. Merge the pull request that adds it, or upload it with docs-builder changelog ci upload bundle. To use a local copy instead, pass --force-local, or pass --force to remove it by file name only."
			: $"'{file}' hasn't been published yet. Merge the pull request that adds it, or upload it with docs-builder changelog ci upload bundle. To use a local copy instead, pass --force-local.";

	public static string EntryFetchFailed(string file, bool canRetry) =>
		canRetry
			? $"Couldn't get '{file}' from the release notes service. {TryAgain}"
			: $"Couldn't get '{file}' from the release notes service, and trying again won't help. Check the file name and that you have access, or tell the docs team.";

	public static string UnreadableFile(string file) =>
		$"Couldn't read '{file}'. Check that the file exists and that you can open it, then run the command again.";

	public static string BadCdnSetting() =>
		$"{ChangelogCdn.BaseUrlEnvironmentVariable} isn't a valid URL. Unset it, or set it to a full https:// address.";

	public static string NotesSidecarInPr(string file) =>
		$"'{file}' is created automatically and can't be added by hand. Remove it from your PR. To add a note, use docs-builder release note.";

	public static string BadAmendName(string file) =>
		$"'{file}' isn't a valid amend name. Create amends with docs-builder release amend, which names them like 9.3.0.amend-1.yaml.";

	public static string AmendWithoutProducts() =>
		"This amend doesn't say which products it changes. Create it again with docs-builder release amend.";

	public static string AmendDoesNothing() => "This amend doesn't add or remove any entries or change the intro, so it does nothing.";

	public static string EntryForAnotherProduct(string subject, IEnumerable<string> entryProducts, IEnumerable<string> amendProducts)
	{
		var entry = List(entryProducts);
		return $"{subject} is for {entry}, but this amend changes {List(amendProducts)}. Change the entry's product, or move it to an amend of a {entry} release.";
	}

	public static string MissingEntryField(string subject, string field, string hint) => $"{subject} has no {field}. Add {hint} to it.";

	public static string MissingExclusionName(int index) =>
		$"{(index < Ordinals.Length ? $"The {Ordinals[index]}" : $"Number {index + 1} of the")} removal has no file name. Add a name: line under its file: block.";

	public static string UnreadableYaml(string file) =>
		$"'{file}' isn't valid YAML, so it can't be read. The exact error is in the verbose log.";

	public static string PublishedAmendEdited(string file, string nextName) =>
		$"'{file}' is already published and can't be changed. Undo your edits to it and put them in a new file named '{nextName}'.";

	public static string LocalAmendOutOfDate(string file) =>
		$"Your copy of '{file}' doesn't match the published one. Delete it or move it out of the folder, then run the command again. To get the published copy back, check it out from your main branch.";

	public static string PublishedAmendsDiffer(string file, string productA, string productB) =>
		$"'{file}' is published with different contents for {productA} and {productB}, so this release can't be amended safely. Ask the docs team to bring them in line.";

	public static string AlreadyInRelease(string file, string version, string? other) =>
		string.IsNullOrWhiteSpace(other) || string.Equals(other, file, StringComparison.OrdinalIgnoreCase)
			? $"'{file}' is already part of {version}, so there is nothing to add."
			: $"'{file}' is already part of {version} (as '{other}'), so there is nothing to add.";

	public static string NotesOnlyRemoval(string file, string version) =>
		$"'{file}' was added to {version} automatically and can't be removed with an amend. Ask the docs team to remove it.";

	public static string SeveralVersionsInRelease(string file, string version) =>
		$"'{file}' is in the {version} release notes in more than one version, and the file you gave is only one of them. Use --force to remove every version.";

	public static string ExclusionMatchesNothing(string file, string version) =>
		$"'{file}' isn't in the {version} release notes (or its content changed), so removing it does nothing. Check the file name.";

	public static string ExclusionMatchesNothingFor(string file, string version, string product) =>
		$"'{file}' isn't in the {version} release notes for {product} (or its content changed), so removing it does nothing there.";

	public static string AmendNumbersUsedUp(string version) =>
		$"{version} already has an amend with the highest possible number, so a new amend can't be numbered. Ask the docs team to look at its amends.";

	public static string Created(string file, int added, int removed) =>
		$"Created {file} (adds {added}, removes {removed}). Commit it in a pull request. With the release notes workflow it's published when the PR merges; otherwise upload it with docs-builder changelog ci upload bundle.";

	/// <summary>The closing advice: retry only when a retry can help, since the other reasons already say what to change.</summary>
	private static string Closing(IEnumerable<RegistryUnavailable> unavailable) =>
		unavailable.Any(u => u.CanRetry) ? $" {TryAgain}" : string.Empty;

	/// <summary>A title as one short literal value: one line, no backticks, so it can't alter the Markdown around it.</summary>
	private static string Literal(string title)
	{
		var oneLine = string.Join(' ', title.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Replace('`', '\'');
		return oneLine.Length <= 60 ? oneLine : $"{oneLine[..57]}...";
	}
}
