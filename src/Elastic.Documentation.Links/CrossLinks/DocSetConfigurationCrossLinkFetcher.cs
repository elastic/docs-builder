// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Frozen;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Builder;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.DocumentationSets;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.LinkIndex;
using Microsoft.Extensions.Logging;

namespace Elastic.Documentation.Links.CrossLinks;

/// Fetches cross-links from all the declared repositories in the docset.yml configuration see <see cref="ConfigurationFile"/>
public class DocSetConfigurationCrossLinkFetcher(
	ILoggerFactory logFactory,
	ConfigurationFile configuration,
	ILinkIndexReader? linkIndexProvider = null,
	ILinkIndexReader? codexLinkIndexReader = null,
	ApplicationDataFileSystem? fileSystem = null
) : CrossLinkFetcher(logFactory, linkIndexProvider ?? Aws3LinkIndexReader.CreateAnonymous(), fileSystem)
{
	private readonly ILogger _logger = logFactory.CreateLogger(nameof(DocSetConfigurationCrossLinkFetcher));
	private readonly ILinkIndexReader? _codexReader = codexLinkIndexReader;

	public override async Task<FetchedCrossLinks> FetchCrossLinks(Cancel ctx)
	{
		Logger.LogInformation("Fetching cross-links for all repositories defined in docset.yml");
		var linkReferences = new Dictionary<string, LinkManifest>();
		var linkIndexEntries = new Dictionary<string, LinkRegistryEntry>();
		var registryUrlsByRepository = new Dictionary<string, string>();
		var registryByRepository = new Dictionary<string, DocSetRegistry>();
		var fetchFailures = new Dictionary<string, CrossLinkFetchFailure>();
		var codexRepositories = new HashSet<string>();
		var declaredRepositories = new HashSet<string>();

		var publicReader = linkIndexProvider ?? Aws3LinkIndexReader.CreateAnonymous();
		var useDualRegistry = configuration.Registry != DocSetRegistry.Public && _codexReader is not null;

		// Fetch each registry once up front so per-repository lookups don't trigger N S3 round-trips.
		var publicRegistry = await FetchRegistryAsync(publicReader, ctx);
		var codexRegistry = useDualRegistry ? await FetchRegistryAsync(_codexReader!, ctx) : default;

		foreach (var entry in configuration.CrossLinkEntries)
		{
			if (!declaredRepositories.Add(entry.Repository))
			{
				_logger.LogWarning(
					"Repository '{Repository}' is declared more than once under cross_links. Using the first entry.",
					entry.Repository
				);
				continue;
			}

			registryByRepository[entry.Repository] = entry.Registry;
			var isCodexEntry = useDualRegistry && entry.Registry != DocSetRegistry.Public;
			var reader = isCodexEntry ? _codexReader! : publicReader;
			var registry = isCodexEntry ? codexRegistry : publicRegistry;
			registryUrlsByRepository[entry.Repository] = reader.RegistryUrl;

			if (isCodexEntry)
				_ = codexRepositories.Add(entry.Repository);

			// One repository never stops the others: its failure is recorded against it and the loop goes on.
			switch (registry)
			{
				case Failed registryFailed:
					fetchFailures[entry.Repository] = new RegistryUnavailable(registryFailed.Reason);
					break;
				case Fetched<LinkRegistry> { Value: var linkRegistry }:
					switch (await FetchRepositoryLinksAsync(reader, linkRegistry, entry.Repository, ctx))
					{
						case Fetched<RepositoryLinks> { Value: var links }:
							linkReferences.Add(entry.Repository, links.Manifest);
							linkIndexEntries.Add(entry.Repository, links.Entry);
							break;
						case NotFound notFound:
							fetchFailures[entry.Repository] = new RepositoryUnavailable(notFound.Description);
							break;
						case Failed failed:
							fetchFailures[entry.Repository] = new RepositoryUnavailable(failed.Reason);
							break;
					}
					break;
			}

			if (!linkReferences.ContainsKey(entry.Repository))
				linkReferences.Add(entry.Repository, LinkManifest.Empty(entry.Repository));
		}

		RecordRegistryHints(
			publicRegistry is Fetched<LinkRegistry> { Value: var publicLinks } ? publicLinks : null,
			publicReader.RegistryUrl,
			[.. declaredRepositories.Except(codexRepositories)]
		);
		if (useDualRegistry)
			RecordRegistryHints(
				codexRegistry is Fetched<LinkRegistry> { Value: var codexLinks } ? codexLinks : null,
				_codexReader!.RegistryUrl,
				codexRepositories
			);

		return new FetchedCrossLinks
		{
			DeclaredRepositories = declaredRepositories,
			LinkReferences = linkReferences.ToFrozenDictionary(),
			LinkIndexEntries = linkIndexEntries.ToFrozenDictionary(),
			RegistryUrlsByRepository = registryUrlsByRepository.ToFrozenDictionary(),
			RegistryByRepository = registryByRepository.ToFrozenDictionary(),
			CodexRepositories = codexRepositories.Count > 0 ? codexRepositories.ToFrozenSet() : null,
			FetchFailures = fetchFailures.ToFrozenDictionary(),
			LinkHints = CollectedLinkHints,
		};
	}

	private readonly record struct RepositoryLinks(LinkManifest Manifest, LinkRegistryEntry Entry);

	/// <summary>The link index registry of <paramref name="reader"/>: a <see cref="Failed"/> result names the cause, and no repository of that registry loads.</summary>
	private async Task<FetchResult<LinkRegistry>> FetchRegistryAsync(ILinkIndexReader reader, Cancel ctx)
	{
		try
		{
			return new Fetched<LinkRegistry>(await reader.GetRegistry(ctx));
		}
		catch (OperationCanceledException)
		{
			throw;
		}
		catch (Exception ex)
		{
			_logger.LogWarning(ex, "Failed to fetch link index registry from {RegistryUrl}", reader.RegistryUrl);
			return new Failed(ex.Message);
		}
	}

	/// <summary>
	/// The links of one repository: <see cref="NotFound"/> when the registry has no entry for it, <see cref="Failed"/> when its entry or its
	/// <c>links.json</c> could not be read.
	/// </summary>
	private async Task<FetchResult<RepositoryLinks>> FetchRepositoryLinksAsync(
		ILinkIndexReader reader,
		LinkRegistry registry,
		string repository,
		Cancel ctx
	)
	{
		if (!registry.Repositories.TryGetValue(repository, out var repoBranches))
		{
			var description = $"Repository {repository} not found in link index";
			_logger.LogWarning(
				"Error fetching link data for repository '{Repository}'. Cross-links to this repository may not resolve correctly. {Reason}",
				repository,
				description
			);
			return new NotFound(description);
		}

		try
		{
			var linkIndexEntry = GetNextContentSourceLinkIndexEntry(repoBranches, repository);
			var linkReference = await FetchLinkIndexEntryFromReader(reader, repository, linkIndexEntry, ctx);
			return new Fetched<RepositoryLinks>(new RepositoryLinks(linkReference, linkIndexEntry));
		}
		catch (Exception ex) when (ex is not OperationCanceledException)
		{
			_logger.LogWarning(
				ex,
				"Error fetching link data for repository '{Repository}'. Cross-links to this repository may not resolve correctly.",
				repository
			);
			return new Failed(ex.Message);
		}
	}
}
