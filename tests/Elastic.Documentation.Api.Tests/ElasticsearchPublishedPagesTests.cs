// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Api.Adapters.PageFeedback;

namespace Elastic.Documentation.Api.Tests;

public class ElasticsearchPublishedPagesTests
{
	[Test]
	[Arguments("/docs/deploy-manage", "/docs/deploy-manage")]
	[Arguments("/docs/deploy-manage/", "/docs/deploy-manage")]
	[Arguments("/docs/deploy-manage/#install", "/docs/deploy-manage")]
	[Arguments("/docs/deploy-manage?x=1", "/docs/deploy-manage")]
	[Arguments("/docs/", "/docs")]
	[Arguments("/", "/")]
	public void NormalizePath_StripsTheTrailingSlashQueryAndFragment(string pageUrl, string expected) =>
		ElasticsearchPublishedPages.NormalizePath(pageUrl).Should().Be(expected);
}
