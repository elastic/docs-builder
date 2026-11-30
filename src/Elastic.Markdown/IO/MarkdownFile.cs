// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Diagnostics.CodeAnalysis;
using System.IO.Abstractions;
using Elastic.Documentation.AppliesTo;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.Products;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.Extensions;
using Elastic.Documentation.Navigation;
using Elastic.Markdown.Helpers;
using Elastic.Markdown.Myst;
using Elastic.Markdown.Myst.AppliesTo;
using Elastic.Markdown.Myst.Directives;
using Elastic.Markdown.Myst.Directives.Changelog;
using Elastic.Markdown.Myst.Directives.Hub;
using Elastic.Markdown.Myst.Directives.Include;
using Elastic.Markdown.Myst.Directives.RelatedLearning;
using Elastic.Markdown.Myst.Directives.Settings;
using Elastic.Markdown.Myst.Directives.Stepper;
using Elastic.Markdown.Myst.FrontMatter;
using Elastic.Markdown.Myst.InlineParsers;
using Elastic.Markdown.Myst.Renderers;
using Markdig;
using Markdig.Extensions.Yaml;
using Markdig.Syntax;

namespace Elastic.Markdown.IO;

public record MarkdownFile : DocumentationFile, ITableOfContentsScope, IDocumentationFile
{
	private readonly IFileInfo _configurationFile;
	private readonly string _checkoutDirectory;

	private readonly IReadOnlyDictionary<string, string> _globalSubstitutions;

	public MarkdownFile(IFileInfo sourceFile, IDirectoryInfo rootPath, MarkdownParser parser, BuildContext build) : base(
			sourceFile,
			rootPath,
			build.Git.RepositoryName
		)
	{
		FileName = sourceFile.Name;
		FilePath = sourceFile.FullName;

		UrlPathPrefix = build.UrlPathPrefix;
		MarkdownParser = parser;
		Collector = build.Collector;
		_configurationFile = build.Configuration.SourceFile;
		_checkoutDirectory = build.FileSystem.Paths.CheckoutDirectory.FullName;
		_globalSubstitutions = build.Configuration.Substitutions;
		//may be updated by DocumentationGroup.ProcessTocItems
		//todo refactor mutability of MarkdownFile as a whole
		ScopeDirectory = build.Configuration.ScopeDirectory;
		Products = build.ProductsConfiguration;
		Title = RelativePath;
	}

	public ProductsConfiguration Products { get; }

	public IDirectoryInfo ScopeDirectory { get; set; }

	protected IDiagnosticsCollector Collector { get; }

	public string? UrlPathPrefix { get; }

	/// <summary>
	/// False for merge fragments (API <c>op-*.md</c> / <c>tag-*.md</c>) whose title comes from elsewhere,
	/// so a missing <c>#</c> heading is not reported.
	/// </summary>
	public bool WarnWhenTitleMissing { get; init; } = true;
	protected MarkdownParser MarkdownParser { get; }
	public YamlFrontMatter? YamlFrontMatter { get; private set; }

	/// <summary>
	/// When set, provides a default <see cref="ApplicableTo"/> used for generated pages that have no
	/// <c>applies_to</c> in their YAML front matter. Page-level front matter always takes priority.
	/// </summary>
	protected ApplicableTo? FallbackAppliesTo { get; set; }
	public string? TitleRaw { get; protected set; }

	public string Title
	{
		get;
		protected set
		{
			field = value.StripMarkdown();
			TitleRaw = value;
		}
	}

	public string? Description { get; private set; }
	public string? MetaTitle { get; private set; }

	[field: AllowNull, MaybeNull]
	public virtual string NavigationTitle
	{
		get => !string.IsNullOrEmpty(field) ? field : Title ?? string.Empty;
		private set => field = value.StripMarkdown();
	}

	public virtual string? RedirectUrl => null;

	//indexed by slug
	private readonly Dictionary<string, PageTocItem> _pageTableOfContent = [with(StringComparer.OrdinalIgnoreCase)];
	public IReadOnlyDictionary<string, PageTocItem> PageTableOfContent => _pageTableOfContent;

