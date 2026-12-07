// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Text;
using System.Text.Json;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using AwesomeAssertions;
using Elastic.Documentation.LinkIndex;
using FakeItEasy;

namespace Elastic.Markdown.Tests.CrossLinks;

/// <summary>
/// Law: an S3 object is read as UTF-8 JSON, as the stream parser always read it. Consequence if broken: the index publisher accepts an artifact
/// (UTF-16 or UTF-32 with a byte order mark) that it used to reject.
/// </summary>
public class Aws3LinkIndexReaderTests
{
	private const string Manifest =
		"""{ "origin": { "branch": "main", "remote": "r", "ref": "x" }, "url_path_prefix": "", "cross_links": [], "links": {} }""";

	private static Aws3LinkIndexReader ReaderOf(byte[] body)
	{
		var s3 = A.Fake<IAmazonS3>();
		var config = A.Fake<IClientConfig>();
		A.CallTo(() => config.RegionEndpoint).Returns(Amazon.RegionEndpoint.USEast2);
		A.CallTo(() => s3.Config).Returns(config);
		A.CallTo(() => s3.GetObjectAsync(A<GetObjectRequest>._, A<CancellationToken>._)).ReturnsLazily(
			() => Task.FromResult(new GetObjectResponse { ResponseStream = new MemoryStream(body), ETag = "\"e\"" })
		);
		return new Aws3LinkIndexReader(s3);
	}

	[Test]
	[Arguments(false)]
	[Arguments(true)]
	public async Task GetRepositoryLinks_Utf8WithOrWithoutABom_IsRead(bool bom)
	{
		var reader = ReaderOf([.. bom ? Encoding.UTF8.GetPreamble() : [], .. Encoding.UTF8.GetBytes(Manifest)]);

		var manifest = await reader.GetRepositoryLinks("elastic/repo/main/links.json", CancellationToken.None);

		manifest.Origin.Branch.Should().Be("main");
	}

	[Test]
	[Arguments("utf-16")]
	[Arguments("utf-16BE")]
	[Arguments("utf-32")]
	public async Task GetRepositoryLinks_AUtf16OrUtf32Object_IsMalformedJson(string encodingName)
	{
		var encoding = Encoding.GetEncoding(encodingName);
		var reader = ReaderOf([.. encoding.GetPreamble(), .. encoding.GetBytes(Manifest)]);

		var read = () => reader.GetRepositoryLinks("elastic/repo/main/links.json", CancellationToken.None);

		_ = await read.Should().ThrowAsync<JsonException>();
	}

	[Test]
	public async Task GetRegistry_AUtf16Object_IsMalformedJson()
	{
		var reader = ReaderOf([.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("""{ "repositories": {} }""")]);

		var read = () => reader.GetRegistry(CancellationToken.None);

		_ = await read.Should().ThrowAsync<JsonException>();
	}
}
