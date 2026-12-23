// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text;
using AwesomeAssertions;
using CsCheck;
using Elastic.ApiExplorer.Infrastructure;
using Elastic.ApiExplorer.Model;
using Elastic.ApiExplorer.Operations;
using Elastic.Documentation.Site.FileProviders;
using Elastic.Documentation.Testing.Worlds;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.ApiExplorer.Tests.Generation;

/// <summary>Every page of a generated API, with the design system on and off, renders from the same spec text a real API reference is built from.</summary>
[ClassDataSource<ApiExplorerFixture>(Shared = SharedType.PerClass)]
public class GeneratedSpecRenderingTests(ApiExplorerFixture fixture)
{
	[Test]
	public async Task Operations_OfAnyGeneratedSpec_RenderWithTheDesignSystemOnAndOff()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		await Gen.Select(OpenApiGen.Documents, Gen.Bool).SampleAsync(
			async (json, designSystem) =>
			{
				var collector = new CapturingCollector();
				await using var spec = new MemoryStream(Encoding.UTF8.GetBytes(json));
				var document = await OpenApiReader.Instance.ReadAsync(spec, "generated.json", collector).DocumentOrNullAsync();
				document.Should().NotBeNull(json);
				collector
					.Captured
					.Where(d => d.Severity == Elastic.Documentation.Diagnostics.Severity.Error)
					.Select(d => d.Message)
					.Should()
					.BeEmpty(json);

				var context = fixture.Context with { };
				context.OverrideFeatures(f => f.With("navigation-preview", designSystem));
				var navigation = new OpenApiGenerator(
					NullLoggerFactory.Instance,
					context,
					PassthroughMarkdownRenderer.Instance
				).CreateNavigation("generated", document!);

				var operations = ApiExplorerFixture.Walk(navigation).OfType<OperationNavigationItem>().ToArray();
				operations.Should().HaveCountGreaterThan(0).And.HaveCount(document!.Paths.Values.Sum(p => p.Operations?.Count ?? 0), json);
				foreach (var operation in operations)
				{
					var renderContext = new ApiRenderContext(
						context,
						document,
						new StaticFileContentHashProvider(new EmbeddedOrPhysicalFileProvider(context))
					)
					{
						NavigationHtml = string.Empty,
						CurrentNavigation = operation,
						MarkdownRenderer = PassthroughMarkdownRenderer.Instance
					};
					await using var page = new MemoryStream();
					await operation.Model.RenderAsync(page, renderContext, null, ct);

					Encoding.UTF8.GetString(page.ToArray()).Should().Contain("</html>", operation.Model.Operation.OperationId);
				}
			},
			iter: 20,
			seed: Gen.Seed.Single()
		);
	}
}
