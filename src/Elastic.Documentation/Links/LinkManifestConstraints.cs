// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Nullean.Entities;

namespace Elastic.Documentation.Links;

/// <summary>
/// Every rule a published <see cref="LinkManifest"/> (<c>links.json</c>) must satisfy, in the order they are reported.
/// Reading one has no schema validation of its own, so these say what a well-formed manifest is.
/// </summary>
[Constraints<LinkManifest>]
public static partial class LinkManifestConstraints
{
	public static readonly Constraint<LinkManifest> LinkManifestPagePathsAreMarkdown = Constraints<LinkManifest>.Each(
		Pages,
		p => p.EndsWith(".md", StringComparison.Ordinal),
		p => $"Page path '{p}' does not end in '.md'."
	).Describe("Every key of links is a Markdown page path (ends in '.md'); reading a links.json does not validate its schema.");

	public static readonly Constraint<LinkManifest> LinkManifestOriginNamed = Constraints<LinkManifest>
		.Always(m => m.Origin is { IsAvailable: true, RepositoryName.Length: > 0 }, "The origin of the links.json names no repository.")
		// TODO(link-manifest-origin-named): a build with no git origin writes a manifest that names no repository. Warning until that is settled; raise to Error after.
		.WithSeverity(Severity.Warning)
		.Describe("The origin names the repository that published the manifest; reading a links.json does not validate its schema.");

	public static readonly Constraint<LinkManifest> UrlPathPrefixNormalized = Constraints<LinkManifest>
		.Always(
			m => m.UrlPathPrefix,
			IsNormalizedPrefix,
			describe: prefix => $"url_path_prefix '{prefix}' is not normalized: it is either empty or '/x' with no trailing slash."
		)
		.WithSeverity(Severity.Warning)
		.Describe("url_path_prefix is normalized to '/x' or empty; the build coerces any other value silently.");

	public static readonly Constraint<LinkManifest> LinkManifestPageUrlsUnique = Constraints<LinkManifest>
		.Unique(Pages, PageUrl)
		.WithSeverity(Severity.Warning)
		.Describe("Two pages produce one URL (for example 'foo.md' and 'foo/index.md'); cross-links to either resolve to the same address.");

	public static readonly Constraint<LinkManifest> PagePathSingleMdExtension = Constraints<LinkManifest>
		.Each(
			Pages,
			p => !(p.EndsWith(".md", StringComparison.Ordinal) ? p[..^3] : p).Contains(".md", StringComparison.Ordinal),
			p =>
				$"Page path '{p}' contains '.md' besides its extension; cross-link resolution removes every '.md', so its URL would be '{PageUrl(p)}'."
		)
		.WithSeverity(Severity.Warning)
		.Describe("A page path contains '.md' only as its extension, because URL resolution removes every '.md'.");

	public static readonly Constraint<LinkManifest> CrossLinkSchemeAllowed = Constraints<LinkManifest>
		.Each<string>(
			m => m.CrossLinks ?? [],
			link => CrossLinkValidator.IsValidCrossLink(link, out var error) ? null : error ?? $"'{link}' is not a cross-link."
		)
		.WithSeverity(Severity.Warning)
		.Describe(
			"Every cross_links entry is an absolute URI with a repository scheme; http, https, ftp, file, tel, jdbc and mailto are never cross-links."
		);

	public static readonly Constraint<LinkManifest> RedirectSourceIsNotAPage = Constraints<LinkManifest>
		.Disjoint(
			m => Redirects(m).Where(r => !string.IsNullOrEmpty(r.Value.To)).Select(r => r.Key),
			Pages,
			StringComparer.OrdinalIgnoreCase,
			describe: source => $"Redirect '{source}' shadows an existing page of the same path; the redirect wins."
		)
		.WithSeverity(Severity.Warning)
		.Describe(
			"A redirect source is not also a page, because a redirect is checked before the page and wins even when the page still exists; a redirect without a 'to' remaps the anchors of a page that exists, so it is left out."
		);

