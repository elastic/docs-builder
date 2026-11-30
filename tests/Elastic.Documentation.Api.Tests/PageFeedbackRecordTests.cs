// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Api.PageFeedback;
using Nullean.Snapshots;
using Nullean.Snapshots.TUnit;

namespace Elastic.Documentation.Api.Tests;

public class PageFeedbackRecordTests
{
	private static readonly Guid Key = Guid.Parse("00000000-0000-4000-8000-000000000001");

	[Test]
	public void IdForKey_KnownKeyAndPage_IsStable() =>
		PageFeedbackRecord.IdForKey(Key, "/docs/test-page").Should().MatchInlineSnapshot("l-gjwklYxbmATHQKfchTj7pGbXLyfbwgLx0xj7EBFwE");

	[Test]
	public void IdForPathId_KnownIdAndPage_IsStable() =>
		PageFeedbackRecord.IdForPathId(Key, "/docs/test-page").Should().MatchInlineSnapshot("rDZS_lznmAT6j-Gk0qLaB8ADoeKqZpWS5qRK83JA1lA");

	[Test]
	public void IdForKey_SameKeyOnAnotherPage_IsAnotherId() =>
		PageFeedbackRecord.IdForKey(Key, "/docs/a").Should().NotBe(PageFeedbackRecord.IdForKey(Key, "/docs/b"));

	[Test]
	public void IdForPathId_SameValueAsAFeedbackKey_IsAnotherId() =>
		PageFeedbackRecord.IdForPathId(Key, "/docs/a").Should().NotBe(PageFeedbackRecord.IdForKey(Key, "/docs/a"));
}
