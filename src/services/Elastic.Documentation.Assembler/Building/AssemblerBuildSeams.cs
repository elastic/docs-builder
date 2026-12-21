// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.ApiExplorer.Model;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Navigation.Assembler;
using Elastic.Documentation.Publishing;

namespace Elastic.Documentation.Assembler.Building;

/// <summary>
/// What <see cref="AssemblerBuildService"/> reaches outside its file system: the link index, the application data
/// cache, the release notes CDN, the OpenAPI specs, git and the checkout and output folders. Each member that is left out keeps the
/// CLI's behaviour; a test sets them to run the whole build in memory.
/// </summary>
public sealed record AssemblerBuildSeams
{
	/// <summary>Serves the link index registry and the <c>links.json</c> of each repository. Defaults to the anonymous S3 reader.</summary>
	public ILinkIndexReader? LinkIndexReader { get; init; }

	/// <summary>Where the fetched <c>links.json</c> files are cached. Defaults to the physical application data folder.</summary>
	public ApplicationDataFileSystem? ApplicationData { get; init; }

	/// <summary>Serves the release notes CDN. Defaults to the shared <see cref="HttpClient"/> of the CDN fetcher.</summary>
	public HttpMessageHandler? ReleaseNotesHandler { get; init; }

	/// <summary>Reads the OpenAPI version index and the specs. Defaults to the public CloudFront distribution; the build does not dispose a client it is given.</summary>
	public VersionIndexClient? VersionIndexClient { get; init; }

	/// <summary>The commit a checkout is at. Defaults to <c>git rev-parse HEAD</c> in the checkout folder.</summary>
	public Func<Repository, IDirectoryInfo, string>? CurrentCommit { get; init; }

	/// <summary>The folder the repositories are checked out in. Defaults to the one below the application data folder.</summary>
	public string? CheckoutDirectory { get; init; }

	/// <summary>The folder the site is written to. Defaults to <c>.artifacts/assembly</c> below the working directory.</summary>
	public string? OutputDirectory { get; init; }

	/// <summary>Receives the site navigation as soon as it exists, for a test or a fake world that snapshots it. The build service itself does not return it.</summary>
	public Action<SiteNavigation>? NavigationBuilt { get; init; }
}
