// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net.Http;
using Elastic.Documentation;
using Elastic.Documentation.Codex;
using Elastic.Documentation.Configuration;
using Elastic.Documentation.FileSystems;
using Elastic.Documentation.LinkIndex;

namespace Elastic.Codex.Building;

/// <summary>
/// Everything a codex build reaches outside the file system of its context: the link indexes, the application data cache of
/// fetched <c>links.json</c> files and the release notes CDN. <see cref="CodexBuildService"/> requires one, so a build cannot
/// reach the network or the physical application data folder by leaving something out. The commands pass <see cref="ForCli"/>;
/// a test passes fakes.
/// </summary>
/// <param name="PublicLinkIndex">Serves the registry and <c>links.json</c> of the public link index, for cross links to public repositories.</param>
/// <param name="CodexLinkIndex">Serves the codex link index, for cross links to repositories of a non-public registry.</param>
/// <param name="ApplicationData">Where fetched <c>links.json</c> files are cached.</param>
/// <param name="Variables">The environment variables the build reads, or <c>null</c> for the process.</param>
/// <param name="ReleaseNotesHandler">The HTTP handler of the release notes CDN requests, or <c>null</c> for the default network handler.</param>
public sealed record CodexBuildEnvironment(
	ILinkIndexReader PublicLinkIndex,
	ILinkIndexReader CodexLinkIndex,
	ApplicationDataFileSystem ApplicationData,
	HttpMessageHandler? ReleaseNotesHandler,
	IEnvironmentVariables? Variables = null
) : IDisposable
{
	private readonly IDisposable? _owned;

	private CodexBuildEnvironment(GitLinkIndexReader codexLinkIndex, ApplicationDataFileSystem applicationData) : this(
			Aws3LinkIndexReader.CreateAnonymous(),
			codexLinkIndex,
			applicationData,
			null
		) => _owned = codexLinkIndex;

	/// <summary>
	/// The environment of the commands: the anonymous S3 link index, the clone of the codex link index that the clone step
	/// already fetched (read without fetching again), the physical application data folder and the default network handler.
	/// </summary>
	public static CodexBuildEnvironment ForCli(CodexConfiguration configuration) =>
		new(
			new GitLinkIndexReader(configuration.Environment ?? "internal", new ApplicationDataFileSystem(), skipFetch: true),
			new ApplicationDataFileSystem()
		);

	public void Dispose() => _owned?.Dispose();
}
