// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using Elastic.Documentation.Diagnostics;
using Elastic.Markdown.Diagnostics;
using Elastic.Markdown.Helpers;
using SharpYaml;
using SharpYaml.Serialization;

namespace Elastic.Markdown.Myst.Directives.Hub;

/// <summary>
/// Renders the "What's new" panel for a product. Two usage shapes:
///
/// <para><b>Centralized lookup (preferred):</b></para>
/// <code>
/// :::{whats-new}
/// :product: kibana
/// :::
/// </code>
/// <para>The directive looks the product key up in <c>config/whats-new.yml</c>
/// and renders the data declared there. Authors edit one file; any page can
/// surface the panel.</para>
///
/// <para><b>Inline override:</b> if no <c>:product:</c> option is provided,
/// the directive expects a YAML body declaring <c>title</c>, <c>items</c>,
/// etc. directly. Useful for one-offs that don't belong in the central
/// feed.</para>
/// </summary>
public class WhatsNewBlock(DirectiveBlockParser parser, ParserContext context) : DirectiveBlock(parser, context)
{
	private const string WhatsNewFileName = "hub-whats-new.yml";

	private static readonly ConcurrentDictionary<string, CentralConfigEntry> CentralConfigCache = new();

	private sealed record CentralConfigEntry(
		string Yaml,
		WhatsNewConfig? Config,
		IReadOnlyList<Diagnostic> Diagnostics,
		bool ParseFailed = false
	);

	private sealed record NoProducts;

	private readonly union CentralLookup(Loaded<WhatsNewData>, Missing, Unreadable<WhatsNewData>, NoProducts);

	public override string Directive => "whats-new";

	public WhatsNewData Data { get; private set; } = WhatsNewData.Empty;

	public override void FinalizeAndValidate(ParserContext context)
	{
		var product = Prop("product");

		if (!string.IsNullOrWhiteSpace(product))
		{
			switch (LoadFromCentralConfig(product))
			{
				case Loaded<WhatsNewData> resolved:
					Data = ResolveLinks(resolved.Value, context);
					return;
				case Missing:
					this.EmitError(
						$"{{whats-new}} :product: '{product}' was not found in {WhatsNewFileName} at the root of this documentation set."
					);
					return;
				// The parse error is already in the collector, so a second "not found" would only mislead.
				case Unreadable<WhatsNewData>:
					return;
				case NoProducts:
					this.EmitError(
						$"{{whats-new}} :product: '{product}' cannot be resolved: {WhatsNewFileName} at the root of this documentation set defines no `products`."
					);
					return;
				default:
					throw new InvalidOperationException("CentralLookup has no value");
			}
		}

		var yaml = HubYamlBody.Extract(this, new BuildContextFileReader(Build.ReadFileSystem));
		if (yaml is null)
		{
			this.EmitError("{whats-new} requires either a `:product:` option or a YAML body.");
			return;
		}

		try
		{
			Data = YamlSerialization.Deserialize<WhatsNewData>(yaml, Build.Catalog.Products, this.YamlReporting()) ?? WhatsNewData.Empty;
		}
		catch (YamlException ex)
		{
			this.EmitError($"{{whats-new}} YAML parse error: {ex.Message}");
			return;
		}

		Data = ResolveLinks(Data, context);
	}

	/// <summary>
	/// Returns a copy of the panel with its links resolved and its substitutions replaced. The
	/// source is never changed, because a <c>:product:</c> panel is shared through
	/// <see cref="CentralConfigCache"/> and every page must resolve its own substitutions and
	/// relative links from the original values.
	/// </summary>
	private WhatsNewData ResolveLinks(WhatsNewData source, ParserContext context) =>
		source with
		{
			// A release link label can carry a substitution, for example `{{version.stack}}`, so a
			// patch release does not mean editing the panel.
			ReleaseLinks =
			[
				.. source.ReleaseLinks.Select(
					link =>
						link with
						{
							Label = link.Label?.ReplaceSubstitutions(context),
							Url = DirectiveLinkValidator.ValidateAndResolve(link.Url, this, context)
						}
				)
			],
			UpgradeLink = source.UpgradeLink is { } upgrade
				? upgrade with { Url = DirectiveLinkValidator.ValidateAndResolve(upgrade.Url, this, context) }
				: null,
			Items =
			[
				.. source.Items.Select(
					item =>
						item with
						{
							Link = DirectiveLinkValidator.ValidateAndResolve(item.Link, this, context),
							Availability = [.. item.Availability.Select(entry => entry.ReplaceSubstitutions(context))]
						}
				)
			]
		};

