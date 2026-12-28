// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Deploying.Synchronization;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Publishing;
using Elastic.Documentation.Search;

namespace Elastic.Documentation.Assembler;

public class AssembleContext : IDocumentationConfigurationContext, IDocsSyncContext
{
	private readonly IConfigurationContext _configurationContext;

	public CheckoutsFileSystem ReadFileSystem { get; }
	public DocumentationWriteFileSystem WriteFileSystem { get; }

	public IDiagnosticsCollector Collector { get; }

	/// <summary>Every docset of the build writes its <c>_static</c> bundle to the same folder, so one of them does it.</summary>
	public OneTimeClaim StaticAssetExtraction { get; } = new();

	public AssemblyConfiguration Configuration { get; }

	/// <inheritdoc />
	public GlobalCatalog Catalog { get; }

	public RelatedLearningCatalog RelatedLearning => _configurationContext.RelatedLearning;

	public ConfigurationFileProvider ConfigurationFileProvider { get; }

	/// <inheritdoc />
	public DocumentationEndpoints Endpoints { get; }

	public SearchTuning SearchTuning { get; }

	// Always use the production URL. In case a page is leaked to a search engine, it should point to the production site.
	/// <inheritdoc />
	public Uri? CanonicalBaseUrl { get; } = new("https://www.elastic.co");

	public IDirectoryInfo CheckoutDirectory { get; }

	public IDirectoryInfo OutputDirectory { get; }

	/// <summary>
	/// The output directory with the path prefix applied.
	/// This is where assembled content (sitemap.xml, llms.txt, link-index.snapshot.json, etc.) should be written.
	/// </summary>
	public IDirectoryInfo OutputWithPathPrefixDirectory { get; }

	/// <inheritdoc />
	public IFileInfo ConfigurationPath { get; }

	/// <inheritdoc />
	public BuildType BuildType => BuildType.Assembler;

	public PublishEnvironment Environment { get; }

	/// <summary>The process environment the build reads <c>FEATURE_*</c> overrides and instance selection from.</summary>
	public IEnvironmentVariables EnvironmentVariables { get; }

	/// <inheritdoc cref="IDocsSyncContext.EnvironmentName"/>
	public string EnvironmentName => Environment.Name;

	public AssembleContext(
		AssemblyConfiguration configuration,
		IConfigurationContext configurationContext,
		string environment,
		IDiagnosticsCollector collector,
		CheckoutsFileSystem fileSystem,
		string? checkoutDirectory = null,
		string? output = null,
		IEnvironmentVariables? environmentVariables = null
	)
	{
		Collector = collector;
		ReadFileSystem = fileSystem;
		WriteFileSystem = fileSystem.Write;

		Configuration = configuration;
		ConfigurationFileProvider = configurationContext.ConfigurationFileProvider;
		ConfigurationPath = ConfigurationFileProvider.AssemblerFile;
		_configurationContext = configurationContext;
		Catalog = configurationContext.Catalog;
		SearchTuning = configurationContext.SearchTuning;
		Endpoints = configurationContext.Endpoints;
		Endpoints.BuildType = "assembler";

		if (!Configuration.Environments.TryGetValue(environment, out var env))
			throw new Exception($"Could not find environment {environment}");
		EnvironmentVariables = environmentVariables ?? SystemEnvironmentVariables.Instance;
		Environment = ApplyInstance(env, EnvironmentVariables);

		if (Environment.ToFeatureFlags(EnvironmentVariables).NavigationPreviewEnabled)
			_ = ConfigurationFileProvider.UseNavigationPreview();

		Endpoints.Environment = environment;

		var contentSource = Environment.ContentSource.ToStringFast(true);
		var defaultCheckoutDirectory = Path.Join(Paths.ApplicationData.FullName, "checkouts", contentSource);
		CheckoutDirectory = checkoutDirectory is null
			? fileSystem.DirectoryInfo.New(defaultCheckoutDirectory)
			: fileSystem.DirectoryInfo.New(checkoutDirectory);
		var defaultOutputDirectory = Path.Join(Paths.WorkingDirectoryRoot.FullName, ".artifacts", "assembly");
		OutputDirectory = WriteFileSystem.DirectoryInfo.New(output ?? defaultOutputDirectory);

		// Calculate the output directory with path prefix once
		var pathPrefix = Environment.PathPrefix;
		OutputWithPathPrefixDirectory = string.IsNullOrEmpty(pathPrefix)
			? OutputDirectory
			: WriteFileSystem.DirectoryInfo.New(WriteFileSystem.Path.Join(OutputDirectory.FullName, pathPrefix));
	}

	private PublishEnvironment ApplyInstance(PublishEnvironment environment, IEnvironmentVariables variables)
	{
		switch (PublishEnvironmentInstance.Resolve(Configuration, environment, variables))
		{
			case InstanceNone:
				return environment;
			case InstanceApplied { Environment: var applied, Name: var instance }:
				Endpoints.Instance = instance;
				Collector.EmitHint(
					ConfigurationPath.FullName,
					$"Building instance '{instance}' of environment '{environment.Name}': it is served from {applied.Uri}, has its own search index, is not indexed by search engines and has no analytics."
				);
				return applied;
			case InstanceRejected { Problem: var problem }:
				throw new Exception(problem);
			default:
				throw new InvalidOperationException($"Unhandled instance resolution for {environment.Name}");
		}
	}
}
