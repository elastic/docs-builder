// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Microsoft.Extensions.Logging.Abstractions;

namespace Mcp.Remote.Tests;

/// <summary>The versions catalog the MCP server gets from its embedded configuration.</summary>
public static class EmbeddedVersions
{
	public static VersioningSystemCatalog Catalog { get; } = Load();

	private static VersioningSystemCatalog Load()
	{
		using var provider = new ConfigurationFileProvider(
			NullLoggerFactory.Instance,
			new ConfigurationFileSystem(),
			configurationSource: ConfigurationSource.Embedded
		);
		return CatalogLoader.Load(provider).OrThrow().VersioningSystems;
	}
}
