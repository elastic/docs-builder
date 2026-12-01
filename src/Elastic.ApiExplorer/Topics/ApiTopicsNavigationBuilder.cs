// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.ApiExplorer.Infrastructure;
using Elastic.ApiExplorer.Landing;
using Elastic.ApiExplorer.Model;
using Elastic.ApiExplorer.Navigation;
using Elastic.ApiExplorer.Structural;
using Elastic.ApiExplorer.Supplemental;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Site.Navigation;
using Microsoft.Extensions.Logging;
using Microsoft.OpenApi;

namespace Elastic.ApiExplorer.Topics;

/// <summary>
/// Builds the guide pages of one API product, listed right after the Overview row and before the generated OpenAPI groups: the
/// docset's <c>children:</c> pages first, in declared order, then the spec's <c>x-topics</c> that no child covers.
/// </summary>
public class ApiTopicsNavigationBuilder(ILogger logger, BuildContext context)
{
	/// <summary>Pages listed first, in this order, whether they come from a <c>children:</c> page or the spec. Add a title here to pin it.</summary>
	private static readonly string[] PinnedTitles = ["Authentication", "Rate limiting"];

	/// <summary>The docset's <c>children:</c> files for one version: unsuffixed files, and <c>.vN.md</c> files of that major.</summary>
	public static IReadOnlyList<IFileInfo> ChildFiles(ResolvedApiConfiguration? apiConfig, int? versionMajor) =>
		apiConfig is null
			? []
			: [
				.. apiConfig.Children.Where(
					file => !ApiSupplementalName.TryParseVersionSuffix(file.Name, out _, out var fileMajor) || fileMajor == versionMajor
				)
			];

	/// <summary>
	/// The topic pages, in sidebar order, and whether they list the generated Authentication page. When a <c>children:</c> page
	/// stands for the Authentication topic it is listed instead, and the generated page stays hidden so old links keep working.
	/// </summary>
	public (IReadOnlyList<INavigationItem> Items, bool ListsAuthentication) Create(
		string apiUrlSuffix,
		OpenApiDocument openApiDocument,
		IReadOnlyList<IFileInfo> children,
		LandingNavigationItem landing,
		bool isMirror = false
	)
	{
		var topics = OpenApiExtensionReader.ParseXTopics(openApiDocument);
		var hasSchemes = StructuralViewModel.HasSchemes(openApiDocument);
		var coveredTopics = CoveredTopics(apiUrlSuffix, topics, children, hasSchemes: hasSchemes);
		var remainingTopics = topics.Where(topic => !coveredTopics.ContainsKey(topic)).ToArray();
		var authenticationChild = children.FirstOrDefault(child => IsAuthenticationChild(child, coveredTopics));
		var childItems = CreateChildNavigationItems(
			apiUrlSuffix,
			children,
			ReplacedTopicNames(apiUrlSuffix, coveredTopics, hasSchemes: hasSchemes),
			landing
		);
		var topicItems = CreateTopicNavigationItems(apiUrlSuffix, remainingTopics, landing);
		// The mirror of the default major reads the same spec and children: pages, so only the first copy reports.
		if (!isMirror && topicItems.Count > 0)
			EmitDeprecatedTopicsHint(apiUrlSuffix, topicItems);
		var hasAuthenticationTopic = remainingTopics.Any(static topic => topic.IsAuthentication);
		var listsAuthentication = authenticationChild is null && (hasAuthenticationTopic || hasSchemes);
		if (authenticationChild is null && hasSchemes && !hasAuthenticationTopic)
			topicItems.Add(StructuralNavigationItem.ForGeneratedAuthentication(context.UrlPathPrefix, apiUrlSuffix, landing));

		foreach (var item in childItems)
			item.PinnedTitle = PinnedTitleOf(item.FileInfo, coveredTopics);
		MarkAuthenticationChild(childItems, authenticationChild);
		landing.AuthenticationUrl = AuthenticationPageUrl(apiUrlSuffix, childItems, listsAuthentication: listsAuthentication);
		IEnumerable<INavigationItem> topicsByTitle = topicItems.OrderBy(
			static item => item.NavigationTitle,
			StringComparer.OrdinalIgnoreCase
		);
		return (PinnedFirst([.. childItems, .. topicsByTitle]), listsAuthentication);
	}

	/// <summary>
	/// Lists the pages built from <c>x-topics</c>, one per URL. A hint, not a warning: strict builds would fail every docset
	/// that fetches a spec still using <c>x-topics</c>.
	/// </summary>
	private void EmitDeprecatedTopicsHint(string apiUrlSuffix, IReadOnlyList<INavigationItem> topicItems) =>
		context.EmitHint(
			context.ConfigurationPath,
			$"API '{apiUrlSuffix}' builds pages from the deprecated x-topics extension: {string.Join(", ", topicItems.Select(static item => $"'{item.NavigationTitle}'"))}. Write each one as a children: page under api/<key>/ whose first heading matches the topic title, and redirect its topic URL in elastic/docs-infra."
		);

