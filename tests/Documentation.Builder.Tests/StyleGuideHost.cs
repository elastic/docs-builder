// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using System.IO.Abstractions;
using Elastic.Documentation;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Search;
using Elastic.Documentation.Site.Hosting;
using Elastic.Documentation.Versions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Documentation.Builder.Tests;

/// <summary>
/// The style-guide routes on a real Kestrel in this process, on a free port: no <c>docs</c> checkout, no child process. The routes
/// are the ones <c>docs-builder serve</c> maps, through <see cref="StyleGuideEndpoints.MapStyleGuide"/>.
/// </summary>
internal sealed class StyleGuideHost : IAsyncDisposable
{
	private readonly WebApplication _app;

	public HttpClient Client { get; }

	private StyleGuideHost(WebApplication app, HttpClient client)
	{
		_app = app;
		Client = client;
	}

	public static async Task<StyleGuideHost> StartAsync(Cancel ctx)
	{
		var builder = WebApplication.CreateSlimBuilder();
		_ = builder.WebHost.UseUrls("http://127.0.0.1:0");
		var app = builder.Build();
		// A failing route answers with its exception, so a sweep that fails says why.
		app.Use(async (http, next) =>
		{
			try
			{
				await next(http);
			}
			catch (Exception e)
			{
				http.Response.StatusCode = StatusCodes.Status500InternalServerError;
				await http.Response.WriteAsync(e.ToString());
			}
		});
		app.MapStyleGuide(CreateContext());
		await app.StartAsync(ctx);

		var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
		return new StyleGuideHost(app, new HttpClient { BaseAddress = new Uri(address) });
	}

	// The template only lends its configuration to the sample documentation sets, as in the preview tests.
	private static BuildContext CreateContext()
	{
		var fileSystem = new FileSystem();
		var invocation = fileSystem.DirectoryInfo.New(Paths.WorkingDirectoryRoot.FullName);
		return new BuildContext(new DiagnosticsCollector([]), DocumentationFileSystem.Resolve(invocation), CreateConfiguration(fileSystem));
	}

	private static ConfigurationContext CreateConfiguration(IFileSystem fileSystem)
	{
		var stack = new VersioningSystem
		{
			Id = VersioningSystemId.Stack,
			Current = new SemVersion(8, 0, 0),
			Base = new SemVersion(8, 0, 0)
		};
		var versions = new VersioningSystemCatalog
		{
			VersioningSystems = new[]
			{
				VersioningSystemId.Stack,
				VersioningSystemId.Self,
				VersioningSystemId.Ess,
				VersioningSystemId.Eck,
				VersioningSystemId.Ece
			}.ToDictionary(id => id, id => new VersioningSystem { Id = id, Current = stack.Current, Base = stack.Base })
		};
		var products = new Dictionary<string, Product>
		{
			["elasticsearch"] = new Product { Id = "elasticsearch", DisplayName = "Elasticsearch", VersioningSystem = stack },
			["kibana"] = new Product { Id = "kibana", DisplayName = "Kibana", VersioningSystem = stack }
		};
		return new ConfigurationContext
		{
			Endpoints = new DocumentationEndpoints { Elasticsearch = ElasticsearchEndpoint.Default },
			ConfigurationFileProvider = new ConfigurationFileProvider(NullLoggerFactory.Instance, new ConfigurationFileSystem(fileSystem)),
			Catalog = new GlobalCatalog(
				versions,
				new ProductCatalog { Products = products.ToFrozenDictionary() },
				new LegacyUrlMappingCatalog { Mappings = [] }
			),
			SearchTuning = new SearchTuning { Synonyms = [], Rules = [], DiminishTerms = [] }
		};
	}

	public async ValueTask DisposeAsync()
	{
		Client.Dispose();
		await _app.DisposeAsync();
	}
}
