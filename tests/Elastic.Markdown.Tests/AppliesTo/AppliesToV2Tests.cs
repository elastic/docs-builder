// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using AwesomeAssertions;
using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Site.ApplicabilityBadges;
using Elastic.Documentation.Versions;
using Elastic.Markdown.Exporters;
using Elastic.Markdown.Myst;
using Elastic.Markdown.Myst.AppliesTo;
using RazorSlices;
using SharpYaml;

namespace Elastic.Markdown.Tests.AppliesTo;

public class AppliesToV2Tests
{
	private static readonly IReadOnlyCollection<string> ProductKeys = TestHelpers
		.CreateConfigurationContext(new MockFileSystem())
		.ProductsConfiguration
		.PublicReferenceProducts
		.Keys
		.ToArray();

	private static readonly VersionsConfiguration Versions = new()
	{
		VersioningSystems = new Dictionary<VersioningSystemId, VersioningSystem>
		{
			[VersioningSystemId.Stack] = new()
			{
				Id = VersioningSystemId.Stack,
				Base = new SemVersion(9, 0, 0),
				Current = new SemVersion(9, 5, 0)
			},
			[VersioningSystemId.Ess] = VersioningSystem.None with { Id = VersioningSystemId.Ess },
			[VersioningSystemId.Ece] = VersioningSystem.None with { Id = VersioningSystemId.Ece }
		}
	};

	private static ApplicableTo Read(string yaml, bool v2 = true)
	{
		var options = DocsBuilderYamlStaticContext.Default.CreateOptions(
			o => o with { Converters = [new ApplicableToYamlConverter(ProductKeys, true, v2)] }
		);
		return YamlSerializer.Deserialize<ApplicableTo>(yaml, options)!;
	}

	[Test]
	public void ExpandedStackKeepsProjectAndDeploymentLifecyclesSeparate()
	{
		var input = Read(
			"""
			stack:
			  version: serverless, 9.5+
			  project: observability, security
			  deployment: preview ech, ga ece
			"""
		);
		input.Diagnostics.Should().BeNull();
		var scope = ResolvedApplicability.Resolve(input, isPage: true);
		scope.Numbered!.Single().Version!.ToString().Should().Be("9.5+");
		scope.Numbered!.Single().Lifecycle.Should().Be(ProductLifecycle.Unspecified);
		scope.Projects!.Elasticsearch.Should().BeNull();
		scope.Projects.Security!.Single().Lifecycle.Should().Be(ProductLifecycle.Unspecified);
		scope.Deployments!.Ess!.Single().Lifecycle.Should().Be(ProductLifecycle.TechnicalPreview);
		scope.Deployments.Ece!.Single().Lifecycle.Should().Be(ProductLifecycle.GenerallyAvailable);
		scope.Deployments.Self.Should().BeNull();
	}

	[Test]
	[Arguments("stack:", ProductLifecycle.Unspecified)]
	[Arguments("stack: <9.0+, serverless", ProductLifecycle.Unspecified)]
	[Arguments("stack: ga <9.0+, unavailable serverless", ProductLifecycle.Unavailable)]
	[Arguments("stack: preview 9.5+, preview serverless", ProductLifecycle.TechnicalPreview)]
	public void ScalarStackResolvesBothVersionBranches(string yaml, ProductLifecycle serverlessLifecycle)
	{
		var input = Read(yaml);
		input.Diagnostics.Should().BeNull();
		var scope = ResolvedApplicability.Resolve(input, isPage: true);
		scope.Numbered.Should().NotBeNull();
		scope.Projects!.AllProjects!.Single().Lifecycle.Should().Be(serverlessLifecycle);
	}

	[Test]
	public void DeploymentRestrictionDoesNotNarrowServerless()
	{
		var scope = ResolvedApplicability.Resolve(Read("stack: { deployment: 'ech, self' }"), isPage: true);
		scope.Projects!.AllProjects.Should().NotBeNull();
		scope.Deployments!.Ess.Should().NotBeNull();
		scope.Deployments.Self.Should().NotBeNull();
		scope.Deployments.Ece.Should().BeNull();
	}