	private readonly HashSet<string> _anchors = [with(StringComparer.OrdinalIgnoreCase)];
	public IReadOnlySet<string> Anchors => _anchors;

	public string FilePath { get; }
	public string FileName { get; }
	public string? SourcePath => RelativePath;

	private bool _instructionsParsed;

	/// this get set by documentationset when validating redirects
	/// because we need to minimally parse to see the anchors anchor validation is deferred.
	public IReadOnlyDictionary<string, string?>? AnchorRemapping { get; set; }

	private void ValidateAnchorRemapping()
	{
		if (AnchorRemapping is null)
			return;
		foreach (var (_, v) in AnchorRemapping)
		{
			if (v is null or "" or "!")
				continue;
			if (Anchors.Contains(v))
				continue;

			Collector.EmitError(_configurationFile.FullName, $"Bad anchor remap '{v}' does not exist in {RelativePath}");
		}
	}

	protected virtual async Task<MarkdownDocument> GetMinimalParseDocumentAsync(Cancel ctx) =>
		await MarkdownParser.MinimalParseAsync(SourceFile, ctx);

	protected virtual async Task<MarkdownDocument> GetParseDocumentAsync(Cancel ctx) =>
		await MarkdownParser.ParseAsync(SourceFile, YamlFrontMatter, ctx);

	public async Task<MarkdownDocument> MinimalParseAsync(Func<string, DocumentationFile?> documentationFileLookup, Cancel ctx)
	{
		var document = await GetMinimalParseDocumentAsync(ctx);
		ReadDocumentInstructions(document, documentationFileLookup);
		await ValidatePageApplicabilityAsync(document, ctx);
		ValidateAnchorRemapping();
		return document;
	}

	private async Task ValidatePageApplicabilityAsync(MarkdownDocument document, Cancel ctx)
	{
		if (
			!FeatureFlags.AppliesToV2Enabled
			|| YamlFrontMatter?.AppliesTo is not { } appliesTo
			|| document.FirstOrDefault() is not YamlFrontMatterBlock
			|| !SourceFile.Exists
		)
			return;
		var scope = ResolvedApplicability.Resolve(appliesTo, isPage: true, sourcePath: RelativePath);
		if (scope is not { HasVersionList: true, ExplicitServerless: false, Numbered: not null })
			return;
		var baseline = Environment.GetEnvironmentVariable("APPLIES_TO_BASE_REF");
		if (!scope.IsNewSyntax && string.IsNullOrWhiteSpace(baseline))
			return;
		var source = await SourceFile.FileSystem.File.ReadAllLinesAsync(FilePath, ctx);
		if (ApplicabilityAudit.FindFrontmatterTag(source) is not { } tag)
			return;
		if (
			scope.IsNewSyntax
			|| await ApplicabilityPageChange.HasChangedAsync(
				new ApplicabilityBaseline(baseline, _checkoutDirectory),
				FilePath,
				tag.Text,
				ctx
			)
		)
			Collector.Write(new Diagnostic
			{
				Severity = Severity.Error,
				File = FilePath,
				Line = tag.Line + 1,
				RuleId = "applies-to-page-serverless",
				Message = "Add 'serverless' or 'unavailable serverless' to the page's explicit Stack version list."
			});
	}

	public async Task<MarkdownDocument> ParseFullAsync(Func<string, DocumentationFile?> documentationFileLookup, Cancel ctx)
	{
		if (!_instructionsParsed)
			_ = await MinimalParseAsync(documentationFileLookup, ctx);

		var document = await GetParseDocumentAsync(ctx);
		RelatedLearningBlock.InsertHeadings(document);
		if (FeatureFlags.AppliesToV2Enabled)
			ApplicabilityScopeResolver.Resolve(document, YamlFrontMatter?.AppliesTo, RelativePath);
		return document;
	}

	private IReadOnlyDictionary<string, string> GetSubstitutions() => GetSubstitutions(_globalSubstitutions, YamlFrontMatter?.Properties);

