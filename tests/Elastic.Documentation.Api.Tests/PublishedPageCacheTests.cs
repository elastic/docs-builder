// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Api.Adapters.PageFeedback;
using Microsoft.Extensions.Time.Testing;

namespace Elastic.Documentation.Api.Tests;

public class PublishedPageCacheTests
{
	[Test]
	public void IsKnownPublished_UnknownPath_IsFalse()
	{
		var cache = new PublishedPageCache(TimeSpan.FromHours(1), new FakeTimeProvider(DateTimeOffset.UnixEpoch));

		cache.IsKnownPublished("/docs/a").Should().BeFalse();
	}

	[Test]
	public void IsKnownPublished_MarkedPathWithinTheTimeToLive_IsTrueOnlyForThatPath()
	{
		var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
		var cache = new PublishedPageCache(TimeSpan.FromHours(1), time);

		cache.MarkPublished("/docs/a");
		time.Advance(TimeSpan.FromMinutes(59));

		cache.IsKnownPublished("/docs/a").Should().BeTrue();
		cache.IsKnownPublished("/docs/b").Should().BeFalse();
	}

	[Test]
	public void IsKnownPublished_MarkedPathAfterTheTimeToLive_IsFalse()
	{
		var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
		var cache = new PublishedPageCache(TimeSpan.FromHours(1), time);

		cache.MarkPublished("/docs/a");
		time.Advance(TimeSpan.FromHours(1));

		cache.IsKnownPublished("/docs/a").Should().BeFalse();
	}
}
