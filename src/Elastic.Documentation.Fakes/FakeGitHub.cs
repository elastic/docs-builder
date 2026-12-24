// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Elastic.Documentation.Fakes;

/// <summary>One pull request of a <see cref="FakeGitHub"/>: the fields the changelog services read.</summary>
public sealed record FakePullRequest(
	string Owner,
	string Repository,
	int Number,
	string Title,
	string Body,
	IReadOnlyList<string> Labels,
	IReadOnlyList<string> Files
)
{
	public string Url => $"https://github.com/{Owner}/{Repository}/pull/{Number}";
	public string HeadSha => $"{Number:x8}".PadRight(40, 'a');
	public string HeadRef => $"feature/change-{Number}";
}

/// <summary>One release of a repository of a <see cref="FakeGitHub"/>; the tag is <c>v9.{n}.0</c>, as the release notes registry versions it.</summary>
public sealed record FakeRelease(string Owner, string Repository, string Tag, string Body, DateTimeOffset PublishedAt)
{
	public string Url => $"https://github.com/{Owner}/{Repository}/releases/tag/{Tag}";
}

/// <summary>
/// The GitHub of a <see cref="FakeWorld"/>: every product has a repository <c>elastic/{product}</c> with the same number of merged pull requests,
/// each linking an issue of the same number. <see cref="Handler"/> answers the REST calls of the changelog services
/// (<c>/pulls/{n}</c>, <c>/pulls/{n}/files</c>, <c>/issues/{n}</c>) from that data, so they run against it through their <c>HttpMessageHandler</c> seam
/// with no network and no token. Anything it does not know is a 404, as on GitHub.
/// </summary>
public sealed partial class FakeGitHub
{
	public const string Owner = "elastic";

	private static readonly string[] Types = ["feature", "enhancement", "bug"];

	private readonly Dictionary<(string Repository, int Number), FakePullRequest> _pullRequests = [];
	private readonly Dictionary<(string Repository, int Number), IReadOnlyList<int>> _backports = [];

	private FakeGitHub() { }

	public IReadOnlyCollection<FakePullRequest> PullRequests => _pullRequests.Values;

	/// <summary>The originals of each backport, by the repository and number of the backport; see <see cref="AddBackport"/>.</summary>
	public IReadOnlyDictionary<(string Repository, int Number), IReadOnlyList<int>> Backports => _backports;

	/// <summary>
	/// Adds a pull request to <paramref name="repository"/> that backports <paramref name="original"/>, as a bot does: the title says
	/// <c>[backport] {title} (#original)</c> and the body <c>Backport of #original</c>. It gets the next number of the repository and ships in a release like any other pull request.
	/// </summary>
	public FakePullRequest AddBackport(string repository, int original)
	{
		var source = _pullRequests.GetValueOrDefault((repository, original))
			?? throw new InvalidOperationException($"{repository} has no pull request #{original} to backport.");
		var number = _pullRequests.Keys.Where(k => k.Repository == repository).Max(k => k.Number) + 1;
		var backport = source with
		{
			Number = number,
			Title = $"[backport] {source.Title} (#{original})",
			Body = $"Backport of #{original}",
			Labels = [.. source.Labels, "backport"]
		};
		_pullRequests[(repository, number)] = backport;
		_backports[(repository, number)] = [original];
		return backport;
	}

	/// <summary>The release a pull request ships in: pull requests are dealt to the releases of their repository in turn.</summary>
	public FakeRelease ReleaseOf(FakePullRequest pr)
	{
		var releases = Releases.Where(r => r.Repository == pr.Repository).OrderBy(r => r.PublishedAt).ToList();
		return releases[(pr.Number - 1) % releases.Count];
	}

	/// <summary>The releases of every repository, oldest first within a repository.</summary>
	public IReadOnlyList<FakeRelease> Releases { get; private set; } = [];

