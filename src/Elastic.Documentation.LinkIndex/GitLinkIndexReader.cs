// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions;
using System.Text.RegularExpressions;
using Elastic.Documentation;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.ExternalCommands;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.Links;
using Nullean.ScopedFileSystem;
using ProcNet;

namespace Elastic.Documentation.LinkIndex;

/// <summary>
/// Reads the link index from a cloned git repository (elastic/codex-link-index).
/// Uses local SSH credentials for cloning, enabling private access without S3.
/// </summary>
public partial class GitLinkIndexReader : ILinkIndexReader, IDisposable
{
	private const string LinkIndexOrigin = "elastic/codex-link-index";
	private static readonly string CloneDirectory = Path.Join(Paths.ApplicationData.FullName, "codex-link-index");

	private static readonly Dictionary<string, string> GitEnvironmentVars = new() { { "GIT_EDITOR", "true" } };

	// Fetch retries up to 3 times with exponential back-off, each bounded by the CI default timeout.
	private static readonly RetryPolicy FetchRetry = new(
		MaxAttempts: 3,
		BaseDelay: TimeSpan.FromSeconds(5),
		AttemptTimeout: GitTimeouts.CiDefault
	);

	private readonly string _environment;
	private readonly IFileSystem _fileSystem;
	private readonly IEnvironmentVariables _environmentVariables;
	private readonly bool _skipFetch;
	private readonly SemaphoreSlim _cloneLock = new(1, 1);
	private bool _ensuredClone;

	public GitLinkIndexReader(
		string environment,
		ApplicationDataFileSystem? fileSystem = null,
		bool skipFetch = false,
		IEnvironmentVariables? environmentVariables = null
	)
	{
		if (string.IsNullOrWhiteSpace(environment))
			throw new ArgumentException(
				"Environment must be specified in the codex configuration (e.g., 'internal', 'security').",
				nameof(environment)
			);

		_environment = environment;
		_fileSystem = fileSystem ?? new ApplicationDataFileSystem();
		_skipFetch = skipFetch;
		_environmentVariables = environmentVariables ?? SystemEnvironmentVariables.Instance;
	}

	/// <inheritdoc />
	public void Dispose()
	{
		_cloneLock.Dispose();
		GC.SuppressFinalize(this);
	}

	public string RegistryUrl => "https://github.com/elastic/codex-link-index";

	private bool HasToken => !string.IsNullOrEmpty(_environmentVariables.GetEnvironmentVariable("GITHUB_TOKEN"));

	private static void EnsureSafeRelativePath(string value, string paramName)
	{
		if (Path.IsPathRooted(value))
			throw new ArgumentException($"'{paramName}' must be a relative path.", paramName);
		var root = Path.GetFullPath(CloneDirectory + Path.DirectorySeparatorChar);
		var normalized = Path.GetFullPath(Path.Join(CloneDirectory, value));
		if (!normalized.StartsWith(root, StringComparison.Ordinal))
			throw new ArgumentException($"'{paramName}' contains invalid traversal segments.", paramName);
	}

	/// <inheritdoc />
	public async Task<LinkRegistry> GetRegistry(Cancel cancellationToken = default)
	{
		await EnsureCloneAsync(cancellationToken);
		EnsureSafeRelativePath(_environment, nameof(_environment));
		var registryPath = Path.Join(CloneDirectory, _environment, "link-index.json");
		if (!_fileSystem.File.Exists(registryPath))
			throw new FileNotFoundException(
				$"Link index registry not found at {registryPath}. Ensure the codex-link-index repository has {_environment}/link-index.json."
			);

		var json = await _fileSystem.File.ReadAllTextAsync(registryPath, cancellationToken);
		return LinkRegistry.Deserialize(json);
	}

	/// <inheritdoc />
	public async Task<RepositoryLinks> GetRepositoryLinks(string key, Cancel cancellationToken = default)
	{
		await EnsureCloneAsync(cancellationToken);
		EnsureSafeRelativePath(key, nameof(key));
		var linksPath = Path.Join(CloneDirectory, key);
		if (!_fileSystem.File.Exists(linksPath))
			throw new FileNotFoundException($"Repository links not found at {linksPath}.");

		var json = await _fileSystem.File.ReadAllTextAsync(linksPath, cancellationToken);
		return RepositoryLinks.Deserialize(json);
	}

