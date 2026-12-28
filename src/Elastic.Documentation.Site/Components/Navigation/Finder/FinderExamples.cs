// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Site.Components.Primitives.Method;

namespace Elastic.Documentation.Site.Components.Navigation.Finder;

public static class FinderExamples
{
	public static IReadOnlyList<FinderResult> SampleResults { get; } =
	[
		new("Elasticsearch API / Security", "<mark>Authenticate</mark> a user", HttpVerb.Get, "/_security/_authenticate", Selected: true),
		new("Elasticsearch API / Security", "<mark>Authenticate</mark> OpenID Connect", HttpVerb.Post, "/_security/oidc/authenticate"),
		new(
			"Elasticsearch API / Snapshot and restore",
			"<mark>Authenticate</mark> a snapshot repository",
			HttpVerb.Post,
			"/_snapshot/{repository}/_analyze"
		)
	];

	public static ComponentSection Finders { get; } = new(
		"Finder",
		"A search field that lists matches beside it and follows one to its page, used for the APIs and, as the docs search, across the whole site: no search UI of ours opens a modal. It asks the navigation search, so it needs the site's search service (docs-fake serves one over its own pages). The first example is the live control, inert here; the others are open specimens of a state.",
		"finder",
		[
			ComponentExample.Of("Live markup", _Finder.Create, new FinderModel { Id = "finder-live" }),
			ComponentExample.Of(
				"Results",
				_Finder.Create,
				new FinderModel { Id = "finder-results", State = FinderState.Results, Query = "authenticate", Results = SampleResults }
			),
			ComponentExample.Of(
				"No results",
				_Finder.Create,
				new FinderModel { Id = "finder-empty", State = FinderState.NoResults, Query = "zzz" }
			),
			ComponentExample.Of("Large", _Finder.Create, new FinderModel { Id = "finder-large", Large = true }),
			ComponentExample.Of(
				"Docs search",
				_Finder.Create,
				new FinderModel
				{
					Id = "finder-docs",
					Source = FinderSource.Site,
					Type = "all",
					Label = "Search the documentation",
					Placeholder = "Search the docs"
				}
			)
		]
	);
}
