// Licensed to Elasticsearch B.V under one or more agreements.
// Elasticsearch B.V licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information

using Elastic.Documentation.Diagnostics;

namespace Elastic.Documentation.Testing;

public static class LoadResultTestExtensions
{
	/// <summary>The loaded record, null when the load is <see cref="Unreadable{T}"/>. For assertions only: product code matches on the case.</summary>
	public static T? ValueOrNull<T>(this LoadResult<T> result) where T : class => result is Loaded<T> loaded ? loaded.Value : null;

	/// <summary>The loaded record, null when the source is <see cref="Missing"/> or <see cref="Unreadable{T}"/>. For assertions only: product code matches on the case.</summary>
	public static T? ValueOrNull<T>(this ReadResult<T> result) where T : class => result is Loaded<T> loaded ? loaded.Value : null;
}
