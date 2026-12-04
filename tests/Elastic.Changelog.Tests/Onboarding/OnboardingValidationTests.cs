// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using System.Net;
using AwesomeAssertions;
using Elastic.Changelog.GitHub;
using Elastic.Changelog.Onboarding;
using Elastic.Changelog.Tests.Changelogs;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using FakeItEasy;

namespace Elastic.Changelog.Tests.Onboarding;

/// <summary>
/// Tests for <c>changelog validate-onboarding</c>: every product registered as
/// <c>features.release-notes: dra</c> must carry the DRA scaffolding in its repository.
/// </summary>
public class OnboardingValidationTests() : ChangelogTestBase()
{
	private static IConfigurationContext ContextWith(params Product[] products)
	{
		var map = products.ToDictionary(p => p.Id, p => p).ToFrozenDictionary();
		var configuration = new ProductCatalog { Products = map };
		var context = A.Fake<IConfigurationContext>();
		var catalog = new GlobalCatalog(
			new VersioningSystemCatalog { VersioningSystems = new Dictionary<VersioningSystemId, VersioningSystem>() },
			configuration,
			new LegacyUrlMappingCatalog { Mappings = [] }
		);
		_ = A.CallTo(() => context.Catalog).Returns(catalog);
		return context;
	}

	private static Product PrestageProduct(string id, string? repository = null) =>
		new()
		{
			Id = id,
			DisplayName = id,
			Repository = repository ?? id,
			Features = new ProductFeatures { PublicReference = true, ReleaseNotes = ReleaseNotesPath.DailyReleasableArtifacts }
		};

	private ChangelogOnboardingValidationService Service(IConfigurationContext context, StubHandler handler) =>
		new(LoggerFactory, context, new GitHubApiTransport(handler, "test-token"));

