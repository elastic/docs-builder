// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Markdown.Myst.Directives.Hub;
using Elastic.Markdown.Tests.Inline;

namespace Elastic.Markdown.Tests.Directives;

[InheritsTests]
public class HeroApiLinkTests() : DirectiveTest<HeroBlock>(
	"""
	:::{hero}
	:title: Kibana
	:description: Start with the [saved objects API](https://www.elastic.co/docs/api/kibana/operation/operation-missing-description).
	:primary-action: [Create](https://www.elastic.co/docs/api/kibana/operation/operation-missing-action)
	:secondary-action: [Existing](https://www.elastic.co/docs/api/kibana/operation/operation-exists)
	:tertiary-action: [Install](https://www.elastic.co/downloads/kibana)
	:::
	"""
)
{
	[Test]
	public void HintsForMissingApiPagesInTheDescriptionAndActions()
	{
		Collector.HasApiHint("operation-missing-description");
		Collector.HasApiHint("operation-missing-action");
	}

	[Test]
	public void DoesNotHintForExistingOrOtherLinks()
	{
		Collector.HasNoApiHintFor("operation-exists");
		Collector.HasNoApiHintFor("downloads");
	}
}

[InheritsTests]
public class LinkCardApiLinkTests() : DirectiveTest<LinkCardBlock>(
	"""
	:::{link-card}
	title: Search
	link: https://www.elastic.co/docs/api/kibana/operation/operation-missing-card
	links:
	  - label: Existing
	    url: https://www.elastic.co/docs/api/kibana/operation/operation-exists
	:::
	"""
)
{
	[Test]
	public void HintsForTheMissingTarget() => Collector.HasApiHint("operation-missing-card");

	[Test]
	public void DoesNotHintForTheExistingTarget() => Collector.HasNoApiHintFor("operation-exists");
}

[InheritsTests]
public class HeroDuplicateSlashLinkTests() : DirectiveTest<HeroBlock>(
	"""
	:::{hero}
	:title: Kibana
	:description: Start with the [saved objects API](https://www.elastic.co/docs/api/kibana//operation/operation-exists).
	:primary-action: [Existing](https://www.elastic.co/docs/api/kibana/operation/operation-exists)
	:::
	"""
)
{
	[Test]
	public void FailsTheBuildForADoubleSlash() => Collector.HasOneDoubleSlashError("kibana//operation/operation-exists");
}
