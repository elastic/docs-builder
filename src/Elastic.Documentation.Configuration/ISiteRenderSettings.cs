// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation.Catalog;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.FileSystems;

namespace Elastic.Documentation.Configuration;

/// <summary>
/// What a page needs to know about the site it is rendered into: where it is served from, how it is indexed,
/// which features are on and which file systems it reads and writes. A <see cref="BuildContext"/> implements it
/// for builds; <see cref="SiteRenderSettings"/> builds one without a docset, a catalog or any configuration files.
/// </summary>
public interface ISiteRenderSettings
{
	BuildType BuildType { get; }

	/// <summary>The assembler environment the site publishes to; null for isolated builds and production.</summary>
	string? EnvironmentName { get; }

	/// <summary>The origin the site is served from (assembler builds only), unlike <see cref="CanonicalBaseUrl"/>.</summary>
	Uri? PublicBaseUrl { get; }

	Uri? CanonicalBaseUrl { get; }

	/// <summary>Empty, or a path that starts with <c>/</c> and has no trailing <c>/</c>.</summary>
	string? UrlPathPrefix { get; }

	bool AllowIndexing { get; }

	GoogleTagManagerConfiguration GoogleTagManager { get; }

	OptimizelyConfiguration Optimizely { get; }

	GitCheckoutInformation Git { get; }

	FeatureFlags Features { get; }

	VersioningSystemCatalog VersioningSystems { get; }

	IDocumentationFileSystem ReadFileSystem { get; }

	DocumentationWriteFileSystem WriteFileSystem { get; }

	IDirectoryInfo OutputDirectory { get; }
}

/// <summary>Render settings held as plain values, for pages built outside a documentation set.</summary>
public sealed record SiteRenderSettings : ISiteRenderSettings
{
	public required DocumentationFileSystem FileSystem { get; init; }
	public required FeatureFlags Features { get; init; }
	public required VersioningSystemCatalog VersioningSystems { get; init; }
	public BuildType BuildType { get; init; } = BuildType.Isolated;
	public string? EnvironmentName { get; init; }
	public Uri? PublicBaseUrl { get; init; }
	public Uri? CanonicalBaseUrl { get; init; }
	public string? UrlPathPrefix { get => string.IsNullOrWhiteSpace(field) ? "" : $"/{field.Trim('/')}"; init; }
	public bool AllowIndexing { get; init; }
	public GoogleTagManagerConfiguration GoogleTagManager { get; init; } = new() { Enabled = false };
	public OptimizelyConfiguration Optimizely { get; init; } = new() { Enabled = false };

	public GitCheckoutInformation Git => FileSystem.Paths.Git;
	public IDocumentationFileSystem ReadFileSystem => FileSystem.Read;
	public DocumentationWriteFileSystem WriteFileSystem => FileSystem.Write;
	public IDirectoryInfo OutputDirectory => FileSystem.Paths.OutputDirectory;
}
