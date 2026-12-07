// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.ApiExplorer.Infrastructure;
using Elastic.ApiExplorer.Landing;
using Elastic.ApiExplorer.Navigation;
using Elastic.ApiExplorer.Structural;
using Elastic.ApiExplorer.Supplemental;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Toc;
using Elastic.Documentation.DocumentationSets;
using Elastic.Documentation.Navigation;
using Elastic.Documentation.Site.Navigation;
using Microsoft.OpenApi;

namespace Elastic.ApiExplorer.Topics;

/// <summary>
/// Builds the guide pages of one API product, listed right after the Overview row and before the generated OpenAPI groups: the
/// docset's <c>children:</c> pages, in declared order, and the generated Authentication page when no child stands for it.
/// </summary>
public class ApiTopicsNavigationBuilder(BuildContext context)
{
	private const string AuthenticationTitle = "Authentication";

	/// <summary>Pages listed first, in this order, by their first heading. Add a title here to pin it.</summary>
	private static readonly string[] PinnedTitles = [AuthenticationTitle, "Rate limiting"];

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
	/// The guide pages, in sidebar order, and whether they list the generated Authentication page. A <c>children:</c> page whose
	/// first heading is Authentication is listed instead, and the generated page stays hidden so old links keep working.
	/// </summary>
	public (IReadOnlyList<INavigationItem> Items, bool ListsAuthentication) Create(
		string apiUrlSuffix,
		OpenApiDocument openApiDocument,
		IReadOnlyList<IFileInfo> children,
		LandingNavigationItem landing
	)
	{
		var childItems = CreateChildNavigationItems(apiUrlSuffix, children, landing);
		foreach (var item in childItems)
			item.PinnedTitle = PinnedTitleOf(item.FileInfo);

		var authenticationChild = childItems.FirstOrDefault(static item => item.PinnedTitle == AuthenticationTitle);
		authenticationChild?.ShowsAuthentication = true;

		var listsAuthentication = authenticationChild is null && StructuralViewModel.HasSchemes(openApiDocument);
		landing.AuthenticationUrl = authenticationChild?.Url
			?? (listsAuthentication ? ApiUrlBuilder.AuthenticationUrl(context.UrlPathPrefix, apiUrlSuffix) : null);

		List<INavigationItem> items = [.. childItems];
		if (listsAuthentication)
			items.Add(StructuralNavigationItem.ForGeneratedAuthentication(context.UrlPathPrefix, apiUrlSuffix, landing));
		return (PinnedFirst(items), listsAuthentication);
	}

	/// <summary>Authentication, then Rate limiting, lead the guide pages. The rest keep their declared order.</summary>
	private static List<INavigationItem> PinnedFirst(IReadOnlyList<INavigationItem> items) => [.. items.OrderBy(PinnedRank)];

	/// <summary>The position of a pinned title in <see cref="PinnedTitles"/>, or one past the end for any other page.</summary>
	private static int PinnedRank(string? title)
	{
		var rank = Array.FindIndex(PinnedTitles, pinned => string.Equals(pinned, title, StringComparison.OrdinalIgnoreCase));
		return rank < 0 ? PinnedTitles.Length : rank;
	}

	private static int PinnedRank(INavigationItem item) =>
		PinnedRank(item is SimpleMarkdownNavigationItem { PinnedTitle: { } title } ? title : item.NavigationTitle);

	/// <summary>The pinned title a child page stands for, from its first heading, whatever its navigation title is.</summary>
	private string? PinnedTitleOf(IFileInfo child)
	{
		var heading = MarkdownNavigationTitleReader.ReadHeadingAndBody(context.ReadFileSystem, child).Heading;
		return PinnedTitles.FirstOrDefault(pinned => string.Equals(pinned, heading, StringComparison.OrdinalIgnoreCase));
	}

	private List<SimpleMarkdownNavigationItem> CreateChildNavigationItems(
		string apiUrlSuffix,
		IReadOnlyList<IFileInfo> children,
		LandingNavigationItem landing
	)
	{
		var markdownSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		return [.. children.Select(child => CreateChildNavigationItem(apiUrlSuffix, child, landing, markdownSlugs))];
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
}