	private static IReadOnlyDictionary<string, string> GetSubstitutions(
		IReadOnlyDictionary<string, string> globalSubstitutions,
		IReadOnlyDictionary<string, string>? fileSubstitutions
	)
	{
		if (fileSubstitutions is not { Count: >= 0 })
			return globalSubstitutions;

		var allProperties = new Dictionary<string, string>(fileSubstitutions);
		foreach (var (key, value) in globalSubstitutions)
			allProperties[key] = value;
		return allProperties;
	}

	// A page with no top-level H1 can still declare its title inside a directive, either as a
	// nested H1 or as {hero}'s :title: option. Hub pages are composed purely from directives,
	// so this is the only title source they have.
	private static string? FindNestedTitle(MarkdownDocument document)
	{
		if (document.Descendants<HeadingBlock>().FirstOrDefault(h => h.Level == 1)?.GetData("header") is string nestedHeading)
			return nestedHeading;

		var heroTitle = document.Descendants<HeroBlock>().FirstOrDefault()?.Title;
		return string.IsNullOrWhiteSpace(heroTitle) ? null : heroTitle;
	}

	internal static string? ReadTitle(MarkdownDocument document) =>
		document.FirstOrDefault(block => block is HeadingBlock { Level: 1 })?.GetData("header") as string ?? FindNestedTitle(document);

	internal static (string? Title, string? MetaTitle) ReadTitles(MarkdownDocument document, BuildContext build, IFileInfo source)
	{
		YamlFrontMatter? frontMatter = null;
		if (document.FirstOrDefault() is YamlFrontMatterBlock yaml)
		{
			var raw = string.Join(Environment.NewLine, yaml.Lines.Lines);
			frontMatter = ReadYamlFrontMatter(raw, build.ProductsConfiguration, build.Collector, source.FullName);
		}
		var substitutions = GetSubstitutions(build.Configuration.Substitutions, frontMatter?.Properties);

		var rawTitle = ReadTitle(document);
		if (rawTitle is not null && rawTitle.AsSpan().ReplaceSubstitutions(substitutions, build.Collector, out var replacement))
			rawTitle = replacement;

		return (rawTitle?.StripMarkdown(), NormalizeMetaTitle(frontMatter?.MetaTitle, substitutions, build.Collector));
	}

	private static string? NormalizeMetaTitle(
		string? metaTitle,
		IReadOnlyDictionary<string, string> substitutions,
		IDiagnosticsCollector collector
	)
	{
		if (string.IsNullOrWhiteSpace(metaTitle))
			return null;

		if (metaTitle.AsSpan().ReplaceSubstitutions(substitutions, collector, out var replacement))
			metaTitle = replacement;
		metaTitle = metaTitle.StripMarkdown();
		return string.IsNullOrWhiteSpace(metaTitle) ? null : metaTitle;
	}

	protected void ReadDocumentInstructions(MarkdownDocument document, Func<string, DocumentationFile?> documentationFileLookup)
	{
		Title = ReadTitle(document) ?? Title;

		var yamlFrontMatter = ProcessYamlFrontMatter(document);
		YamlFrontMatter = yamlFrontMatter;

		// The hub layout suppresses the page H1, so {hero} is the only thing that can title the
		// page. Without it the page renders with no title at all and falls back to its file path.
		if (yamlFrontMatter.Layout == MarkdownPageLayout.Hub && !document.Descendants<HeroBlock>().Any())
			Collector.EmitError(
				FilePath,
				"A page with `layout: hub` requires a {hero} directive. Without it the page renders without a title."
			);

		if (yamlFrontMatter.NavigationTitle is not null)
			NavigationTitle = yamlFrontMatter.NavigationTitle;
		if (yamlFrontMatter.Description is not null)
			Description = yamlFrontMatter.Description;

		var subs = GetSubstitutions();

		MetaTitle = NormalizeMetaTitle(yamlFrontMatter.MetaTitle, subs, Collector);

		if (!string.IsNullOrEmpty(NavigationTitle))
		{
			if (NavigationTitle.AsSpan().ReplaceSubstitutions(subs, Collector, out var replacement))
				NavigationTitle = replacement;
		}

		if (Title == RelativePath)
		{
			if (WarnWhenTitleMissing)
				Collector.EmitWarning(FilePath, "Document has no title, using file name as title.");
		}
		else if (Title.AsSpan().ReplaceSubstitutions(subs, Collector, out var replacement))
			Title = replacement;

		RelatedLearningBlock.InsertHeadings(document);

		var toc = GetAnchors(Collector, documentationFileLookup, MarkdownParser, YamlFrontMatter, document, subs, out var anchors);

		_pageTableOfContent.Clear();
		foreach (var t in toc)
			_pageTableOfContent[t.Slug] = t;

		foreach (var label in anchors)
			_ = _anchors.Add(label);

		_instructionsParsed = true;
	}

