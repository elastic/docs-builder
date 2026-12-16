// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links.CrossLinks;

namespace Elastic.Documentation.Assembler;

/// <summary>
/// What an assembler build reads from outside the process. The CLI uses <see cref="Production"/>; a test supplies readers and
/// handlers that serve the same content from memory.
/// </summary>
public sealed record AssemblerExternalSources
{
	/// <summary>The public link registry the cross links are read from.</summary>
	public required ILinkIndexReader LinkIndex { get; init; }

	/// <summary>Where fetched <c>links.json</c> files are cached. Null is the application data folder on disk.</summary>
	public ApplicationDataFileSystem? LinkCache { get; init; }

	/// <summary>Serves the changelog CDN. Null is the network.</summary>
	public HttpMessageHandler? ChangelogHandler { get; init; }

	/// <summary>Reads the OpenAPI version index. Null is the public index.</summary>
	public Elastic.ApiExplorer.Model.VersionIndexClient? VersionIndex { get; init; }

	/// <summary>Reads and clones the repositories. Null runs the git command line.</summary>
	public Sourcing.IGitRepositoryFactory? Git { get; init; }

	public static AssemblerExternalSources Production() => new() { LinkIndex = Aws3LinkIndexReader.CreateAnonymous() };
}
