// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Documentation.Links;

namespace Elastic.Documentation.Tests.Diagnostics;

public class ApiLegacyRedirectsTests
{
	[Test]
	// A page the edge redirects to another page.
	[Arguments("/docs/api/doc/elasticsearch/servers", "/docs/api/elasticsearch")]
	// A renamed Kibana operation id.
	[Arguments("/docs/api/doc/kibana/operation/operation-findsavedobjects", "/docs/api/kibana/operation/operation-get-saved-objects-find")]
	[Arguments("/docs/api/doc/kibana/v9/operation/operation-findsavedobjects", "/docs/api/kibana/v9/operation/operation-get-saved-objects-find")]
	// The v8 page kept its id, so it only drops /doc.
	[Arguments("/docs/api/doc/kibana/v8/operation/operation-findsavedobjects", "/docs/api/kibana/v8/operation/operation-findsavedobjects")]
	// A renamed root keeps the rest of the path.
	[Arguments("/docs/api/doc/serverless/operation/operation-x", "/docs/api/kibana-serverless/operation/operation-x")]
	// The bump.sh spaces topic is a children: page in every version.
	[Arguments("/docs/api/doc/kibana/topic/topic-kibana-spaces", "/docs/api/kibana/spaces")]
	[Arguments("/docs/api/doc/kibana/v8/topic/topic-kibana-spaces", "/docs/api/kibana/v8/spaces")]
	[Arguments("/docs/api/doc/kibana/v9/topic/topic-kibana-spaces", "/docs/api/kibana/v9/spaces")]
	// An exact page redirect wins over the renamed root.
	[Arguments("/docs/api/doc/serverless/topic/topic-kibana-spaces", "/docs/api/kibana-serverless/spaces")]
	[Arguments("/docs/api/doc/kibana-serverless/topic/topic-kibana-spaces", "/docs/api/kibana-serverless/spaces")]
	// The Cloud topics are children: pages; Cloud keeps its generated /authentication page.
	[Arguments("/docs/api/doc/cloud/topic/topic-principles", "/docs/api/cloud/principles")]
	[Arguments("/docs/api/doc/cloud/topic/topic-rate-limiting", "/docs/api/cloud/rate-limiting")]
	[Arguments("/docs/api/doc/cloud/topic/topic-authentication", "/docs/api/cloud/authentication")]
	[Arguments("/docs/api/doc/cloud-billing/topic/topic-authentication", "/docs/api/cloud-billing/api-key-authentication")]
	[Arguments("/docs/api/doc/cloud-billing/authentication", "/docs/api/cloud-billing/api-key-authentication")]
	// Any other legacy path is the same page without /doc.
	[Arguments("/docs/api/doc/elasticsearch/v8/operation/operation-search", "/docs/api/elasticsearch/v8/operation/operation-search")]
	[Arguments("/docs/api/doc/kibana", "/docs/api/kibana")]
	public void Resolve_LegacyPath_ReturnsTheCurrentPage(string legacy, string expected) =>
		ApiLegacyRedirects.Resolve(legacy).Should().Be(expected);

	[Test]
	public void IsGone_RootWithoutPages_IsTrue() =>
		ApiLegacyRedirects.IsGone("/docs/api/doc/observability-serverless/operation/operation-x").Should().BeTrue();
}
