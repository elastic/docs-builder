// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using AwesomeAssertions;
using Elastic.Documentation.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Documentation.LegacyDocs.Tests;

/// <summary>The legacy page bloom filter is generated from a built-docs checkout and written back, on a file system the test owns.</summary>
public class LegacyPagesInMemoryTests
{
	private const string Checkout = "/built-docs";

	private static MockFileSystem BuiltDocs() =>
		new(new Dictionary<string, MockFileData>
		{
			[$"{Checkout}/html/en/elasticsearch/reference/8.15/index.html"] = new("x"),
			[$"{Checkout}/html/en/kibana/7.17/dashboard.html"] = new("x"),
			[$"{Checkout}/html/en/kibana/7.17/readme.txt"] = new("not a page"),
			[$"{Checkout}/html/de/elasticsearch/index.html"] = new("another language")
		});

	[Test]
	public void GetPages_OfABuiltDocsCheckout_ListsTheEnglishHtmlPagesAsGuideUrls()
	{
		var pages = new LocalPagesProvider(Checkout, BuiltDocs()).GetPages();

		pages.Should().BeEquivalentTo("/guide/en/elasticsearch/reference/8.15/index.html", "/guide/en/kibana/7.17/dashboard.html");
	}

	[Test]
	public void GenerateBloomFilterBinary_FromThoseCheckoutPages_WritesAFilterThatFindsThemAndNotOthers()
	{
		var fileSystem = BuiltDocs();
		var binary = fileSystem.Path.Join(
			Paths.WorkingDirectoryRoot.FullName,
			"src",
			"Elastic.Documentation.LegacyDocs",
			"legacy-pages.bloom.bin"
		);
		fileSystem.AddDirectory(fileSystem.Path.GetDirectoryName(binary)!);
		var service = new LegacyPageService(NullLoggerFactory.Instance, fileSystem);

		var written = service.GenerateBloomFilterBinary(new LocalPagesProvider(Checkout, fileSystem));

		written.Should().BeTrue();
		fileSystem.File.Exists(binary).Should().BeTrue();
		using var stream = fileSystem.File.OpenRead(binary);
		var filter = BloomFilter.Load(stream);
		filter.Check("/guide/en/elasticsearch/reference/8.15/index.html").Should().BeTrue();
		filter.Check("/guide/en/kibana/7.17/dashboard.html").Should().BeTrue();
		filter.Check("/guide/en/kibana/7.17/readme.txt").Should().BeFalse();
		filter.Check("/guide/de/elasticsearch/index.html").Should().BeFalse();
	}

	[Test]
	public void Save_ToAStream_RoundTripsThroughLoadAndMatchesTheFileFormat()
	{
		var filter = BloomFilter.FromCollection(["/a", "/b"], 0.001);
		using var memory = new MemoryStream();

		filter.Save(memory);
		memory.Position = 0;
		var loaded = BloomFilter.Load(memory);

		loaded.Check("/a").Should().BeTrue();
		loaded.Check("/b").Should().BeTrue();
		loaded.Check("/c").Should().BeFalse();
	}
}
