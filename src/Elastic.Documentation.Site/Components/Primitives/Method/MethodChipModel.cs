// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Primitives.Method;

/// <summary>
/// The labelled method chip of an API page: an icon and the method in capitals. Several methods join into one chip, the
/// main one first, and a tooltip says the others work the same way. The page styles it with <c>api-method</c> rules.
/// </summary>
public sealed record MethodChipModel
{
	public required IReadOnlyList<string> Methods { get; init; }

	public bool IsGroup => Methods.Count > 1;

	public string Tooltip
	{
		get
		{
			var names = Methods.Select(static m => m.ToUpperInvariant()).ToArray();
			var others = names[1..];
			var alike = others.Length == 1 ? others[0] : string.Join(", ", others[..^1]) + " and " + others[^1];
			return $"{names[0]} is the main method. {alike} {(others.Length == 1 ? "works" : "work")} the same way: same parameters, body, and response.";
		}
	}
}
