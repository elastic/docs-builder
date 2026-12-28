// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.StyleGuide;

/// <summary>Which preview to render, and with the new design on or off. A bare id renders it with the design on, as the style guide always has.</summary>
public sealed record PreviewRequest(string Id, bool NavigationPreview = true)
{
	public static implicit operator PreviewRequest(string id) => new(id);
}