	[Test]
	public void LegacyStackWithoutServerlessGetsOnlyAPageLevelExclusion()
	{
		var legacy = Read("stack: ga 9.4+");
		ResolvedApplicability.Resolve(legacy, isPage: false).Projects.Should().BeNull();
		var page = ResolvedApplicability.Resolve(legacy, isPage: true);
		page.Projects!.AllProjects!.Single().Lifecycle.Should().Be(ProductLifecycle.Unavailable);
		page.ExplicitServerless.Should().BeFalse();
	}

	[Test]
	public void BlankLegacyStackSelectsNumberedReleasesInBodyTags()
	{
		var source = Read("stack:");
		var local = ResolvedApplicability.Resolve(source, isPage: false);
		local.Numbered.Should().NotBeNull();
		local.Projects.Should().BeNull();
		ApplicabilitySummary.Create(source, Versions, isPage: false)!.Details.Select(line => line.Text).Should().Equal("Elastic Stack.");
	}

	[Test]
	public void LegacyDeploymentScopesKeepExclusionsAndOrchestratorVersions()
	{
		var stack = ResolvedApplicability.Resolve(Read("stack: ga\ndeployment: { self: unavailable }"), isPage: true);
		stack.Deployments!.Self!.Single().Lifecycle.Should().Be(ProductLifecycle.Unavailable);
		stack.Deployments.Ece.Should().BeNull();
		var orchestration = ResolvedApplicability.Resolve(Read("deployment: { ece: 'ga 4.2+' }"), isPage: true);
		orchestration.Orchestration["ece"].Single().Version!.ToString().Should().Be("4.2+");
		orchestration.Projects.Should().BeNull();
		var circuitBreaker = ResolvedApplicability.Resolve(
			Read("deployment: { ech: '', self: '' }"),
			isPage: true,
			"elasticsearch/configuration-reference/circuit-breaker-settings.md"
		);
		circuitBreaker.Numbered!.Single().Lifecycle.Should().Be(ProductLifecycle.Unspecified);
		circuitBreaker.Projects!.AllProjects.Should().NotBeNull();
		circuitBreaker.Deployments!.Ece.Should().BeNull();
	}

	[Test]
	[Arguments("stack: { version: '9.5+', project: observability }", "project")]
	[Arguments("stack: { version: serverless, deployment: ech }", "deployment")]
	[Arguments("stack: { deployment: 'ess, ech' }", "ech")]
	[Arguments("stack: { version: '9.5+, preview 9.6+' }", "overlap")]
	[Arguments("stack: { version: 'preview 9.7-9.5' }", "range")]
	[Arguments("stack: 'serverless, unavailable serverless'", "Serverless")]
	[Arguments("stack: { deployment: 'ga ece 4.2+' }", "deployment")]
	[Arguments("stack: { deploymnt: ech }", "deploymnt")]
	[Arguments("stack: 'preview oops, serverless'", "oops")]
	[Arguments("stack: 'serverless, foobar,'", "foobar")]
	[Arguments("stack: 'unavailable serverless'\norchestration: { ece: 'ga 4.2+' }", "orchestration")]
	[Arguments("orchestration: { ece: 'ga 4.2+' }\nserverless: ga", "orchestration")]
	public void MalformedNewMetadataReportsAnError(string yaml, string detail) =>
		Read(yaml).Diagnostics.Should().Contain(d => d.Item1 == Severity.Error && d.Item2.Contains(detail));

	[Test]
	public void DisabledFlagKeepsLegacyParseShape()
	{
		var legacy = Read("stack: ga 9.4+\nserverless: preview", v2: false);
		legacy.Resolved.Should().BeNull();
		legacy.Stack!.Single().Version!.ToString().Should().Be("9.4+");
		legacy.Serverless!.AllProjects!.Single().Lifecycle.Should().Be(ProductLifecycle.TechnicalPreview);
	}

