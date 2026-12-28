// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Collections.Concurrent;
using System.IO.Abstractions;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.Configuration.Assembler;
using Elastic.Documentation.Configuration.Loading;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.LinkIndex;
using Elastic.Documentation.Links;
using Elastic.Documentation.Publishing;
using Elastic.Documentation.Serialization;
using Microsoft.Extensions.Logging;

// ReSharper disable DuplicateItemInLoggerTemplate

namespace Elastic.Documentation.Assembler.Sourcing;

public class AssemblerRepositorySourcer(
	ILoggerFactory logFactory,
	AssembleContext context,
	Func<Repository, IDirectoryInfo, string>? currentCommit = null,
	IGitRepositoryFactory? gitFactory = null,
	ILinkIndexReader? linkIndexReader = null
)
{
	private const int MaxConcurrentClones = 32;
	private readonly IGitRepositoryFactory _gitFactory = gitFactory ?? new GitCommandLineRepositoryFactory(logFactory);
	private readonly ILogger<AssemblerRepositorySourcer> _logger = logFactory.CreateLogger<AssemblerRepositorySourcer>();

	private AssemblyConfiguration Configuration => context.Configuration;
	private PublishEnvironment PublishEnvironment => context.Environment;

	private RepositorySourcer RepositorySourcer =>
		new(logFactory, context.CheckoutDirectory, context.ReadFileSystem, context.Collector, _gitFactory);

	public CheckoutResult GetAll()
	{
		var fs = context.ReadFileSystem;
		var repositories = Configuration.AvailableRepositories;
		var checkouts = new List<Checkout>();
		var linkRegistrySnapshotPath = Path.Join(context.CheckoutDirectory.FullName, CheckoutResult.LinkRegistrySnapshotFileName);
		if (!fs.File.Exists(linkRegistrySnapshotPath))
			throw new FileNotFoundException("Link-index snapshot not found. Run the clone-all command first.", linkRegistrySnapshotPath);
		var linkRegistrySnapshotStr = fs.File.ReadAllText(linkRegistrySnapshotPath);
		var linkRegistry = LinkLoader.ReadRegistry(linkRegistrySnapshotStr, linkRegistrySnapshotPath);
		foreach (var repo in repositories.Values)
		{
			Paths.ValidateSinglePathSegment(repo.Name, nameof(repo.Name));
			var checkoutFolder = fs.DirectoryInfo.New(Path.Join(context.CheckoutDirectory.FullName, repo.Name));
			// if we are running locally, always allow repository path overrides. Otherwise, only for docs-builder.
			if (
				!string.IsNullOrWhiteSpace(repo.Path)
				&& (string.IsNullOrWhiteSpace(context.EnvironmentVariables.GetEnvironmentVariable("CI")) || repo.Name == "docs-builder")
			)
			{
				_logger.LogInformation(
					"{RepositoryName}: Using local override path for {RepositoryName} at {Path}",
					repo.Name,
					repo.Name,
					repo.Path
				);
				checkoutFolder = fs.DirectoryInfo.New(repo.Path);
			}
			var gitFacade = _gitFactory.Create(context.Collector, checkoutFolder, repo.CloneTimeout);
			if (!checkoutFolder.Exists)
			{
				context.Collector.EmitError(checkoutFolder.FullName, $"'{repo.Name}' does not exist in link index checkout directory");
				continue;
			}
			var head = currentCommit is null ? gitFacade.GetCurrentCommit() : currentCommit(repo, checkoutFolder);
			var checkout = new Checkout { Repository = repo, Directory = checkoutFolder, HeadReference = head };
			checkouts.Add(checkout);
		}
		return new CheckoutResult { Checkouts = checkouts, LinkRegistrySnapshot = linkRegistry };
	}

	public async Task<CheckoutResult> CloneAll(bool fetchLatest, bool assumeCloned, Cancel ctx = default)
	{
		_logger.LogInformation(
			"Cloning all repositories for environment {EnvironmentName} using '{ContentSourceStrategy}' content sourcing strategy",
			PublishEnvironment.Name,
			PublishEnvironment.ContentSource.ToStringFast(true)
		);
		var checkouts = new ConcurrentBag<Checkout>();

		var linkRegistry = await (linkIndexReader ?? Aws3LinkIndexReader.CreateAnonymous()).GetRegistry(ctx);

		// Full checkouts fetch whole repositories, so they start first: queued last they would be the tail of the step.
		var repositories = Configuration
			.AvailableRepositories
			.OrderBy(static r => r.Value.CheckoutStrategy == CheckoutStrategy.Full ? 0 : 1)
			.ToList();
		await Parallel.ForEachAsync(repositories, new ParallelOptions
		{
			CancellationToken = ctx,
			MaxDegreeOfParallelism = MaxConcurrentClones
		}, async (repo, c) =>
		{
			// Dedicated threads: the git processes block and their output readers need the thread pool, which
			// otherwise starves and stalls the first batch of repositories for seconds.
			await Task
				.Factory
				.StartNew(
					() =>
					{
						if (!linkRegistry.Repositories.TryGetValue(repo.Key, out var entry))
						{
							context.Collector.EmitError("", $"'{repo.Key}' does not exist in link index");
							return;
						}
						var branch = repo.Value.GetBranch(PublishEnvironment.ContentSource);
						var gitRef = branch;
						if (!fetchLatest)
						{
							if (!entry.TryGetValue(branch, out var entryInfo))
							{
								context.Collector.EmitError("", $"'{repo.Key}' does not have a '{branch}' entry in link index");
								return;
							}
							gitRef = entryInfo.GitReference;
						}

						var cloneInformation = RepositorySourcer.CloneRef(repo.Value, gitRef, fetchLatest, assumeCloned: assumeCloned);
						checkouts.Add(cloneInformation);
					},
					c,
					TaskCreationOptions.LongRunning,
					TaskScheduler.Default
				)
				.ConfigureAwait(false);
		}).ConfigureAwait(false);
		await context
			.WriteFileSystem
			.File
			.WriteAllTextAsync(
				Path.Join(context.CheckoutDirectory.FullName, CheckoutResult.LinkRegistrySnapshotFileName),
				LinkJson.Serialize(linkRegistry),
				ctx
			);
		return new CheckoutResult { Checkouts = checkouts, LinkRegistrySnapshot = linkRegistry };
	}

	public async Task WriteLinkRegistrySnapshot(LinkRegistry linkRegistrySnapshot, Cancel ctx = default) =>
		await context
			.WriteFileSystem
			.File
			.WriteAllTextAsync(
				context
					.WriteFileSystem
					.Path
					.Join(context.OutputWithPathPrefixDirectory.FullName, CheckoutResult.LinkRegistrySnapshotFileName),
				LinkJson.Serialize(linkRegistrySnapshot),
				ctx
			);
}

