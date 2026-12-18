// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using System.IO.Abstractions;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Configuration.Versions;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Search;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Fakes;

/// <summary>The configuration a fake world builds with: every versioning system at 8.0.0 and a few products, with nothing read from disk.</summary>
internal static class FakeConfiguration
{
	public static IConfigurationContext CreateContext(IFileSystem fileSystem, VersioningSystemCatalog versions)
	{
		var stack = versions.GetVersioningSystem(VersioningSystemId.Stack);
		var products = new[]
		{
			("elasticsearch", "Elasticsearch"),
			("kibana", "Kibana"),
			("apm", "APM"),
			("apm-agent", "APM Agent")
		}.ToFrozenDictionary(p => p.Item1, p => new Product { Id = p.Item1, DisplayName = p.Item2, VersioningSystem = stack });
		return new ConfigurationContext
		{
			Endpoints = new DocumentationEndpoints { Elasticsearch = ElasticsearchEndpoint.Default },
			ConfigurationFileProvider = new ConfigurationFileProvider(NullLoggerFactory.Instance, new ConfigurationFileSystem(fileSystem)),
			Catalog = new GlobalCatalog(
				versions,
				new ProductCatalog { Products = products },
				new LegacyUrlMappingCatalog { Mappings = [] }
			),
			SearchTuning = new SearchTuning { Synonyms = [], Rules = [], DiminishTerms = [] }
		};
	}
}

/// <summary>No environment variables and not CI.</summary>
internal sealed class FakeEnvironmentVariables : IEnvironmentVariables
{
	public string? GetEnvironmentVariable(string name) => null;

	public bool IsRunningOnCI => false;
}