	[Test]
	public void SummaryKeepsReleaseAndEnvironmentClaimsTogether()
	{
		var source = Read(
			"""
			stack:
			  version: serverless, 9.5+
			  project: observability, security
			  deployment: preview ech, ga ece
			"""
		);
		var summary = ApplicabilitySummary.Create(source, Versions, isPage: true)!;
		summary.Label.Should().Be("Serverless · Elastic 9.5+");
		summary
			.Details
			.Select(line => line.Text)
			.Should()
			.ContainInOrder(
				"Elastic Cloud Serverless for Observability and Security projects.",
				"Elastic 9.5 or later on Elastic Cloud Hosted (preview).",
				"Elastic 9.5 or later on Elastic Cloud Enterprise (generally available)."
			);
	}

	[Test]
	public void SummaryStatesServerlessExclusionInText()
	{
		var summary = ApplicabilitySummary.Create(Read("stack: <9.0+, unavailable serverless"), Versions, isPage: true)!;
		summary.ServerlessUnavailable.Should().BeTrue();
		summary.Details.Select(line => line.Text).Should().Contain("Unavailable in Elastic Cloud Serverless.");
	}

	[Test]
	public async Task PageSummaryRendersThePrototypeBoxAndScopeRows()
	{
		var source = Read(
			"""
			stack:
			  version: serverless, 9.5+
			  project: observability, security
			  deployment: preview ech, ga ece
			"""
		);
		var summary = ApplicabilitySummary.Create(source, Versions, isPage: true)!;
		var html = await ApplicabilitySummaryView.Create(summary).RenderAsync(
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);

		html.Should().Contain(">Elastic Stack:</span>").And.Contain("More details");
		html.Should().Contain(">Project types:</span>").And.Contain("Deployment types:").And.Contain(">or</span>");
		html
			.IndexOf("Deployment types:", StringComparison.Ordinal)
			.Should()
			.BeLessThan(html.IndexOf("Project types:", StringComparison.Ordinal));
		html.Split("metadata-row-scope").Should().HaveCount(3);
		html.Should().Contain("metadata-detail-badge\">Observability</span>").And.Contain("metadata-detail-badge\">Security</span>");
		html.Should().Contain("metadata-detail-badge\">ECH</span>").And.Contain("metadata-detail-badge\">ECE</span>");
		html.Should().Contain("<del>Elasticsearch</del>").And.Contain("<del>VectorDB</del>");
		html.Should().Contain("data-tooltip=").And.Contain(">Preview</span>").And.NotContain(">Generally available</span>");
		html.Split("metadata-value-separated").Should().HaveCount(3);
		summary.ToMarkdown().Should().Contain("Elastic 9.5 or later on Elastic Cloud Enterprise (generally available).");
	}

	[Test]
	public void CloudOrchestrationDoesNotInferHostedOrServerless()
	{
		var current = Read("orchestration: { ecloud: preview }");
		var legacy = Read("orchestration: { cloud: preview }");

		current.Resolved!.Orchestration.Keys.Should().Equal("ecloud");
		legacy.Resolved!.Orchestration.Keys.Should().Equal("ecloud");
		current.Resolved.Projects.Should().BeNull();
		current.Resolved.Deployments.Should().BeNull();
	}

