// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Deploying.Synchronization;

namespace Elastic.Documentation.Deploying.Tests;

public class ExplicitContentTypeTests
{
	[Test]
	[Arguments("docs/api/elasticsearch.json", "application/json")]
	[Arguments("docs/api/elasticsearch/v8.yaml", "text/plain; charset=utf-8")]
	[Arguments("docs/api/elasticsearch.YML", "text/plain; charset=utf-8")]
	// The SDK has no type for .md and would store application/octet-stream.
	[Arguments("docs/get-started.md", "text/markdown; charset=utf-8")]
	[Arguments("docs/README.MD", "text/markdown; charset=utf-8")]
	public void ExplicitContentType_KnownExtension_ReturnsItsType(string key, string expected) =>
		AwsS3SyncApplyStrategy.ExplicitContentType(key).Should().Be(expected);

	[Test]
	[Arguments("docs/index.html")]
	[Arguments("docs/llms.txt")]
	[Arguments("docs/_static/main.js")]
	[Arguments("docs/md")]
	public void ExplicitContentType_OtherFile_IsNullSoTheSdkDecides(string key) =>
		AwsS3SyncApplyStrategy.ExplicitContentType(key).Should().BeNull();
}
