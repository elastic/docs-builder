// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Changelog.Bundling;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Elastic.Documentation.ReleaseNotes;

namespace Elastic.Changelog.Tests.Bundling;

public class AmendMessagesTests
{
	private static readonly BundledProduct[] Products = [new("elasticsearch", target: "9.3.0"), new("kibana", target: "9.4.0")];

	[Test]
	public void NotReleasedForProducts_ProductsWithDifferentTargets_NamesEachProductsOwnRelease() =>
		AmendMessages
			.NotReleasedForProducts(Products, "9.3.0.yaml", ["elasticsearch", "kibana"])
			.Should()
			.Be("Not released yet: 9.3.0 for elasticsearch; 9.4.0 for kibana. The amend only takes effect there once it is.");

	[Test]
	public void NotReleasedForProducts_ProductsWithTheSameTarget_NamesTheReleaseOnce() =>
		AmendMessages
			.NotReleasedForProducts(
				[new("elasticsearch", target: "9.3.0"), new("kibana", target: "9.3.0")],
				"9.3.0.yaml",
				["elasticsearch", "kibana"]
			)
			.Should()
			.Be("Not released yet: 9.3.0 for elasticsearch and kibana. The amend only takes effect there once it is.");

	[Test]
	public void ReleaseUnknown_ReasonThatRetryingCannotFix_DoesNotAskToRetry() =>
		AmendMessages
			.ReleaseUnknown(
				"9.3.0",
				[
					new RegistryUnavailable(
						"elasticsearch",
						"this version of docs-builder is too old to read the release notes service; update docs-builder"
					)
					{ CanRetry = false }
				]
			)
			.Should()
			.Be(
				"Couldn't check whether 9.3.0 is released because this version of docs-builder is too old to read the release notes service; update docs-builder."
			);

	[Test]
	public void ExistingAmendsUnknown_ServiceDidNotRespond_AsksToRetry() =>
		AmendMessages
			.ExistingAmendsUnknown("9.3.0", [new RegistryUnavailable("elasticsearch", "the release notes service didn't respond")])
			.Should()
			.Be(
				"Couldn't check the existing amends of 9.3.0 (elasticsearch: the release notes service didn't respond). Try again in a few minutes. If it keeps happening, tell the docs team."
			);

	[Test]
	public void ExistingAmendsUnknown_OneReasonCanBeRetried_AsksToRetry() =>
		AmendMessages
			.ExistingAmendsUnknown(
				"9.3.0",
				[
					new RegistryUnavailable("elasticsearch", "'x' isn't a valid product name") { CanRetry = false },
					new RegistryUnavailable("kibana", "the release notes service didn't respond")
				]
			)
			.Should()
			.EndWith("Try again in a few minutes. If it keeps happening, tell the docs team.");

	[Test]
	public void EntrySubject_TitleWithMarkdownAndNewlines_IsOneLiteralLine() =>
		AmendMessages
			.EntrySubject(0, "Fix `a`\n\n# heading\r\n**bold** [link](http://x)")
			.Should()
			.Be("The entry `Fix 'a' # heading **bold** [link](http://x)`");

	[Test]
	public void Created_SaysBothWaysToPublish() =>
		AmendMessages
			.Created("9.3.0.amend-1.yaml", 1, 0)
			.Should()
			.Be(
				"Created 9.3.0.amend-1.yaml (adds 1, removes 0). Commit it in a pull request. With the release notes workflow it's published when the PR merges; otherwise upload it with docs-builder changelog ci upload bundle."
			);

	[Test]
	public void NotPublishedYet_KeepsTheManualUploadAmongTheWays() =>
		AmendMessages
			.NotPublishedYet("late.yaml", canForce: false)
			.Should()
			.Be(
				"'late.yaml' hasn't been published yet. Merge the pull request that adds it, or upload it with docs-builder changelog ci upload bundle. To use a local copy instead, pass --force-local."
			);

	[Test]
	public void EntryFetchFailed_ThatRetryingCannotFix_DoesNotAskToRetry() =>
		AmendMessages
			.EntryFetchFailed("late.yaml", canRetry: false)
			.Should()
			.Be(
				"Couldn't get 'late.yaml' from the release notes service, and trying again won't help. Check the file name and that you have access, or tell the docs team."
			);
}
