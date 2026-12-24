// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Navigation.IdentityMenu;

public static class IdentityMenuExamples
{
	// A product mark of the shape the catalog hands over: inline SVG that takes its colour from the page.
	private const string Mark =
		"<svg viewBox=\"0 0 16 16\" fill=\"none\"><rect x=\"1\" y=\"2\" width=\"14\" height=\"3.5\" rx=\"1.75\" fill=\"currentColor\"/><rect x=\"1\" y=\"6.25\" width=\"14\" height=\"3.5\" rx=\"1.75\" fill=\"currentColor\" opacity=\".7\"/><rect x=\"1\" y=\"10.5\" width=\"14\" height=\"3.5\" rx=\"1.75\" fill=\"currentColor\" opacity=\".45\"/></svg>";

	public static ComponentSection Menus { get; } = new(
		"Identity menu",
		"Which thing this is and which version of it, as one control: a mark, the name, a chip and a menu that changes either. The groups hold versions, products or any other choice that moves to another page, and every item can carry its own mark. With nothing to choose it is a plain heading.",
		"identity-menu",
		[
			ComponentExample.Of(
				"Product and version",
				_IdentityMenu.Create,
				new IdentityMenuModel
				{
					Id = "identity-menu-example",
					Title = "Elasticsearch API",
					IconSvg = Mark,
					Chip = "v9",
					Groups =
					[
						new("Version", [new("v9 (latest)", "#", Selected: true), new("v8", "#")]),
						new(
							"Products",
							[
								new("Elasticsearch API", "#", Selected: true, IconSvg: Mark),
								new("Kibana API", "#", IconSvg: Mark),
								new("Elastic Cloud API", "#", IconSvg: Mark)
							]
						)
					],
					Footer = new("All APIs", "#")
				}
			),
			ComponentExample.Of(
				"Versions only",
				_IdentityMenu.Create,
				new IdentityMenuModel
				{
					Id = "identity-menu-versions",
					Title = "Kibana API",
					Chip = "v9",
					Groups = [new("Version", [new("v9", "#", Selected: true), new("v8", "#")])]
				}
			),
			ComponentExample.Of("Nothing to choose", _IdentityMenu.Create, new IdentityMenuModel { Title = "Logstash API", IconSvg = Mark })
		]
	);
}
