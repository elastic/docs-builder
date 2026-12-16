// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Nullean.Entities;

namespace Elastic.Documentation.Links;

/// <summary>Every rule the link registry (the link index of published <c>links.json</c> files) must satisfy, in the order they are reported.</summary>
[Constraints<LinkRegistry>]
public static partial class LinkRegistryConstraints
{
	public static readonly ConstraintSet<LinkRegistry> Rules = Constraints<LinkRegistry>
		.Define
		.Add(
			Constraints<LinkRegistry>
				.MonotonicPerKey(
					Entries,
					e => (e.Repository, e.Branch),
					e => e.Entry.UpdatedAt,
					MonotonicDirection.NonDecreasing,
					describe: (key, before, after) =>
						$"Entry {key.Repository}/{key.Branch} moved back from updated_at {before:O} to {after:O}; an entry is replaced only by a strictly newer one."
				)
				.WithSeverity(Severity.Warning)
				.Describe(
					"An entry's updated_at never moves back; adding an entry replaces the existing one only when it is strictly newer."
				),
			"registry-entry-updated-at-monotonic"
		)
		.Add(
			Constraints<LinkRegistry>.EachCheck(Entries, (_, e) => LegacyParts(e)).Describe(
				"An entry has an updated_at; legacy entries default to updated_at MinValue (the git ref part of this row is registry-entry-git-ref-known)."
			),
			"registry-entry-has-ref-and-timestamp"
		)
		// TODO(severity): promote to Error with WithSeverityUntil(Warning, <date>, Error) once the date is picked with the user
		.Add(
			Constraints<LinkRegistry>
				.Each(
					Entries,
					e => e.Entry.GitReference != LinkRegistryEntry.UnknownGitReference,
					e => $"Entry {e.Repository}/{e.Branch} is a legacy entry: its ref is '{LinkRegistryEntry.UnknownGitReference}'."
				)
				.WithSeverity(Severity.Warning)
				.Describe(
					"A registry entry's git ref is never 'unknown' (a legacy entry that has not republished); cloning 'unknown' fails later."
				),
			"registry-entry-git-ref-known"
		)
		.Add(
			Constraints<LinkRegistry>
				.Each(
					Repositories,
					r => r.Value.ContainsKey("main") || r.Value.ContainsKey("master"),
					r =>
						$"Repository '{r.Key}' has neither a 'main' nor a 'master' entry in the link registry (it has: {string.Join(", ", r.Value.Keys)})."
				)
				// the index publisher files whatever branch is published first, so a repository can legitimately be without one for a while
				.WithSeverity(Severity.Warning)
				.Describe(
					"A repository has a 'main' or a 'master' entry, because branch selection falls back from main to master and then fails."
				),
			"repository-has-main-or-master"
		)
		.Add(
			Constraints<LinkRegistry>
				.Each(
					Entries,
					e => PathMatchesKey(e.Repository, e.Branch, e.Entry.Path),
					e =>
						$"Entry {e.Repository}/{e.Branch} has path '{e.Entry.Path}', expected 'elastic/{e.Repository}/{e.Branch}/links.json' or, in a codex registry, '{{environment}}/elastic/{e.Repository}/links.json'."
				)
				.WithSeverity(Severity.Warning)
				.Describe(
					"An entry's path is 'elastic/{repository}/{branch}/links.json' (public registry) or '{environment}/elastic/{repository}/links.json' (codex registry, one entry per repository) for the repository and branch it is filed under."
				),
			"registry-entry-path-matches-key"
		)
		.Add(
			Constraints<LinkRegistry>.Each(
				r => (IEnumerable<string>?)r.Repositories?.Keys ?? [],
				IsOneDirectoryName,
				k => $"Repository name '{k}' is not one directory name: it is empty, rooted, or contains a separator or a '..' segment."
			).Describe(
				"A repository name is one nonempty directory name (no separator, not rooted, not '.' or '..'), because it is the checkout folder when cloning and only the folders directly under the checkout are discovered."
			),
			"registry-repository-name-single-segment"
		);

	// a file can hold a null repository or entry; the reader accepts it, so the rules skip it instead of failing the load
	private static IEnumerable<KeyValuePair<string, Dictionary<string, LinkRegistryEntry>>> Repositories(LinkRegistry registry) =>
		(registry.Repositories ?? []).Where(r => r.Value is not null);

	private static IEnumerable<(string Repository, string Branch, LinkRegistryEntry Entry)> Entries(LinkRegistry registry) =>
		Repositories(registry).SelectMany(r => r.Value.Where(b => b.Value is not null).Select(b => (r.Key, b.Key, b.Value)));

	private static IEnumerable<Violation> LegacyParts((string Repository, string Branch, LinkRegistryEntry Entry) e)
	{
		if (e.Entry.UpdatedAt == DateTime.MinValue)
			yield return Violation.Warning($"Entry {e.Repository}/{e.Branch} is a legacy entry: its updated_at is unset.");
	}

	// the public registry files a links.json per branch; the codex registry (read through GitLinkIndexReader with the same rules) has one per repository under its environment
	private static bool PathMatchesKey(string repository, string branch, string? path)
	{
		if (path == $"elastic/{repository}/{branch}/links.json")
			return true;
		var parts = path?.Split('/');
		return parts is [var environment, "elastic", var repo, "links.json"] && IsEnvironmentDirectory(environment) && repo == repository;
	}

	// the codex reader joins the path onto its clone folder, so the environment must be one plain directory name on every OS (no drive prefix, no separator)
	private static bool IsEnvironmentDirectory(string name) =>
		!string.IsNullOrWhiteSpace(name) && name is not ("." or "..") && name.IndexOfAny(['\\', ':']) < 0;

	private static bool IsOneDirectoryName(string name) =>
		!string.IsNullOrWhiteSpace(name) && name is not ("." or "..") && name.IndexOfAny(['/', '\\']) < 0 && !Path.IsPathRooted(name);
}
