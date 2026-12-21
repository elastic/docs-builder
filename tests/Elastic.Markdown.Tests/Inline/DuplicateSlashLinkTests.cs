// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Diagnostics;

namespace Elastic.Markdown.Tests.Inline;

public static class DuplicateSlashAssertions
{
	public static void HasOneDoubleSlashError(this TestDiagnosticsCollector collector, string url) =>
		collector
			.Diagnostics
			.Should()
			.ContainSingle(d => d.Severity == Severity.Error && d.Message.Contains("double slash") && d.Message.Contains(url));

	public static void HasNoDoubleSlashError(this TestDiagnosticsCollector collector) =>
		collector.Diagnostics.Should().NotContain(d => d.Message.Contains("double slash"));
}

public class DuplicateSlashInlineLinkTests() : InlineTest(
	"""
[Page](https://www.elastic.co/docs/api/kibana//operation/operation-exists)
"""
)
{
	[Test]
	public void FailsTheBuild() => Collector.HasOneDoubleSlashError("kibana//operation/operation-exists");

	[Test]
	public void HasOneError() => Collector.Errors.Should().Be(1);
}

public class DuplicateSlashFromSubstitutionTests() : InlineTest(
	"""
[Page]({{kib-apis}}/operation/operation-exists) and [Fixed]({{kib-apis}}operation/operation-exists).
""",
	new Dictionary<string, string> { ["kib-apis"] = "https://www.elastic.co/docs/api/kibana/" }
)
{
	[Test]
	public void FailsOnlyTheLinkThatAddsASlashAfterTheSubstitution() =>
		Collector.HasOneDoubleSlashError("https://www.elastic.co/docs/api/kibana//operation/operation-exists");

	[Test]
	public void MeasuresTheErrorByTheUrlAsWritten() =>
		// The substituted URL is longer than the source, so measuring it would point past the end of the file.
		Collector
			.Diagnostics
			.Single(d => d.Message.Contains("double slash"))
			.Length
			.Should()
			.Be("{{kib-apis}}/operation/operation-exists".Length);
}

public class DuplicateSlashAutoLinkTests() : InlineTest("""
See https://www.elastic.co/docs/solutions//search for details.
""")
{
	[Test]
	public void FailsTheBuild() => Collector.HasOneDoubleSlashError("solutions//search");
}

public class DuplicateSlashNotCheckedTests() : InlineTest(
	"""
[Scheme](https://www.elastic.co/docs/api/kibana/operation/operation-exists), [query](https://www.elastic.co/docs/solutions/search?next=https://example.com/a), [fragment](https://www.elastic.co/docs/solutions/search#a//b) and [other host](https://example.com/a//b).

% [comment](https://www.elastic.co/docs/api/kibana//operation/operation-exists)
"""
)
{
	[Test]
	public void DoesNotFail() => Collector.HasNoDoubleSlashError();
}

public class DuplicateSlashCheckTests
{
	[Test]
	[Arguments("https://www.elastic.co/docs/api/kibana//operation/x", true)]
	[Arguments("https://elastic.co/docs//solutions", true)]
	[Arguments("http://www.elastic.co/docs/a///b", true)]
	[Arguments("https://www.elastic.co/docs/api/kibana/", false)]
	[Arguments("https://www.elastic.co/docs/api/kibana/operation/x?url=https://a//b", false)]
	[Arguments("https://www.elastic.co/docs/api/kibana/operation/x#a//b", false)]
	[Arguments("https://example.com/a//b", false)]
	[Arguments("https://discuss.elastic.co//c/observability/synthetics/75", false)]
	[Arguments("mailto:someone@elastic.co", false)]
	[Arguments("kibana://api//x", false)]
	[Arguments("/docs//relative", false)]
	[Arguments("", false)]
	[Arguments(null, false)]
	public void GetError_FlagsOnlyDocsSitePaths(string? url, bool expected) =>
		(DuplicateSlashCheck.GetError(url) is not null).Should().Be(expected);
}
