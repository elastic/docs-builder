// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.ApiExplorer.Components.PropertyTree;
	public IReadOnlyList<KeyValuePair<string, string>> Metadata => ((SchemaTreeBlock)DirectiveBlock).Metadata;

namespace Elastic.Markdown.Myst.Directives.SchemaTree;

public class SchemaTreeViewModel : DirectiveViewModel
{
	public ApiPropertyList Tree => ((SchemaTreeBlock)DirectiveBlock).Tree;
}
