// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.Versions;
using Elastic.Markdown.Helpers;
using Elastic.Markdown.Myst.AppliesTo;
using Elastic.Markdown.Myst.Directives.AppliesSwitch;
using Elastic.Markdown.Myst.Roles.AppliesTo;
using Elastic.Markdown.Tests.Inline;
using Markdig.Syntax;

namespace Elastic.Markdown.Tests.AppliesTo;

public class ApplicabilityScopeTests() : ApplicabilityScopeFixture(
	"""
	---
	applies_to:
	  stack: ga 9.4+
	  serverless: preview
	---
	# Example

	## Inherited

	### Narrower
	```{applies_to}
	serverless:
	  observability: preview
	  security: preview
	```

	{applies_to}`stack: 9.5+` Numbered detail.

	{applies_to}`{serverless: {security: ga}}` Security detail.

	## Sibling

	{applies_to}`serverless:` Local blank status.

	:::::{applies-switch}
	::::{applies-item} {serverless: {security: ga}}
	{applies_to}`stack: 9.6+` First tab.
	::::
	::::{applies-item} {serverless: {observability: beta}}
	{applies_to}`stack: 9.6+` Second tab.
	::::
	::::{applies-item} stack:
	{applies_to}`stack: 9.7+` Numbered tab.
	::::
	:::::
	"""
)
{
	public override async Task InitializeAsync()
	{
		await base.InitializeAsync();
		lock (Document)
		{
			if (ApplicabilityScopeResolver.GetScope(Document) is null)
				ApplicabilityScopeResolver.Resolve(Document, File.YamlFrontMatter?.AppliesTo);
		}
	}

	[Test]
	public void SectionScope_UsesAncestorAndResetsAtSibling()
	{
		var headings = Document.Descendants<HeadingBlock>().ToDictionary(h => (string)h.GetData("header")!);
		var inherited = ScopeOf(headings["Inherited"]);
		inherited.Local.Should().BeNull();
		inherited.Effective!.Projects!.Elasticsearch.Should().NotBeNull();

		var narrower = ScopeOf(headings["Narrower"]);
		narrower.Effective!.Projects!.Elasticsearch.Should().BeNull();
		narrower.Effective.Projects.Security.Should().NotBeNull();
		narrower.Effective.Projects.Observability.Should().NotBeNull();

		var sibling = ScopeOf(headings["Sibling"]);
		sibling.Local.Should().BeNull();
		sibling.Effective!.Projects!.Elasticsearch.Should().NotBeNull();
	}

	[Test]
	public void InlineScope_TracksLocalStatusAndInheritedProjectsSeparately()
	{
		var roles = Document.Descendants<AppliesToRole>().ToArray();
		var numbered = ScopeOf(roles[0]);
		numbered.Local!.Projects.Should().BeNull();
		numbered.Local.Numbered!.Single().Lifecycle.Should().Be(ProductLifecycle.Unspecified);
		numbered.Effective!.Projects!.Elasticsearch.Should().BeNull();
		numbered.Effective.Projects.Security!.Single().Lifecycle.Should().Be(ProductLifecycle.TechnicalPreview);

		var security = ScopeOf(roles[1]);
		security.Effective!.Projects!.Observability.Should().BeNull();
		security.Effective.Projects.Security!.Single().Lifecycle.Should().Be(ProductLifecycle.GenerallyAvailable);
		security.Effective.Numbered!.Single().Version!.ToString().Should().Be("9.4+");

		var blank = ScopeOf(roles[2]);
		blank.Local!.Projects!.Security!.Single().Lifecycle.Should().Be(roles[2].AppliesTo!.Serverless!.Security!.Single().Lifecycle);
		blank.Effective!.Projects!.Security!.Single().Lifecycle.Should().NotBe(ProductLifecycle.TechnicalPreview);
	}

	[Test]
	public void SwitchVariants_HaveIndependentRegions()
	{
		var items = Document.Descendants<AppliesItemBlock>().ToArray();
		var first = ScopeOf(items[0].Descendants<AppliesToRole>().Single());
		var second = ScopeOf(items[1].Descendants<AppliesToRole>().Single());
		first.Effective!.Projects!.Security.Should().NotBeNull();
		first.Effective.Projects.Observability.Should().BeNull();
		first.Effective.Numbered.Should().BeNull();
		second.Effective!.Projects!.Observability.Should().NotBeNull();
		second.Effective.Projects.Security.Should().BeNull();

		var numbered = ScopeOf(items[2].Descendants<AppliesToRole>().Single());
		numbered.Effective!.Projects!.AllProjects!.Single().Lifecycle.Should().Be(ProductLifecycle.Unavailable);
	}

	private static ApplicabilityScope ScopeOf(MarkdownObject element) => ApplicabilityScopeResolver.GetScope(element)!;
}