	public static readonly Constraint<LinkManifest> RedirectCatchAllAfterExact = Constraints<LinkManifest>
		.Each(Redirects, ExactRulesAfterCatchAll)
		.WithSeverity(Severity.Warning)
		.Describe("In a redirect's 'many' list no exact-anchor rule follows a catch-all ('!') rule, because the first catch-all wins.");

	public static readonly Constraint<LinkManifest> RedirectEmptyAnchorsKeepsAnchor = Constraints<LinkManifest>
		.Each(
			Redirects,
			r => r.Value.Anchors is not { Count: 0 },
			r => $"Redirect '{r.Key}' has empty anchors ('{{}}'), which keeps the anchor; write '!' to drop it."
		)
		.WithSeverity(Severity.Warning)
		.Describe("A redirect's empty anchors map ('{}') keeps the anchor; it is not a catch-all, which is written '!'.");

	public static readonly Constraint<LinkManifest> RedirectSamePageNeedsAnchors = Constraints<LinkManifest>
		.Each(
			Redirects,
			r => !string.IsNullOrEmpty(r.Value.To) || r.Value.Many is { Length: > 0 } || r.Value.Anchors is { Count: > 0 },
			r => $"Redirect '{r.Key}' has no 'to' and no anchors, so it redirects the page onto itself."
		)
		.WithSeverity(Severity.Hint)
		.Describe("A redirect without a 'to' remaps anchors on the same page, so it declares anchors or 'many' rules.");

	public static readonly Constraint<LinkManifest> RedirectNoChains = Constraints<LinkManifest>
		.NoChains(LocalRedirects, r => r.Source, r => r.Target, StringComparer.OrdinalIgnoreCase)
		.WithSeverity(Severity.Warning)
		.Describe("A local redirect target does not itself redirect onwards; redirect chains are not followed.");

	public static readonly Constraint<LinkManifest> RedirectTargetAnchorsExist = Constraints<LinkManifest>.EachCheck(
		Redirects,
		RedirectAnchorsThatTargetsLack
	).Describe("An anchor a redirect maps to exists on the local page it targets; target anchors are not validated.");

	public static readonly Constraint<LinkManifest> RedirectTargetInNavigation = Constraints<LinkManifest>
		.Each(
			RedirectTargetsOutsideNavigation,
			r => $"Redirect '{r.Source}' targets '{r.Target}', which is not a page in the manifest (not in the navigation)."
		)
		.WithSeverity(Severity.Warning)
		.Describe(
			"A local redirect target is a published page of the manifest (a target that is itself a redirect is a chain, reported by N30); a target need not be in the navigation."
		);

	/// <summary>The URL a page path is published at: every '.md' removed, then a trailing '/index', exactly as cross-link resolution does.</summary>
	public static string PageUrl(string path)
	{
		var url = path.Replace(".md", "", StringComparison.Ordinal);
		if (url.EndsWith("/index", StringComparison.OrdinalIgnoreCase))
			url = url[..^6];
		return url == "index" ? string.Empty : url;
	}

	/// <summary>The page path a cross-link looks up in the target's manifest: its host and path, without the scheme or fragment.</summary>
	public static string LookupPath(Uri uri)
	{
		var path = (uri.Host + '/' + uri.AbsolutePath.TrimStart('/')).Trim('/');
		return path.Length == 0 && uri.Host.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ? uri.Host : path;
	}

	/// <summary>True for a redirect target in another repository (<c>scheme://path</c>); http and https are external, not cross-repository.</summary>
	public static bool IsCrossRepositoryTarget(string target, out Uri uri) =>
		Uri.TryCreate(target, UriKind.Absolute, out uri!) && uri.Scheme is not ("http" or "https");

	/// <summary>Every redirect of the manifest (none when it has none).</summary>
	public static IEnumerable<KeyValuePair<string, LinkRedirect>> Redirects(LinkManifest manifest) =>
		(manifest.Redirects ?? []).Where(r => r.Value is not null);

