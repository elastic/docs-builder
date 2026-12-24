// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Changelog.GitHub;
using Elastic.Documentation.Diagnostics;

namespace Elastic.Documentation.Fakes;

/// <summary>
/// The backports of a <see cref="FakeGitHub"/> behind <see cref="IGitHubBackportService"/>. A backport added with
/// <see cref="FakeGitHub.AddBackport"/> resolves to its original through the body route, which is how its pull request says it; any other
/// number has no roots, as a pull request that is not a backport has none. As the interface asks, every requested number has an entry.
/// </summary>
public sealed class FakeGitHubBackportService(FakeGitHub github) : IGitHubBackportService
{
	public Task<IReadOnlyDictionary<int, BackportRoots?>?> ResolveRootsAsync(
		IDiagnosticsCollector collector,
		string owner,
		string repo,
		IReadOnlyCollection<int> backportNumbers,
		IReadOnlyDictionary<int, DateTimeOffset> updatedAt,
		Cancel ctx
	) =>
		Task.FromResult<IReadOnlyDictionary<int, BackportRoots?>?>(
			owner == FakeGitHub.Owner
				? backportNumbers.Distinct().ToDictionary(number => number, number => RootsOf(repo, number))
				: backportNumbers.Distinct().ToDictionary(number => number, _ => (BackportRoots?)null)
		);

	private BackportRoots? RootsOf(string repo, int number) =>
		github.Backports.TryGetValue((repo, number), out var roots)
			? new BackportRoots(roots, BackportRootRoute.Body, RoutesDisagree: false)
			: null;
}
