// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Journeys.Tests.Targets;
using Nullean.Snapshots;
using Nullean.Snapshots.Browser;
using Nullean.Snapshots.TUnit;

namespace Elastic.Documentation.Journeys.Tests.Areas;

/// <summary>Journeys of the large generated world with the navigation preview on, whose sidebars are published once instead of repeated in every page: run them with <c>JOURNEY_TARGET=fake-assembler-preview</c>.</summary>
[ClassDataSource<JourneyTarget>(Shared = SharedType.PerTestSession)]
public class FakePreviewJourneys(JourneyTarget target)
{
	[Test]
	[JourneyFiles("journeys/fake-preview")]
	public async Task Run(SnapshotFile journey)
	{
		var options = target.OptionsForFakePreview(journey);
		await JourneyTest.RunAsync(journey, options).ConfigureAwait(false);
	}
}
