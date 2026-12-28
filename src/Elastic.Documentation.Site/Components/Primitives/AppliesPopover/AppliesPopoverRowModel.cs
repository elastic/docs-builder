// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Primitives.AppliesPopover;

/// <summary>The page-level row under a title: badges grouped by dimension, in the larger block form.</summary>
public sealed record AppliesPopoverRowModel
{
	/// <summary>Badges that sit together, such as the stack, serverless or the deployments. Each group is named for assistive technology.</summary>
	public required IReadOnlyList<AppliesPopoverGroup> Groups { get; init; }
}

public sealed record AppliesPopoverGroup(string Name, IReadOnlyList<AppliesPopoverModel> Badges);

/// <summary>A sentence with inline badges in it: text segments, and a badge after each.</summary>
public sealed record AppliesPopoverProseModel
{
	public required IReadOnlyList<AppliesPopoverSegment> Segments { get; init; }
}

public sealed record AppliesPopoverSegment(string Text, AppliesPopoverModel? Badge = null);
