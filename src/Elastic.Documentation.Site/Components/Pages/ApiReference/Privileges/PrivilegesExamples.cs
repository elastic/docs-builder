// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Microsoft.AspNetCore.Html;

namespace Elastic.Documentation.Site.Components.Pages.ApiReference.Privileges;

public static class PrivilegesExamples
{
	public static ComponentSection Privileges { get; } = new(
		"Required privileges",
		"What a caller needs before using an operation, as one row per kind of privilege with its names as tags. A row can join alternatives with a word, and a row with no names is a note.",
		"api-privileges",
		[
			ComponentExample.Of(
				"Labelled rows",
				_Privileges.Create,
				new PrivilegesModel
				{
					Groups =
					[
						new PrivilegeGroup { Label = "Cluster", Names = [new("monitor"), new("manage")] },
						new PrivilegeGroup { Label = "Index", Names = [new("read"), new("view_index_metadata")] }
					]
				}
			),
			ComponentExample.Of(
				"Alternatives",
				_Privileges.Create,
				new PrivilegesModel { Groups = [new PrivilegeGroup { Names = [new("read"), new("manage")], Join = "or" }] }
			),
			ComponentExample.Of(
				"Note",
				_Privileges.Create,
				new PrivilegesModel
				{
					Groups = [new PrivilegeGroup { Note = new HtmlString("<p>Needs the <code>manage</code> role on the space</p>") }]
				}
			)
		]
	);
}
