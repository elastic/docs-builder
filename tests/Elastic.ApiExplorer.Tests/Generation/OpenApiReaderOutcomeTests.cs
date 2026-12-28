// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.IO.Abstractions.TestingHelpers;
using System.Text;
using AwesomeAssertions;
using Elastic.ApiExplorer.Model;
using Elastic.Documentation.Diagnostics;
using Microsoft.OpenApi;

namespace Elastic.ApiExplorer.Tests.Generation;

/// <summary>Each outcome of reading a spec, from a file and from a stream.</summary>
public class OpenApiReaderOutcomeTests
{
	private const string ValidJson = """{"openapi":"3.0.3","info":{"title":"T","version":"1"},"paths":{}}""";

	private static MockFileSystem FileSystemWith(string path, string content) =>
		new(new Dictionary<string, MockFileData> { [path] = new(content) });

	[Test]
	public async Task ReadAsync_File_ParsedSpec_IsLoaded()
	{
		var fs = FileSystemWith("/spec.json", ValidJson);

		var result = await OpenApiReader.Instance.ReadAsync(fs.FileInfo.New("/spec.json"));

		result.Value.Should().BeOfType<Loaded<OpenApiDocument>>().Which.Value.Info.Title.Should().Be("T");
	}

	[Test]
	public async Task ReadAsync_File_NoSuchFile_IsMissing()
	{
		var fs = new MockFileSystem();

		var result = await OpenApiReader.Instance.ReadAsync(fs.FileInfo.New("/spec.json"));

		result.Value.Should().BeOfType<Missing>();
	}

	[Test]
	public async Task ReadAsync_File_UnsupportedFileName_IsUnreadableWithoutDiagnostics()
	{
		var fs = FileSystemWith("/spec.txt", ValidJson);
		var collector = new DiagnosticsCollector([]);

		var result = await OpenApiReader.Instance.ReadAsync(fs.FileInfo.New("/spec.txt"), collector);

		result.Value.Should().BeOfType<Unreadable<OpenApiDocument>>();
		collector.Errors.Should().Be(0);
	}

	[Test]
	public async Task ReadAsync_File_UnparsableSpec_IsUnreadableAndReportsToTheCollector()
	{
		var fs = FileSystemWith("/spec.json", """{"info":{"title":"T"}""");
		var collector = new DiagnosticsCollector([]);

		var result = await OpenApiReader.Instance.ReadAsync(fs.FileInfo.New("/spec.json"), collector);

		result.Value.Should().BeOfType<Unreadable<OpenApiDocument>>();
		collector.Errors.Should().BeGreaterThan(0);
	}

	[Test]
	public async Task ReadAsync_Stream_ParsedSpec_IsLoaded()
	{
		var result = await OpenApiReader.Instance.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(ValidJson)), "spec.json");

		result.Value.Should().BeOfType<Loaded<OpenApiDocument>>();
	}

	[Test]
	public async Task ReadAsync_Stream_UnsupportedFileName_IsUnreadable()
	{
		var result = await OpenApiReader.Instance.ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(ValidJson)), "spec.txt");

		result.Value.Should().BeOfType<Unreadable<OpenApiDocument>>();
	}

	[Test]
	public async Task ReadAsync_Stream_UnparsableSpec_IsUnreadableAndReportsToTheCollector()
	{
		var collector = new DiagnosticsCollector([]);

		var result = await OpenApiReader.Instance.ReadAsync(
			new MemoryStream(Encoding.UTF8.GetBytes("""{"info":{"title":"T"}""")),
			"spec.json",
			collector
		);

		result.Value.Should().BeOfType<Unreadable<OpenApiDocument>>();
		collector.Errors.Should().BeGreaterThan(0);
	}
}