	[Test]
	public async Task OrchestratorPanelShowsIndependentBadgesWithoutAnExpander()
	{
		var source = Read("orchestration: { ece: 'ga 4.2+', ech: ga, ecloud: preview, serverless: unavailable, self: '' }");
		var summary = ApplicabilitySummary.Create(source, Versions, isPage: true)!;
		var html = await ApplicabilitySummaryView.Create(summary).RenderAsync(
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);
		var panel = new HtmlParser().ParseDocument(html).QuerySelector(".applies-to-summary")!;

		panel.QuerySelector(".metadata-box-title")!.TextContent.Should().Be("Orchestrators:");
		panel.QuerySelectorAll("details, summary, .metadata-box-toggle").Should().BeEmpty();
		panel
			.QuerySelectorAll(".metadata-badge > span:first-child, .metadata-badge > del")
			.Select(badge => badge.TextContent)
			.Should()
			.Equal("Elastic Cloud Enterprise 4.2+", "Elastic Cloud Hosted", "Elastic Cloud", "Elastic Cloud Serverless", "Self-managed");
		panel.QuerySelector("del")!.ParentElement!.GetAttribute("data-tooltip").Should().Be("Not available on Elastic Cloud Serverless");
		summary
			.ToMarkdown()
			.Should()
			.Contain("Elastic Cloud administration (preview).")
			.And
			.Contain("Elastic Cloud Hosted administration (generally available).");
	}

	[Test]
	public void InlineOrchestrationKeepsCloudOfferingsSeparate()
	{
		var source = Read("orchestration: { ecloud: preview, ech: ga, serverless: unavailable }");
		var summary = ApplicabilitySummary.Create(source, Versions, isPage: false)!;
		var items = new ApplicableToViewModel
		{
			AppliesTo = source,
			CompactSummary = summary,
			Inline = true,
			VersionsConfig = Versions
		}.GetApplicabilityItems().ToArray();

		items.Select(item => item.Key).Should().Equal("Elastic Cloud", "Hosted", "Serverless administration (unavailable)");
		items.Select(item => item.RenderData.LifecycleName).Should().Equal("Preview", "", "");
		items.Should().OnlyContain(item => item.RenderData.PopoverData!.AvailabilityItems!.Length == 1);
	}

	[Test]
	[Arguments("stack: ga\nserverless: ga")]
	[Arguments("stack: <9.0+, serverless")]
	public async Task PageSummaryListsUnrestrictedDeploymentAndProjectTypes(string yaml)
	{
		var summary = ApplicabilitySummary.Create(Read(yaml), Versions, isPage: true)!;
		var html = await ApplicabilitySummaryView.Create(summary).RenderAsync(
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);
		var rows = new HtmlParser().ParseDocument(html).QuerySelectorAll(".metadata-row");

		rows.Select(row => row.QuerySelector("dt > span:last-child")!.TextContent).Should().Equal("Deployment types:", "Project types:");
		rows[0].QuerySelector(".metadata-row-scope")!.TextContent.Trim().Should().Be("9.0+");
		rows[0]
			.QuerySelectorAll(".metadata-detail-badge")
			.Select(badge => badge.TextContent)
			.Should()
			.Equal("ECH", "ECE", "ECK", "self-managed");
		rows[1]
			.QuerySelectorAll(".metadata-detail-badge")
			.Select(badge => badge.TextContent)
			.Should()
			.Equal("Elasticsearch", "Observability", "Security", "VectorDB");
		summary.ToMarkdown().Should().Contain("Elastic versions from before 9.0 onward").And.Contain("Elastic Cloud Serverless");
	}

	[Test]
	[Arguments("", false)]
	[Arguments("  deployment: ech\n", false)]
	[Arguments("  deployment: ga ech, preview ece\n", true)]
	public async Task PageSummaryMovesVersionLifecyclesToHeaderBadges(string deployments, bool showsOverrides)
	{
		var source = Read("stack:\n  version: ga 9.5+, preview =9.4, ga serverless\n" + deployments);
		var summary = ApplicabilitySummary.Create(source, Versions, isPage: true)!;
		var html = await ApplicabilitySummaryView.Create(summary).RenderAsync(
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);

		var document = new HtmlParser().ParseDocument(html);
		var header = document.QuerySelector(".metadata-box-intro")!;
		header.QuerySelectorAll(".metadata-lifecycle").Select(status => status.TextContent).Should().Equal("(GA)", "(Preview)");
		var details = document.QuerySelector(".metadata-box-rows")!;
		details.QuerySelector("dt > span:last-child")!.TextContent.Should().Be("Deployment types:");
		details.TextContent.Contains("Generally available").Should().Be(showsOverrides);
		details.TextContent.Contains("Preview").Should().Be(showsOverrides);
	}