public class AppliesSwitchListTests() : ApplicabilityScopeFixture(
	"""
	---
	applies_to:
	  stack: ga 9.4+
	  serverless: ga
	---
	# Example

	- A compatible environment.

	  ::::{applies-switch}
	  :display: list

	  :::{applies-item} serverless: ga
	  Use a Serverless project.

	  - Verify the project.
	  :::

	  :::{applies-item} stack: 9.3+
	  Use a Stack deployment.
	  :::
	  ::::

	- A shared prerequisite.
	"""
)
{
	public override async Task InitializeAsync()
	{
		await base.InitializeAsync();
		lock (Document)
		{
			if (ApplicabilityScopeResolver.GetScope(Document) is null)
				ApplicabilityScopeResolver.Resolve(Document, File.YamlFrontMatter?.AppliesTo);
		}
	}

	[Test]
	public void ListAlternatives_SelectOneScopeAndKeepThePageVersionFloor()
	{
		var items = Document.Descendants<AppliesItemBlock>().ToArray();
		ApplicabilityScopeResolver.GetScope(items[0])!.Effective!.Numbered.Should().BeNull();
		var numbered = ApplicabilityScopeResolver.GetScope(items[1])!.Effective!;
		numbered.Projects.Should().BeNull();
		numbered.Numbered!.Single().Version!.ToString().Should().Be("9.4+");
	}

	[Test]
	public void ListAlternatives_RenderAsNestedBulletsInHtmlAndMarkdown()
	{
		Html.Should().Contain("Use a Serverless project.").And.Contain("Use a Stack deployment.").And.NotContain("applies-switch-input");
		var markdown = DocumentationObjectPoolProvider.UseLlmMarkdownRenderer(
			Set.Context,
			Document,
			static (renderer, document) => renderer.WriteChildren(document)
		);
		var rendered = Markdig.Markdown.Parse(markdown);
		var list = rendered.OfType<ListBlock>().Single();
		list.Count.Should().Be(2);
		var alternatives = ((ListItemBlock)list[0]).OfType<ListBlock>().Single();
		alternatives.Count.Should().Be(2);
		((ListItemBlock)alternatives[0]).OfType<ListBlock>().Should().ContainSingle();
		markdown.Should().Contain("Use a Stack deployment.").And.NotContain("<applies-switch");
	}
}

public class ApplicabilityAuditTests() : ApplicabilityScopeFixture(
	"""
	---
	applies_to:
	  stack: ga 9.4+
	---
	# Scope audit

	```{include} /_snippets/scope-audit.md
	```

	:::{note}
	:applies_to: {serverless: {security: preview}}
	Note for security.
	:::
	"""
)
{
	protected override void AddToFileSystem(MockFileSystem fileSystem) =>
		fileSystem.AddFile("docs/_snippets/scope-audit.md", new MockFileData("{applies_to}`serverless: preview` Included scope."));

	[Test]
	public async Task Audit_RetainsTagLocationsAndEnclosingCoverage()
	{
		var document = await File.ParseFullAsync(Set.TryFindDocumentByRelativePath, CancellationToken.None);
		ApplicabilityScopeResolver.Resolve(document, File.YamlFrontMatter?.AppliesTo);
		var context = new ApplicabilityAuditContext(Set.Context, "test-content-sha");
		var entries = await ApplicabilityAudit.InspectPageAsync(File, document, context, CancellationToken.None);
		var page = entries.Single(e => e.Kind == "frontmatter");
		page.ContentSha.Should().Be("test-content-sha");
		page.Line.Should().Be(2);
		page.OriginalTag.Should().Contain("stack: ga 9.4+");
		page.Evidence.Should().Contain("page-missing-serverless");
		page.ProposedInterpretation.Should().Contain(e => e.Scope == "stack" && e.Version == "9.4+");

		var note = entries.Single(e => e.Kind == "directive-option");
		note.Line.Should().Be(11);
		note.OriginalTag.Should().Contain("serverless: {security: preview}");
		note.Evidence.Should().Contain("body-serverless-outside-frontmatter");
		note.EnclosingScope.Should().Contain(e => e.Scope == "serverless.security" && e.Lifecycle == "unavailable");

		var included = entries.Single(e => e.Kind == "inline");
		included.File.Should().Be("_snippets/scope-audit.md");
		included.Page.Should().Be("index.md");
		included.Line.Should().Be(1);
		included.Evidence.Should().Contain("included-tag").And.Contain("body-serverless-outside-frontmatter");
	}
}