	public static FakeGitHub For(FakeWorld world, int pullRequestsPerProduct = 3, int releasesPerProduct = 2)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(pullRequestsPerProduct, 1);
		ArgumentOutOfRangeException.ThrowIfLessThan(releasesPerProduct, 1);
		var github = new FakeGitHub();
		foreach (var product in world.Products.Products.Keys.Order(StringComparer.Ordinal))
		{
			for (var number = 1; number <= pullRequestsPerProduct; number++)
			{
				var type = Types[(number - 1) % Types.Length];
				var pr = new FakePullRequest(
					Owner,
					product,
					number,
					$"Change {number} of {product}",
					Body(product, number),
					[$">{type}", $"@Public{product}"],
					[$"src/{product}/change-{number}.cs", $"docs/{product}/change-{number}.md"]
				);
				github._pullRequests[(product, number)] = pr;
			}
		}
		github.Releases =
		[
			.. world
				.Products
				.Products
				.Keys
				.Order(StringComparer.Ordinal)
				.SelectMany(
					product => Enumerable.Range(1, releasesPerProduct).Select(
						n => new FakeRelease(
							Owner,
							product,
							$"v9.{n}.0",
							$"Release 9.{n}.0 of {product}.\n\n{string.Join("\n", github._pullRequests.Values.Where(pr => pr.Repository == product).Select(pr => $"* {pr.Title} ({pr.Url})"))}",
							new DateTimeOffset(2026, n, 1, 0, 0, 0, TimeSpan.Zero)
						)
					)
				)
		];
		return github;
	}

	/// <summary>The pull requests behind <c>IGitHubPrService</c> itself, with no HTTP: for a test that does not need the real service's requests.</summary>
	public FakeGitHubPrService CreatePrService() => new(this);

	/// <summary>The commit ranges between releases behind <c>IGitHubCommitRangeService</c> itself, with no HTTP.</summary>
	public FakeGitHubCommitRangeService CreateCommitRangeService() => new(this);

	/// <summary>The releases behind <c>IGitHubReleaseService</c> itself, with no HTTP.</summary>
	public FakeGitHubReleaseService CreateReleaseService() => new(this);

	// every pull request has a release note; the even ones also say what the change impacts and what to do about it
	private static string Body(string product, int number) =>
		$"Describes change {number}.\n\nRelease note: Change {number} of {product} is released.\n\n"
			+ (number % 2 == 0 ? $"Impact: Change {number} alters a default.\n\nAction: Review change {number}.\n\n" : string.Empty)
			+ $"Fixes #{number}";

	/// <summary>
	/// The sticky comments behind <c>IGitHubCommentService</c> itself, with no HTTP: it keeps them, so a test reads what a run commented.
	/// A new one for every call, as a comment belongs to the run that wrote it.
	/// </summary>
	public FakeGitHubCommentService CreateCommentService() => new(this);

	/// <summary>The backport roots behind <c>IGitHubBackportService</c> itself, with no HTTP: the originals <see cref="AddBackport"/> recorded.</summary>
	public FakeGitHubBackportService CreateBackportService() => new(this);

	/// <summary>The summaries behind <c>IPullRequestSummaryProvider</c> itself, with no HTTP.</summary>
	public FakeGitHubSummaryProvider CreateSummaryProvider() => new(this);

	/// <summary>Serves the pull requests and issues; records the paths asked for.</summary>
	public Handler CreateHandler() => new(this);

	private HttpResponseMessage Respond(string path)
	{
		var match = RepositoryPath().Match(path);
		if (!match.Success || match.Groups["owner"].Value != Owner)
			return new HttpResponseMessage(HttpStatusCode.NotFound);

		var repository = match.Groups["repo"].Value;
		var number = int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture);
		if (!_pullRequests.TryGetValue((repository, number), out var pr))
			return new HttpResponseMessage(HttpStatusCode.NotFound);

		var json = match.Groups["kind"].Value switch
		{
			"pulls" when match.Groups["files"].Success => FilesJson(pr),
			"pulls" => PullJson(pr),
			_ => IssueJson(pr)
		};
		return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
	}

	private static string PullJson(FakePullRequest pr) =>
		Write(w =>
		{
			w.WriteStartObject();
			w.WriteNumber("number", pr.Number);
			w.WriteString("title", pr.Title);
			w.WriteString("body", pr.Body);
			WriteLabels(w, pr);
			w.WriteStartObject("head");
			w.WriteString("sha", pr.HeadSha);
			w.WriteString("ref", pr.HeadRef);
			w.WriteStartObject("repo");
			w.WriteBoolean("fork", false);
			w.WriteEndObject();
			w.WriteEndObject();
			w.WriteEndObject();
		});

	private static string IssueJson(FakePullRequest pr) =>
		Write(w =>
		{
			w.WriteStartObject();
			w.WriteNumber("number", pr.Number);
			w.WriteString("title", $"Issue {pr.Number} of {pr.Repository}");
			w.WriteString("body", string.Empty);
			WriteLabels(w, pr);
			w.WriteEndObject();
		});

	private static string FilesJson(FakePullRequest pr) =>
		Write(w =>
		{
			w.WriteStartArray();
			foreach (var file in pr.Files)
			{
				w.WriteStartObject();
				w.WriteString("filename", file);
				w.WriteString("status", "modified");
				w.WriteEndObject();
			}
			w.WriteEndArray();
		});

	private static void WriteLabels(Utf8JsonWriter w, FakePullRequest pr)
	{
		w.WriteStartArray("labels");
		foreach (var label in pr.Labels)
		{
			w.WriteStartObject();
			w.WriteString("name", label);
			w.WriteEndObject();
		}
		w.WriteEndArray();
	}

	private static string Write(Action<Utf8JsonWriter> write)
	{
		using var stream = new MemoryStream();
		using (var writer = new Utf8JsonWriter(stream))
			write(writer);
		return Encoding.UTF8.GetString(stream.ToArray());
	}

	[GeneratedRegex(@"^/repos/(?<owner>[^/]+)/(?<repo>[^/]+)/(?<kind>pulls|issues)/(?<number>\d+)(?<files>/files)?$", RegexOptions.None, RegexTimeouts.MatchTimeoutMilliseconds)]
	private static partial Regex RepositoryPath();

	public sealed class Handler(FakeGitHub github) : HttpMessageHandler
	{
		private readonly List<string> _requests = [];

		public IReadOnlyList<string> RequestedPaths
		{
			get
			{
				lock (_requests)
					return [.. _requests];
			}
		}

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Cancel cancellationToken)
		{
			var path = request.RequestUri!.AbsolutePath;
			lock (_requests)
				_requests.Add(path);
			return Task.FromResult(github.Respond(path));
		}
	}
}
