// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

namespace Elastic.Documentation.Site.Components.Pages.ApiReference.ParamSummary;

public static class ParamSummaryExamples
{
	private static readonly string[] Names = ["index", "id", "routing"];

	public static ComponentSection Summaries { get; } = new(
		"Parameter summary",
		"The names of a folded section on one line. The punctuation says what the names are: braces for the fields of an object, bars for alternatives, commas for the rest. The page script fits the line and counts the names that do not fit.",
		"api-param-summary",
		[
			ComponentExample.Of("List", _ParamSummary.Create, new ParamSummaryModel { Names = Names, Style = ParamSummaryStyle.List }),
			ComponentExample.Of("Fields of an object", _ParamSummary.Create, new ParamSummaryModel { Names = Names }),
			ComponentExample.Of(
				"Fields of each object in an array",
				_ParamSummary.Create,
				new ParamSummaryModel { Names = Names, Style = ParamSummaryStyle.ArrayOfFields }
			),
			ComponentExample.Of(
				"Alternatives",
				_ParamSummary.Create,
				new ParamSummaryModel { Names = ["Dog", "Cat"], Style = ParamSummaryStyle.Variants }
			)
		]
	);
}
