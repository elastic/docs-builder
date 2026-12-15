// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation;
using Elastic.Documentation.Diagnostics;

namespace Elastic.Markdown.Tests.Inline;

public class ApiDescriptionLinkTests() : InlineTest("""
Placeholder.
""")
{
	[Test]
	public void RenderApiDescription_LinksToMissingApiPages_HintAtTheDescription()
	{
		var writer = new HtmlWriter(Set, FileSystem, new DescriptionGenerator());
		var source = FileSystem.FileInfo.New("docs/api/kibana/operation/operation-x/description.md");

		var markdown =
			"""
			See [gone](/docs/api/kibana/operation/operation-gone), [here](/docs/api/kibana/operation/operation-exists),
			[groups](https://www.elastic.co/docs/api/kibana/group/endpoint-gone) and [elsewhere](https://example.com).
			""";
		_ = writer.RenderApiDescription(markdown, source, null);
		// The same description renders again on another page, which must not warn a second time.
		_ = writer.RenderApiDescription(markdown, FileSystem.FileInfo.New("docs/api/kibana/operation/operation-y/description.md"), null);

		var warnings = Collector.Diagnostics.Where(d => d.Severity == Severity.Hint && d.Message.Contains("API link")).ToArray();
		warnings.Should().HaveCount(2);
		warnings.Should().OnlyContain(d => d.File.EndsWith("description.md"));
		Collector.HasApiHint("https://www.elastic.co/docs/api/kibana/operation/operation-gone");
		Collector.HasApiHint("endpoint-gone");
		Collector.HasNoApiHintFor("operation-exists");
	}
}

public class ApiDescriptionOriginTests() : InlineTest("""
Placeholder.
""")
{
	[Test]
	public void RenderApiDescription_WithOrigin_HintsAtTheSpecAndNamesThePage()
	{
		var writer = new HtmlWriter(Set, FileSystem, new DescriptionGenerator());
		var source = FileSystem.FileInfo.New("docs/api/kibana/v8/operation/operation-createrule/description.md");
		var origin = new ApiDescriptionOrigin("oas_docs/output/kibana.yaml", "8.19", "/docs/api/kibana/v8/operation/operation-createrule");

		_ = writer.RenderApiDescription("See [gone](/docs/api/kibana/operation/operation-gone).", source, origin);

		var hint = Collector.Diagnostics.Single(d => d.Severity == Severity.Hint && d.Message.Contains("API link"));
		hint.File.Should().Be("oas_docs/output/kibana.yaml");
		hint.Message.Should().EndWith("Found in a description of the 8.19 spec, on /docs/api/kibana/v8/operation/operation-createrule.");
	}
}
