// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Site.Components;

namespace Elastic.Markdown.Components.Table;

public static class TableExamples
{
	// The Markdown renderer writes the wrapper and the table; there is no slice for them, so the guide shows the markup it writes.
	private const string Markup =
		"""
		<div class="table-wrapper"><table>
		<thead><tr><th>Setting</th><th>Default</th><th>Notes</th></tr></thead>
		<tbody>
		<tr><td><code>number_of_shards</code></td><td>1</td><td>Fixed at index creation.</td></tr>
		<tr><td><code>number_of_replicas</code></td><td>1</td><td>Can change at any time.</td></tr>
		<tr><td><code>refresh_interval</code></td><td>1s</td><td>Set to <code>-1</code> to turn refresh off.</td></tr>
		</tbody>
		</table></div>
		""";

	public static ComponentSection Tables { get; } = new(
		"Table",
		"A table in a rounded card with a header band and hairline rows. Wide tables scroll inside the card.",
		"table",
		[ComponentExample.FromHtml("Settings", "The table markup the Markdown renderer writes", _ => Task.FromResult(Markup))]
	);
}