	// a file can hold a null page, redirect or rule; the reader accepts it, so the rules skip it instead of failing the load
	private static IEnumerable<string> Pages(LinkManifest manifest) => (IEnumerable<string>?)manifest.Links?.Keys ?? [];

	private static IEnumerable<LinkSingleRedirect> Rules(LinkRedirect redirect) => (redirect.Many ?? []).Where(r => r is not null);

	/// <summary>Every <c>to</c> of every redirect, top-level and in 'many' rules, with the page it redirects from. Empty targets are left out.</summary>
	public static IEnumerable<(string Source, string Target)> RedirectTargets(LinkManifest manifest) =>
		Redirects(manifest).SelectMany(r => RuleTargets(r.Value).Select(t => (r.Key, t)));

	private static IEnumerable<string> RuleTargets(LinkRedirect redirect) =>
		new[] { redirect.To }.Concat(Rules(redirect).Select(s => s.To)).OfType<string>().Where(t => t.Length > 0);

	private static IEnumerable<(string Source, string Target)> LocalRedirects(LinkManifest manifest) =>
		RedirectTargets(manifest).Where(r => !r.Target.Contains("://", StringComparison.Ordinal));

	private static bool IsNormalizedPrefix(string? prefix) =>
		string.IsNullOrEmpty(prefix) || (prefix.StartsWith('/') && prefix.Length > 1 && !prefix.EndsWith('/') && prefix.Trim() == prefix);

	private static string? ExactRulesAfterCatchAll(KeyValuePair<string, LinkRedirect> entry)
	{
		var (source, redirect) = entry;
		var rules = Rules(redirect).Where(r => !string.IsNullOrEmpty(r.To) && r.Anchors is { Count: > 0 }).ToList();
		var catchAll = rules.FindIndex(r => r.Anchors!.ContainsKey("!"));
		if (catchAll < 0)
			return null;
		var shadowed = rules.Skip(catchAll + 1).Where(r => !r.Anchors!.ContainsKey("!")).SelectMany(r => r.Anchors!.Keys).ToList();
		return shadowed.Count > 0
			? $"Redirect '{source}' has exact anchor rule(s) ({string.Join(", ", shadowed)}) after a catch-all ('!') rule, which wins first, so they are never used."
			: null;
	}

	private static IEnumerable<Violation> RedirectAnchorsThatTargetsLack(LinkManifest manifest, KeyValuePair<string, LinkRedirect> entry)
	{
		var (source, redirect) = entry;
		// a redirect without a 'to' maps the anchors of its own page; a rule of 'many' without one is skipped by the resolver
		IEnumerable<(string? Target, LinkSingleRedirect Rule)> targets =
		[
			(string.IsNullOrEmpty(redirect.To) ? source : redirect.To, redirect),
			.. Rules(redirect).Select(r => (r.To, r))
		];
		foreach (var (to, rule) in targets)
		{
			if (string.IsNullOrEmpty(to) || to.Contains("://", StringComparison.Ordinal) || rule.Anchors is null)
				continue;
			if (manifest.Links?.TryGetValue(to, out var target) is not true || target is null)
				continue;
			foreach (var mapped in rule.Anchors.Values.Where(a => !string.IsNullOrEmpty(a) && a != "!").OfType<string>())
			{
				if (!(target.Anchors ?? []).Contains(mapped, StringComparer.OrdinalIgnoreCase))
					yield return Violation.Warning($"Redirect '{source}' maps an anchor to '#{mapped}', which '{to}' does not have.");
			}
		}
	}

	private static IEnumerable<(string Source, string Target)> RedirectTargetsOutsideNavigation(LinkManifest manifest)
	{
		var redirectSources = Redirects(manifest).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
		return LocalRedirects(manifest).Where(
			r => manifest.Links?.ContainsKey(r.Target) is not true && !redirectSources.Contains(r.Target)
		);
	}
}