	[Test]
	public async Task PageSummaryMovesOnlyTheAuthoredServerlessLifecycleToTheHeader()
	{
		var summary =
			ApplicabilitySummary.Create(
				Read("stack: { version: 'preview 9.5+, preview serverless', project: 'security, beta observability' }"),
				Versions,
				isPage: true
			)!;
		var html = await ApplicabilitySummaryView.Create(summary).RenderAsync(
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);
		var document = new HtmlParser().ParseDocument(html);

		document
			.QuerySelectorAll("summary .metadata-lifecycle")
			.Select(status => status.TextContent)
			.Should()
			.Equal("(Preview)", "(Preview)");
		document.QuerySelectorAll(".metadata-box-rows .metadata-lifecycle").Select(status => status.TextContent).Should().Equal("Beta");
		summary.ToMarkdown().Should().Contain("Elastic 9.5 or later (preview).");
	}

	[Test]
	[Arguments("<9.0+", "9.0+", true)]
	[Arguments("8.19+", "9.0+", true)]
	[Arguments("8.19-9.3", "9.0-9.3", true)]
	[Arguments("=8.19", "", true)]
	[Arguments("9.4+", "9.4+", false)]
	[Arguments("unavailable 8.19+", "9.0+", false)]
	public void PageSummarySeparatesEarlierStackVersions(string sourceVersion, string currentVersions, bool hasEarlierVersions)
	{
		var summary = ApplicabilitySummary.Create(Read($"stack: {sourceVersion}, serverless"), Versions, isPage: true)!;
		(summary.StackVersions, summary.HasEarlierStackVersions).Should().Be((currentVersions, hasEarlierVersions));
	}

	[Test]
	[Arguments("project: observability", true, false)]
	[Arguments("deployment: ech", false, true)]
	[Arguments("project: security, deployment: ech", true, true)]
	[Arguments("deployment: 'ech, ece, eck, self'", false, false)]
	public async Task PageSummarySignalsEachRestrictedScope(string scopes, bool projectWarning, bool deploymentWarning)
	{
		var summary = ApplicabilitySummary.Create(Read($"stack: {{ version: 'serverless, 9.5+', {scopes} }}"), Versions, isPage: true)!;
		var html = await ApplicabilitySummaryView.Create(summary).RenderAsync(
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);

		html.Contains("data-tooltip=\"Requires specific project types\"").Should().Be(projectWarning);
		html.Contains("data-tooltip=\"Requires specific deployment types\"").Should().Be(deploymentWarning);
		html.Should().NotContain("Limited availability");
	}

	[Test]
	[Arguments("stack: { version: 'serverless, 9.5+', deployment: 'ech, unavailable ece' }", true)]
	[Arguments("stack: ga 9.5+\ndeployment: { ech: ga, ece: unavailable }", false)]
	public async Task PageSummaryListsUnavailableDeployments(string yaml, bool exact)
	{
		var summary = ApplicabilitySummary.Create(Read(yaml), Versions, isPage: true)!;
		var html = await ApplicabilitySummaryView.Create(summary).RenderAsync(
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);

		html.Should().Contain("metadata-detail-badge metadata-unavailable\"><del>ECE</del>");
		html.Contains("metadata-detail-badge metadata-unavailable\"><del>ECK</del>").Should().Be(exact);
		html.Contains("metadata-detail-badge metadata-unavailable\"><del>self-managed</del>").Should().Be(exact);
		html.Contains("metadata-detail-badge\">ECK</span>").Should().Be(!exact);
		html.Contains("metadata-detail-badge\">self-managed</span>").Should().Be(!exact);
		html.Split("metadata-value-separated").Should().HaveCount(2);
	}

