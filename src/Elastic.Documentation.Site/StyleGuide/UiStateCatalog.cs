// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.RegularExpressions;
using Elastic.Documentation.Site.Components;

namespace Elastic.Documentation.Site.StyleGuide;

public enum UiStateKind
{
	Page,
	Component,
	Layout,
	Preview
}

/// <summary>One thing the UI can show: a guide page, a component example, a layout sample or a whole-page preview.</summary>
/// <param name="Id">Stable and unique. It is the address of the state under <c>/style-guide/state</c> and the key tests enumerate.</param>
/// <param name="Group">The page of the guide or the build the state belongs to.</param>
/// <param name="SupportsFlagOff">Whether the state can also be rendered with <c>NAVIGATION_PREVIEW</c> off.</param>
public sealed record UiState(string Id, UiStateKind Kind, string Title, string Group, bool SupportsFlagOff)
{
	/// <summary>Every state can be shown with the design on; only some can be shown without it.</summary>
	public bool SupportsFlag(bool navigationPreview) => navigationPreview || SupportsFlagOff;

	/// <summary>The route that renders the state alone, with the design on or off.</summary>
	public string Url(bool navigationPreview = true) => $"{UiStateCatalog.Route}/{Id}{(navigationPreview ? string.Empty : "?flags=off")}";
}

/// <summary>
/// The one list of every page and state the UI exposes. The states page shows it and the tests walk it, so a state
/// added to the guide or the previews is listed and checked without being named anywhere else.
/// </summary>
public static partial class UiStateCatalog
{
	public const string Route = "/style-guide/state";

	public const string StatesPage = "states";

	// Previews whose markup is built from design-system parts that have no flag-off counterpart.
	private static readonly HashSet<string> FlagOnlyPreviews = ["assembler-article-island", "codex-docs-group"];

	/// <summary>Every state, in the order the guide shows them. Components are read when called, because the Markdown components register after start-up.</summary>
	public static IReadOnlyList<UiState> All()
	{
		var states = new List<UiState>();

		states.AddRange(
			StyleGuideCatalog.Pages.Select(p => new UiState($"page/{p.Slug}", UiStateKind.Page, p.Title, p.Group, SupportsFlagOff: false))
		);

		foreach (var (slug, sections) in StyleGuideCatalog.ComponentPages.OrderBy(p => p.Key, StringComparer.Ordinal))
		{
			states.AddRange(
				sections.SelectMany(
					s => s.Examples.Select(
						e => new UiState(
							ComponentId(slug, s, e),
							UiStateKind.Component,
							$"{s.Title}: {e.Title}",
							slug,
							SupportsFlagOff: false
						)
					)
				)
			);
		}

		states.AddRange(
			LayoutSamples.Names.Select(n => new UiState($"layout/{n}", UiStateKind.Layout, n, "layouts", SupportsFlagOff: false))
		);

		states.AddRange(
			StyleGuidePreviewCatalog.Entries.Select(
				e => new UiState(PreviewId(e.Id), UiStateKind.Preview, e.Title, e.Build, SupportsFlagOff: !FlagOnlyPreviews.Contains(e.Id))
			)
		);
		return states;
	}

	/// <summary>Whether a request's <c>flags</c> value asks for the design system. Only <c>off</c> turns it off.</summary>
	public static bool NavigationPreviewOn(string? flags) => !string.Equals(flags, "off", StringComparison.OrdinalIgnoreCase);

	public static string PreviewId(string id) => $"preview/{id}";

	public static string ComponentId(string page, ComponentSection section, ComponentExample example) =>
		$"component/{page}/{Slugify(section.ClassName)}/{Slugify(example.Title)}";

	/// <summary>The state with this id, or <c>null</c> when there is none.</summary>
	public static UiState? Find(string id) => All().FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));

	/// <summary>The component example behind a <c>component/...</c> id, or <c>null</c>.</summary>
	public static ComponentExample? FindExample(string id)
	{
		foreach (var (slug, sections) in StyleGuideCatalog.ComponentPages)
		{
			foreach (var section in sections)
			{
				var match = section.Examples.FirstOrDefault(
					e => string.Equals(ComponentId(slug, section, e), id, StringComparison.OrdinalIgnoreCase)
				);
				if (match is not null)
					return match;
			}
		}
		return null;
	}

	private static string Slugify(string text) => NonSlug().Replace(text.ToLowerInvariant(), "-").Trim('-');

	[GeneratedRegex("[^a-z0-9]+", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex NonSlug();
}
