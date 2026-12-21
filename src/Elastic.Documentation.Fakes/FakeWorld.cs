// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Catalog;

namespace Elastic.Documentation.Fakes;

/// <summary>A link from a page of one repository to a heading of a page in another.</summary>
public sealed record FakeCrossLink(string FromRepository, string FromPage, string ToRepository, string ToPage, string Anchor);

/// <summary>
/// A generated documentation world. Every product owns a repository, the repositories are listed in the assembler configuration
/// and the navigation, and every cross link points at a page and heading that exists, so the link index resolves all of them.
/// </summary>
public sealed class FakeWorld
{
	public required int Seed { get; init; }
	public required WorldSize Size { get; init; }

	/// <summary>The products of the world, each in the repository named like its id.</summary>
	public required ProductCatalog Products { get; init; }

	/// <summary>The files, the assembler configuration, the navigation and the link index of every repository.</summary>
	public required FakeSiteContent Content { get; init; }

	public required IReadOnlyList<FakeCrossLink> CrossLinks { get; init; }

	/// <summary>The mistakes the world was asked to hold: empty unless <see cref="FakeWorldBuilder.Broken"/> was used.</summary>
	public required IReadOnlyList<FakeFault> Faults { get; init; }

	/// <summary>The number of Markdown pages over all repositories.</summary>
	public int PageCount => Content.Repositories.Sum(r => Content.FilesOf(r).Keys.Count(k => k.EndsWith(".md", StringComparison.Ordinal)));
}