	[Test]
	public async Task PageSummaryStrikesThroughUnavailableServerlessAndItsProjectTypes()
	{
		var summary = ApplicabilitySummary.Create(Read("stack: <9.0+, unavailable serverless"), Versions, isPage: true)!;
		var html = await ApplicabilitySummaryView.Create(summary).RenderAsync(
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);

		html
			.Should()
			.Contain("metadata-badge metadata-unavailable")
			.And
			.Contain("<del>Serverless</del>")
			.And
			.Contain("metadata-badge-earlier");
		new HtmlParser()
			.ParseDocument(html)
			.QuerySelectorAll(".metadata-project-values .metadata-detail-badge del")
			.Select(badge => badge.TextContent)
			.Should()
			.Equal("Elasticsearch", "Observability", "Security", "VectorDB");
		html
			.Should()
			.Contain("metadata-detail-badge\">self-managed</span>")
			.And
			.NotContain("metadata-value-separated")
			.And
			.NotContain(">or</span>")
			.And
			.NotContain("metadata-scope-restriction")
			.And
			.NotContain("Limited availability");
	}

	[Test]
	public void BodySummaryUsesInheritedCoverageWithoutInheritingLifecycle()
	{
		var enclosing = ResolvedApplicability.Resolve(
			Read("""
			stack:
			  version: preview serverless, 9.5+
			  deployment: preview ech
			"""),
			isPage: true
		);
		var source = Read("stack: 9.4+");
		var local = ResolvedApplicability.Resolve(source, isPage: false);
		var scope = new ApplicabilityScope(source, enclosing, local, enclosing);
		var summary = MarkdownApplicabilitySummary.Create(source, Versions, scope)!;
		summary.Label.Should().Be("Elastic Stack 9.5+");
		summary.Details.Select(line => line.Text).Should().Equal("Elastic 9.5 or later on Elastic Cloud Hosted.");
	}

	[Test]
	[Arguments("stack: preview 9.4+", "stack: preview 9.5+", "Elastic Stack 9.5+", "Elastic 9.5 or later.", "")]
	[Arguments("stack: preview 9.4+", "stack: beta 9.5+", "Elastic Stack 9.5+", "Elastic 9.5 or later (beta).", "Beta")]
	[Arguments("stack: preview 9.4+", "stack: ga 9.5+, preview =9.4", "Elastic Stack 9.5+", "Elastic 9.5 or later (generally available).", "")]
	[Arguments("serverless: preview", "stack: { version: 'preview serverless', project: security }", "Serverless Security", "Elastic Cloud Serverless for Security projects.", "")]
	[Arguments("stack: { version: '9.4+', deployment: 'preview ech, preview ece' }", "stack: { version: '9.5+', deployment: 'preview ece' }", "ECE 9.5+", "Elastic 9.5 or later on Elastic Cloud Enterprise.", "")]
	public void BodySummaryKeepsScopeAndShowsOnlyNewLifecycle(
		string parentYaml,
		string childYaml,
		string label,
		string detail,
		string lifecycle
	)
	{
		var enclosing = ResolvedApplicability.Resolve(Read(parentYaml), isPage: true);
		var source = Read(childYaml);
		var local = ResolvedApplicability.Resolve(source, isPage: false);
		var summary = MarkdownApplicabilitySummary.Create(source, Versions, new ApplicabilityScope(source, enclosing, local, local))!;
		var item = new ApplicableToViewModel
		{
			AppliesTo = source,
			CompactSummary = summary,
			Inline = true,
			VersionsConfig = Versions
		}.GetApplicabilityItems().Single();

		item.Key.Should().Be(label);
		item.RenderData.LifecycleName.Should().Be(lifecycle);
		summary.ToMarkdown().Should().Contain(detail);
	}

	[Test]
	[Arguments(true)]
	[Arguments(false)]
	public void ServerlessAvailabilityHidesTheFirstFutureStackRelease(bool isPage)
	{
		var summary =
			ApplicabilitySummary.Create(Read("stack: { version: 'preview 99.9+, serverless', deployment: ech }"), Versions, isPage)!;

		summary.Label.Should().Be("Serverless");
		summary.StackVersionBadges.Should().BeEmpty();
		summary.HasDeploymentLimits.Should().BeFalse();
		summary.Details.Select(detail => detail.Group).Should().Equal(ApplicabilitySummaryGroup.Serverless);
		summary.ToMarkdown().Should().NotContain("planned");
	}

