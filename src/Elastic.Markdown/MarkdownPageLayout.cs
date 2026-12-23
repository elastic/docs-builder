// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Runtime.Serialization;

namespace Elastic.Markdown;

public enum MarkdownPageLayout
{
	[EnumMember(Value = "landing-page")]
	LandingPage,
	[EnumMember(Value = "not-found")]
	NotFound,
	[EnumMember(Value = "archive")]
	Archive,
	[EnumMember(Value = "full-search")]
	FullSearch,
	[EnumMember(Value = "hub")]
	Hub,
	/// <summary>A section's index page, listing the entries of its navigation as tiles. Only the design system renders it; without it the page is a plain page.</summary>
	[EnumMember(Value = "directory")]
	Directory
}
