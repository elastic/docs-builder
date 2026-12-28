// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Site.Components;
using RazorSlices;

namespace Elastic.Documentation.Site.StyleGuide;

/// <summary>One component example alone on a page, with the head of the design it is shown in.</summary>
public sealed record StateFrameModel(string Title, string Html, bool NavigationPreview, Func<string, string> Static, string? Theme = null);

/// <summary>Renders the states that live in this project; the previews of the other builds are rendered by their own projects.</summary>
public static class UiStateFrame
{
	/// <summary>A component example as a complete page, or <c>null</c> when the id names no example or the example has no such flag.</summary>
	public static async Task<string?> RenderComponentAsync(
		string id,
		bool navigationPreview,
		Func<string, string> staticUrl,
		Cancel ctx = default
	)
	{
		var example = UiStateCatalog.FindExample(id);
		if (example is null || !UiStateCatalog.Find(id)!.SupportsFlag(navigationPreview))
			return null;

		var html = await example.RenderAsync(ctx);
		return await StateFrame.Create(new StateFrameModel(example.Title, html, navigationPreview, staticUrl, example.Theme)).RenderAsync(
			cancellationToken: ctx
		);
	}
}
