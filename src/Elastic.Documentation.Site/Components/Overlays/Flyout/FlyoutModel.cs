// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Microsoft.AspNetCore.Html;

namespace Elastic.Documentation.Site.Components.Overlays.Flyout;

/// <summary>A panel that slides in from the edge and docks beside the page. It is a non-modal dialog, so the page stays usable; Escape closes it and focus returns to the button that opened it.</summary>
public sealed record FlyoutModel
{
	public required string Id { get; init; }
	public required string Title { get; init; }
	public required string OpenLabel { get; init; }
	public required IHtmlContent Body { get; init; }
}