	/// <summary>
	/// Authentication, then Rate limiting, lead the guide pages whether they come from a <c>children:</c> page or the spec. The rest
	/// keep their order: the <c>children:</c> pages as declared, then the spec's topics by title.
	/// </summary>
	private static List<INavigationItem> PinnedFirst(IReadOnlyList<INavigationItem> items) => [.. items.OrderBy(PinnedRank)];

	/// <summary>The position of a pinned title in <see cref="PinnedTitles"/>, or one past the end for any other page.</summary>
	private static int PinnedRank(string? title)
	{
		var rank = Array.FindIndex(PinnedTitles, pinned => string.Equals(pinned, title, StringComparison.OrdinalIgnoreCase));
		return rank < 0 ? PinnedTitles.Length : rank;
	}

	private static int PinnedRank(INavigationItem item) =>
		PinnedRank(item is SimpleMarkdownNavigationItem { PinnedTitle: { } title } ? title : item.NavigationTitle);

	/// <summary>The pinned title a child page stands for: its first heading, or the title of the spec topic it covers.</summary>
	private string? PinnedTitleOf(IFileInfo child, IReadOnlyDictionary<ApiTopicPage, IFileInfo> coveredTopics)
	{
		var heading = MarkdownNavigationTitleReader.ReadHeadingAndBody(context.ReadFileSystem, child).Heading;
		var covered = coveredTopics.Where(pair => pair.Value == child).Select(static pair => pair.Key.Title);
		return PinnedTitles.FirstOrDefault(
			pinned => string.Equals(pinned, heading, StringComparison.OrdinalIgnoreCase) || covered.Any(
				title => string.Equals(pinned, title, StringComparison.OrdinalIgnoreCase)
			)
		);
	}

	/// <summary>A child stands for the Authentication topic when it covers the spec's topic, or its first heading is Authentication.</summary>
	private bool IsAuthenticationChild(IFileInfo child, IReadOnlyDictionary<ApiTopicPage, IFileInfo> coveredTopics) =>
		coveredTopics.Any(pair => pair.Key.IsAuthentication && pair.Value == child)
			|| string.Equals(
				MarkdownNavigationTitleReader.ReadHeadingAndBody(context.ReadFileSystem, child).Heading,
				ApiUrlBuilder.AuthenticationSegment,
				StringComparison.OrdinalIgnoreCase
			);

	private static void MarkAuthenticationChild(List<SimpleMarkdownNavigationItem> items, IFileInfo? authenticationChild)
	{
		foreach (var item in items.Where(item => item.FileInfo == authenticationChild))
			item.ShowsAuthentication = true;
	}

	/// <summary>Where the <c>auth</c> badge on endpoints points: the child page that stands for Authentication, else the generated page.</summary>
	private string? AuthenticationPageUrl(string apiUrlSuffix, List<SimpleMarkdownNavigationItem> childItems, bool listsAuthentication) =>
		childItems.FirstOrDefault(static item => item.ShowsAuthentication)?.Url
			?? (listsAuthentication ? ApiUrlBuilder.AuthenticationUrl(context.UrlPathPrefix, apiUrlSuffix) : null);

	private List<INavigationItem> CreateTopicNavigationItems(
		string apiUrlSuffix,
		IReadOnlyList<ApiTopicPage> topics,
		LandingNavigationItem landing
	)
	{
		var items = new List<INavigationItem>(topics.Count);
		var urls = new HashSet<string>(StringComparer.Ordinal);
		foreach (var topic in topics)
		{
			var url = topic.IsAuthentication
				? ApiUrlBuilder.AuthenticationUrl(context.UrlPathPrefix, apiUrlSuffix)
				: ApiUrlBuilder.TopicUrl(context.UrlPathPrefix, apiUrlSuffix, topic.Title);
			if (!urls.Add(url))
			{
				logger.LogWarning(
					"API '{ApiKey}' skips x-topics entry '{Title}', because an earlier entry already builds the page {Url}. Give each topic a distinct title.",
					apiUrlSuffix,
					topic.Title,
					url
				);
				continue;
			}

			if (topic.IsAuthentication)
			{
				items.Add(StructuralNavigationItem.ForAuthenticationTopic(context.UrlPathPrefix, apiUrlSuffix, landing, topic));
				continue;
			}

			items.Add(new TopicNavigationItem(url, topic, landing, landing));
		}

		return items;
	}