public class AlternativeListAuditTests() : ApplicabilityScopeFixture(
	"""
	---
	applies_to:
	  stack: ga 9.0+
	  serverless: ga
	---
	# Review alternative content

	- A compatible Elastic environment:
	  - An Elastic Cloud Serverless project
	  - An Elastic Cloud Hosted deployment

	- Shared credentials
	- An API key

	- {applies_to}`stack: ga 9.4+` Use the new menu.
	- {applies_to}`stack: ga 9.0-9.3` Use the previous menu.
	- {applies_to}`serverless: unavailable` A limitation.

	::::{applies-switch}
	:display: list
	:::{applies-item} serverless: ga
	- On Serverless, open the project.
	- On Elastic Cloud Hosted, open the deployment.
	:::
	::::
	"""
)
{
	[Test]
	public async Task Audit_ReportsTaggedAndUntaggedListsWithSourceEvidence()
	{
		var document = await File.ParseFullAsync(Set.TryFindDocumentByRelativePath, CancellationToken.None);
		ApplicabilityScopeResolver.Resolve(document, File.YamlFrontMatter?.AppliesTo);
		var context = new ApplicabilityAuditContext(Set.Context, "test-content-sha");
		var entries = await ApplicabilityAudit.InspectPageAsync(File, document, context, CancellationToken.None);
		var candidates = entries.Where(entry => entry.Kind == "list-alternative-candidate").ToArray();
		candidates.Select(entry => entry.Line).Should().Equal(9, 15);
		candidates[0].Evidence.Should().Contain("shared-choice-lead-in").And.Contain("includes-untagged-bullets");
		candidates[0].ListItems!.Select(item => item.ScopeCues.Single()).Should().Equal("serverless", "ech");
		candidates[1].Evidence.Should().Contain("multiple-bullets-have-applicability-tags");
		candidates[1].ListItems!.Select(item => item.Line).Should().Equal(15, 16);
		candidates.Should().OnlyContain(entry => entry.ProposedInterpretation.Count == 0);
	}
}

public abstract class ApplicabilityScopeFixture(string content) : InlineTest(content)
{
	protected override BuildContext CreateBuildContext(
		TestDiagnosticsCollector collector,
		MockFileSystem fileSystem,
		IConfigurationContext configurationContext
	)
	{
		var systems = new Dictionary<VersioningSystemId, VersioningSystem>(configurationContext.VersionsConfiguration.VersioningSystems);
		VersioningSystemId[] projectSystems =
		[
			VersioningSystemId.Serverless,
			VersioningSystemId.ObservabilityProject,
			VersioningSystemId.SecurityProject,
			VersioningSystemId.ElasticsearchProject
		];
		foreach (var id in projectSystems)
			systems[id] = new VersioningSystem { Id = id, Current = AllVersions.Instance, Base = AllVersions.Instance };
		var versions = new VersionsConfiguration { VersioningSystems = systems };
		return base.CreateBuildContext(collector, fileSystem, TestHelpers.CreateConfigurationContext(fileSystem, versions));
	}
}

public class ApplicabilityPageChangeTests
{
	private const string PresentTag = "applies_to:\n  stack: 9.5+";

	[Test]
	public void TagChanged_ReportsAnAddedOrEditedTag()
	{
		const string priorTag = "---\napplies_to:\n  stack: 9.4+\n---\n# Prior page";
		const string priorWithoutTag = "---\ndescription: Original text\n---\n# Prior page";
		ApplicabilityPageChange.TagChanged(PresentTag, priorTag).Should().BeTrue();
		ApplicabilityPageChange.TagChanged(PresentTag, priorWithoutTag).Should().BeTrue();
	}

	[Test]
	public void TagChanged_IgnoresAnUnrelatedProseChange()
	{
		const string prior = "---\napplies_to:\n  stack: 9.5+\ndescription: Original text\n---\n# Prior page";
		ApplicabilityPageChange.TagChanged(PresentTag, prior).Should().BeFalse();
	}

	[Test]
	public async Task HasChanged_WhenBaselineIsMissing_KeepsTheFindingInTheAudit()
	{
		var baseline = new ApplicabilityBaseline(null, Directory.GetCurrentDirectory());
		var changed = await ApplicabilityPageChange.HasChangedAsync(baseline, "test.md", PresentTag, CancellationToken.None);
		changed.Should().BeFalse();
	}
}
