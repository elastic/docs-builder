// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.ApiExplorer.Floating;
using Elastic.Documentation;
using Elastic.Documentation.Assembler.Building;
using Elastic.Documentation.Assembler.Sourcing;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Links.CrossLinks;
using Elastic.Documentation.Navigation.Floating;
using Elastic.Documentation.Publishing;
using Elastic.Markdown.IO;
using Microsoft.Extensions.Logging;

namespace Elastic.Documentation.Assembler.Navigation;

public record AssemblerDocumentationSet
{
	public AssembleContext AssembleContext { get; }

	public Checkout Checkout { get; }

	public BuildContext BuildContext { get; }

	public DocumentationSet DocumentationSet { get; }

	/// <summary>
	/// Offers the APIs this docset declares, so its navigation tree and <c>links.json</c> have them. It is only set when
	/// the build renders the API Explorer.
	/// </summary>
	internal ApiFloatingSectionProvider? ApiSections { get; }

	public AssemblerDocumentationSet(
		ILoggerFactory logFactory,
		AssembleContext context,
		Checkout checkout,
		ICrossLinkResolver crossLinkResolver,
		IReleaseNotesResolver releaseNotesResolver,
		IConfigurationContext configurationContext,
		IReadOnlySet<Exporter> availableExporters
	)
	{
		AssembleContext = context;
		Checkout = checkout;

		var env = context.Environment;

		var path = checkout.Directory.FullName;
		var output = env.PathPrefix != null
			? Path.Join(context.OutputDirectory.FullName, env.PathPrefix)
			: context.OutputDirectory.FullName;

		var gitConfiguration = new GitCheckoutInformation
		{
			RepositoryName = checkout.Repository.Name,
			Ref = checkout.HeadReference,
			Remote = $"elastic/{checkout.Repository.Name}",
			Branch = checkout.Repository.GetBranch(env.ContentSource)
		};

		var docFs = DocumentationFileSystem.Resolve(
			path,
			new DocumentationScopeOptions
			{
				Output = output,
				Git = gitConfiguration,
				Inner = context.ReadFileSystem.InnerFileSystem,
				InnerWrite = context.ReadFileSystem.InnerWriteFileSystem
			}
		);
		var buildContext = new BuildContext(context.Collector, docFs, configurationContext)
		{
			AvailableExporters = availableExporters,
			StaticAssetExtraction = context.StaticAssetExtraction,
			UrlPathPrefix = env.PathPrefix,
			Force = true,
			AllowIndexing = env.AllowIndexing,
			GoogleTagManager = new GoogleTagManagerConfiguration
			{
				Enabled = env.GoogleTagManager.Enabled,
				Id = env.GoogleTagManager.Id,
				Auth = env.GoogleTagManager.Auth,
				Preview = env.GoogleTagManager.Preview,
				CookiesWin = env.GoogleTagManager.CookiesWin
			},
			Optimizely = new OptimizelyConfiguration { Enabled = env.Optimizely.Enabled, Id = env.Optimizely.Id },
			CanonicalBaseUrl = new Uri(
				"https://www.elastic.co"
			), // Always use the production URL. In case a page is leaked to a search engine, it should point to the production site.
			BuildType = BuildType.Assembler,
			EnvironmentName = env.Name,
			PublicBaseUrl = Uri.TryCreate(env.Uri, UriKind.Absolute, out var publicUri) ? publicUri : null,
			ContentSource = env.ContentSource
		};
		BuildContext = buildContext;

		if (AssemblerApiSections.IsEnabled(context) && availableExporters.Contains(Exporter.Html))
			ApiSections = new ApiFloatingSectionProvider(buildContext);

		DocumentationSet = new DocumentationSet(
			buildContext,
			logFactory,
			crossLinkResolver,
			releaseNotesResolver,
			ApiSections is null ? null : new FloatingSectionRegistry([ApiSections])
		);
	}
}