	/// <summary>
	/// The panel content lives in the content repository, next to the pages that use it, so a
	/// writer edits it without touching the build tool. It is read from the current documentation
	/// set, which means the directive cannot render another repository's panel. In an isolated
	/// build the other repository is not checked out at all, so there would be no file to read.
	/// </summary>
	/// <remarks>
	/// <see cref="Missing"/> when the file does not exist or has no entry for <paramref name="productKey"/>. <see cref="Unreadable{T}"/> when the file
	/// could not be parsed: its findings are the parse diagnostics, which are already written to the collector. <see cref="NoProducts"/> when the file
	/// parsed but is empty or has a null <c>products</c> key.
	/// </remarks>
	private CentralLookup LoadFromCentralConfig(string productKey)
	{
		var path = Path.Combine(Build.DocumentationSourceDirectory.FullName, WhatsNewFileName);
		if (!Build.ReadFileSystem.File.Exists(path))
			return new Missing();

		// The parse is cached per path across builds (e.g. --watch) and keyed by the file's content, so
		// an edit to the file, such as fixing a typo, is parsed again instead of replaying the old result.
		// A rebuild that hits the cache must still see the diagnostics the parse produced, so every call
		// replays them into the current Build.Collector rather than relying on whichever collector
		// happened to trigger the parse.
		var yaml = Build.ReadFileSystem.File.ReadAllText(path);
		var entry = CentralConfigCache.AddOrUpdate(
			path,
			_ => ParseCentralConfig(path, yaml),
			(_, cached) => cached.Yaml == yaml ? cached : ParseCentralConfig(path, yaml)
		);
		foreach (var diagnostic in entry.Diagnostics)
			Build.Collector.Write(diagnostic);

		if (entry.ParseFailed)
			return new Unreadable<WhatsNewData>(entry.Diagnostics);
		if (entry.Config?.Products is null)
			return new NoProducts();
		return entry.Config.Products.TryGetValue(productKey, out var data) && data is not null
			? new Loaded<WhatsNewData>(data, entry.Diagnostics)
			: new Missing();
	}

	private CentralConfigEntry ParseCentralConfig(string path, string yaml)
	{
		var diagnostics = new List<Diagnostic>();
		try
		{
			var config = YamlSerialization.Deserialize<WhatsNewConfig>(
				yaml,
				Build.Catalog.Products,
				new YamlUnmappedMemberReporting(diagnostics.Add, path)
			);
			return new CentralConfigEntry(yaml, config, diagnostics);
		}
		catch (YamlException e)
		{
			var message = $"Unable to parse {WhatsNewFileName}: {e.Message}{Environment.NewLine}{e}"
				+ (e.InnerException != null ? Environment.NewLine + e.InnerException : string.Empty);
			diagnostics.Add(new Diagnostic { Severity = Severity.Error, File = path, Message = message });
			return new CentralConfigEntry(yaml, null, diagnostics, ParseFailed: true);
		}
	}

	public override IEnumerable<string> GeneratedAnchors => string.IsNullOrWhiteSpace(Data.Id) ? [] : [Data.Id];
}

public record WhatsNewConfig
{
	[YamlPropertyName("products")]
	public Dictionary<string, WhatsNewData> Products { get; set; } = [];
}

public record WhatsNewData
{
	[YamlPropertyName("title")]
	public string? Title { get; set; }

	[YamlPropertyName("id")]
	public string? Id { get; set; }

	[YamlPropertyName("intro")]
	public string? Intro { get; set; }

	[YamlPropertyName("release-links")]
	public LinkCardLink[] ReleaseLinks { get; set; } = [];

	[YamlPropertyName("upgrade-link")]
	public LinkCardLink? UpgradeLink { get; set; }

	[YamlPropertyName("items")]
	public WhatsNewItem[] Items { get; set; } = [];

	[YamlIgnore]
	public static WhatsNewData Empty { get; } = new();
}

public record WhatsNewItem
{
	[YamlPropertyName("title")]
	public string? Title { get; set; }

	[YamlPropertyName("description")]
	public string? Description { get; set; }

	[YamlPropertyName("link")]
	public string? Link { get; set; }

	/// <summary>
	/// Where the item is available, for example <c>9.5</c> and <c>Serverless</c>. The card shows the
	/// entries in order. When the list is empty the card falls back to <see cref="Date"/>.
	/// </summary>
	[YamlPropertyName("availability")]
	public string[] Availability { get; set; } = [];

	[YamlPropertyName("date")]
	public string? Date { get; set; }

	[YamlPropertyName("tag")]
	public string? Tag { get; set; }

	[YamlPropertyName("featured")]
	public bool Featured { get; set; }
}