	private List<SimpleMarkdownNavigationItem> CreateChildNavigationItems(
		string apiUrlSuffix,
		IReadOnlyList<IFileInfo> children,
		IReadOnlyDictionary<IFileInfo, IReadOnlyList<string>> replacedTopicNames,
		LandingNavigationItem landing
	)
	{
		var markdownSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var items = new List<SimpleMarkdownNavigationItem>(children.Count);
		foreach (var child in children)
		{
			var item = CreateChildNavigationItem(apiUrlSuffix, child, landing, markdownSlugs);
			item.ReplacedTopicUrls = replacedTopicNames.TryGetValue(child, out var names) ? names : [];
			items.Add(item);
		}

		return items;
	}

	private SimpleMarkdownNavigationItem CreateChildNavigationItem(
		string apiUrlSuffix,
		IFileInfo markdownFile,
		LandingNavigationItem landing,
		HashSet<string> markdownSlugs
	)
	{
		var slug = SimpleMarkdownNavigationItem.CreateSlugFromFile(markdownFile);
		if (!markdownSlugs.Add(slug))
		{
			throw new InvalidOperationException(
				$"Duplicate markdown slug '{slug}' found in API product '{apiUrlSuffix}'. " + $"File: {markdownFile.FullName}"
			);
		}

		SimpleMarkdownNavigationItem.ValidateSlugForCollisions(slug, apiUrlSuffix, markdownFile.FullName);

		var url = ApiUrlBuilder.ChildUrl(context.UrlPathPrefix, apiUrlSuffix, slug);
		var title = MarkdownNavigationTitleReader.GetNavigationTitle(context.ReadFileSystem, markdownFile);
		if (string.Equals(title, NavigationRenderModel.OverviewTitle, StringComparison.OrdinalIgnoreCase))
		{
			context.EmitWarning(
				markdownFile,
				$"The API sidebar already opens with an '{NavigationRenderModel.OverviewTitle}' row that leads to the API landing page, so this children: page shows as a second '{title}' row. Set navigation_title in its front matter to a label that names what it covers; the page URL stays the same."
			);
		}
		return new SimpleMarkdownNavigationItem(url, title, markdownFile, landing) { Parent = landing };
	}

	/// <summary>The URLs each child takes over from the topics it replaces, for the version switcher.</summary>
	private Dictionary<IFileInfo, IReadOnlyList<string>> ReplacedTopicNames(
		string apiUrlSuffix,
		IReadOnlyDictionary<ApiTopicPage, IFileInfo> coveredTopics,
		bool hasSchemes
	) =>
		coveredTopics.GroupBy(static pair => pair.Value).ToDictionary(
			group => group.Key,
			group => (IReadOnlyList<string>)[.. group.SelectMany(pair => ReplacedNames(apiUrlSuffix, pair.Key, hasSchemes: hasSchemes))]
		);

	/// <summary>
	/// The topic page, and for an Authentication topic the <c>/authentication</c> page another version builds from it. That page
	/// name stays with the generated Authentication page when this version's spec declares security schemes.
	/// </summary>
	private IEnumerable<string> ReplacedNames(string apiUrlSuffix, ApiTopicPage topic, bool hasSchemes)
	{
		yield return ApiUrlBuilder.TopicUrl(context.UrlPathPrefix, apiUrlSuffix, topic.Title);
		if (topic.IsAuthentication && !hasSchemes)
			yield return ApiUrlBuilder.AuthenticationUrl(context.UrlPathPrefix, apiUrlSuffix);
	}

	/// <summary>
	/// The spec topics that a <c>children:</c> page already covers, with the child that covers each. The topic is not built;
	/// elastic/docs-infra redirects its bump.sh URL to the child.
	/// </summary>
	private Dictionary<ApiTopicPage, IFileInfo> CoveredTopics(
		string apiUrlSuffix,
		IReadOnlyList<ApiTopicPage> topics,
		IReadOnlyList<IFileInfo> children,
		bool hasSchemes
	)
	{
		var covered = new Dictionary<ApiTopicPage, IFileInfo>();
		if (topics.Count == 0 || children.Count == 0)
			return covered;

		var childPages = children
			.Select(child => (File: child, Page: MarkdownNavigationTitleReader.ReadHeadingAndBody(context.ReadFileSystem, child)))
			.Where(child => child.Page.Heading is not null)
			.ToArray();
		foreach (var topic in topics)
		{
			var match = childPages.FirstOrDefault(child => topic.IsCoveredBy(child.Page.Heading, child.Page.Body)).File;
			if (match is null)
				continue;

			logger.LogInformation(
				"API '{ApiKey}' builds no page for x-topics entry '{Title}', because the children: page '{File}' covers it.",
				apiUrlSuffix,
				topic.Title,
				match.Name
			);
			covered[topic] = match;
			if (topic.IsAuthentication && !hasSchemes)
			{
				logger.LogWarning(
					"API '{ApiKey}' builds no /authentication page: the children: page '{File}' replaces the Authentication topic and the spec declares no security schemes. Redirect /authentication to the child page in elastic/docs-infra.",
					apiUrlSuffix,
					match.Name
				);
			}
		}

		return covered;
	}
}
