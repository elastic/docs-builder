// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Amazon.S3;
using AwesomeAssertions;
using Elastic.Documentation.Fakes;

namespace Elastic.Documentation.Build.Tests;

/// <summary>The real S3 link index reader reads the link files of a generated world over HTTP, and every link of the world is in what it reads.</summary>
public class FakeLinkIndexTests
{
	private static FakeWorld World() => FakeWorldBuilder.Create().Size(WorldSize.Small).Seed(11).Build();

	[Test]
	public async Task GetRegistry_OfAWorld_ListsEveryRepositoryAndEveryManifestReadsBack(CancellationToken ct)
	{
		var world = World();
		var handler = FakeLinkIndex.For(world).CreateHandler();
		var reader = FakeLinkIndex.CreateReader(handler);

		var registry = await reader.GetRegistry(ct);

		registry.Repositories.Keys.Should().BeEquivalentTo(world.Content.LinkRegistry().Repositories.Keys);
		foreach (var entry in registry.Repositories.Values.SelectMany(branches => branches.Values))
		{
			var manifest = await reader.GetRepositoryLinks(entry.Path, ct);
			manifest.Links.Keys.Should().BeEquivalentTo(world.Content.LinkManifests()[entry.Path].Links.Keys);
		}

		handler.RequestedKeys.Should().StartWith("link-index.json");
		handler.RequestedKeys.Should().HaveCount(1 + registry.Repositories.Count);
	}

	[Test]
	public async Task GetRepositoryLinks_OfAKeyThatIsNotInTheBucket_FailsAsS3Does(CancellationToken ct)
	{
		var reader = FakeLinkIndex.CreateReader(FakeLinkIndex.For(World()).CreateHandler());

		var read = () => reader.GetRepositoryLinks("elastic/missing/main/links.json", ct);

		_ = await read.Should().ThrowAsync<AmazonS3Exception>();
	}
}
