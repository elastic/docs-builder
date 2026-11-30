// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using AwesomeAssertions;
using Elastic.Markdown.Myst.Directives.AppliesSwitch;
using Elastic.Markdown.Tests.Inline;
using Markdig.Extensions.DefinitionLists;
using Markdig.Syntax;

namespace Elastic.Markdown.Tests.Directives;

public class AppliesSwitchDefinitionListTests() : InlineTest(
	"""
Width
:   The default depends on your deployment.

    ::::{applies-switch}
    :display: list

    :::{applies-item} serverless: ga
    Auto is the default.
    :::

    :::{applies-item} stack: ga
    Medium is the default.
    :::
    ::::

Values
:   The available settings are:

    - Top values
      - Number of values

        ::::{applies-switch}
        :display: list

        :::{applies-item} serverless: ga
        Defaults to 9.
        :::

        :::{applies-item} stack: ga
        Defaults to 5.
        :::
        ::::

      - Sort order

Privileges
:   ::::{applies-switch}
    :display: list

    :::{applies-item} serverless: ga
    Use a project role.
    :::

    :::{applies-item} stack: ga
    Use a space privilege.
    :::
    ::::
"""
)
{
	[Test]
	public void DefinitionBody_RetainsAppliesItemsInList()
	{
		var definitions = Document.Descendants<DefinitionItem>().ToArray();
		definitions[0].OfType<AppliesSwitchBlock>().Should().ContainSingle().Which.OfType<AppliesItemBlock>().Should().HaveCount(2);
		definitions[2].OfType<AppliesSwitchBlock>().Should().ContainSingle().Which.OfType<AppliesItemBlock>().Should().HaveCount(2);
	}

	[Test]
	public void NestedListInDefinitionBody_RetainsAppliesSwitchInListItem()
	{
		var definition = Document.Descendants<DefinitionItem>().ElementAt(1);
		var appliesSwitch = definition.Descendants<AppliesSwitchBlock>().Should().ContainSingle().Which;
		appliesSwitch.Parent.Should().BeOfType<ListItemBlock>();
		appliesSwitch.DisplayAsList.Should().BeTrue();
		appliesSwitch.OfType<AppliesItemBlock>().Should().HaveCount(2);
	}
}
