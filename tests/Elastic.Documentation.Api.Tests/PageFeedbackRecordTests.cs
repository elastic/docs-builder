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
	[Test]
	public void DeriveId_KnownKeyAndPage_IsStable() =>
		PageFeedbackRecord
			.DeriveId(Guid.Parse("00000000-0000-4000-8000-000000000001"), "/docs/test-page")
			.Should()
			.MatchInlineSnapshot("QXtlk3zHT-2KmLkm5FaCNI5vUis2l1mFNbPbLmWNKaw");

	[Test]
	public void DeriveId_SameKeyOnAnotherPage_IsAnotherId()
	{
		var key = Guid.NewGuid();

		PageFeedbackRecord.DeriveId(key, "/docs/a").Should().NotBe(PageFeedbackRecord.DeriveId(key, "/docs/b"));
	}
}
