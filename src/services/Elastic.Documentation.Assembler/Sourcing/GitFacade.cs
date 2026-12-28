// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using Elastic.Documentation.Diagnostics;
using Elastic.Documentation.ExternalCommands;
using Microsoft.Extensions.Logging;

namespace Elastic.Documentation.Assembler.Sourcing;

public interface IGitRepository
{
	void Init();
	string GetCurrentCommit();
	void GitAddOrigin(string origin);
	bool IsInitialized();
	bool Pull(string branch);
	/// <param name="reference">The commit or branch to fetch, one commit deep.</param>
	/// <param name="omitBlobs">Fetch trees and commits only; the files a checkout needs are fetched when it checks them out.</param>
	bool Fetch(string reference, bool omitBlobs = false);
	void EnableSparseCheckout(string[] folders);
	void DisableSparseCheckout();
	void Checkout(string reference);
}

/// <summary>Creates the git repository of a working directory. A test supplies a factory whose repositories write fake content instead of running git.</summary>
public interface IGitRepositoryFactory
{
	IGitRepository Create(IDiagnosticsCollector collector, IDirectoryInfo workingDirectory, TimeSpan? cloneTimeout = null);
}

/// <summary>The factory of <see cref="SingleCommitOptimizedGitRepository"/>, which runs the git command line.</summary>
public sealed class GitCommandLineRepositoryFactory(ILoggerFactory logFactory) : IGitRepositoryFactory
{
	public IGitRepository Create(IDiagnosticsCollector collector, IDirectoryInfo workingDirectory, TimeSpan? cloneTimeout = null) =>
		new SingleCommitOptimizedGitRepository(logFactory, collector, workingDirectory, cloneTimeout);
}

// This git repository implementation is optimized for pull and fetching single commits.
// It uses `git pull --depth 1` and `git fetch --depth 1` to minimize the amount of data transferred.
public class SingleCommitOptimizedGitRepository(
	ILoggerFactory logFactory,
	IDiagnosticsCollector collector,
	IDirectoryInfo workingDirectory,
	TimeSpan? cloneTimeout = null
) : ExternalCommandExecutor(collector, workingDirectory), IGitRepository
{
	private static readonly Dictionary<string, string> EnvironmentVars = new()
	{
		// Disable git editor prompts:
		// There are cases where `git pull` would prompt for an editor to write a commit message.
		// This env variable prevents that.
		{
			"GIT_EDITOR",
			"true"
		}
	};

	// Network-bound operations retry up to 3 times with exponential back-off.
	// Each attempt is bounded by the per-repo clone_timeout (default: CI ? 10min : unbounded).
	// CloneRef wraps Fetch with up to 3 wipe-and-reclone passes, so the realistic worst case is
	// 3 × 3 = 9 fetch invocations, each bounded by the per-attempt timeout.
	private readonly RetryPolicy _networkRetry = new(
		MaxAttempts: 3,
		BaseDelay: TimeSpan.FromSeconds(5),
		AttemptTimeout: cloneTimeout ?? GitTimeouts.CiDefault
	);

	/// <inheritdoc />
	protected override ILogger Logger { get; } = logFactory.CreateLogger<SingleCommitOptimizedGitRepository>();

	protected override void OnBeforeRetry() =>
		GitLocks.ClearStale(
			WorkingDirectory.FileSystem,
			WorkingDirectory.FullName,
			f => Logger.LogWarning("{RepositoryName}: Removed stale git lock file {LockFile}", WorkingDirectory.Name, f)
		);

	public string GetCurrentCommit() => Capture("git", "rev-parse", "HEAD");

	public void Init() => ExecIn(EnvironmentVars, "git", "init");
	public bool IsInitialized() =>
		WorkingDirectory.FileSystem.Directory.Exists(WorkingDirectory.FileSystem.Path.Join(WorkingDirectory.FullName, ".git"));
	public bool Pull(string branch) =>
		ExecInWithRetry(
			EnvironmentVars,
			_networkRetry,
			"git",
			"pull",
			"--depth",
			"1",
			"--allow-unrelated-histories",
			"--no-ff",
			"origin",
			branch
		);
	public bool Fetch(string reference, bool omitBlobs = false)
	{
		var args = new List<string>
		{
			"fetch",
			"--no-tags",
			"--prune",
			"--no-recurse-submodules",
			"--depth",
			"1"
		};
		if (omitBlobs)
			args.Add("--filter=blob:none");
		args.Add("origin");
		args.Add(reference);
		return ExecInWithRetry(EnvironmentVars, _networkRetry, "git", [.. args]);
	}

	public void EnableSparseCheckout(string[] folders) =>
		ExecIn(EnvironmentVars, "git", ["sparse-checkout", "set", "--no-cone", .. folders]);

	public void DisableSparseCheckout() => ExecIn(EnvironmentVars, "git", "sparse-checkout", "disable");
	public void Checkout(string reference) => ExecIn(EnvironmentVars, "git", "checkout", "--force", reference);

	public void GitAddOrigin(string origin) => ExecIn(EnvironmentVars, "git", "remote", "add", "origin", origin);
}
