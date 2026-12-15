// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.LinkIndex;

namespace Elastic.Markdown.Tests.CrossLinks;

public class GitLinkIndexReaderTests
{
	[Test]
	[Arguments("Git command failed (exit 3): git remote add origin https://oauth2:secret-token@github.com/elastic/codex-link-index.git", "Git command failed (exit 3): git remote add origin https://***@github.com/elastic/codex-link-index.git")]
	[Arguments("Process exited with '128' \"git remote add origin https://oauth2:secret-token@github.com/elastic/codex-link-index.git\"", "Process exited with '128' \"git remote add origin https://***@github.com/elastic/codex-link-index.git\"")]
	[Arguments("git remote add origin https://github.com/elastic/codex-link-index.git", "git remote add origin https://github.com/elastic/codex-link-index.git")]
	[Arguments("git remote add origin git@github.com:elastic/codex-link-index.git", "git remote add origin git@github.com:elastic/codex-link-index.git")]
	public void RedactCredentials_HidesUrlCredentialsAndLeavesTheRestAlone(string text, string expected) =>
		GitLinkIndexReader.RedactCredentials(text).Should().Be(expected);
}
