// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Primitives.Method;

public static class MethodChipExamples
{
	public static ComponentSection Chips { get; } = new(
		"HTTP method chip",
		"The labelled method chip of an API page, with an icon. An operation that accepts several methods shows one joined chip, the main method first.",
		"api-method",
		[
			ComponentExample.Of("Single", _MethodChip.Create, new MethodChipModel { Methods = ["get"] }),
			ComponentExample.Of("Delete", _MethodChip.Create, new MethodChipModel { Methods = ["delete"] }),
			ComponentExample.Of("Several methods", _MethodChip.Create, new MethodChipModel { Methods = ["post", "put", "patch"] })
		]
	);
}
