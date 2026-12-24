// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links.CrossLinks;
using Elastic.Documentation.Services;
using Microsoft.Extensions.Logging;

namespace Elastic.Documentation.Links.InboundLinks;

public class LinkIndexService(
	ILoggerFactory logFactory,
	IFileSystem fileSystem,
	ILinkIndexReader? linkIndexReader = null,
	IEnvironmentVariables? environment = null,
	ApplicationDataFileSystem? applicationData = null
) : IService
{
	private readonly ILogger _logger = logFactory.CreateLogger<LinkIndexService>();
	private readonly ILinkIndexReader _linkIndexProvider = linkIndexReader ?? Aws3LinkIndexReader.CreateAnonymous();

	private sealed record RepositoryFilter
	{
		public string? LinksTo { get; init; }
		public string? LinksFrom { get; init; }

		public static RepositoryFilter None => new();
	}

	private sealed record LinkCheck(
		IDiagnosticsCollector Collector,
		FetchedCrossLinks CrossLinks,
		CrossLinkResolver Resolver,
		RepositoryFilter Filter
	);

	public async Task<bool> CheckAll(IDiagnosticsCollector collector, Cancel ctx)
	{
		var fetcher = new LinksIndexCrossLinkFetcher(logFactory, _linkIndexProvider, applicationData);
		var crossLinks = await fetcher.FetchCrossLinks(ctx);
		var resolver = new CrossLinkResolver(crossLinks);

		return ValidateCrossLinks(collector, crossLinks, resolver, RepositoryFilter.None);
	}

	public async Task<bool> CheckRepository(IDiagnosticsCollector collector, string? toRepository, string? fromRepository, Cancel ctx)
	{
		var root = fileSystem.DirectoryInfo.New(Paths.WorkingDirectoryRoot.FullName);
		if (fromRepository == null && toRepository == null)
		{
			fromRepository ??= GitCheckoutInformationFactory.Create(
				root,
				fileSystem,
				logFactory.CreateLogger(nameof(GitCheckoutInformation))
			).RepositoryName;
			if (fromRepository == null)
				throw new Exception("Unable to determine repository name");
		}
		var fetcher = new LinksIndexCrossLinkFetcher(logFactory, _linkIndexProvider, applicationData);
		var crossLinks = await fetcher.FetchCrossLinks(ctx);
		var resolver = new CrossLinkResolver(crossLinks);
		var filter = new RepositoryFilter { LinksTo = toRepository, LinksFrom = fromRepository };

		return ValidateCrossLinks(collector, crossLinks, resolver, filter);
	}

	public async Task<bool> CheckWithLocalLinksJson(
		IDiagnosticsCollector collector,
		string? file = null,
		string? path = null,
		Cancel ctx = default
	)
	{
		file ??= ".artifacts/docs/html/links.json";
		var root = !string.IsNullOrEmpty(path)
			? fileSystem.DirectoryInfo.New(path)
			: fileSystem.DirectoryInfo.New(Paths.WorkingDirectoryRoot.FullName);
		var repository = GitCheckoutInformationFactory.Create(
			root,
			fileSystem,
			logFactory.CreateLogger(nameof(GitCheckoutInformation))
		).RepositoryName
			?? throw new Exception("Unable to determine repository name");

		var localLinksJson = fileSystem.FileInfo.New(Path.Join(root.FullName, file));

		var runningOnCi =
			!string.IsNullOrEmpty((environment ?? SystemEnvironmentVariables.Instance).GetEnvironmentVariable("GITHUB_ACTIONS"));
		if (runningOnCi && !localLinksJson.Exists)
		{
			_logger.LogInformation("Running on CI after a build that produced no {File}, skipping the validation", localLinksJson.FullName);
			return true;
		}
		if (runningOnCi && !Paths.TryFindDocsFolderFromRoot(fileSystem, root, out _, out _))
		{
			_logger.LogInformation("Running on CI, {Directory} has no documentation, skipping the validation", root.FullName);
			return true;
		}

		if (!fileSystem.File.Exists(localLinksJson.FullName))
		{
			collector.EmitError(localLinksJson.FullName, "Unable to find local links");
			return false;
		}

		_logger.LogInformation("Validating {File} in {Directory}", file, root.FullName);
		var fetcher = new LinksIndexCrossLinkFetcher(logFactory, _linkIndexProvider, applicationData);
		var crossLinks = await fetcher.FetchCrossLinks(ctx);
		var resolver = new CrossLinkResolver(crossLinks);

		_logger.LogInformation("Checking '{Repository}' with local '{LocalLinksJson}'", repository, localLinksJson);

		try
		{
			var json = await fileSystem.File.ReadAllTextAsync(localLinksJson.FullName, ctx);
			var localLinkReference = LinkLoader.ReadManifest(json, localLinksJson.FullName);
			crossLinks = resolver.UpdateLinkReference(repository, localLinkReference);
		}
		catch (Exception e)
		{
			_logger.LogError(e, "Failed to read {LocalLinksJson}", localLinksJson);
			throw;
		}

		_logger.LogInformation(
			"Validating all cross links to {Repository}:// from all repositories published to link-index.json",
			repository
		);
		var filter = new RepositoryFilter { LinksTo = repository };

		return ValidateCrossLinks(collector, crossLinks, resolver, filter);
	}

	private bool ValidateCrossLinks(
		IDiagnosticsCollector collector,
		FetchedCrossLinks crossLinks,
		CrossLinkResolver resolver,
		RepositoryFilter filter
	)
	{
		var check = new LinkCheck(collector, crossLinks, resolver, filter);
		foreach (var (repository, linkReference) in crossLinks.LinkReferences)
		{
			if (!string.IsNullOrEmpty(filter.LinksTo))
				_logger.LogInformation("Validating '{CurrentRepository}://' links in {TargetRepository}", filter.LinksTo, repository);
			else if (!string.IsNullOrEmpty(filter.LinksFrom))
			{
				if (repository != filter.LinksFrom)
					continue;
				_logger.LogInformation("Validating cross_links from {TargetRepository}", filter.LinksFrom);
			}
			else
				_logger.LogInformation("Validating all cross_links in {Repository}", repository);

			foreach (var crossLink in linkReference.CrossLinks)
				ValidateLink(check, repository, new Uri(crossLink), $"'elastic/{repository}' links to unknown file: ");

			// a redirect into another repository breaks when its target goes away, whether or not the repository lists it under cross_links
			var listed = linkReference.CrossLinks.ToHashSet(StringComparer.Ordinal);
			foreach (var (source, target) in LinkManifestConstraints.RedirectTargets(linkReference))
			{
				if (!LinkManifestConstraints.IsCrossRepositoryTarget(target, out var uri) || listed.Contains(target))
					continue;
				ValidateLink(check, repository, uri, $"'elastic/{repository}' redirects '{source}' to unknown file: ");
			}
		}

		return collector.Errors == 0;
	}

	private static void ValidateLink(LinkCheck check, string repository, Uri uri, string unknownFilePrefix)
	{
		var (collector, crossLinks, resolver, filter) = check;
		// if we are filtering, we only want errors from inbound links to a certain repository
		if (filter.LinksTo != null && uri.Scheme != filter.LinksTo)
			return;

		var linksJson = $"https://elastic-docs-link-index.s3.us-east-2.amazonaws.com/elastic/{uri.Scheme}/main/links.json";
		if (crossLinks.LinkIndexEntries.TryGetValue(uri.Scheme, out var linkIndexEntry))
			linksJson = $"https://elastic-docs-link-index.s3.us-east-2.amazonaws.com/{linkIndexEntry.Path}";

		var resolution = resolver.Resolve(uri);
		if (resolution.ResolvedUri() is not null)
			return;

		var s = resolution.ToDiagnosticMessage(uri);
		if (s.Contains("is not a valid link in the"))
			collector.EmitError(linksJson, (unknownFilePrefix + s).Replace("is not a valid link in the", "in the"));
		else
			collector.EmitError(repository, s);
	}
}