	public static List<PageTocItem> GetAnchors(
		IDiagnosticsCollector collector,
		Func<string, DocumentationFile?> documentationFileLookup,
		MarkdownParser parser,
		YamlFrontMatter? frontMatter,
		MarkdownDocument document,
		IReadOnlyDictionary<string, string> subs,
		out string[] anchors
	)
	{
		// Single traversal — collects typed lists in DFS order.
		// We also track the last heading seen so that IncludeBlocks can be annotated
		// with their preceding heading level at discovery time, eliminating any need for
		// a position index or secondary traversal.
		// IncludeBlock / StepBlock / ChangelogBlock / SettingsBlock all extend DirectiveBlock,
		// so one bucket covers them all.
		List<HeadingBlock> headings = [];
		List<DirectiveBlock> directives = [];
		List<InlineAnchor> inlineAnchors = [];
		// Pairs each IncludeBlock with the heading level that immediately precedes it in
		// DFS order — recorded inline so we never need to re-traverse.
		List<(IncludeBlock Block, int? PrecedingHeadingLevel)> includeContexts = [];
		int? lastHeadingLevel = null;
		foreach (var node in document.Descendants())
		{
			switch (node)
			{
				case HeadingBlock h:
					headings.Add(h);
					lastHeadingLevel = h.Level;
					break;
				case IncludeBlock inc:
					directives.Add(inc);
					includeContexts.Add((inc, lastHeadingLevel));
					break;
				case DirectiveBlock d:
					directives.Add(d);
					break;
				case InlineAnchor a:
					inlineAnchors.Add(a);
					break;
			}
		}

		var includes = includeContexts
			.Where(t => t.Block.Found)
			.Select(t =>
			{
				var relativePath = t.Block.IncludePathRelativeToSource;
				if (relativePath is null)
					return null;
				var doc = documentationFileLookup(relativePath);
				if (doc is not SnippetFile snippet)
					return null;

				var anchors = snippet.GetAnchors(collector, documentationFileLookup, parser, frontMatter);
				return new { t.Block, Anchors = anchors, t.PrecedingHeadingLevel };
			})
			.Where(i => i is not null)
			.ToArray();

		var includedTocs = includes.SelectMany(i =>
		{
			var precedingLevel = i!.PrecedingHeadingLevel;

			return i.Anchors!.TableOfContentItems.Select(item =>
			{
				// Only adjust stepper steps, not regular headings
				// Stepper steps default to level 2 when parsed in isolation (no preceding heading in snippet),
				// but should be relative to the preceding heading in the parent document
				var adjustedItem = item;
				if (item.IsStepperStep && precedingLevel.HasValue && item.Level == 2)
				{
					// The step was parsed without context (defaulted to h2)
					// Adjust it to be one level deeper than the preceding heading
					adjustedItem = item with { Level = Math.Min(precedingLevel.Value + 1, 6) };
				}
				return new { TocItem = adjustedItem, i.Block.Line };
			});
		}).ToArray();

		// Collect headings from standard markdown (already have the list — no second traversal)
		// Same slug as the id SectionedHeadingRenderer writes, so TOC links and anchor validation match the page.
		var headingTocs = headings.Where(block => block is { Level: >= 2 } && block.GetData("header") is string).Select(
			h =>
				new
				{
					TocItem = new PageTocItem
					{
						Heading = RenderedHeadings.Title(h),
						Slug = SectionedHeadingRenderer.Slug(h),
						Level = h.Level
					},
					h.Line
				}
		);

		// Collect headings from Stepper steps (filter from already-collected directives)
		var stepperTocs = directives
			.OfType<StepBlock>()
			.Where(step => !string.IsNullOrEmpty(step.Title))
			.Where(step => step.RenderAsHeading)
			.Where(step => !IsNestedInOtherDirective(step))
			.Select(step =>
			{
				var processedTitle = step.Title;
				// Apply substitutions to step titles
				if (subs.Count > 0 && processedTitle.AsSpan().ReplaceSubstitutions(subs, collector, out var replacement))
					processedTitle = replacement;

				return new
				{
					TocItem = new PageTocItem
					{
						Heading = processedTitle,
						Slug = step.Anchor,
						Level = step.HeadingLevel, // Use dynamic heading level
						IsStepperStep = true
					},
					step.Line
				};
			});

		// Collect headings from Changelog directives
		var changelogTocs = directives.OfType<ChangelogBlock>().SelectMany(
			changelog => changelog.GeneratedTableOfContent.Select(tocItem => new { TocItem = tocItem, changelog.Line })
		);

		// Collect settings group headings (h2) from {settings} directives
		var settingsTocs = directives
			.OfType<SettingsBlock>()
			.Where(settings => !IsNestedInOtherDirective(settings))
			.SelectMany(settings => settings.GeneratedTableOfContent.Select(tocItem => new { TocItem = tocItem, settings.Line }));

		var toc = headingTocs
			.Concat(stepperTocs)
			.Concat(changelogTocs)
			.Concat(settingsTocs)
			.Concat(includedTocs)
			.OrderBy(item => item.Line)
			.Select(item => item.TocItem)
			.Select(
				toc => subs.Count == 0
					? toc
					: toc.Heading.AsSpan().ReplaceSubstitutions(subs, collector, out var r) ? toc with { Heading = r } : toc
			)
			.ToList();

		var includedAnchors = includes.SelectMany(i => i!.Anchors!.Anchors).ToArray();
		anchors =
		[
			.. directives
				.Select(b => b.CrossReferenceName)
				.Where(l => !string.IsNullOrWhiteSpace(l))
				.Select(s => s.Slugify())
				.Concat(directives.SelectMany(b => b.GeneratedAnchors))
				.Concat(inlineAnchors.Select(a => a.Anchor))
				.Concat(toc.Select(t => t.Slug))
				.Where(anchor => !string.IsNullOrEmpty(anchor))
				.Concat(includedAnchors)
		];
		return toc;
	}

