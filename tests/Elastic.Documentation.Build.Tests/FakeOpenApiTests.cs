// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text.Json;
using AwesomeAssertions;
using CsCheck;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Fakes;
using Elastic.Documentation.Publishing;
using Elastic.Documentation.Testing;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The generated APIs: an assembler build renders them from memory and reaches nothing outside the process.</summary>
// the API steps read the assembler-api-explorer flag, whose FEATURE_* variable the feature flag tests set process-wide
[NotInParallel(nameof(FeatureFlagsTests))]
public class FakeOpenApiTests
{
	private static readonly string[] Products = ["alpha-000", "bravo-001", "charlie-002", "delta-003"];

	[Test]
	public async Task Build_OfAWorldWithApis_RendersAPagePerOperationWithNoDiagnosticsAndNoIo()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Api().Build();
		InMemoryAssemblerSiteResult? site = null;

		var report = await NoIoGuard.RunAsync(
			async () => site = await InMemoryAssemblerSite.BuildAsync(ct, world.Content, products: world.Products)
		);

		report.IsClean.Should().BeTrue(report.ToString());
		site!.Diagnostics.Select(d => $"{d.Severity} {d.File}: {d.Message}").Should().BeEmpty();
		var operations = site
			.Files
			.Where(
				f => f.StartsWith("docs/api/elasticsearch/operation/", StringComparison.Ordinal) && f.EndsWith(
					"index.html",
					StringComparison.Ordinal
				)
			)
			.ToArray();
		operations.Should().HaveCountGreaterThanOrEqualTo(world.Content.Apis[0].Operations);
		site.Files.Should().Contain("docs/api/elasticsearch/index.html");
	}

	[Test]
	public void Generate_OfAnApiWithManyTags_GivesCreateOperationsOneToFiveCodeSamples()
	{
		var api = FakeOpenApi.Generate(seed: 1, "elasticsearch", "elasticsearch", tags: 12);

		using var document = JsonDocument.Parse(api.Json);
		var counts = document
			.RootElement
			.GetProperty("paths")
			.EnumerateObject()
			.Where(p => p.Value.TryGetProperty("post", out _))
			.Select(p => p.Value.GetProperty("post").TryGetProperty("x-codeSamples", out var samples) ? samples.GetArrayLength() : 0)
			.Distinct()
			.Order()
			.ToArray();

		// 0 is the operations left to the generated sample, 2 to 5 the ones that carry their own.
		counts.Should().Equal(0, 2, 3, 4, 5);
	}

	[Test]
	public async Task Build_OfAWorldWithoutApis_HasNoApiPages()
	{
		var ct = TestContext.Current!.Execution.CancellationToken;
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Build();

		var site = await InMemoryAssemblerSite.BuildAsync(ct, world.Content, products: world.Products);

		site.Files.Should().NotContain(f => f.StartsWith("docs/api/", StringComparison.Ordinal));
	}

	[Test]
	public void Api_DeclaresTheApisInTheNarrativeDocsetTheFlagAndTheNavigationSections()
	{
		var world = FakeWorldBuilder.Create().Size(WorldSize.Medium).NavigationPreview().Api().Build();

		world.Content.Apis.Should().HaveCount(2);
		world
			.Content
			.FilesOf(NarrativeRepository.RepositoryName)["docset.yml"]
			.Should()
			.Contain("api:\n  elasticsearch:\n    - spec: elasticsearch.json\n      product: alpha-000");
		world.Content.AssemblerYaml.Should().Contain("assembler-api-explorer: true").And.Contain("navigation-preview: true");
		world.Content.NavigationYaml.Should().Contain("- section: APIs\n    floating: api");
		world.Content.NavigationPreviewYaml.Should().Contain("- section: APIs\n    external: /api/\n    floating: api");
	}

	[Test]
	public void Generate_IsTheSameForTheSameSeedAndBiggerForABiggerWorld()
	{
		FakeOpenApi.For(5, WorldSize.Small, Products)[0].Json.Should().Be(FakeOpenApi.For(5, WorldSize.Small, Products)[0].Json);
		FakeOpenApi.For(5, WorldSize.Small, Products)[0].Json.Should().NotBe(FakeOpenApi.For(6, WorldSize.Small, Products)[0].Json);
		FakeOpenApi
			.For(1, WorldSize.Large, Products)
			.Sum(a => a.Operations)
			.Should()
			.BeGreaterThan(FakeOpenApi.For(1, WorldSize.Small, Products).Sum(a => a.Operations) * 10);
	}

	private static IEnumerable<string> References(JsonElement element) => element.ValueKind switch
	{
		JsonValueKind.Object =>
			element.EnumerateObject().SelectMany(
				p => p.Name == "$ref" ? [p.Value.GetString()![(p.Value.GetString()!.LastIndexOf('/') + 1)..]] : References(p.Value)
			),
		JsonValueKind.Array => element.EnumerateArray().SelectMany(References),
		_ => []
	};

	[Test]
	public void Generate_ForAnySeedAndSize_IsADocumentTheReaderAccepts() =>
		Gen
			.Int[0, 5000]
			.Select(Gen.Int[1, 12])
			.Sample(
				(seed, tags) =>
				{
					var api = FakeOpenApi.Generate(seed, "elasticsearch", "alpha-000", tags);
					var result = Microsoft.OpenApi.OpenApiDocument.Parse(api.Json, "json");
					result.Diagnostic!.Errors.Should().BeEmpty();
					result.Document!.Paths.Should().HaveCount(tags * 2);
					using var json = JsonDocument.Parse(api.Json);
					var schemas = json
						.RootElement
						.GetProperty("components")
						.GetProperty("schemas")
						.EnumerateObject()
						.Select(p => p.Name)
						.ToHashSet();
					References(json.RootElement)
						.Should()
						.OnlyContain(r => schemas.Contains(r), "every $ref points at a schema the document defines");
				},
				iter: 30,
				print: _ => "seed and tags"
			);
}
