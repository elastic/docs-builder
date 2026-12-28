// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using System.IO.Abstractions;
using AwesomeAssertions;
using CsCheck;
using Elastic.Documentation;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Site.StyleGuide;
using Elastic.Documentation.Versions;
using Elastic.Markdown.StyleGuide;

namespace Elastic.Markdown.Tests;

/// <summary>The previews are pages of a documentation set built over whatever versions the catalog holds, so they render for any of them.</summary>
public class StyleGuidePreviewWorldTests
{
	private static readonly Gen<SemVersion> Versions = Gen.Select(
		Gen.OneOf(0, 1, 7, 8, 9, 99, 99999),
		Gen.OneOf(0, 1, 5, 17),
		Gen.OneOf(0, 3),
		(major, minor, patch) => new SemVersion(major, minor, patch)
	);

	private static readonly string[] PreviewIds = ["isolated-article", "isolated-nested"];

	private static readonly VersioningSystemId[] SystemIds =
	[
		VersioningSystemId.Stack,
		VersioningSystemId.Self,
		VersioningSystemId.Ess,
		VersioningSystemId.Eck,
		VersioningSystemId.Ece
	];

	private static BuildContext TemplateWith(SemVersion current)
	{
		var fileSystem = new FileSystem();
		var versions = new VersioningSystemCatalog
		{
			VersioningSystems = new[]
			{
				VersioningSystemId.Stack,
				VersioningSystemId.Self,
				VersioningSystemId.Ess,
				VersioningSystemId.Eck,
				VersioningSystemId.Ece
			}.ToDictionary(id => id, id => new VersioningSystem { Id = id, Current = current, Base = current })
		};
		var invocation = fileSystem.DirectoryInfo.New(Paths.WorkingDirectoryRoot.FullName);
		return new BuildContext(
			new DiagnosticsCollector([]),
			DocumentationFileSystem.Resolve(invocation),
			TestHelpers.CreateConfigurationContext(fileSystem, versions)
		);
	}

	[Test]
	public async Task Previews_RenderForAnyCurrentVersion_WithTheDesignSystemOnAndOff()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		await Gen.Select(Versions, Gen.Bool).SampleAsync(
			async (current, navigationPreview) =>
			{
				var template = TemplateWith(current);
				foreach (var id in PreviewIds)
				{
					var html = await StyleGuidePreviews.RenderAsync(new PreviewRequest(id, navigationPreview), template, ct);
					html.Should().NotBeNull().And.Contain("<!DOCTYPE html>");
				}
			},
			iter: 12,
			seed: Gen.Seed.Single()
		);
	}
}