	private async Task EnsureCloneAsync(Cancel cancellationToken)
	{
		await _cloneLock.WaitAsync(cancellationToken);
		try
		{
			if (_ensuredClone)
				return;

			var gitDir = Path.Join(CloneDirectory, ".git");
			if (_skipFetch)
			{
				if (!_fileSystem.Directory.Exists(gitDir))
					throw new InvalidOperationException(
						$"Codex link index not found at {CloneDirectory}. Run 'docs-builder codex clone' first."
					);
				_ensuredClone = true;
				return;
			}

			var cloneDir = _fileSystem.DirectoryInfo.New(CloneDirectory);
			var gitUrl = GetCodexLinkIndexGitUrl();

			if (!_fileSystem.Directory.Exists(gitDir))
			{
				if (!cloneDir.Exists)
					cloneDir.Create();
				RunGit(CloneDirectory, "init");
				RunGit(CloneDirectory, "remote", "add", "origin", gitUrl);
			}

			RunGitWithRetry(CloneDirectory, FetchRetry, "fetch", "--no-tags", "--prune", "--depth", "1", "origin", "HEAD");
			RunGit(CloneDirectory, "checkout", "--force", "FETCH_HEAD");

			_ensuredClone = true;
		}
		finally
		{
			_ = _cloneLock.Release();
		}
	}

	private string GetCodexLinkIndexGitUrl()
	{
		if (_environmentVariables.IsRunningOnCI)
		{
			var token = _environmentVariables.GetEnvironmentVariable("GITHUB_TOKEN");
			return !string.IsNullOrEmpty(token)
				? $"https://oauth2:{token}@github.com/{LinkIndexOrigin}.git"
				: $"https://github.com/{LinkIndexOrigin}.git";
		}

		return $"git@github.com:{LinkIndexOrigin}.git";
	}

	/// <summary>
	/// Runs a git command with a retry policy. Throws <see cref="InvalidOperationException"/> on exhaustion.
	/// </summary>
	private void RunGitWithRetry(string workingDirectory, RetryPolicy policy, params string[] args)
	{
		var failure = CommandRetry.Invoke(policy, invoke: () => ExecGit(
			workingDirectory,
			args,
			policy.AttemptTimeout
		), delay: d => Thread.Sleep(d), onRetry: f =>
		{
			GitLocks.ClearStale(
				_fileSystem,
				workingDirectory,
				l => Console.Error.WriteLine($"[git {string.Join(" ", args)}] Removed stale lock file {l}")
			);
			Console.Error.WriteLine($"[git {string.Join(" ", args)}] {f}; retrying…");
		});

		if (failure is not null)
			throw new InvalidOperationException(
				DescribeGitFailure(
					$"Git command failed after {policy.MaxAttempts} attempts (last: {failure.Value}).",
					_environmentVariables.IsRunningOnCI,
					HasToken
				)
			);
	}

	/// <summary>
	/// Runs a single git command with no retry. Throws <see cref="InvalidOperationException"/> on failure.
	/// </summary>
	private void RunGit(string workingDirectory, params string[] args)
	{
		int exitCode;
		try
		{
			exitCode = ExecGit(workingDirectory, args, timeout: null);
		}
		catch (ProcExecException ex)
		{
			// ProcNet names the full command line, which can carry the token in a remote URL. Leave the inner exception out for the same reason.
			throw new InvalidOperationException(DescribeGitFailure(ex.Message, _environmentVariables.IsRunningOnCI, HasToken));
		}

		if (exitCode != 0)
			throw new InvalidOperationException(
				DescribeGitFailure(
					$"Git command failed (exit {exitCode}): git {string.Join(" ", args)}",
					_environmentVariables.IsRunningOnCI,
					HasToken
				)
			);
	}

	private static int ExecGit(string workingDirectory, string[] args, TimeSpan? timeout)
	{
		var arguments = new ExecArguments("git", args)
		{
			WorkingDirectory = workingDirectory,
			Environment = GitEnvironmentVars,
			Timeout = timeout
		};
		return Proc.Exec(arguments);
	}

	/// <summary>
	/// Replaces credentials embedded in a URL, such as the <c>oauth2:{token}@</c> of the CI remote, so a token never reaches an exception message or a diagnostic.
	/// </summary>
	public static string RedactCredentials(string text) => UrlCredentialsRegex().Replace(text, "***@");

	[GeneratedRegex(@"(?<=://)[^/@\s]+@", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex UrlCredentialsRegex();

	private static string DescribeGitFailure(string message, bool onActions, bool hasToken)
	{
		message = RedactCredentials(message);
		if (onActions && !hasToken)
			return $"{message}{Environment.NewLine}{Environment.NewLine}"
				+ "GitHub Actions did not provide GITHUB_TOKEN for the private Elastic Internal Docs link index."
				+ $"{Environment.NewLine}Fork pull_request jobs do not receive the OIDC token needed to fetch this token. Push fork branches to the upstream repository."
				+ $"{Environment.NewLine}For same-repository jobs, confirm permissions.id-token: write and the catalog-info token policy.";

		return !onActions
			? $"{message}{Environment.NewLine}{Environment.NewLine}Run 'docs-builder codex clone' first, or ensure SSH access to github.com works for git@github.com:elastic/codex-link-index.git."
			: message;
	}
}
