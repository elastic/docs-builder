// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using AwesomeAssertions;
using Elastic.Documentation;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.DocumentationSets;
using Elastic.Documentation.Links;
using Elastic.Documentation.Links.CrossLinks;
using Elastic.Documentation.Testing;
using Nullean.Snapshots;

namespace Elastic.Markdown.Tests.CrossLinks;

public class CrossLinkFetchFailureTests
{
	private const string FailureReason = "Git clone failed: fatal: could not read Username for 'https://github.com'";

	[Test]
	public void Resolve_WhenFetchFailed_SynthesizesTheLinkWithoutAFailure()
	{
		var crossLinks = BuildCrossLinksWithFetchFailure("synthetics-service", new RegistryUnavailable("Git clone failed: auth error"));

		var resolution = CrossLinkResolver.Resolve(
			crossLinks,
			new IsolatedBuildEnvironmentUriResolver(),
			new Uri("synthetics-service://index.md", UriKind.Absolute)
		);

		resolution.ResolvedUri().Should().NotBeNull();
	}

	[Test]
	public void Resolve_WhenFetchFailed_KeepsTheFragment()
	{
		var crossLinks = BuildCrossLinksWithFetchFailure("synthetics-service", new RegistryUnavailable(FailureReason));

		var resolution = CrossLinkResolver.Resolve(
			crossLinks,
			new IsolatedBuildEnvironmentUriResolver(),
			new Uri("synthetics-service://guide.md#setup", UriKind.Absolute)
		);

		resolution.ResolvedUri()!.Fragment.Should().Be("#setup");
	}

	[Test]
	public void Resolve_WhenARedirectTargetsARepositoryThatFailedToFetch_SynthesizesTheTarget()
	{
		var failed = BuildCrossLinksWithFetchFailure("synthetics-service", new RegistryUnavailable(FailureReason));
		var loaded = EmptyRepositoryLinks("elasticsearch") with
		{
			Redirects = new Dictionary<string, LinkRedirect> { ["old.md"] = new() { To = "synthetics-service://guide.md" } }
		};
		var crossLinks = failed with
		{
			DeclaredRepositories = ["elasticsearch", "synthetics-service"],
			LinkReferences = new Dictionary<string, LinkManifest>(failed.LinkReferences) { ["elasticsearch"] = loaded }.ToFrozenDictionary()
		};
		var resolver = new CrossLinkResolver(crossLinks);

		var resolution = resolver.Resolve(new Uri("elasticsearch://old.md", UriKind.Absolute));

		resolution.ResolvedUri().Should().NotBeNull();
		resolver.UnvalidatedRepositories.Should().BeEquivalentTo(["synthetics-service"]);
	}

