// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using System.Runtime.CompilerServices;
using RazorSlices;

namespace Elastic.Documentation.Site.Components;

/// <summary>
/// One canonical use of a component. The style guide renders it live and shows its HTML, and tests assert against it,
/// so there is a single definition of what each component looks like.
/// </summary>
public sealed class ComponentExample
{
	private readonly Func<Cancel, Task<string>> _render;

	private ComponentExample(string title, string modelCode, Func<Cancel, Task<string>> render)
	{
		Title = title;
		ModelCode = modelCode;
		_render = render;
	}

	public string Title { get; }

	/// <summary>The model expression exactly as written in the example, for display in the style guide.</summary>
	public string ModelCode { get; }

	/// <summary>Set for examples shown on a dark or otherwise pinned surface.</summary>
	public string? Theme { get; init; }

	public static ComponentExample Of<TModel>(
		string title,
		Func<TModel, RazorSlice<TModel>> create,
		TModel model,
		[CallerArgumentExpression(nameof(model))] string modelCode = ""
	) => new(title, modelCode, ctx => RenderSliceAsync(create(model), ctx));

	/// <summary>An example whose HTML is written by something other than one slice, such as the Markdown renderer.</summary>
	/// <param name="code">What the guide shows under Code in place of a model expression.</param>
	public static ComponentExample FromHtml(string title, string code, Func<Cancel, Task<string>> render) => new(title, code, render);

	public Task<string> RenderAsync(Cancel ctx = default) => _render(ctx);

	private static async Task<string> RenderSliceAsync(RazorSlice slice, Cancel ctx)
	{
		using var writer = new StringWriter();
		await slice.RenderAsync(writer, cancellationToken: ctx);
		return writer.ToString().Trim();
	}
}

public sealed record ComponentSection(string Title, string Intro, string ClassName, IReadOnlyList<ComponentExample> Examples);
