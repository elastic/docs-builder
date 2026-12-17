// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Net;
using Amazon.S3;
using AwesomeAssertions;
using Elastic.Changelog.Reconciliation;
using Elastic.Documentation.Configuration.ReleaseNotes;
using Microsoft.Extensions.Logging.Abstractions;

namespace Elastic.Changelog.Tests.Reconciliation;

/// <summary>
/// The public release-notes store of one world: one in-memory bucket that the authoring services write to through
/// <see cref="Client"/> and that the docs build reads as a CDN through this handler. A path of the CDN is a key of the bucket, as in
/// production, so what a test uploads and reconciles is what a build then fetches.
/// </summary>
internal sealed class ChangelogWorld : HttpMessageHandler
{
	public const string PublicBucket = "public-bucket";

	public FakeS3 S3 { get; } = new(PublicBucket);

	public IAmazonS3 Client => S3.Client;

	/// <summary>The paths the docs build asked the CDN for.</summary>
	public List<string> CdnRequests { get; } = [];

	/// <summary>Puts an object in the public bucket, as the scrubber does after it scrubbed an upload.</summary>
	public void Publish(string key, string content) => _ = S3.Seed(PublicBucket, key, content);

	/// <summary>Rebuilds the registry of a product from the bundles in the bucket.</summary>
	public async Task<GroupReconcileOutcome> ReconcileBundlesAsync(string product, Cancel ctx)
	{
		ChangelogScope.TryCreateBundle(product, out var scope).Should().BeTrue();
		var reconciler = new BundleRegistryReconciler(NullLoggerFactory.Instance, Client, PublicBucket);
		return await reconciler.ReconcileGroupAsync(scope!, ctx);
	}

	protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
	{
		var path = request.RequestUri!.AbsolutePath;
		lock (CdnRequests)
			CdnRequests.Add(path);

		var key = path.TrimStart('/');
		return Task.FromResult(
			S3.Exists(PublicBucket, key)
				? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(S3.ContentOf(PublicBucket, key)) }
				: new HttpResponseMessage(HttpStatusCode.NotFound)
		);
	}
}
