// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Diagnostics;
using Microsoft.OpenApi;

namespace Elastic.ApiExplorer.Tests;

/// <summary>Reads of a spec for tests that only want the document, or a fake reader that returns one.</summary>
internal static class OpenApiReadTestExtensions
{
	/// <summary>The document, or null when the spec could not be read for any reason.</summary>
	public static async Task<OpenApiDocument?> DocumentOrNullAsync(this Task<ReadResult<OpenApiDocument>> read) => await read switch
	{
		Loaded<OpenApiDocument> loaded => loaded.Value,
		Missing => null,
		Unreadable<OpenApiDocument> => null,
		_ => throw new InvalidOperationException("ReadResult has no value")
	};

	/// <inheritdoc cref="DocumentOrNullAsync(Task{ReadResult{OpenApiDocument}})"/>
	public static async Task<OpenApiDocument?> DocumentOrNullAsync(this Task<LoadResult<OpenApiDocument>> read) => await read switch
	{
		Loaded<OpenApiDocument> loaded => loaded.Value,
		Unreadable<OpenApiDocument> => null,
		_ => throw new InvalidOperationException("LoadResult has no value")
	};

	/// <summary>What a fake stream reader returns: the spec it parsed, or an unreadable one for null.</summary>
	public static LoadResult<OpenApiDocument> ParsedSpec(OpenApiDocument? document) =>
		document is null ? new Unreadable<OpenApiDocument>([]) : new Loaded<OpenApiDocument>(document, []);

	/// <summary>What a fake file reader returns: the spec it parsed, or an unreadable one for null.</summary>
	public static ReadResult<OpenApiDocument> ReadSpec(OpenApiDocument? document) =>
		document is null ? new Unreadable<OpenApiDocument>([]) : new Loaded<OpenApiDocument>(document, []);
}
