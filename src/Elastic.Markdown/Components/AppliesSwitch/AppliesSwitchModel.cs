// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Site.Components.Primitives.AppliesPopover;
using Microsoft.AspNetCore.Html;

namespace Elastic.Markdown.Components.AppliesSwitch;

/// <param name="Badge">The applies-to badge that titles the tab, or <c>null</c> when the definition has none and <paramref name="Fallback"/> is shown as text.</param>
public sealed record AppliesSwitchItemModel(IHtmlContent Body, AppliesPopoverModel? Badge = null, string? Fallback = null);

/// <summary>Content switched by what applies: radio tabs titled with applies-to badges. The directive's own view renders the same markup.</summary>
public sealed record AppliesSwitchModel
{
	public required int SetIndex { get; init; }
	public required IReadOnlyList<AppliesSwitchItemModel> Items { get; init; }
}