	[Test]
	[Arguments("stack: preview 9.2-9.6, ga 9.7+, ga serverless", "Elastic Stack 9.2+ (preview), Serverless (GA)")]
	[Arguments("stack: preview 9.2-9.3, ga 9.4+, ga serverless", "Elastic Stack 9.4+, Serverless")]
	[Arguments("stack: preview 9.4+, preview serverless", "Elastic Stack 9.4+, Serverless (preview)")]
	public void InlineStackAndServerlessShowTheCurrentReleaseWithLifecycleHistory(string tag, string label)
	{
		var summary = ApplicabilitySummary.Create(Read(tag), Versions, isPage: false)!;
		summary.Label.Should().Be(label);
		summary.Details.Should().Contain(line => line.Lifecycle == ProductLifecycle.TechnicalPreview);
	}

	[Test]
	[Arguments("stack: <9.0+, unavailable serverless", "Serverless")]
	[Arguments("stack: 9.4+, unavailable serverless", "Elastic Stack 9.4+, Serverless")]
	[Arguments("stack: { version: '<9.0+, unavailable serverless', deployment: 'ech, self' }", "ECH, self-managed, Serverless")]
	public void InlineExclusionKeepsOnlyNewInformation(string yaml, string label)
	{
		var parent = ResolvedApplicability.Resolve(Read("stack:"), isPage: true);
		var source = Read(yaml);
		var local = ResolvedApplicability.Resolve(source, isPage: false);
		var summary = MarkdownApplicabilitySummary.Create(source, Versions, new ApplicabilityScope(source, parent, local, local))!;
		summary.Label.Should().Be(label);
		summary.InlineParts.Last().Unavailability.Should().Be("Not available on Serverless");
	}

	[Test]
	[Arguments("serverless: unavailable", "Serverless", "Not available on Serverless")]
	[Arguments("stack: 9.4+, unavailable serverless", "Serverless", "Not available on Serverless")]
	[Arguments("stack: unavailable 9.4+, serverless", "Elastic Stack 9.4+", "Not available on Elastic Stack 9.4+")]
	public async Task InlineAvailabilityCrossesOnlyTheExplicitExclusion(string tag, string label, string tooltip)
	{
		var source = Read(tag);
		var view = new ApplicableToViewModel
		{
			AppliesTo = source,
			CompactSummary = ApplicabilitySummary.Create(source, Versions, isPage: false),
			Inline = true,
			VersionsConfig = Versions
		};
		var html = await ApplicableToComponent.Create(view).RenderAsync(
			cancellationToken: TestContext.Current!.Execution.CancellationToken
		);
		var excluded = new HtmlParser().ParseDocument(html).QuerySelectorAll(".applicability-exclusion del").Single();
		excluded.TextContent.Should().Be(label);
		excluded.ParentElement!.GetAttribute("data-tooltip").Should().Be(tooltip);
	}

	[Test]
	[Arguments("stack: 9.5+", "9.5+", "Elastic Stack 9.5 or later.")]
	[Arguments("stack: serverless, 9.5+", "9.5+, Serverless", "Elastic Stack 9.5 or later.")]
	[Arguments("stack: preview <9.0+", "Stack", "Elastic Stack (preview).")]
	[Arguments("stack: { version: 'serverless, 9.5+', deployment: ech }", "ECH 9.5+, Serverless", "Elastic Stack 9.5 or later on Elastic Cloud Hosted.")]
	public void InlineRolesCanShortenTheStackLabelWhileKeepingScopeDetails(string tag, string label, string detail)
	{
		var summary = MarkdownApplicabilitySummary.Create(Read(tag), Versions, null, shortenStackLabel: true)!;
		summary.Label.Should().Be(label);
		summary.Details.Should().Contain(line => line.Text == detail);
	}