public class RepositorySourcer(
	ILoggerFactory logFactory,
	IDirectoryInfo checkoutDirectory,
	IFileSystem readFileSystem,
	IDiagnosticsCollector collector,
	IGitRepositoryFactory? gitFactory = null
)
{
	private const int MaxConcurrentClones = 32;
	private readonly IGitRepositoryFactory _gitFactory = gitFactory ?? new GitCommandLineRepositoryFactory(logFactory);
	private readonly ILogger<RepositorySourcer> _logger = logFactory.CreateLogger<RepositorySourcer>();

	// <summary>
	// Clones the repository to the checkout directory and checks out the specified git reference.
	// </summary>
	// <param name="repository">The repository to clone.</param>
	// <param name="gitRef">The git reference to check out. Branch, commit or tag</param>
	public Checkout CloneRef(
		Repository repository,
		string gitRef,
		bool pull = false,
		int attempt = 1,
		bool appendRepositoryName = true,
		bool assumeCloned = false
	)
	{
		if (appendRepositoryName)
			Paths.ValidateSinglePathSegment(repository.Name, nameof(repository.Name));
		var checkoutFolder = appendRepositoryName
			? readFileSystem.DirectoryInfo.New(Path.Join(checkoutDirectory.FullName, repository.Name))
			: checkoutDirectory;

		// if we are running locally, allow for repository path override
		if (!string.IsNullOrWhiteSpace(repository.Path))
		{
			var di = readFileSystem.DirectoryInfo.New(repository.Path);
			if (!di.Exists)
			{
				_logger.LogInformation(
					"{RepositoryName}: Can not find {RepositoryName}@{Commit} at local override path {CheckoutFolder}",
					repository.Name,
					repository.Name,
					gitRef,
					di.FullName
				);
				collector.EmitError("", $"Can not find  {repository.Name}@{gitRef} at local override path {di.FullName}");
				return new Checkout { Directory = di, HeadReference = "", Repository = repository };
			}
			checkoutFolder = di;
			assumeCloned = true;
			_logger.LogInformation(
				"{RepositoryName}: Using override path for {RepositoryName}@{Commit} at {CheckoutFolder}",
				repository.Name,
				repository.Name,
				gitRef,
				checkoutFolder.FullName
			);
		}

		var git = _gitFactory.Create(collector, checkoutFolder, repository.CloneTimeout);

		if (assumeCloned && checkoutFolder.Exists)
		{
			_logger.LogInformation(
				"{RepositoryName}: Assuming {RepositoryName}@{Commit} is already checked out to {CheckoutFolder}",
				repository.Name,
				repository.Name,
				gitRef,
				checkoutFolder.FullName
			);
			return new Checkout { Directory = checkoutFolder, HeadReference = git.GetCurrentCommit(), Repository = repository };
		}

		if (attempt > 3)
		{
			collector.EmitError("", $"Failed to clone repository {repository.Name}@{gitRef} after 3 attempts");
			return new Checkout { Directory = checkoutFolder, HeadReference = "", Repository = repository };
		}
		_logger.LogInformation(
			"{RepositoryName}: Cloning repository {RepositoryName}@{Commit} to {CheckoutFolder}",
			repository.Name,
			repository.Name,
			gitRef,
			checkoutFolder.FullName
		);
		if (!checkoutFolder.Exists)
		{
			checkoutFolder.Create();
			checkoutFolder.Refresh();
		}
		var isGitInitialized = GitInit(git, repository);
		string? head = null;
		if (isGitInitialized)
		{
			try
			{
				head = git.GetCurrentCommit();
			}
			catch (Exception e)
			{
				_logger.LogError(
					e,
					"{RepositoryName}: Failed to acquire current commit, falling back to recreating from scratch",
					repository.Name
				);
				checkoutFolder.Delete(true);
				checkoutFolder.Refresh();
				return CloneRef(repository, gitRef, pull, attempt + 1, appendRepositoryName, assumeCloned);
			}
		}
		// Repository already checked out the same commit
		if (head != null && head == gitRef)
			// nothing to do, already at the right commit
			_logger.LogInformation("{RepositoryName}: HEAD already at {GitRef}", repository.Name, gitRef);
		else
		{
			if (!FetchAndCheckout(git, repository, gitRef))
			{
				_logger.LogError(
					"{RepositoryName}: Fetch failed for {GitRef}, falling back to recreating from scratch",
					repository.Name,
					gitRef
				);
				checkoutFolder.Delete(true);
				checkoutFolder.Refresh();
				return CloneRef(repository, gitRef, pull, attempt + 1, appendRepositoryName, assumeCloned);
			}
			if (!pull)
			{
				return new Checkout { Directory = checkoutFolder, HeadReference = git.GetCurrentCommit(), Repository = repository, };
			}
			if (!git.Pull(gitRef))
			{
				_logger.LogError(
					"{RepositoryName}: Pull failed for {GitRef} from {Path}, falling back to recreating from scratch",
					repository.Name,
					gitRef,
					checkoutFolder.FullName
				);
				checkoutFolder.Delete(true);
				checkoutFolder.Refresh();
				return CloneRef(repository, gitRef, pull, attempt + 1, appendRepositoryName, assumeCloned);
			}
		}

		return new Checkout { Directory = checkoutFolder, HeadReference = git.GetCurrentCommit(), Repository = repository, };
	}

	/// <summary>
	/// Initializes the git repository if it is not already initialized.
	/// Returns true if the repository was already initialized.
	/// </summary>
	private static bool GitInit(IGitRepository git, Repository repository)
	{
		var isGitAlreadyInitialized = git.IsInitialized();
		if (isGitAlreadyInitialized)
			return true;
		git.Init();
		git.GitAddOrigin(repository.Origin);
		return false;
	}

	private static bool FetchAndCheckout(IGitRepository git, Repository repository, string gitRef)
	{
		// A partial checkout keeps a few folders of a repository, so it fetches no file contents up front: the checkout
		// below fetches those of the sparse paths. A large repository is a few hundred MB of files the build never reads.
		if (!git.Fetch(gitRef, omitBlobs: repository.CheckoutStrategy == CheckoutStrategy.Partial))
			return false;
		switch (repository.CheckoutStrategy)
		{
			case CheckoutStrategy.Full:
				git.DisableSparseCheckout();
				break;
			case CheckoutStrategy.Partial:
				git.EnableSparseCheckout(repository.SparsePaths);
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(repository), repository.CheckoutStrategy, null);
		}
		git.Checkout(gitRef);
		return true;
	}
}

public record CheckoutResult
{
	public static string LinkRegistrySnapshotFileName => "link-index.snapshot.json";
	public required LinkRegistry LinkRegistrySnapshot { get; init; }
	public required IReadOnlyCollection<Checkout> Checkouts { get; init; }
}
