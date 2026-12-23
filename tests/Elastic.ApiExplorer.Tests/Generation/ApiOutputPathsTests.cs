// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.ApiExplorer.Infrastructure;

namespace Elastic.ApiExplorer.Tests.Generation;

public class ApiOutputPathsTests
{
	[Test]
	[Arguments("/api/elasticsearch/", "/api/elasticsearch.md")]
	[Arguments("/api/elasticsearch/operation/operation-search", "/api/elasticsearch/operation/operation-search.md")]
	[Arguments("/api/", "/api.md")]
	[Arguments("/", "/index.md")]
	public void MarkdownUrl_AppendsMdToTrimmedPageUrl(string pageUrl, string expected) =>
		ApiOutputPaths.MarkdownUrl(pageUrl).Should().Be(expected);

	[Test]
	[Arguments("docs/api/elasticsearch", "docs", "api/elasticsearch/index.html")]
	[Arguments("/api/elasticsearch/operation/operation-search", "", "api/elasticsearch/operation/operation-search/index.html")]
	public void RelativeHtmlFile_StripsPrefix(string pageUrl, string prefix, string expected) =>
		ApiOutputPaths.RelativeHtmlFile(pageUrl, prefix).Should().Be(expected);

	[Test]
	[Arguments("docs/api/elasticsearch", "docs", "api/elasticsearch.md")]
	[Arguments("docs/api/", "docs", "api.md")]
	[Arguments("/api/elasticsearch/operation/operation-search", "", "api/elasticsearch/operation/operation-search.md")]
	public void RelativeMarkdownFile_StripsPrefix(string pageUrl, string prefix, string expected) =>
		ApiOutputPaths.RelativeMarkdownFile(pageUrl, prefix).Should().Be(expected);

	[Test]
	[Arguments("/docs/api/elasticsearch/", "/docs/api/elasticsearch.json")]
	[Arguments("/docs/api/elasticsearch/v8/", "/docs/api/elasticsearch/v8.json")]
	[Arguments("/api/", "/api.json")]
	[Arguments("/", "/index.json")]
	public void JsonUrl_AppendsJsonToTrimmedPageUrl(string pageUrl, string expected) =>
		ApiOutputPaths.JsonUrl(pageUrl).Should().Be(expected);

	[Test]
	[Arguments("/docs/api/elasticsearch/", "/docs/api/elasticsearch.yaml")]
	[Arguments("/docs/api/elasticsearch/v8/", "/docs/api/elasticsearch/v8.yaml")]
	[Arguments("/api/", "/api.yaml")]
	[Arguments("/", "/index.yaml")]
	public void YamlUrl_AppendsYamlToTrimmedPageUrl(string pageUrl, string expected) =>
		ApiOutputPaths.YamlUrl(pageUrl).Should().Be(expected);

	[Test]
	[Arguments("docs/api/elasticsearch", "docs", "api/elasticsearch.json")]
	[Arguments("/api/elasticsearch/v8/", "", "api/elasticsearch/v8.json")]
	public void RelativeJsonFile_StripsPrefix(string pageUrl, string prefix, string expected) =>
		ApiOutputPaths.RelativeJsonFile(pageUrl, prefix).Should().Be(expected);

	[Test]
	[Arguments("docs/api/elasticsearch", "docs", "api/elasticsearch.yaml")]
	[Arguments("/api/elasticsearch/v8/", "", "api/elasticsearch/v8.yaml")]
	public void RelativeYamlFile_StripsPrefix(string pageUrl, string prefix, string expected) =>
		ApiOutputPaths.RelativeYamlFile(pageUrl, prefix).Should().Be(expected);
}