	[Test]
	public void AbbreviatedUnavailableVersionNamesTheProductInItsTooltip()
	{
		var summary =
			MarkdownApplicabilitySummary.Create(Read("stack: unavailable 9.4+, serverless"), Versions, null, shortenStackLabel: true)!;
		summary
			.InlineParts
			.Single(part => part.Unavailability is not null)
			.Should()
			.Be(new ApplicabilityInlinePart("9.4+", "Not available on Elastic Stack 9.4+"));
	}

	[Test]
	public void CompactVersionWithOneAvailableScopeOnlyNeedsATooltip()
	{
		var source = Read("stack: 9.5+");
		var item = CompactInlineItem(source);
		item.Tooltip.Should().Be("Elastic Stack 9.5 or later.");
		item.OpenDetailsOnClick.Should().BeFalse();
	}

	[Test]
	public void CompactVersionHistoryUsesClickDetailsWithThePlannedReleaseListedLast()
	{
		var source = Read("stack: preview 9.4-9.5, ga 99.9+, ga serverless");
		var item = CompactInlineItem(source);
		item.Tooltip.Should().BeNull();
		item.OpenDetailsOnClick.Should().BeTrue();
		item.RenderData.PopoverData!
			.AvailabilityItems
			.Select(line => line.Text)
			.Should()
			.Equal(
				"Elastic Cloud Serverless (generally available).",
				"Elastic Stack 9.4 through 9.5 (preview).",
				"Planned for Elastic Stack 99.9."
			);
	}

	private static ApplicabilityItem CompactInlineItem(ApplicableTo source) =>
		new ApplicableToViewModel
		{
			AppliesTo = source,
			CompactSummary = MarkdownApplicabilitySummary.Create(source, Versions, null, shortenStackLabel: true),
			CompactInlineDetails = true,
			Inline = true,
			VersionsConfig = Versions
		}.GetApplicabilityItems().Single();

	[Test]
	public void ServerlessRemovalHidesAnUnreleasedStackRemoval()
	{
		var summary = ApplicabilitySummary.Create(Read("stack: removed 99.9+, removed serverless"), Versions, isPage: false)!;

		summary.Label.Should().Be("Serverless");
		summary.ToMarkdown().Should().Be("Elastic Cloud Serverless (removed).");
	}

	[Test]
	public void FutureStackChangeRemainsVisibleAlongsideReleasedStackAndServerless()
	{
		var summary = ApplicabilitySummary.Create(Read("stack: preview 99.9+, ga =9.5, serverless"), Versions, isPage: true)!;

		summary.Details.Should().Contain(detail => detail.Text == "Elastic (planned).");
		summary.ToMarkdown().Should().Contain("Elastic 9.5 (generally available).");
	}

	[Test]
	[Arguments("preview 99.9+", "Elastic (planned).")]
	[Arguments("removed 99.9+", "Elastic (removal planned).")]
	public void FutureStackReleaseDoesNotClaimCurrentAvailability(string tag, string wording)
	{
		var summary = ApplicabilitySummary.Create(Read($"stack: {tag}, unavailable serverless"), Versions, isPage: true)!;
		summary.ToMarkdown().Should().Contain(wording).And.NotContain("Available on").And.NotContain("99.9");
	}

	[Test]
	[Arguments("# Example\n\nBody.")]
	[Arguments("Body.")]
	public void SummaryFollowsOneHeadingInBuiltAndLiveMarkdown(string body)
	{
		var summary = ApplicabilitySummary.Create(Read("stack: <9.0+, serverless"), Versions, isPage: true)!;
		var rendered = LlmMarkdownExporter.AddPageApplicability(body, "Example", summary);
		rendered.Split("# Example").Should().HaveCount(2);
		rendered.Should().StartWith("# Example\n\n**Available on**").And.EndWith("Body.");
	}
}
