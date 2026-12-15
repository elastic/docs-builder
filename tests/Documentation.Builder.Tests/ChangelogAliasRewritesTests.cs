// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Documentation.Builder.Commands;

namespace Documentation.Builder.Tests;

public class ChangelogAliasRewritesTests
{
	[Test]
	[Arguments(new[] { "--metadata", "m.json", "--owner", "o" }, new[] { "m.json", "--owner", "o" })]
	[Arguments(new[] { "--owner", "o", "--metadata=m.json", "--repo", "r" }, new[] { "m.json", "--owner", "o", "--repo", "r" })]
	[Arguments(new[] { "--owner", "o" }, new[] { "--owner", "o" })]
	public void MetadataToPositional_MovesTheFlagValueToTheFront(string[] args, string[] expected) =>
		ChangelogAliasRewrites.MetadataToPositional(args).Should().Equal(expected);

	[Test]
	public void ArtifactTypeToPositional_MovesTheFlagValueToTheFront() =>
		ChangelogAliasRewrites
			.ArtifactTypeToPositional(["--target", "s3", "--artifact-type", "bundle", "--directory", "b"])
			.Should()
			.Equal("bundle", "--target", "s3", "--directory", "b");
}