	[Test]
	public void EmitFetchFailures_WhenAPageLinksToTheFailedRepository_EmitsAnError()
	{
		var collector = new TestDiagnosticsCollector();
		var resolver = new CrossLinkResolver(BuildCrossLinksWithFetchFailure("synthetics-service", new RegistryUnavailable(FailureReason)));
		_ = resolver.Resolve(new Uri("synthetics-service://index.md", UriKind.Absolute));

		CrossLinkFetchDiagnostics.EmitFetchFailures(collector, "/docs/docset.yml", resolver);

		collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			error /docs/docset.yml Could not fetch the Elastic Internal Docs link index from https://github.com/elastic/codex-link-index.

			Git clone failed: fatal: could not read Username for 'https://github.com'

			Cross-links to synthetics-service were not validated.
			"""
			);
	}

	[Test]
	public void EmitFetchFailures_WhenNoPageLinksToTheFailedRepository_EmitsAWarning()
	{
		var collector = new TestDiagnosticsCollector();
		var resolver = new CrossLinkResolver(BuildCrossLinksWithFetchFailure("synthetics-service", new RegistryUnavailable(FailureReason)));

		CrossLinkFetchDiagnostics.EmitFetchFailures(collector, "/docs/docset.yml", resolver);

		collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			warning /docs/docset.yml Could not fetch the Elastic Internal Docs link index from https://github.com/elastic/codex-link-index.

			Git clone failed: fatal: could not read Username for 'https://github.com'

			No page links to synthetics-service, so no cross-link went unvalidated.
			"""
			);
	}

	[Test]
	public void EmitFetchFailures_WhenTheRegistryLoadedButTheRepositoryIsMissing_DoesNotBlameTheLinkIndexFetch()
	{
		var collector = new TestDiagnosticsCollector();
		var resolver = new CrossLinkResolver(
			BuildCrossLinksWithFetchFailure(
				"synthetics-service",
				new RepositoryUnavailable("Repository synthetics-service not found in link index")
			)
		);
		_ = resolver.Resolve(new Uri("synthetics-service://index.md", UriKind.Absolute));

		CrossLinkFetchDiagnostics.EmitFetchFailures(collector, "/docs/docset.yml", resolver);

		collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			error /docs/docset.yml Could not fetch cross-link index data for: synthetics-service.

			Repository synthetics-service not found in link index

			Cross-links to synthetics-service were not validated.
			"""
			);
	}

	[Test]
	public void EmitFetchFailures_WhenAnInternalRepositoryWasFetchedFromThePublicIndex_DoesNotBlameTheLinkIndexFetch()
	{
		var collector = new TestDiagnosticsCollector();
		var resolver = new CrossLinkResolver(
			BuildCrossLinksWithFetchFailure("synthetics-service", new RegistryUnavailable(FailureReason), servedByCodexReader: false)
		);
		_ = resolver.Resolve(new Uri("synthetics-service://index.md", UriKind.Absolute));

		CrossLinkFetchDiagnostics.EmitFetchFailures(collector, "/docs/docset.yml", resolver);

		collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			error /docs/docset.yml Could not fetch cross-link index data for: synthetics-service.

			Git clone failed: fatal: could not read Username for 'https://github.com'

			Cross-links to synthetics-service were not validated.
			"""
			);
	}

	[Test]
	public void EmitFetchFailureWarning_WhenLinkUseIsUnknown_EmitsAWarning()
	{
		var collector = new TestDiagnosticsCollector();
		var crossLinks = BuildCrossLinksWithFetchFailure("synthetics-service", new RegistryUnavailable(FailureReason));

		CrossLinkFetchDiagnostics.EmitFetchFailureWarning(collector, "/docs/docset.yml", crossLinks);

		collector
			.Diagnostics
			.ToSnapshotText()
			.Should()
			.MatchInlineSnapshot(
				"""
			warning /docs/docset.yml Could not fetch the Elastic Internal Docs link index from https://github.com/elastic/codex-link-index.

			Git clone failed: fatal: could not read Username for 'https://github.com'

			Cross-links to synthetics-service are not validated.
			"""
			);
	}

	private static LinkManifest EmptyRepositoryLinks(string repository) =>
		new()
		{
			Links = [],
			Origin = new GitCheckoutInformation
			{
				Branch = "main",
				RepositoryName = repository,
				Remote = "origin",
				Ref = "refs/heads/main"
			},
			UrlPathPrefix = "",
			CrossLinks = []
		};

	private static FetchedCrossLinks BuildCrossLinksWithFetchFailure(
		string repository,
		CrossLinkFetchFailure failure,
		bool servedByCodexReader = true
	) =>
		new FetchedCrossLinks
		{
			DeclaredRepositories = [repository],
			LinkReferences = new Dictionary<string, LinkManifest> { [repository] = EmptyRepositoryLinks(repository) }.ToFrozenDictionary(),
			LinkIndexEntries = new Dictionary<string, LinkRegistryEntry>().ToFrozenDictionary(),
			RegistryUrlsByRepository = new Dictionary<string, string>
			{
				[repository] = "https://github.com/elastic/codex-link-index"
			}.ToFrozenDictionary(),
			RegistryByRepository = new Dictionary<string, DocSetRegistry> { [repository] = DocSetRegistry.Internal }.ToFrozenDictionary(),
			CodexRepositories = servedByCodexReader ? new HashSet<string> { repository }.ToFrozenSet() : null,
			FetchFailures = new Dictionary<string, CrossLinkFetchFailure> { [repository] = failure }.ToFrozenDictionary()
		};
}