	/// <summary>Responds 200 for the given repo paths, 404 for everything else.</summary>
	private static StubHandler RepoWith(string repo, params string[] existingPaths) =>
		new(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			var prefix = $"/repos/elastic/{repo}/contents/";
			if (path.StartsWith(prefix, StringComparison.Ordinal) && existingPaths.Contains(path[prefix.Length..], StringComparer.Ordinal))
				return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{}") };
			return new HttpResponseMessage(HttpStatusCode.NotFound);
		});

	private static readonly string[] AllScaffolding = [".github/workflows/release-notes.yml", "docs/changelog.yml"];

	[Test]
	public async Task PrestageProductWithAllFiles_Passes()
	{
		var handler = RepoWith("widget", AllScaffolding);
		var service = Service(ContextWith(PrestageProduct("widget")), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments(),
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		handler.RequestedPaths.Should().Contain("/repos/elastic/widget/contents/.github/workflows/release-notes.yml");
	}

	[Test]
	public async Task PrestageProduct_DoesNotRequireOrProbeTheLegacyChangelogWorkflows()
	{
		// The shape of the DRA repositories onboarded today (for example kibana): only the shared release-notes.yml caller.
		var handler = RepoWith("widget", ".github/workflows/release-notes.yml", "docs/changelog.yml");
		var service = Service(ContextWith(PrestageProduct("widget")), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments(),
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		handler.RequestedPaths.Should().NotContain(p => p.Contains("/workflows/changelog-", StringComparison.Ordinal));
		handler.RequestedPaths.Should().NotContain(p => p.EndsWith("release-notes-changelog-file.yml", StringComparison.Ordinal));
	}

	[Test]
	public async Task PrestageProductMissingWorkflow_FailsListingTheFile()
	{
		var handler = RepoWith("widget", "docs/changelog.yml");
		var service = Service(ContextWith(PrestageProduct("widget")), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments(),
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.Should()
			.Contain(d => d.Severity == Severity.Error && d.Message.Contains("widget") && d.Message.Contains("release-notes.yml"));
	}

	[Test]
	public async Task RootChangelogConfig_IsAcceptedAsFallback()
	{
		var handler = RepoWith("widget", ".github/workflows/release-notes.yml", "changelog.yml");
		var service = Service(ContextWith(PrestageProduct("widget")), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments(),
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
	}

	[Test]
	public async Task RepositoryOverride_IsProbedInsteadOfProductId()
	{
		var handler = RepoWith("widget-src", AllScaffolding);
		var service = Service(ContextWith(PrestageProduct("widget", repository: "widget-src")), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments(),
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue();
		handler.RequestedPaths.Should().OnlyContain(p => p.StartsWith("/repos/elastic/widget-src/", StringComparison.Ordinal));
	}

	[Test]
	public async Task NoManagedProducts_PassesWithoutAnyRequest()
	{
		var unmanaged = PrestageProduct("widget") with
		{
			Features = new ProductFeatures { PublicReference = true, ReleaseNotes = ReleaseNotesPath.None }
		};
		var handler = RepoWith("widget");
		var service = Service(ContextWith(unmanaged), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments(),
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue();
		handler.RequestedPaths.Should().BeEmpty();
	}

	[Test]
	public async Task OnReleaseProductWithWorkflow_Passes()
	{
		var product = PrestageProduct("widget") with { Features = ProductFeatures.All };
		var handler = RepoWith("widget", ".github/workflows/release-notes.yml", "docs/changelog.yml");
		var service = Service(ContextWith(product), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments(),
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		handler.RequestedPaths.Should().Contain("/repos/elastic/widget/contents/.github/workflows/release-notes.yml");
	}

	[Test]
	public async Task OnReleaseProductMissingWorkflow_FailsListingTheFile()
	{
		var product = PrestageProduct("widget") with { Features = ProductFeatures.All };
		var handler = RepoWith("widget", "docs/changelog.yml");
		var service = Service(ContextWith(product), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments(),
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.Should()
			.Contain(d => d.Severity == Severity.Error && d.Message.Contains("widget") && d.Message.Contains("release-notes.yml"));
	}

	[Test]
	public async Task ProductsFilter_ProbesOnlyTheRequestedProducts()
	{
		var added = PrestageProduct("added") with { Features = ProductFeatures.All };
		var untouched = PrestageProduct("untouched") with { Features = ProductFeatures.All };
		var handler = RepoWith("added", ".github/workflows/release-notes.yml", "docs/changelog.yml");
		var service = Service(ContextWith(added, untouched), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments { Products = ["added"] },
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue("'untouched' is missing its files, but this run only validates 'added'");
		handler.RequestedPaths.Should().NotContain(p => p.Contains("/repos/elastic/untouched/", StringComparison.Ordinal));
	}

	[Test]
	public async Task ProductsFilter_UnknownProduct_Fails()
	{
		var product = PrestageProduct("widget") with { Features = ProductFeatures.All };
		var handler = RepoWith("widget", ".github/workflows/release-notes.yml", "docs/changelog.yml");
		var service = Service(ContextWith(product), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments { Products = ["nonexistent"] },
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeFalse();
		Collector.Diagnostics.Should().Contain(d => d.Severity == Severity.Error && d.Message.Contains("nonexistent"));
		handler.RequestedPaths.Should().BeEmpty();
	}

	[Test]
	public async Task ProductsFilter_ProductWithoutReleaseNotes_PassesWithoutAnyRequest()
	{
		var unmanaged = PrestageProduct("widget") with
		{
			Features = new ProductFeatures { PublicReference = true, ReleaseNotes = ReleaseNotesPath.None }
		};
		var handler = RepoWith("widget");
		var service = Service(ContextWith(unmanaged), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments { Products = ["widget"] },
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue();
		handler.RequestedPaths.Should().BeEmpty();
	}

	[Test]
	public async Task UnreadableRepository_FailsWithCredentialsHint()
	{
		var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));
		var service = Service(ContextWith(PrestageProduct("widget")), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments(),
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeFalse();
		Collector.Diagnostics.Should().Contain(d => d.Severity == Severity.Error && d.Message.Contains("GITHUB_TOKEN"));
	}

	[Test]
	public async Task FullRun_SkipsAProductWhoseRepositoryHasNoChangelogConfig()
	{
		// Most registered products have never onboarded. A full run does not report them.
		var handler = RepoWith("widget");
		var service = Service(ContextWith(PrestageProduct("widget")), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments(),
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		handler.RequestedPaths.Should().NotContain(p => p.Contains("/workflows/", StringComparison.Ordinal));
	}

	[Test]
	public async Task FullRun_ValidatesOnlyTheProductsThatHaveAChangelogConfig()
	{
		var handler = new StubHandler(req =>
		{
			var path = req.RequestUri!.AbsolutePath;
			var found =
				path is "/repos/elastic/onboarded/contents/docs/changelog.yml" or "/repos/elastic/onboarded/contents/.github/workflows/release-notes.yml";
			return new HttpResponseMessage(found ? HttpStatusCode.OK : HttpStatusCode.NotFound) { Content = new StringContent("{}") };
		});
		var service = Service(ContextWith(PrestageProduct("onboarded"), PrestageProduct("never")), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments(),
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeTrue();
		Collector.Errors.Should().Be(0);
		handler.RequestedPaths.Should().Contain("/repos/elastic/onboarded/contents/.github/workflows/release-notes.yml");
		handler.RequestedPaths.Should().NotContain(p => p.Contains("/repos/elastic/never/contents/.github/", StringComparison.Ordinal));
	}

	[Test]
	public async Task FullRun_StillFailsAProductWithAConfigAndNoWorkflow()
	{
		var handler = RepoWith("widget", "docs/changelog.yml");
		var service = Service(ContextWith(PrestageProduct("widget")), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments(),
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeFalse();
		Collector.Diagnostics.Should().Contain(d => d.Severity == Severity.Error && d.Message.Contains("release-notes.yml"));
	}

	[Test]
	public async Task ProductsFilter_StillFailsAProductWhoseRepositoryHasNoChangelogConfig()
	{
		// A pull request that registers a product names it, so a missing config fails the pull request.
		var handler = RepoWith("widget");
		var service = Service(ContextWith(PrestageProduct("widget")), handler);

		var result = await service.ValidateOnboardingAsync(
			Collector,
			new ValidateOnboardingArguments { Products = ["widget"] },
			TestContext.Current!.Execution.CancellationToken
		);

		result.Should().BeFalse();
		Collector
			.Diagnostics
			.Should()
			.Contain(d => d.Severity == Severity.Error && d.Message.Contains("widget") && d.Message.Contains("changelog.yml"));
	}

	internal sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
	{
		public List<string> RequestedPaths { get; } = [];

		protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			RequestedPaths.Add(request.RequestUri!.AbsolutePath);
			return responder(request);
		}

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
			Task.FromResult(Send(request, cancellationToken));
	}
}
