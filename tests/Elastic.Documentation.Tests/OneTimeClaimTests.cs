// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;

namespace Elastic.Documentation.Tests;

public class OneTimeClaimTests
{
	[Test]
	public void TryClaim_CalledTwice_ClaimsOnlyTheFirstTime()
	{
		var claim = new OneTimeClaim();

		claim.TryClaim().Should().BeTrue();
		claim.TryClaim().Should().BeFalse();
	}

	[Test]
	public void TryClaim_CalledFromManyThreads_ClaimsExactlyOnce()
	{
		var claim = new OneTimeClaim();
		var claimed = 0;

		_ = Parallel.For(0, 1000, _ =>
		{
			if (claim.TryClaim())
				_ = Interlocked.Increment(ref claimed);
		});

		claimed.Should().Be(1);
	}
}
