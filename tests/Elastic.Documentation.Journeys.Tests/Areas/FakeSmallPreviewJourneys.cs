// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Journeys.Tests.Targets;
using Nullean.Snapshots;
using Nullean.Snapshots.Browser;
using Nullean.Snapshots.TUnit;

namespace Elastic.Documentation.Journeys.Tests.Areas;

/// <summary>Journeys of the small isolated or Codex world with the navigation preview on, neither of which has the elastic.co masthead: run them with <c>JOURNEY_TARGET=fake-isolated-preview</c> or <c>fake-codex-preview</c>; a journey's <c># @requires build-type</c> picks one.</summary>
[ClassDataSource<JourneyTarget>(Shared = SharedType.PerTestSession)]
public class FakeSmallPreviewJourneys(JourneyTarget target)
{
	[Test]
	[JourneyFiles("journeys/fake-small-preview")]
	public async Task Run(SnapshotFile journey)
	{
		var options = target.OptionsForFakeSmallPreview(journey);
		await JourneyTest.RunAsync(journey, options).ConfigureAwait(false);
	}
}
