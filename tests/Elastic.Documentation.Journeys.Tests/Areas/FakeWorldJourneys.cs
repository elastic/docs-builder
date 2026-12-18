// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Journeys.Tests.Targets;
using Nullean.Snapshots;
using Nullean.Snapshots.Browser;
using Nullean.Snapshots.TUnit;

namespace Elastic.Documentation.Journeys.Tests.Areas;

/// <summary>Journeys of the generated world that <c>docs-builder fake</c> serves: run them with <c>JOURNEY_TARGET=fake-assembler</c>, <c>fake-codex</c> or <c>fake-isolated</c>.</summary>
[ClassDataSource<JourneyTarget>(Shared = SharedType.PerTestSession)]
public class FakeWorldJourneys(JourneyTarget target)
{
	[Test]
	[JourneyFiles("journeys/fake")]
	public async Task Run(SnapshotFile journey)
	{
		var options = target.OptionsForFake(journey);
		await JourneyTest.RunAsync(journey, options).ConfigureAwait(false);
	}
}
