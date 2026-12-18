// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.GitHub;
using Elastic.Documentation.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The fake GitHub of a world answers the real changelog services, so a test needs no network and no token.</summary>
public class FakeGitHubTests
{
	private static (FakeGitHub Github, FakeGitHub.Handler Handler, GitHubPrService Service) Create(int size = 3)
	{
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(7).Build();
		var github = FakeGitHub.For(world, size);
		var handler = github.CreateHandler();
		return (github, handler, new GitHubPrService(NullLoggerFactory.Instance, new GitHubApiTransport(handler, githubToken: "fake")));
	}

	[Test]
	public async Task FetchPrInfo_OfEveryPullRequestOfTheWorld_ReturnsItsTitleLabelsAndLinkedIssue(CancellationToken ct)
	{
		var (github, _, service) = Create();

		github.PullRequests.Should().HaveCount(9);
		foreach (var pr in github.PullRequests)
		{
			var info = await service.FetchPrInfoAsync(pr.Url, ctx: ct);

			info.Should().NotBeNull();
			info!.Title.Should().Be(pr.Title);
			info.Labels.Should().NotBeEmpty().And.BeEquivalentTo(pr.Labels);
			info.HeadSha.Should().Be(pr.HeadSha);
			info.LinkedIssues.Should().ContainSingle().Which.Should().Contain($"{pr.Number}");
		}
	}

	[Test]
	public async Task FetchChangedFiles_OfAPullRequest_ListsItsFiles(CancellationToken ct)
	{
		var (github, _, service) = Create();
		var pr = github.PullRequests.First();

		var files = await service.FetchChangedFilesAsync(pr.Owner, pr.Repository, pr.Number, ct);

		files.Should().BeEquivalentTo(pr.Files);
	}

	[Test]
	public async Task FetchPrInfo_OfAPullRequestThatDoesNotExist_ReturnsNullAfterAskingTheFakeOnly(CancellationToken ct)
	{
		var (_, handler, service) = Create();

		var info = await service.FetchPrInfoAsync("elastic/no-such-repo#1", ctx: ct);

		info.Should().BeNull();
		handler.RequestedPaths.Should().Equal("/repos/elastic/no-such-repo/pulls/1");
	}

	[Test]
	public async Task GitHubToken_FromTheInjectedEnvironment_IsSentAsTheBearerAndNeverReadFromTheProcess(CancellationToken ct)
	{
		var world = FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(7).Build();
		var handler = new AuthorizationRecorder(FakeGitHub.For(world).CreateHandler());
		var transport = new GitHubApiTransport(handler, environment: new TokenEnvironment("from-the-fake-environment"));

		transport.ResolveToken().Should().Be("from-the-fake-environment");
		using var response = await transport.GetAsync("https://api.github.com/repos/elastic/anything/pulls/1", ct);

		handler.Authorization.Should().Be("Bearer from-the-fake-environment");
		new GitHubApiTransport(handler, environment: EmptyEnvironmentVariables.Instance).ResolveToken().Should().BeNull();
	}

	private sealed class TokenEnvironment(string token) : IEnvironmentVariables
	{
		public string? GetEnvironmentVariable(string name) => name == "GITHUB_TOKEN" ? token : null;

		public bool IsRunningOnCI => false;
	}

	private sealed class AuthorizationRecorder(HttpMessageHandler inner) : DelegatingHandler(inner)
	{
		public string? Authorization { get; private set; }

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Cancel cancellationToken)
		{
			Authorization = request.Headers.Authorization?.ToString();
			return base.SendAsync(request, cancellationToken);
		}
	}
}