	private static bool IsNestedInOtherDirective(DirectiveBlock block)
	{
		var parent = block.Parent;
		while (parent is not null)
		{
			if (parent is DirectiveBlock { } otherDirective && otherDirective != block && otherDirective is not StepperBlock)
				return true;
			parent = parent.Parent;
		}
		return false;
	}

	private YamlFrontMatter ProcessYamlFrontMatter(MarkdownDocument document)
	{
		if (document.FirstOrDefault() is not YamlFrontMatterBlock yaml)
			return new YamlFrontMatter { Title = Title, AppliesTo = FallbackAppliesTo };

		var raw = string.Join(Environment.NewLine, yaml.Lines.Lines);
		var fm = ReadYamlFrontMatter(raw, yaml.Line + 1);
		fm.AppliesTo ??= FallbackAppliesTo;

		if (fm.AppliesTo?.Diagnostics is not null)
		{
			foreach (var (severity, message) in fm.AppliesTo.Diagnostics)
				Collector.Emit(severity, FilePath, message);
		}

		// Validate mapped_pages URLs
		if (fm.MappedPages is not null)
		{
			foreach (var url in fm.MappedPages)
			{
				if (
					!string.IsNullOrEmpty(url)
					&& (!url.StartsWith("https://www.elastic.co/guide", StringComparison.OrdinalIgnoreCase)
						|| !Uri.IsWellFormedUriString(url, UriKind.Absolute))
				)
					Collector.EmitError(
						FilePath,
						$"Invalid mapped_pages URL: \"{url}\". All mapped_pages URLs must start with \"https://www.elastic.co/guide\". Please update the URL to reference content under the Elastic documentation guide."
					);
			}
		}

		// TODO remove when migration tool and our demo content sets are updated
		var deprecatedTitle = fm.Title;
		if (!string.IsNullOrEmpty(deprecatedTitle))
		{
			Collector.EmitWarning(FilePath, "'title' is no longer supported in yaml frontmatter please use a level 1 header instead.");
			// TODO remove fallback once migration is over and we fully deprecate front matter titles
			if (string.IsNullOrEmpty(Title))
				Title = deprecatedTitle;
		}

		// set title on yaml front matter manually.
		// frontmatter gets passed around as page information throughout
		fm.Title = Title;
		return fm;
	}

