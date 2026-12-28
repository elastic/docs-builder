// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using System.IO.Abstractions;
using System.Reflection;
using Elastic.Documentation;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.DocumentationSets;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Publishing;
using Elastic.Documentation.Search;
using Nullean.ScopedFileSystem;

namespace Elastic.Documentation.Configuration;

public record BuildContext : IDocumentationSetContext, IDocumentationConfigurationContext, ISiteRenderSettings
{
	public static string Version { get; } = Assembly
		.GetExecutingAssembly()
		.GetCustomAttributes<AssemblyInformationalVersionAttribute>()
		.FirstOrDefault()?.InformationalVersion
		?? "0.0.0";

	/// <summary>The resolved documentation filesystem. All other path/scope properties are computed from this.</summary>
	public DocumentationFileSystem FileSystem { get; }

	/// <summary>
	/// Read scope. Satisfies <see cref="IDocumentationSetContext"/>.
	/// Use <see cref="FileSystem"/> directly when the richer type is needed.
	/// </summary>
	public IDocumentationFileSystem ReadFileSystem => FileSystem.Read;

	/// <summary>Write scope. Does not permit <c>.git</c> writes.</summary>
	public DocumentationWriteFileSystem WriteFileSystem => FileSystem.Write;

	public IReadOnlySet<Exporter> AvailableExporters { get; init; }

	public IDirectoryInfo DocumentationCheckoutDirectory => FileSystem.Paths.CheckoutDirectory;
	public IDirectoryInfo DocumentationSourceDirectory => FileSystem.Paths.SourceDirectory;
	public IDirectoryInfo OutputDirectory => FileSystem.Paths.OutputDirectory;
	public IFileInfo ConfigurationPath => FileSystem.Paths.ConfigurationPath;
	public GitCheckoutInformation Git => FileSystem.Paths.Git;

	public ConfigurationFile Configuration { get; private set; }

	FeatureFlags ISiteRenderSettings.Features => Configuration.Features;
	VersioningSystemCatalog ISiteRenderSettings.VersioningSystems => Catalog.VersioningSystems;
	public DocumentationSetDefinition Definition { get; set; }

	public GlobalCatalog Catalog { get; }
	public ConfigurationFileProvider ConfigurationFileProvider { get; }
	public DocumentationEndpoints Endpoints { get; }
	public RelatedLearningCatalog RelatedLearning { get; }
	public SearchTuning SearchTuning { get; }
	public IEnvironmentVariables Environment { get; }
	public IDiagnosticsCollector Collector { get; }

	/// <summary>The cross-links this documentation set uses, apart from those of other sets that share the collector.</summary>
	public ConcurrentBag<string> CrossLinks { get; } = [];

	public void EmitCrossLink(string link)
	{
		CrossLinks.Add(link);
		Collector.EmitCrossLink(link);
	}
	public bool Force { get; init; }
	public BuildType BuildType { get; init; } = BuildType.Isolated;

	/// <summary>The assembler environment this build publishes to (e.g. <c>staging</c>). Null for isolated builds and for production.</summary>
	public string? EnvironmentName { get; init; }

	/// <summary>The origin this build is served from (assembler builds only), unlike <see cref="CanonicalBaseUrl"/>, which always points at production.</summary>
	public Uri? PublicBaseUrl { get; init; }

	/// <summary>The build does not render the API Explorer, so navigation hides the API sections. Saved in the generation state to invalidate incremental builds.</summary>
	public bool SkipOpenApi { get; init; }

	/// <summary>Skips copying the embedded <c>_static</c> bundle into the output. Tests that never read it opt in; the bundle is megabytes per build.</summary>
	public bool SkipStaticAssetExtraction { get; init; }

	/// <summary>
	/// Set when several builds write into the same output folder, as the assembler's do: only the first of them copies the <c>_static</c> bundle.
	/// </summary>
	public OneTimeClaim? StaticAssetExtraction { get; init; }

	/// <summary>
	/// The content source this build publishes (assembler builds only): <see cref="Assembler.ContentSource.Current"/>
	/// for production, <see cref="Assembler.ContentSource.Next"/> for staging. Null for isolated/local
	/// builds, which have no publish target and render everything.
	/// </summary>
	public ContentSource? ContentSource { get; init; }

