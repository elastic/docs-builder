// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Navigation.RailHead;

/// <summary>The icon and the tone of a docs section, by its name. The docs bar and the rail head read the same table.</summary>
public static class SectionIdentity
{
	/// <summary>For a level that is not one of the sections the bar lists.</summary>
	public const string NeutralIcon = "documents";

	public static string IconFor(string title) => TryIconFor(title) ?? NeutralIcon;

	public static string? TryIconFor(string title) => title switch
	{
		"Guides" => "documentation",
		"Reference" => "list_bullet",
		"Troubleshoot" => "wrench",
		"Products" => "grid",
		"APIs" => "code",
		"Release notes" => "refresh_time",
		_ => null
	};

	public static RailTone ToneFor(string title) => title switch
	{
		"Guides" => RailTone.Guides,
		"Reference" => RailTone.Reference,
		"Troubleshoot" => RailTone.Troubleshoot,
		"Release notes" => RailTone.ReleaseNotes,
		"APIs" => RailTone.Apis,
		_ => RailTone.Default
	};
}