	private YamlFrontMatter ReadYamlFrontMatter(string raw, int lineOffset) =>
		ReadYamlFrontMatter(
			raw,
			Products,
			Collector,
			FilePath,
			new YamlUnmappedMemberReporting(Collector, FilePath, lineOffset, FrontMatterUnknownKeys())
		);

	// Content repositories carry many frontmatter keys we don't model (slug, status, last_updated, ...), so
	// an unknown key is a hint with the usual message, not an error, until those repositories are cleaned up.
	// internal: exercised directly by tests without a full page parse.
	internal static YamlUnknownKeyPolicy FrontMatterUnknownKeys() =>
		member => new YamlUnknownKeyOverride(Severity.Hint, $"{YamlUnmappedMemberDiagnostics.FormatMessage(member)} It is ignored.");

	// reporting is null when the same front matter is only being read for its titles, so unknown keys
	// are reported once, by the full page parse.
	private static YamlFrontMatter ReadYamlFrontMatter(
		string raw,
		ProductsConfiguration products,
		IDiagnosticsCollector collector,
		string filePath,
		YamlUnmappedMemberReporting? reporting = null
	)
	{
		try
		{
			// Comment-only front matter deserializes to null; treat it as empty front matter.
			var frontMatter = reporting is null
				? YamlSerialization.Deserialize<YamlFrontMatter>(raw, products)
				: YamlSerialization.Deserialize<YamlFrontMatter>(raw, products, reporting);
			return frontMatter ?? new YamlFrontMatter();
		}
		catch (InvalidProductException e)
		{
			collector.EmitError(filePath, "Invalid product in yaml front matter.", e);
			return new YamlFrontMatter();
		}
		catch (Exception e)
		{
			collector.EmitError(filePath, "Failed to parse yaml front matter block.", e);
			return new YamlFrontMatter();
		}
	}

	public static string CreateHtml(MarkdownDocument document, bool stripFirstHeadingLevel1 = true, MarkdownPipeline? renderPipeline = null)
	{
		// We manually render title and optionally append an applies block embedded in yaml front matter.
		if (stripFirstHeadingLevel1)
		{
			var h1 = RenderedHeadings.FirstLevel1(document);
			if (h1 is not null)
				_ = document.Remove(h1);
		}

		var html = document.ToHtml(renderPipeline ?? MarkdownParser.Pipeline);
		return InsertFootnotesHeading(html);
	}

	private static string InsertFootnotesHeading(string html)
	{
		const string footnotesContainer = "<div class=\"footnotes\">";

		var containerIndex = html.IndexOf(footnotesContainer, StringComparison.Ordinal);
		if (containerIndex < 0)
			return html;

		var hrIndex = html.IndexOf("<hr", containerIndex, StringComparison.Ordinal);
		if (hrIndex < 0)
			return html;

		var endOfHr = html.IndexOf('>', hrIndex);
		if (endOfHr < 0)
			return html;

		return html.Insert(endOfHr + 1, "\n<h4>Footnotes</h4>");
	}
}