	// This property is used to determine if the site should be indexed by search engines
	public bool AllowIndexing { get; init; }
	public GoogleTagManagerConfiguration GoogleTagManager { get; init; }
	public OptimizelyConfiguration Optimizely { get; init; }
	public Uri? CanonicalBaseUrl { get; init; }

	public string? UrlPathPrefix { get => string.IsNullOrWhiteSpace(field) ? "" : $"/{field.Trim('/')}"; init; }

	/// <summary>Site root path for HTMX (e.g. codex root). When set, overrides derivation from UrlPathPrefix.</summary>
	public string? SiteRootPath { get; init; }

	/// <summary>
	/// Primary constructor. Pass a resolved <see cref="DocumentationFileSystem"/> from
	/// <see cref="DocumentationFileSystem.Resolve(IDirectoryInfo?, DocumentationScopeOptions?)"/>.
	/// </summary>
	public BuildContext(
		IDiagnosticsCollector collector,
		DocumentationFileSystem fileSystem,
		IConfigurationContext configurationContext,
		IEnvironmentVariables? environment = null
	) : this(
			collector,
			fileSystem,
			configurationContext,
			DocumentationSetLoader.LoadOrEmpty(collector, fileSystem.Paths.ConfigurationPath, fileSystem.Read),
			environment,
			requireDocsetFile: true
		)
	{ }

	/// <summary>
	/// A context for a documentation set that is already loaded: the definition is used as given, whether or not a
	/// <c>docset.yml</c> exists at <see cref="ConfigurationPath"/>.
	/// </summary>
	public BuildContext(
		IDiagnosticsCollector collector,
		DocumentationFileSystem fileSystem,
		IConfigurationContext configurationContext,
		DocumentationSetDefinition definition,
		IEnvironmentVariables? environment = null
	) : this(collector, fileSystem, configurationContext, definition, environment, requireDocsetFile: false) { }

	private BuildContext(
		IDiagnosticsCollector collector,
		DocumentationFileSystem fileSystem,
		IConfigurationContext configurationContext,
		DocumentationSetDefinition definition,
		IEnvironmentVariables? environment,
		bool requireDocsetFile
	)
	{
		Collector = collector;
		FileSystem = fileSystem;
		AvailableExporters = ExportOptions.Default;
		Environment = environment ?? SystemEnvironmentVariables.Instance;
		SearchTuning = configurationContext.SearchTuning;
		Catalog = configurationContext.Catalog;
		ConfigurationFileProvider = configurationContext.ConfigurationFileProvider;
		RelatedLearning = configurationContext.RelatedLearning;
		Endpoints = configurationContext.Endpoints;

		GoogleTagManager = new GoogleTagManagerConfiguration { Enabled = false };
		Optimizely = new OptimizelyConfiguration { Enabled = false };

		Definition = definition;

		Configuration = new ConfigurationFile(Definition, this, Catalog.VersioningSystems, Catalog.Products, requireDocsetFile);
	}

	/// <summary>Re-reads docset.yml from disk and rebuilds the configuration. Used by the serve command on file changes.</summary>
	public void ReloadConfiguration()
	{
		var previousFeatures = Configuration.Features;
		Definition = DocumentationSetLoader.LoadOrEmpty(Collector, ConfigurationPath, ReadFileSystem as ScopedFileSystem);
		Configuration = new ConfigurationFile(Definition, this, Catalog.VersioningSystems, Catalog.Products);
		var diagnosticsPanel = previousFeatures.DiagnosticsPanelEnabled;
		var pageFeedback = previousFeatures.PageFeedbackEnabled;
		OverrideFeatures(f => f.With("diagnostics-panel", diagnosticsPanel).With("page-feedback", pageFeedback));
	}

	/// <summary>
	/// Layers a runtime override (serve's HUD, an assembler environment's flags) on top of the docset's flags. The one
	/// place the feature flags change after construction; readers of <c>Configuration.Features</c> see the new flags from then on.
	/// </summary>
	public void OverrideFeatures(Func<FeatureFlags, FeatureFlags> apply) => Configuration.OverrideFeatures(apply);
}
